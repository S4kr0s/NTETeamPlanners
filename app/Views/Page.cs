using System.Windows;
using System.Windows.Controls;
using NtePlanner.App.Ui;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

/// <summary>A page: title, filters, then one scrolling area.</summary>
public abstract class Page : DockPanel
{
    protected readonly StackPanel Filters = new() { Margin = new(24, 0, 24, 14) };
    protected readonly ScrollViewer Scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, FocusVisualStyle = null, Padding = new(24, 0, 14, 24) };

    protected Page(string title, string? hint = null)
    {
        var head = Row(12, Big(title, 26), hint is null ? null : Hint(hint).At(HorizontalAlignment.Left, VerticalAlignment.Bottom).Pad(0, 0, 0, 4)).Pad(24, 18, 24, 12);
        SetDock(head, Dock.Top);
        SetDock(Filters, Dock.Top);
        Children.Add(head);
        Children.Add(Filters);
        Children.Add(Scroll);
    }

    /// <summary>The way back to where this page was opened from, above the title.</summary>
    protected void ShowBack(State state, Shell shell)
    {
        if (shell.Back is not { } from) return;
        var name = from.Character is { } id ? L.T(state.Character(id).Name) : shell.NameOf(from.Page);
        var text = L.T($"Back to {name}", $"Zurück zu {name}");
        var back = Button(Row(10, Symbol("\uE72B", 14), from.Character is { } c ? new Art(state.Character(c).Icon, 30) : null, Say(text, 13.5, weight: FontWeights.SemiBold)), shell.GoBack, name: text).At(HorizontalAlignment.Left).Pad(24, 14, 24, 0);
        SetDock(back, Dock.Top);
        Children.Insert(0, back);
    }

    public double Offset => Scroll.VerticalOffset;
    /// <summary>Back to where the page was before it was rebuilt. Pages fill bit by bit, so this waits until they are long enough.</summary>
    public void Restore(double offset)
    {
        if (offset <= 0) return;
        void Stop() { Scroll.ScrollChanged -= Try; Scroll.PreviewMouseWheel -= Moved; }
        void Moved(object s, RoutedEventArgs e) => Stop();
        void Try(object s, ScrollChangedEventArgs e) { if (Scroll.ScrollableHeight < offset) return; Stop(); Scroll.ScrollToVerticalOffset(offset); }
        Scroll.ScrollChanged += Try;
        Scroll.PreviewMouseWheel += Moved;
    }

    protected static UIElement Empty(string glyph, string title, string text, params UIElement?[] actions)
    {
        var t = Say(text, 13.5, Theme.Muted, wrap: true);
        t.TextAlignment = TextAlignment.Center;
        t.MaxWidth = 460;
        return Column(12, Symbol(glyph, 44, Theme.Faint).At(HorizontalAlignment.Center), Title(title, 18).At(HorizontalAlignment.Center), t, Row(10, actions).At(HorizontalAlignment.Center)).Pad(0, 90);
    }

    /// <summary>Equal columns that fill the width; as many as fit.</summary>
    protected static Panel Columns(double min, double gap = 14, bool even = false) => new Tiles { Min = min, Gap = gap, Even = even };
}

/// <summary>Lays tiles out in equal columns, each new one into the shortest column.</summary>
public sealed class Tiles : Panel
{
    public double Min { get; init; } = 400;
    public double Gap { get; init; } = 14;
    /// <summary>All tiles as high as the highest.</summary>
    public bool Even { get; init; }
    double high;

    (int Count, double Width) Plan(double width)
    {
        if (double.IsInfinity(width)) width = Min;
        var n = Math.Max(1, (int)((width + Gap) / (Min + Gap)));
        return (n, (width - Gap * (n - 1)) / n);
    }

    protected override Size MeasureOverride(Size space)
    {
        var (n, w) = Plan(space.Width);
        if (Even)
        {
            foreach (UIElement c in Children) c.Measure(new(w, double.PositiveInfinity));
            high = Children.Cast<UIElement>().Select(c => c.DesiredSize.Height).DefaultIfEmpty().Max();
            var rows = (Children.Count + n - 1) / n;
            return new(double.IsInfinity(space.Width) ? Min : space.Width, Math.Max(0, rows * (high + Gap) - Gap));
        }
        var y = new double[n];
        foreach (UIElement c in Children)
        {
            c.Measure(new(w, double.PositiveInfinity));
            var i = Array.IndexOf(y, y.Min());
            y[i] += c.DesiredSize.Height + Gap;
        }
        return new(double.IsInfinity(space.Width) ? Min : space.Width, Math.Max(0, y.Max() - Gap));
    }

    protected override Size ArrangeOverride(Size space)
    {
        var (n, w) = Plan(space.Width);
        if (Even)
        {
            for (var k = 0; k < Children.Count; k++) Children[k].Arrange(new(k % n * (w + Gap), k / n * (high + Gap), w, high));
            return space;
        }
        var y = new double[n];
        foreach (UIElement c in Children)
        {
            var i = Array.IndexOf(y, y.Min());
            c.Arrange(new(i * (w + Gap), y[i], w, c.DesiredSize.Height));
            y[i] += c.DesiredSize.Height + Gap;
        }
        return space;
    }
}
