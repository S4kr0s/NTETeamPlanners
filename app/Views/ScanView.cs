using System.Windows;
using System.Windows.Controls;
using NtePlanner.App.Ui;
using NtePlanner.Core.Decode;
using static NtePlanner.App.Ui.Kit;

namespace NtePlanner.App.Views;

public enum ScanStep { None, Permission, StartGame, LogIn, LogInAgain, Reading, Done, Failed }

/// <summary>The scan as three steps and four numbers that count up.</summary>
public sealed class ScanView(State state, Action cancel, Action finish, Action retry) : StackPanel
{
    public ScanStep Step { get; private set; }
    public IReadOnlyList<NtePlanner.Core.Model.Text> Gaps { get; set; } = [];
    Progress progress = new(0, 0, 0, 0, null);
    string? text;
    readonly TextBlock[] numbers = [.. Enumerable.Range(0, 4).Select(_ => Big("0", 30).At(HorizontalAlignment.Center))];

    public void Go(ScanStep step, string? message) { Step = step; text = message; Draw(); }

    public void Count(Progress p)
    {
        progress = p;
        foreach (var (block, n) in numbers.Zip([p.Characters, p.Arcs, p.Gear, p.Items])) { block.Text = L.N(n); block.Foreground = n > 0 ? Theme.Text : Theme.Faint; }
    }

    void Draw()
    {
        Children.Clear();
        var at = Step switch { ScanStep.Permission => 0, ScanStep.Reading => 2, ScanStep.Done => 3, ScanStep.Failed => -1, _ => 1 };
        var steps = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        string[] names = [L.T("Permission", "Erlaubnis"), L.T("Enter the game", "Ins Spiel"), L.T("Reading", "Lesen")];
        for (var i = 0; i < names.Length; i++)
        {
            var on = i == at;
            var done = i < at;
            steps.Children.Add(Column(8,
                new Border { Width = 38, Height = 38, CornerRadius = new(19), Background = done ? Theme.GoodSoft : on ? Theme.AccentSoft : Theme.Raised, BorderThickness = new(1.5), BorderBrush = done ? Theme.Good : on ? Theme.Accent : Theme.Line,
                    Child = (done ? Symbol("\uE73E", 15, Theme.Good) : (UIElement)Big((i + 1).ToString(), 16, on ? Theme.Accent : Theme.Faint)) is FrameworkElement f ? f.At(HorizontalAlignment.Center) : null },
                Say(names[i], 13, on || done ? Theme.Text : Theme.Faint, FontWeights.SemiBold).At(HorizontalAlignment.Center)));
        }
        Children.Add(steps);

        var (title, hint) = Step switch
        {
            ScanStep.Permission => (L.T("Please confirm the Windows prompt", "Bitte bestätige die Windows-Abfrage"), L.T("It is needed to read the login's network traffic.", "Sie ist nötig, um den Netzwerkverkehr beim Login zu lesen.")),
            ScanStep.StartGame => (L.T("Start the game and enter as usual", "Starte das Spiel und geh ganz normal rein"), L.T("The rest happens by itself.", "Der Rest passiert von selbst.")),
            ScanStep.LogIn => (L.T("The game is starting. Enter as usual", "Das Spiel startet. Geh ganz normal rein"), L.T("The rest happens by itself.", "Der Rest passiert von selbst.")),
            ScanStep.LogInAgain => (L.T("In the game: go back to the login screen, then enter again", "Im Spiel: zurück zum Login-Bildschirm, dann wieder ins Spiel"), L.T("No need to log out. Already on the login screen? Then just enter.", "Ausloggen ist nicht nötig. Schon im Login-Bildschirm? Dann einfach ins Spiel gehen.")),
            ScanStep.Reading => (L.T("Reading your account", "Dein Account wird gelesen"), L.T("You can already play.", "Du kannst schon spielen.")),
            ScanStep.Done => (L.T("Done", "Fertig"), Gaps.Count == 0 ? L.T("Everything was read.", "Alles wurde gelesen.") : L.T("Not everything arrived. Scan again if something is missing: ", "Nicht alles kam an. Scanne nochmal, falls etwas fehlt: ") + string.Join(", ", Gaps.Select(L.T))),
            _ => (L.T("That did not work", "Das hat nicht geklappt"), text ?? ""),
        };
        var h = Say(hint, 13.5, Theme.Muted, wrap: true);
        h.TextAlignment = TextAlignment.Center;
        Children.Add(Column(6, Big(title, 20).At(HorizontalAlignment.Center), h).Pad(0, 26, 0, 22));

        if (Step is ScanStep.Reading or ScanStep.Done)
        {
            var g = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new(-5, 0, -5, 22) };
            string[] kinds = [L.T("Characters", "Charaktere"), L.T("Arcs", "Arkus"), L.T("Console parts", "Konsolenteile"), L.T("Items", "Gegenstände")];
            for (var i = 0; i < kinds.Length; i++)
            {
                (numbers[i].Parent as Panel)?.Children.Remove(numbers[i]);
                g.Children.Add(Card(Column(2, numbers[i], Hint(kinds[i]).At(HorizontalAlignment.Center)), 12).Pad(5, 0, 5));
            }
            Children.Add(g);
            Count(progress);
        }
        Children.Add((Step switch
        {
            ScanStep.Done => Button(state.Account is null ? L.T("Close", "Schließen") : L.T("Show characters", "Charaktere ansehen"), finish, "Primary"),
            ScanStep.Failed => Button(L.T("Try again", "Nochmal versuchen"), retry, "Primary"),
            _ => Button(L.T("Cancel", "Abbrechen"), cancel),
        }).At(HorizontalAlignment.Center));
    }
}
