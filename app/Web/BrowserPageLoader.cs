using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using NtePlanner.Core.Web;

namespace NtePlanner.App.Web;

/// <summary>
/// Opens pages in a normal browser window and reads what the browser shows. Nothing about the browser
/// is changed and no check is answered: if the site wants a person, the result is
/// <see cref="PageStatus.NeedsUser"/> and the app calls <see cref="ShowToUserAsync"/>.
/// Create and use it on the UI thread.
/// </summary>
public sealed class BrowserPageLoader : IPageLoader, IDisposable
{
    static readonly TimeSpan LoadLimit = TimeSpan.FromSeconds(45);
    static readonly TimeSpan CheckLimit = TimeSpan.FromSeconds(20);

    readonly SiteGate gate;
    readonly string profileFolder;
    readonly WebView2 view = new();
    readonly SemaphoreSlim turn = new(1, 1);
    Window? window;
    bool closing;

    public BrowserPageLoader(SiteGate gate, string profileFolder)
    {
        this.gate = gate;
        this.profileFolder = profileFolder;
    }

    public async Task<PageResult> LoadAsync(Uri url, CancellationToken ct) =>
        await view.Dispatcher.Invoke(() => LoadHereAsync(url, ct));

    async Task<PageResult> LoadHereAsync(Uri url, CancellationToken ct)
    {
        await turn.WaitAsync(ct);
        try
        {
            using var pass = await gate.EnterAsync(url, ct);
            if (pass is null) return new(url, PageStatus.Refused, Detail: "robots.txt");
            await StartAsync();
            var code = await NavigateAsync(url, ct);
            var html = await SettledAsync(ct);
            if (BotCheck.Is(html)) return new(url, PageStatus.NeedsUser, Detail: "bot check");
            // The code can belong to a check page that has since made way for the real one.
            if (code is 404 or 410) return new(url, PageStatus.NotFound, Detail: $"{code}");
            if (code == 0 || code >= 500) return new(url, PageStatus.Failed, Detail: $"{code}");
            return new(view.Source ?? url, PageStatus.Ok, html);
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or HttpRequestException or TimeoutException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return new(url, PageStatus.Failed, Detail: e.Message);
        }
        finally { turn.Release(); }
    }

    /// <summary>Shows the page as it is and waits until the person got past the check or closed the window.</summary>
    public async Task<bool> ShowToUserAsync(CancellationToken ct)
    {
        if (window is null) return false;
        window.ShowInTaskbar = true;
        window.WindowState = WindowState.Normal;
        Place(window, visible: true);
        window.Show();
        window.Activate();
        try
        {
            while (window.IsVisible)
            {
                await Task.Delay(1000, ct);
                if (!BotCheck.Is(await HtmlAsync())) return true;
            }
            return false;
        }
        finally { Park(); }
    }

    Task? started;
    /// <summary>True when the browser could not be started; the next update tries it with a new one.</summary>
    public bool Broken => started?.IsFaulted == true;
    Task StartAsync() => started ??= BeginAsync();

    async Task BeginAsync()
    {
        window ??= NewWindow();
        // WebView2 needs a window that exists. It stays outside the screen until a person is needed.
        window.Show();
        var environment = await CoreWebView2Environment.CreateAsync(null, profileFolder).WaitAsync(LoadLimit);
        await view.EnsureCoreWebView2Async(environment).WaitAsync(LoadLimit);
        view.CoreWebView2!.NewWindowRequested += (_, e) => e.Handled = true;
        view.CoreWebView2.DownloadStarting += (_, e) => e.Cancel = true;
        view.CoreWebView2.IsMuted = true;
    }

    Window NewWindow()
    {
        var w = new Window { Title = "NTE Planner", Width = 1280, Height = 900, Content = view, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        Place(w, visible: false);
        w.Closing += (_, e) =>
        {
            if (closing) return;
            e.Cancel = true;
            w.Hide();
        };
        return w;
    }

    void Park()
    {
        if (window is null) return;
        window.ShowInTaskbar = false;
        Place(window, visible: false);
        window.Show();
    }

    static void Place(Window w, bool visible)
    {
        w.Left = visible ? SystemParameters.WorkArea.Left + Math.Max(0, (SystemParameters.WorkArea.Width - w.Width) / 2) : SystemParameters.VirtualScreenLeft - w.Width - 100;
        w.Top = visible ? SystemParameters.WorkArea.Top + Math.Max(0, (SystemParameters.WorkArea.Height - w.Height) / 2) : SystemParameters.VirtualScreenTop;
    }

    async Task<int> NavigateAsync(Uri url, CancellationToken ct)
    {
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Completed(object? s, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult(e.HttpStatusCode);
        view.CoreWebView2.NavigationCompleted += Completed;
        try
        {
            view.CoreWebView2.Navigate(url.ToString());
            return await done.Task.WaitAsync(LoadLimit, ct);
        }
        finally { view.CoreWebView2.NavigationCompleted -= Completed; }
    }

    /// <summary>Waits until the page stops growing. A check page may pass by itself, as in any browser.</summary>
    async Task<string> SettledAsync(CancellationToken ct)
    {
        var start = DateTime.UtcNow;
        var html = "";
        var before = 0;
        for (var same = 0; ;)
        {
            await Task.Delay(700, ct);
            var now = await HtmlAsync();
            var check = BotCheck.Is(now);
            // The words count, not the markup: adverts keep changing that for as long as the page is open.
            var words = await WordsAsync();
            same = !check && words > 200 && Math.Abs(words - before) < 40 ? same + 1 : 0;
            before = words;
            html = now;
            if (same >= 2 || DateTime.UtcNow - start > (check ? CheckLimit : LoadLimit)) return html;
        }
    }

    async Task<int> WordsAsync() =>
        int.TryParse(await view.CoreWebView2.ExecuteScriptAsync("(document.querySelector('main') || document.body)?.innerText.length ?? 0").WaitAsync(LoadLimit), out var n) ? n : 0;

    async Task<string> HtmlAsync()
    {
        var json = await view.CoreWebView2.ExecuteScriptAsync("document.documentElement ? document.documentElement.outerHTML : ''").WaitAsync(LoadLimit);
        return JsonSerializer.Deserialize<string>(json) ?? "";
    }

    public void Dispose()
    {
        closing = true;
        view.Dispose();
        window?.Close();
        turn.Dispose();
    }
}
