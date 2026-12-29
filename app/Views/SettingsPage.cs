using System.Diagnostics;
using System.Windows;
using NtePlanner.App.Ui;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

public sealed class SettingsPage : Page
{
    readonly IActions actions;
    readonly System.Windows.Controls.ContentControl app = new() { Focusable = false };

    /// <summary>The line about the app's own version.</summary>
    public void AppChanged()
    {
        var text = Column(2, Title($"NTE Planner {Controller.Version}", 14), Hint(actions.AppState.Length > 0 ? actions.AppState : L.T("New versions come from GitHub.", "Neue Versionen kommen von GitHub."), true));
        app.Content = Split(text, Row(8, Toggle(L.T("Update by itself", "Selbst aktualisieren"), actions.UpdateApp, () => actions.UpdateApp = !actions.UpdateApp),
            actions.AppReady is null ? Button(L.T("Check now", "Jetzt suchen"), actions.CheckApp) : Button(L.T("Install", "Installieren"), actions.InstallApp, "Primary")).At(HorizontalAlignment.Right));
    }

    public SettingsPage(State state, IActions actions) : base(L.T("Settings", "Einstellungen"))
    {
        this.actions = actions;
        AppChanged();
        var update = Button(L.T("Update", "Aktualisieren"), actions.Update);
        update.IsEnabled = actions.Busy is null;
        void Folder()
        {
            try { System.IO.Directory.CreateDirectory(actions.DataFolder); Process.Start("explorer.exe", $"\"{actions.DataFolder}\"")?.Dispose(); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or System.IO.IOException or UnauthorizedAccessException) { }
        }
        UIElement Line(string title, string hint, UIElement control)
        {
            ((FrameworkElement)control).VerticalAlignment = VerticalAlignment.Center;
            return Split(Column(2, Title(title, 14), Hint(hint, true)), control);
        }
        var sources = Column(10, [Title(L.T("Sources", "Quellen"), 14), .. actions.Sources.Select(s => (UIElement)Split(
            Row(10, Symbol(s.Ok ? "\uE73E" : "\uE7BA", 13, s.Ok ? Theme.Good : Theme.Warn), Say(s.Name, 13), Hint(s.State)), s.Fix is null ? new System.Windows.Controls.Border() : Button(L.T("Open", "Öffnen"), s.Fix)))]);
        var body = Column(12,
            Card(Line(L.T("Language", "Sprache"), L.T("The app only; the game's language does not matter.", "Nur die App; die Sprache des Spiels ist egal."), Choice([("en", "English"), ("de", "Deutsch")], L.Language, actions.SetLanguage)), 16),
            Card(Line(L.T("Game data", "Spieldaten"), state.Catalog.Characters.Count == 0 ? L.T("not loaded", "nicht geladen") : $"{L.T("Version", "Version")} {state.Catalog.GameVersion}, {L.Ago(state.Catalog.BuiltAt)}", update), 16),
            Card(sources, 16),
            Card(app, 16),
            Card(Line(L.T("Your data", "Deine Daten"), L.T("Everything stays on this PC.", "Alles bleibt auf diesem PC."), Button(L.T("Open folder", "Ordner öffnen"), Folder)), 16),
            Card(Column(6, Title(L.T("How the scan works", "So funktioniert der Scan"), 14), Hint(L.T(
                "When you enter the game, its server sends your account to your PC. The app listens on the network card and reads that. It does not touch the game: no clicks, no access to its memory or files. It is still a third-party tool that the game's publisher has not approved.",
                "Wenn du ins Spiel gehst, schickt dessen Server deinen Account an deinen PC. Die App hört an der Netzwerkkarte mit und liest das. Das Spiel fasst sie nicht an: keine Klicks, kein Zugriff auf Speicher oder Dateien. Sie bleibt trotzdem ein Dritt-Tool, das der Publisher nicht freigegeben hat."), true)), 16),
            Hint(L.T("Unofficial fan project. Game content belongs to Hotta Studio and Perfect World.", "Inoffizielles Fan-Projekt. Spielinhalte gehören Hotta Studio und Perfect World."), true));
        body.MaxWidth = 760;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        Scroll.Content = body;
    }
}
