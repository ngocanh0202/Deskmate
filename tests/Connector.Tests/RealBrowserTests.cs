using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Connector.Core;
using Connector.Platform.Input;
using Connector.Platform.Sessions;
using Connector.Platform.Tabs;
using static Connector.Platform.Native;
namespace Connector.Tests;

/// <summary>Drags a tab out of a real browser with the real mouse. GitHub runs it; never run it on a machine somebody is using.</summary>
public sealed class RealBrowserTests : SessionTestBase
{
    /// <summary>The other machine: its pages open in the usual window of the same browser.</summary>
    sealed class Opening(BrowserTabs real) : IBrowserTabs
    {
        public volatile string? Opened;
        public void Prepare() { }
        public BrowserTab? At(PointI p, nint front, Func<bool> wanted) => null;
        public bool Open(string browser, Uri url) { Opened = $"{browser} {url.AbsoluteUri}"; return real.Open(browser, new(url.AbsoluteUri.Replace("/b.html", "/z.html"))); }
        public void Close(BrowserTab tab) { }
        public PointI Cursor => default;
        public nint Front => 0;
    }

    static string Serve()
    {
        int port; using (var free = new TcpListener(IPAddress.Loopback, 0)) { free.Start(); port = ((IPEndPoint)free.LocalEndpoint).Port; }
        var server = new HttpListener { Prefixes = { $"http://127.0.0.1:{port}/" } };
        server.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var c = await server.GetContextAsync();
                var name = Path.GetFileNameWithoutExtension(c.Request.Url!.AbsolutePath);
                c.Response.ContentType = "text/html";
                c.Response.Close(Encoding.UTF8.GetBytes($"<title>Trang {name}</title><div role=tab>Trang {name}</div>"), false);
            }
        }, Ct);
        return $"http://127.0.0.1:{port}/";
    }

    static void Say(string s) => TestContext.Current.SendDiagnosticMessage(s);

    static List<nint> Windows(string browser)
    {
        var found = new List<nint>();
        for (nint w = FindWindowEx(0, 0, null, null); w != 0; w = FindWindowEx(0, w, null, null))
            if (IsWindowVisible(w) && BrowserTabs.BrowserOf(w) == browser) found.Add(w);
        return found;
    }

    [Theory(Explicit = true), InlineData("msedge"), InlineData("chrome"), InlineData("firefox")]
    public async Task A_dragged_tab_opens_there_and_closes_here(string browser)
    {
        SetThreadDpi(-4);
        var site = Serve();
        var program = BrowserTabs.ProgramPath(browser)!;
        // The usual profile, because that is where pages from another machine open. Firefox gets its first-run settings from build.yml.
        string[] own = browser == "firefox" ? [] : ["--no-first-run", "--no-default-browser-check", "--window-position=300,100", "--window-size=900,600"];
        var look = new BrowserTabs();
        string[] Tabs()
        {
            try { return [.. Windows(browser).SelectMany(w => look.Parts(w).Tabs).Select(t => t.CachedName)]; }
            catch (System.Runtime.InteropServices.COMException) { return []; } // it does not answer while it is busy
        }
        // One after the other, because a browser that is still starting can lose a page.
        foreach (var (page, title, count) in ((string, string, int)[])[("a.html", "Trang a", 1), ("b.html?x=1#h", "Trang b", 1), ("b.html?x=2", "Trang b", 2)])
        {
            Process.Start(new ProcessStartInfo(program, (string[])[.. own, site + page]));
            await Until(() => Tabs().Count(t => t.StartsWith(title)) == count, TimeSpan.FromSeconds(30));
            await Task.Delay(1500, Ct);
        }
        Say($"{browser} before: {string.Join(" | ", Tabs())}");
        var tab = Windows(browser).SelectMany(w => look.Parts(w).Tabs).First(t => t.CachedName.StartsWith("Trang b"));
        var r = tab.CurrentBoundingRectangle;
        var start = new PointI(r.left + (r.right - r.left) / 3, (r.top + r.bottom) / 2);

        SetCursorPos(start.X, start.Y); await Task.Delay(200, Ct);
        Mouse(MOUSEEVENTF_LEFTDOWN, 0, 0); Mouse(MOUSEEVENTF_LEFTUP, 0, 0); await Task.Delay(500, Ct);
        foreach (var w in Windows(browser))
        {
            var a = look.Automation(); var under = a.ElementFromPoint(new() { x = start.X, y = start.Y });
            var (tabs, pages) = look.Parts(w);
            Say($"{browser} [{BrowserTabs.Title(w)}] under: {under.CurrentControlType} {under.CurrentName}, same: {tabs.FindIndex(t => a.CompareElements(t, under) != 0)}");
            foreach (var d in pages) Say($"   page [{d.CachedName}] {(d.GetCurrentPattern(10002) as Interop.UIAutomationClient.IUIAutomationValuePattern)?.CurrentValue}");
        }
        var since = Stopwatch.StartNew(); Assert.All(Windows(browser), w => Assert.False(look.IsMarkedPrivate(w)));
        Say($"{browser} found {look.At(start, look.Front, () => true)} in {since.ElapsedMilliseconds} ms");
        SetCursorPos(start.X, start.Y + 300); await Task.Delay(800, Ct); // or the next press is a double click

        PairDirectly();
        InputHook hook = null!; SwitchEngine engine = null!;
        var there = new Opening(new());
        using var laptopInput = new LaptopInput(_laptop, new InputInjector(new FakeSink(), () => LaptopScreen), () => default);
        using var input = new PcInput(_pc, new MonitorReader(), (e, send) => hook = new(engine = e, send) { AcceptInjected = true });
        using var here = new TabSharing(_pc, new BrowserTabs(), input); using var other = new TabSharing(_laptop, there);
        _laptop.Start(); _pc.Start();
        await Until(() => BothConnected && engine is { LaptopLayout: not null, Enabled: true });
        try
        {
            SetCursorPos(start.X, start.Y); await Task.Delay(300, Ct);
            Mouse(MOUSEEVENTF_LEFTDOWN, 0, 0);
            for (int i = 0; i < 250 && engine.Owner == Owner.Pc; i++) { Mouse(MOUSEEVENTF_MOVE, -12, i < 20 ? 6 : 0); await Task.Delay(12, Ct); }
            if (engine.Owner == Owner.Pc)
                foreach (var w in Windows(browser)) Say($"{browser} {w} {BrowserTabs.Title(w)}: {string.Join(" | ", look.Parts(w).Tabs.Select(t => t.CachedName))}; pages {string.Join(" | ", look.Parts(w).Pages.Select(t => t.CachedName))}{(w == GetForegroundWindow() ? " FRONT" : "")}");
            Assert.Equal(Owner.Laptop, engine.Owner);
            await Task.Delay(200, Ct);
            Mouse(MOUSEEVENTF_LEFTUP, 0, 0);
            await Until(() => there.Opened is not null);
            Assert.Equal($"{browser} {site}b.html?x=1#h", there.Opened);
            await Task.Delay(6000, Ct);
            var after = Tabs();
            var front = GetForegroundWindow();
            Say($"{browser} after: {string.Join(" | ", after)}; in front: {BrowserTabs.BrowserOf(front)} {string.Join(" | ", BrowserTabs.BrowserOf(front) is null ? [] : look.Parts(front).Tabs.Select(t => t.CachedName))}");
            Assert.Contains(after, t => t.StartsWith("Trang a"));
            Assert.Single(after, t => t.StartsWith("Trang b")); // the look-alike is still there
            var (home, rest) = Windows(browser).SelectMany(w => look.Parts(w).Tabs.Select(t => (w, t))).First(x => x.t.CachedName.StartsWith("Trang b"));
            (rest.GetCurrentPattern(10010) as Interop.UIAutomationClient.IUIAutomationSelectionItemPattern)!.Select(); await Task.Delay(700, Ct);
            Assert.Contains(look.Parts(home).Pages, d => (d.GetCurrentPattern(10002) as Interop.UIAutomationClient.IUIAutomationValuePattern)?.CurrentValue == site + "b.html?x=2");
            Assert.Contains(after, t => t.StartsWith("Trang z"));
            Assert.Contains(engine.HeldNow, (string[])["", "Left let go"]); // the browser sometimes keeps the release to itself; the next press puts it right
        }
        finally { hook.Invoke(() => hook.Apply(engine.ForceReturn())); foreach (var p in Process.GetProcessesByName(browser)) try { p.Kill(); } catch (Exception) { } }
    }

    [Theory(Explicit = true), InlineData("msedge", "--inprivate"), InlineData("chrome", "--incognito"), InlineData("chrome", "--incognito --lang=vi"), InlineData("firefox", "-private-window")]
    public async Task A_private_tab_is_left_alone(string browser, string option)
    {
        SetThreadDpi(-4);
        string[] first = browser == "firefox" ? [] : ["--no-first-run", "--no-default-browser-check", "--window-position=300,100", "--window-size=900,600"];
        Process.Start(new ProcessStartInfo(BrowserTabs.ProgramPath(browser)!, (string[])[.. first, .. option.Split(' '), Serve() + "p.html"]));
        var look = new BrowserTabs();
        try
        {
            await Task.Delay(5000, Ct); // it may not answer while it starts
            nint w = 0; Interop.UIAutomationClient.tagRECT r = default;
            await Until(() =>
            {
                try
                {
                    foreach (var each in Windows(browser))
                        if (look.Parts(each).Tabs.FirstOrDefault(t => t.CachedName.StartsWith("Trang p")) is { } tab) { (w, r) = (each, tab.CurrentBoundingRectangle); return true; }
                }
                catch (System.Runtime.InteropServices.COMException) { }
                return false;
            }, TimeSpan.FromSeconds(30));
            Say($"{browser} private: [{BrowserTabs.Title(w)}] [{look.Automation().ElementFromHandle(w).CurrentName}]");
            var seen = ""; // a browser that has just started can take a while to tell the address
            try
            {
                await Until(() =>
                {
                    try { seen = string.Join(" | ", look.Parts(w).Pages.Select(d => (d.GetCurrentPattern(10002) as Interop.UIAutomationClient.IUIAutomationValuePattern)?.CurrentValue ?? "no address")); }
                    catch (System.Runtime.InteropServices.COMException e) { seen = e.Message; }
                    return seen.Split(" | ").Any(u => u.EndsWith("p.html"));
                }, TimeSpan.FromSeconds(30));
            }
            finally { Say($"{browser} private pages: [{seen}]"); }
            Assert.True(BrowserTabs.IsPrivate(BrowserTabs.Title(w)) || look.IsMarkedPrivate(w));
            Assert.Null(look.At(new(r.left + (r.right - r.left) / 3, (r.top + r.bottom) / 2), look.Front, () => true));
        }
        finally { foreach (var p in Process.GetProcessesByName(browser)) try { p.Kill(); } catch (Exception) { } }
    }

    static unsafe void Mouse(uint flags, int dx, int dy)
    {
        var i = new INPUT { Type = INPUT_MOUSE, Mouse = new() { Dx = dx, Dy = dy, Flags = flags } };
        SendInput(1, &i, sizeof(INPUT));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetThreadDpiAwarenessContext")] static extern nint SetThreadDpi(nint context);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string? cls, string? name);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
}
