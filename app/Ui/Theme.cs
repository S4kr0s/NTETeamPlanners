using System.Windows;
using System.Windows.Media;
using NtePlanner.Core.Model;

namespace NtePlanner.App.Ui;

/// <summary>Colours, fonts and sizes. Spacing and radii follow EasyKit (4, 8, 12, 16, 24 and 7, 10, 14, 16).</summary>
public static class Theme
{
    public static readonly Brush Window = Of("#15141A");
    public static readonly Brush Panel = Of("#1C1B22");
    public static readonly Brush Card = Of("#24222C");
    public static readonly Brush Raised = Of("#2D2B37");
    public static readonly Brush Popup = Of("#2A2833");
    public static readonly Brush Line = Of("#34313F");
    public static readonly Brush LineStrong = Of("#4A4658");
    public static readonly Brush Scroll = Of("#4A4658");
    public static readonly Brush Text = Of("#F4F2F9");
    public static readonly Brush Muted = Of("#A8A3B8");
    public static readonly Brush Faint = Of("#6E697F");
    public static readonly Brush Accent = Of("#DE9BF3");
    public static readonly Brush AccentSoft = Of("#33DE9BF3");
    public static readonly Brush OnAccent = Of("#23142B");
    public static readonly Brush Good = Of("#6FDDA5");
    public static readonly Brush GoodSoft = Of("#266FDDA5");
    public static readonly Brush Warn = Of("#FFB95E");
    public static readonly Brush WarnSoft = Of("#26FFB95E");
    public static readonly Brush Bad = Of("#FF7A8A");
    public static readonly Brush BadSoft = Of("#26FF7A8A");

    public static readonly FontFamily Body = new("Segoe UI Variable Text, Segoe UI");
    /// <summary>Numbers and headings, close to the signage look of the game.</summary>
    public static readonly FontFamily Display = new("Bahnschrift");

    public static Color RarityColor(Rarity r) => r switch
    {
        Rarity.Orange => Hex("#F7B21B"), Rarity.Purple => Hex("#D63EC4"), Rarity.Blue => Hex("#3E73FF"), Rarity.Green => Hex("#2FB891"), _ => Hex("#A3A3AD"),
    };

    public static Color Hex(string s) => (Color)ColorConverter.ConvertFromString(s);
    public static Brush Of(string s) => Solid(Hex(s));
    public static SolidColorBrush Solid(Color c, double alpha = 1)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)(c.A * alpha), c.R, c.G, c.B));
        b.Freeze();
        return b;
    }
    public static Brush Fade(Color from, Color to, double angle = 90)
    {
        var b = new LinearGradientBrush(from, to, angle);
        b.Freeze();
        return b;
    }
    public static Color Alpha(Color c, double a) => Color.FromArgb((byte)(255 * a), c.R, c.G, c.B);
}
