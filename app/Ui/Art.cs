using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NtePlanner.App.Ui;

/// <summary>A picture from the game, loaded in the background. Shows nothing until it is there.</summary>
public sealed class Art : Decorator
{
    /// <summary>Asset path to local file. Set once at start.</summary>
    public static Func<string, Task<string?>> Source { get; set; } = _ => Task.FromResult<string?>(null);
    static readonly ConcurrentDictionary<(string, int), Task<BitmapSource?>> cache = new();
    /// <summary>Told about a picture that could not be read.</summary>
    public static Action<string, Exception>? Failed { get; set; }
    /// <summary>After an update: pictures that were missing before may exist now.</summary>
    public static void Forget() => cache.Clear();
    static int pending;
    /// <summary>Pictures still loading; the off-screen renderer waits for 0.</summary>
    public static int Pending => pending;

    public Art(string? path, double size, Brush? tint = null, Action<BitmapSource>? loaded = null) : this(path, size, size, tint, Stretch.Uniform, loaded) { }

    public Art(string? path, double width, double height, Brush? tint = null, Stretch stretch = Stretch.Uniform, Action<BitmapSource>? loaded = null)
    {
        Width = width;
        Height = height;
        IsHitTestVisible = false;
        if (string.IsNullOrEmpty(path)) { Missing(); return; }
        Show(path, tint, stretch, loaded);
    }

    /// <summary>A big picture that is not there keeps its place with a mark, a small one next to a text gives the place up.</summary>
    void Missing()
    {
        if (Width < 24) { Visibility = Visibility.Collapsed; return; }
        Child = Kit.Big("?", Math.Min(Width, Height) * 0.4, Theme.Faint).At(HorizontalAlignment.Center);
    }

    async void Show(string path, Brush? tint, Stretch stretch, Action<BitmapSource>? loaded)
    {
        pending++;
        try
        {
            if (await Load(path, (int)Math.Max(Width, Height) * 2) is not { } image) { Missing(); return; }
            if (tint is null)
            {
                var i = new Image { Source = image, Stretch = stretch };
                RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
                Child = i;
            }
            else
            {
                var mask = new ImageBrush(image) { Stretch = stretch };
                RenderOptions.SetBitmapScalingMode(mask, BitmapScalingMode.HighQuality);
                Child = new Border { Background = tint, OpacityMask = mask };
            }
            loaded?.Invoke(image);
        }
        finally { pending--; }
    }

    public static Task<BitmapSource?> Load(string path, int pixels)
    {
        // Few sizes, so one picture is not decoded again for every place it appears in.
        var size = pixels <= 128 ? 128 : pixels <= 256 ? 256 : pixels <= 640 ? 640 : 1280;
        return cache.GetOrAdd((path, size), k => Retry(k, Task.Run(async () =>
        {
            try
            {
                if (await Source(k.Item1) is not { } file) { Failed?.Invoke(k.Item1, new FileNotFoundException()); return null; }
                using var s = new MemoryStream(await File.ReadAllBytesAsync(file));
                // Only after the last await: a picture belongs to the thread that creates it.
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.DecodePixelWidth = k.Item2;
                b.StreamSource = s;
                b.EndInit();
                b.Freeze();
                return (BitmapSource?)b;
            }
            catch (Exception e) when (e is IOException or NotSupportedException or InvalidOperationException or ArgumentException or UnauthorizedAccessException) { Failed?.Invoke(k.Item1, e); return null; }
        })));
    }

    /// <summary>A picture that failed is asked for again a minute later at the earliest, for example once the connection is back.</summary>
    static Task<BitmapSource?> Retry((string, int) key, Task<BitmapSource?> load)
    {
        _ = Task.Run(async () =>
        {
            if (await load is not null) return;
            await Task.Delay(TimeSpan.FromMinutes(1));
            cache.TryRemove(KeyValuePair.Create(key, load));
        });
        return load;
    }

    /// <summary>The colour a picture is remembered by: its strongest hue, brightened for a dark background.</summary>
    public static Color Signature(BitmapSource image)
    {
        var small = new FormatConvertedBitmap(new TransformedBitmap(image, new ScaleTransform(32.0 / image.PixelWidth, 32.0 / image.PixelHeight)), PixelFormats.Bgra32, null, 0);
        var stride = small.PixelWidth * 4;
        var data = new byte[stride * small.PixelHeight];
        small.CopyPixels(data, stride, 0);
        var weight = new double[24];
        for (var i = 0; i < data.Length; i += 4)
        {
            if (data[i + 3] < 200) continue;
            var (h, s, v) = Hsv(data[i + 2], data[i + 1], data[i]);
            // Skin tones would win in every portrait.
            if (h is > 8 and < 42 && s < 0.5) continue;
            weight[(int)(h / 15) % 24] += s * s * v;
        }
        var best = Array.IndexOf(weight, weight.Max());
        return weight[best] < 4 ? Color.FromRgb(0xB9, 0xB4, 0xD6) : FromHsv(best * 15 + 7, 0.5, 0.95);
    }

    static (double H, double S, double V) Hsv(byte r, byte g, byte b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        var h = d == 0 ? 0 : max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return ((h * 60 + 360) % 360, max == 0 ? 0 : d / max, max / 255);
    }

    static Color FromHsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        var (r, g, b) = ((int)(h / 60) % 6) switch { 0 => (c, x, 0d), 1 => (x, c, 0d), 2 => (0d, c, x), 3 => (0d, x, c), 4 => (x, 0d, c), _ => (c, 0d, x) };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}
