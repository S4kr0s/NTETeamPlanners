using System.Windows;
using System.Windows.Controls;
using NtePlanner.App.Ui;
using NtePlanner.Core.Model;

namespace NtePlanner.App.Views;

/// <summary>Where a build comes from: own colour and letters per source, no copied logos.</summary>
public static class SourceMark
{
    public static (string Name, string Short, string Color) Info(BuildSource s) => s switch
    {
        BuildSource.Game => (L.T("In game", "Im Spiel"), "NTE", "#F7B21B"),
        BuildSource.Prydwen => ("Prydwen", "P", "#7C9BFF"),
        BuildSource.Kaiden => ("Kaiden", "K", "#FF7D6B"),
        BuildSource.NteBuild => ("ntebuild", "N", "#5ED6C1"),
        BuildSource.IcyVeins => ("Icy Veins", "IV", "#6EC6FF"),
        _ => (L.T("Own", "Eigener"), "★", "#DE9BF3"),
    };

    public static Border Of(BuildSource s, double size = 22)
    {
        var (name, text, color) = Info(s);
        return new Border
        {
            MinWidth = size, Height = size, CornerRadius = new(size * 0.3), Background = Theme.Of(color), Padding = new(size * 0.2, 0, size * 0.2, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = Kit.Big(text, size * 0.55, Theme.Of("#17151D")).At(HorizontalAlignment.Center),
        }.Tip(name);
    }
}
