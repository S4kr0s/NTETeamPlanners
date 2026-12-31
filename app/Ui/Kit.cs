using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using NtePlanner.Core.Model;

namespace NtePlanner.App.Ui;

/// <summary>The app's building blocks. Views are put together from these in plain C#.</summary>
public static class Kit
{
    public static readonly DependencyProperty CornerProperty = DependencyProperty.RegisterAttached("Corner", typeof(CornerRadius), typeof(Kit), new PropertyMetadata(new CornerRadius(10)));
    public static CornerRadius GetCorner(DependencyObject o) => (CornerRadius)o.GetValue(CornerProperty);
    public static void SetCorner(DependencyObject o, CornerRadius v) => o.SetValue(CornerProperty, v);

    // Text

    public static TextBlock Say(string text, double size = 13, Brush? color = null, FontWeight? weight = null, bool wrap = false) => new()
    {
        Text = text, FontSize = size, Foreground = color ?? Theme.Text, FontWeight = weight ?? FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };
    public static TextBlock Hint(string text, bool wrap = false) => Say(text, 12, Theme.Muted, wrap: wrap);
    public static TextBlock Title(string text, double size = 16) => Say(text, size, weight: FontWeights.SemiBold);
    /// <summary>Numbers and names in the display face.</summary>
    public static TextBlock Big(string text, double size = 22, Brush? color = null)
    {
        var t = Say(text, size, color, FontWeights.SemiBold);
        t.FontFamily = Theme.Display;
        return t;
    }

    // Layout

    public static StackPanel Row(double gap, params UIElement?[] items) => Stack(Orientation.Horizontal, gap, items);
    public static StackPanel Column(double gap, params UIElement?[] items) => Stack(Orientation.Vertical, gap, items);
    static StackPanel Stack(Orientation o, double gap, UIElement?[] items)
    {
        var p = new StackPanel { Orientation = o };
        foreach (var i in items)
        {
            if (i is null) continue;
            if (p.Children.Count > 0 && i is FrameworkElement f)
                f.Margin = o == Orientation.Horizontal ? new(f.Margin.Left + gap, f.Margin.Top, f.Margin.Right, f.Margin.Bottom) : new(f.Margin.Left, f.Margin.Top + gap, f.Margin.Right, f.Margin.Bottom);
            p.Children.Add(i);
        }
        return p;
    }
    /// <summary>Left part takes the space, right part keeps its size.</summary>
    public static DockPanel Split(UIElement left, UIElement right)
    {
        var d = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(right, Dock.Right);
        d.Children.Add(right);
        d.Children.Add(left);
        return d;
    }
    public static WrapPanel Wrap(double gap, IEnumerable<UIElement> items)
    {
        var p = new WrapPanel { Margin = new(0, 0, -gap, -gap) };
        foreach (var i in items)
        {
            if (i is FrameworkElement f) f.Margin = new(0, 0, gap, gap);
            p.Children.Add(i);
        }
        return p;
    }
    public static Grid Layers(params UIElement?[] items)
    {
        var g = new Grid();
        foreach (var i in items) if (i is not null) g.Children.Add(i);
        return g;
    }
    public static T At<T>(this T e, HorizontalAlignment h, VerticalAlignment v = VerticalAlignment.Center) where T : FrameworkElement
    {
        e.HorizontalAlignment = h;
        e.VerticalAlignment = v;
        return e;
    }
    public static T Pad<T>(this T e, double left, double top = 0, double right = 0, double bottom = 0) where T : FrameworkElement
    {
        e.Margin = new(left, top, right, bottom);
        return e;
    }
    public static T Wide<T>(this T e, double width) where T : FrameworkElement { e.Width = width; return e; }
    public static T Tip<T>(this T e, object? tip) where T : FrameworkElement
    {
        if (tip is not null) { e.ToolTip = tip; ToolTipService.SetInitialShowDelay(e, 250); ToolTipService.SetShowDuration(e, 60_000); }
        return e;
    }
    public static T Name<T>(this T e, string name) where T : DependencyObject { System.Windows.Automation.AutomationProperties.SetName(e, name); return e; }

    // Surfaces

    public static Border Card(UIElement content, double padding = 14, Brush? fill = null, double radius = 14) => new()
    {
        Background = fill ?? Theme.Card, BorderBrush = Theme.Line, BorderThickness = new(1), CornerRadius = new(radius), Padding = new(padding), Child = content,
    };
    public static Border Chip(string text, Brush? color = null, Brush? fill = null, string? icon = null, double size = 12) => new()
    {
        Background = fill ?? Theme.Raised, CornerRadius = new(20), Padding = new(icon is null ? 9 : 6, 3, 9, 3), VerticalAlignment = VerticalAlignment.Center,
        Child = Row(5, icon is null ? null : new Art(icon, size + 3, color ?? Theme.Text), Say(text, size, color ?? Theme.Text, FontWeights.Medium)),
    };
    public static Border Badge(string text, Brush? fill = null, Brush? color = null, double size = 12)
    {
        var t = Big(text, size, color ?? Theme.Text);
        return new() { Background = fill ?? Theme.Of("#D9101014"), CornerRadius = new(6), Padding = new(5, 1, 5, 1), Child = t, VerticalAlignment = VerticalAlignment.Center };
    }
    public static Border Divider() => new() { Height = 1, Background = Theme.Line, Margin = new(0, 4, 0, 4) };

    // Buttons

    public static Button Button(object content, Action click, string style = "Quiet", string? name = null)
    {
        var b = new Button { Content = content, Style = (Style)Application.Current.Resources[style], FontSize = 13, FontWeight = FontWeights.SemiBold };
        b.Click += (_, _) => click();
        if ((name ?? content as string) is { } n) b.Name(n);
        return b;
    }
    public static Button Glyph(string glyph, string name, Action click, double size = 14, string style = "Plain")
    {
        var b = Button(Symbol(glyph, size), click, style, name).Tip(name);
        b.Padding = new(8);
        return b;
    }
    /// <summary>A symbol of Windows' own icon font.</summary>
    public static TextBlock Symbol(string glyph, double size = 16, Brush? color = null)
    {
        var t = Say(glyph, size, color);
        if (color is null) t.ClearValue(TextBlock.ForegroundProperty);
        t.FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets");
        return t;
    }
    /// <summary>Tells screen readers which pill is on.</summary>
    public static void Mark(DependencyObject b, bool on) => System.Windows.Automation.AutomationProperties.SetItemStatus(b, on ? L.T("on", "an") : L.T("off", "aus"));
    /// <summary>Pick one of several, as pills.</summary>
    public static Border Choice<T>(IEnumerable<(T Value, string Text)> options, T chosen, Action<T> pick) where T : notnull
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (value, text) in options)
        {
            var on = EqualityComparer<T>.Default.Equals(value, chosen);
            var b = Button(text, () => pick(value), "Plain");
            b.Background = on ? Theme.AccentSoft : Brushes.Transparent;
            b.Foreground = on ? Theme.Text : Theme.Muted;
            b.Padding = new(12, 6, 12, 6);
            SetCorner(b, new(9));
            Mark(b, on);
            row.Children.Add(b);
        }
        return new() { Background = Theme.Card, BorderBrush = Theme.Line, BorderThickness = new(1), CornerRadius = new(12), Padding = new(3), Child = row, HorizontalAlignment = HorizontalAlignment.Left };
    }
    /// <summary>A filter pill that is on or off.</summary>
    public static Button Toggle(string text, bool on, Action click, string? icon = null, bool tint = true)
    {
        var color = on ? Theme.Text : Theme.Muted;
        var b = Button(Row(6, icon is null ? null : new Art(icon, 18, tint ? color : null), Say(text, 12.5, color, FontWeights.Medium)), click, "Plain", text);
        b.Background = on ? Theme.AccentSoft : Theme.Card;
        b.BorderBrush = on ? Theme.Accent : Theme.Line;
        b.Padding = new(10, 5, 11, 5);
        SetCorner(b, new(20));
        Mark(b, on);
        return b;
    }

    // Game pieces

    public static LinearGradientBrush RarityFill(Rarity r)
    {
        var c = Theme.RarityColor(r);
        return new(Theme.Hex("#2B2932"), Color.FromRgb((byte)(c.R * 0.55 + 18), (byte)(c.G * 0.55 + 16), (byte)(c.B * 0.55 + 20)), 90);
    }
    /// <summary>An item the way the game shows it: dark tile, rarity glow and bar at the bottom.</summary>
    public static Grid ItemTile(string? icon, Rarity rarity, double size, string? corner = null, bool dim = false)
    {
        var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        var radius = Math.Max(6, size * 0.14);
        g.Children.Add(new Border { CornerRadius = new(radius), Background = Theme.Solid(Theme.RarityColor(rarity)) });
        g.Children.Add(new Border { CornerRadius = new(radius, radius, radius * 0.7, radius * 0.7), Background = RarityFill(rarity), Margin = new(0, 0, 0, Math.Max(2, size * 0.045)) });
        g.Children.Add(new Art(icon, size * 0.9));
        if (corner is not null) g.Children.Add(Badge(corner, size: Math.Clamp(size * 0.2, 10, 15)).At(HorizontalAlignment.Right, VerticalAlignment.Bottom).Pad(0, 0, 3, Math.Max(4, size * 0.08)));
        if (dim) g.Opacity = 0.35;
        return g;
    }
    /// <summary>Small steps, such as ascensions or refinement: filled up to <paramref name="have"/>.</summary>
    public static StackPanel Pips(int have, int all, Brush color, double size = 9)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < all; i++)
            p.Children.Add(new Border { Width = size, Height = size, CornerRadius = new(2), RenderTransform = new RotateTransform(45, size / 2, size / 2), Margin = new(i == 0 ? 2 : size * 0.65, 2, 2, 2),
                Background = i < have ? color : Brushes.Transparent, BorderBrush = i < have ? color : Theme.LineStrong, BorderThickness = new(1.5) });
        return p;
    }
    public static Border Bar(double part, Brush color, double height = 5)
    {
        part = double.IsFinite(part) ? Math.Clamp(part, 0, 1) : 0;
        var g = new Grid();
        g.ColumnDefinitions.Add(new() { Width = new(part, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new() { Width = new(1 - part, GridUnitType.Star) });
        g.Children.Add(new Border { Background = color, CornerRadius = new(height / 2) });
        return new() { Height = height, CornerRadius = new(height / 2), Background = Theme.Raised, Child = g };
    }

    /// <summary>Fills a panel a few pieces at a time, so a long page opens at once.</summary>
    public static async void Fill(Panel panel, IEnumerable<Func<UIElement>> items, int first = 8)
    {
        var mark = panel.Tag = new object();
        panel.Children.Clear();
        // Nobody sees the rest once the page is gone.
        void Gone(object s, RoutedEventArgs e) { panel.Unloaded -= Gone; if (panel.Tag == mark) panel.Tag = null; }
        panel.Unloaded += Gone;
        var n = 0;
        foreach (var make in items)
        {
            if (++n > first && n % 3 == 0) await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            if (panel.Tag != mark) return;
            panel.Children.Add(make());
        }
    }

    /// <summary>
    /// Sideways scrolling inside a page that scrolls up and down: the wheel keeps moving the page,
    /// Shift + wheel, touchpad and dragging move this row.
    /// </summary>
    public static ScrollViewer Sideways(UIElement content)
    {
        var s = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = content, Focusable = false, PanningMode = PanningMode.HorizontalFirst };
        s.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { s.ScrollToHorizontalOffset(s.HorizontalOffset - e.Delta); return; }
            (VisualTreeHelper.GetParent(s) as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        };
        Point? from = null;
        double start = 0;
        s.PreviewMouseLeftButtonDown += (_, e) => { from = e.OriginalSource is DependencyObject o && Under<ButtonBase>(o, s) is null && Under<ScrollBar>(o, s) is null ? e.GetPosition(s) : null; start = s.HorizontalOffset; };
        s.PreviewMouseMove += (_, e) =>
        {
            if (from is not { } p || e.LeftButton != MouseButtonState.Pressed) { if (s.IsMouseCaptured) s.ReleaseMouseCapture(); return; }
            var dx = e.GetPosition(s).X - p.X;
            if (Math.Abs(dx) > 5 && !s.IsMouseCaptured) s.CaptureMouse();
            if (s.IsMouseCaptured) s.ScrollToHorizontalOffset(start - dx);
        };
        s.PreviewMouseLeftButtonUp += (_, _) => { from = null; if (s.IsMouseCaptured) s.ReleaseMouseCapture(); };
        return s;
    }
    static T? Under<T>(DependencyObject o, DependencyObject stop) where T : DependencyObject
    {
        for (DependencyObject? x = o; x is not null && x != stop; x = x is Visual ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x)) if (x is T t) return t;
        return null;
    }
}

/// <summary>A ring that fills with progress around any content.</summary>
public sealed class Ring(double part, Brush color, double thickness = 3.5) : Decorator
{
    protected override void OnRender(DrawingContext dc)
    {
        var r = Math.Min(ActualWidth, ActualHeight) / 2 - thickness / 2;
        if (r <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(Theme.Raised, new Pen(Theme.Line, thickness), c, r, r);
        var p = Math.Clamp(double.IsFinite(part) ? part : 0, 0, 1);
        if (p <= 0) return;
        var pen = new Pen(color, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (p >= 0.999) { dc.DrawEllipse(null, pen, c, r, r); return; }
        var a = p * Math.PI * 2;
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new(c.X, c.Y - r), false, false);
            x.ArcTo(new(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new(r, r), 0, p > 0.5, SweepDirection.Clockwise, true, true);
        }
        dc.DrawGeometry(null, pen, g);
    }
}

/// <summary>
/// The console of a character: free cells as sockets, modules as joined blocks like in the game.
/// </summary>
public sealed class ConsoleGrid : FrameworkElement
{
    readonly int[][] grid;
    readonly List<(IReadOnlyList<Cell> Cells, Color Color, string? Mark)> modules;
    readonly double cell;
    readonly int top, left;

    public ConsoleGrid(int[][] grid, IEnumerable<(IReadOnlyList<Cell>, Color, string?)> modules, double cell = 30)
    {
        this.grid = grid;
        this.cell = cell;
        this.modules = [.. modules];
        var used = Cells().ToList();
        if (used.Count == 0) { Width = Height = 0; return; }
        top = used.Min(c => c.Row);
        left = used.Min(c => c.Column);
        Width = (used.Max(c => c.Column) - left + 1) * cell;
        Height = (used.Max(c => c.Row) - top + 1) * cell;
    }

    IEnumerable<Cell> Cells()
    {
        for (var r = 0; r < grid.Length; r++) for (var c = 0; c < grid[r].Length; c++) if (grid[r][c] >= 0) yield return new(r, c);
    }

    Rect Box(Cell c, double inset) => new((c.Column - left) * cell + inset, (c.Row - top) * cell + inset, cell - 2 * inset, cell - 2 * inset);

    protected override void OnRender(DrawingContext dc)
    {
        if (Width == 0) return;
        var socket = new Pen(Theme.LineStrong, 1.2);
        foreach (var c in Cells()) dc.DrawRoundedRectangle(Theme.Window, socket, Box(c, 2), 5, 5);
        foreach (var (cells, color, mark) in modules)
        {
            Geometry shape = Geometry.Empty;
            var set = cells.ToHashSet();
            foreach (var c in cells)
            {
                shape = Join(shape, new RectangleGeometry(Box(c, 2), 5, 5));
                if (set.Contains(c with { Column = c.Column + 1 })) { var b = Box(c, 2); shape = Join(shape, new RectangleGeometry(new(b.Right - 5, b.Top, 14, b.Height))); }
                if (set.Contains(c with { Row = c.Row + 1 })) { var b = Box(c, 2); shape = Join(shape, new RectangleGeometry(new(b.Left, b.Bottom - 5, b.Width, 14))); }
            }
            var light = Color.FromRgb((byte)Math.Min(255, color.R * 0.6 + 110), (byte)Math.Min(255, color.G * 0.6 + 110), (byte)Math.Min(255, color.B * 0.6 + 110));
            dc.DrawGeometry(new LinearGradientBrush(light, color, 60), new Pen(Theme.Solid(light), 1.2), shape);
            foreach (var c in cells) dc.DrawRoundedRectangle(null, new Pen(Theme.Solid(Colors.White, 0.28), 1), Box(c, 5), 3, 3);
            if (mark is null || cells.Count == 0) continue;
            var t = new FormattedText(mark, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Theme.Display, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), cell * 0.46, Theme.Of("#3A2200"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var at = Box(cells.OrderBy(c => c.Row).ThenBy(c => c.Column).First(), 0);
            dc.DrawText(t, new(at.X + (cell - t.Width) / 2, at.Y + (cell - t.Height) / 2));
        }
    }

    static Geometry Join(Geometry a, Geometry b) => Geometry.Combine(a, b, GeometryCombineMode.Union, null);
}
