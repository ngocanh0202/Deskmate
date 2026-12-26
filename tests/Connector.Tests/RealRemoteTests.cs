using System.Diagnostics;
using Connector.Core;
using Connector.Platform.Input;
using Connector.Platform.Net;
using Connector.Platform.Remote;
using Connector.Platform.Screen;
using Connector.Platform.Sessions;
using Connector.Platform;
using Interop.UIAutomationClient;
namespace Connector.Tests;

/// <summary>Remote control through the real services and in the real app. GitHub runs it: it installs programs and opens windows.</summary>
public sealed class RealRemoteTests : SessionTestBase, IAsyncDisposable
{
    readonly SentInput _input = new();
    readonly List<SeenPictures> _seen = [];
    readonly string _own = Directory.CreateTempSubdirectory("deskmate-remote").FullName;
    RemoteHost? _host;
    RemoteTunnel? _tunnel;
    RemoteViewer? _viewer;
    async ValueTask IAsyncDisposable.DisposeAsync() { _viewer?.Dispose(); _tunnel?.Dispose(); _host?.Dispose(); await base.DisposeAsync(); }
    static void Say(string s) => TestContext.Current.SendDiagnosticMessage(s);

    static async Task InstallCloudflared()
    {
        if (TunnelProgram.Find(TunnelKind.Cloudflare) is null)
        {
            Assert.True(TunnelProgram.CanInstall, "There is no winget.");
            Assert.True(await TunnelProgram.InstallAsync(TunnelKind.Cloudflare, Ct), "It could not be installed.");
        }
    }

    DrawnSource? _source;
    void StartTunnel(TunnelKind kind)
    {
        PairDirectly(lastAddress: null);
        _laptopSettings.Update(s => s with { AllowRemote = true, RemoteInternet = true, RemoteTunnel = kind });
        _laptop.Start();
        _host = new(_laptop, new InputInjector(_input, () => LaptopScreen), () => (_source = new DrawnSource(1280, 720), 1280, 720), () => false, hardware: false);
        _tunnel = new(_laptop, _host, (k, port) => TunnelProgram.Command(k, port, _own));
    }

    [Fact(Explicit = true)]
    public async Task Cloudflare_is_installed_and_carries_it()
    {
        await InstallCloudflared();
        var t = Stopwatch.StartNew();
        StartTunnel(TunnelKind.Cloudflare);
        await Until(() => _tunnel!.State == TunnelState.Ready, TimeSpan.FromSeconds(60));
        Say($"The link was there after {t.Elapsed.TotalSeconds:0.0} s");
        _pc.SetRemoteLink(RemoteAddress.Parse(_tunnel!.Link)!);
        _viewer = new(_pc, (w, h) => { var s = new SeenPictures(w, h); lock (_seen) _seen.Add(s); return s; });
        await Until(() => _viewer.State == RemoteState.Showing, TimeSpan.FromSeconds(60));
        Say($"The screen was seen after {t.Elapsed.TotalSeconds:0.0} s");
        Assert.False(_viewer.IsDirect);
        uint n = 0; _source!.Always = () => n++ % 2 == 0 ? 0x303030u : 0x909090u;
        await Task.Delay(2000, Ct); int before = _seen[^1].Count; await Task.Delay(5000, Ct);
        double rate = (_seen[^1].Count - before) / 5.0;
        Say($"{rate:0} pictures a second");
        Assert.InRange(rate, 10, 31);
        _viewer.Send(new KeyMsg(30, false, true));
        await Until(() => _input.Count(i => SentInput.IsKey(i, 30, true)) == 1);
        int id = _tunnel.ProcessId; _tunnel.Dispose();
        Assert.ThrowsAny<ArgumentException>(() => Process.GetProcessById(id));
        await Until(() => _input.Count(i => SentInput.IsKey(i, 30, false)) == 1, TimeSpan.FromSeconds(15)); // the way is gone, so the key is let go
    }

    [Fact(Explicit = true)]
    public async Task Ngrok_without_an_account_asks_for_the_token()
    {
        StartTunnel(TunnelKind.Ngrok);
        await Until(() => _tunnel!.State is not TunnelState.Starting and not TunnelState.Off, TimeSpan.FromSeconds(40));
        Say($"{_tunnel!.State} {_tunnel.Error}");
        Assert.Equal(TunnelState.NeedsToken, _tunnel.State);
        Assert.True(await TunnelProgram.SetTokenAsync("2abcDEF_123456789012345678901", Ct)); // well formed, but nobody's
        _tunnel.Restart(); await Task.Delay(500, Ct);
        await Until(() => _tunnel.State is TunnelState.NeedsToken or TunnelState.Failed, TimeSpan.FromSeconds(40));
        Say($"{_tunnel.State} {_tunnel.Error}");
        Assert.Equal(TunnelState.NeedsToken, _tunnel.State);
    }

    [Fact(Explicit = true)]
    public async Task The_app_shows_the_other_machine_in_a_window()
    {
        await InstallCloudflared();
        string exe = Environment.GetEnvironmentVariable("DESKMATE_EXE")!, shots = Environment.GetEnvironmentVariable("SHOTS")!;
        string pc = Path.Combine(_own, "pc"), laptop = Path.Combine(_own, "laptop");
        string Hash(string d) => MachineCertificate.Sha256Hex(MachineCertificate.LoadOrCreate(d));
        new SettingsStore(pc).Save(new() { Role = Role.Pc, Peer = new("Laptop", Hash(laptop), "127.0.0.1"), AutoCheckUpdates = false, ShareClipboard = false });
        new SettingsStore(laptop).Save(new() { Role = Role.Laptop, Peer = new("PC", Hash(pc), null), AllowRemote = true, RemoteInternet = true, AutoCheckUpdates = false, ShareClipboard = false });
        using var there = Process.Start(exe, ["--profile", laptop]);
        using var here = Process.Start(exe, ["--profile", pc]);
        try
        {
            var ui = new CUIAutomation();
            IUIAutomationElement? Find(int process, string name) => ui.GetRootElement().FindFirst(TreeScope.TreeScope_Descendants, ui.CreateAndCondition(
                ui.CreateAndCondition(ui.CreatePropertyCondition(UIA_PropertyIds.UIA_ProcessIdPropertyId, process), ui.CreatePropertyCondition(UIA_PropertyIds.UIA_NamePropertyId, name)),
                ui.CreatePropertyCondition(UIA_PropertyIds.UIA_ControlTypePropertyId, UIA_ControlTypeIds.UIA_ButtonControlTypeId)));
            IUIAutomationElement? open = null;
            await Until(() => (open = Find(here.Id, "Điều khiển từ xa")) is not null, TimeSpan.FromSeconds(40));
            await Until(() => Find(there.Id, "Sao chép") is not null, TimeSpan.FromSeconds(60)); // the link is there
            Show(there.Id); Scroll(ui, there.Id, "Hướng dẫn"); await Task.Delay(1000, Ct); Shot(shots, "secondary");
            Show(here.Id); Scroll(ui, here.Id, "Điều khiển từ xa"); await Task.Delay(1000, Ct); Shot(shots, "main");
            ((IUIAutomationInvokePattern)open!.GetCurrentPattern(UIA_PatternIds.UIA_InvokePatternId)).Invoke();
            bool ok = false;
            for (int i = 0; i < 30 && !ok; i++) { await Task.Delay(500, Ct); here.Refresh(); ok = Titles(here.Id).Any(t => t.Contains("cùng mạng")); }
            await Task.Delay(1500, Ct); Shot(shots, "remote");
            Assert.True(ok, string.Join(" | ", Titles(here.Id)));
            await Until(() => Find(there.Id, "Dừng") is not null);
            ((IUIAutomationInvokePattern)Find(there.Id, "Dừng")!.GetCurrentPattern(UIA_PatternIds.UIA_InvokePatternId)).Invoke();
            await Until(() => !new SettingsStore(laptop).Load().AllowRemote && Find(there.Id, "Dừng") is null);
            await Task.Delay(4000, Ct); Shot(shots, "stopped");
            Assert.False(there.HasExited || here.HasExited);
        }
        finally
        {
            foreach (var d in (string[])[pc, laptop])
            {
                using var q = Process.Start(exe, ["--profile", d, "--quit"]); q.WaitForExit(15000);
                if (File.Exists(Path.Combine(d, "crash.txt"))) Say(File.ReadAllText(Path.Combine(d, "crash.txt")));
            }
        }
        Assert.False(File.Exists(Path.Combine(pc, "crash.txt")) || File.Exists(Path.Combine(laptop, "crash.txt")));
        Assert.Empty(Process.GetProcessesByName("cloudflared"));
    }

    static void Scroll(CUIAutomation ui, int process, string name)
    {
        var e = ui.GetRootElement().FindFirst(TreeScope.TreeScope_Descendants, ui.CreateAndCondition(ui.CreatePropertyCondition(UIA_PropertyIds.UIA_ProcessIdPropertyId, process), ui.CreatePropertyCondition(UIA_PropertyIds.UIA_NamePropertyId, name)));
        if (e?.GetCurrentPattern(UIA_PatternIds.UIA_ScrollItemPatternId) is IUIAutomationScrollItemPattern p) p.ScrollIntoView(); else e?.SetFocus();
    }

    static List<string> Titles(int process)
    {
        var found = new List<string>();
        for (nint w = FindWindowEx(0, 0, null, null); w != 0; w = FindWindowEx(0, w, null, null))
        {
            GetWindowThreadProcessId(w, out int id);
            if (id != process) continue;
            var text = new char[200]; int n = GetWindowText(w, text, 200);
            if (n > 0) found.Add(new(text, 0, n));
        }
        return found;
    }

    static void Show(int process) { using var p = Process.GetProcessById(process); SetForegroundWindow(p.MainWindowHandle); }

    static void Shot(string folder, string name)
    {
        string file = Path.Combine(folder, name + ".png").Replace("'", "''");
        using var p = Process.Start("powershell.exe", ["-NoProfile", "-Command", $"Add-Type -AssemblyName System.Drawing,System.Windows.Forms; $b=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $i=New-Object Drawing.Bitmap $b.Width,$b.Height; [Drawing.Graphics]::FromImage($i).CopyFromScreen(0,0,0,0,$i.Size); $i.Save('{file}')"]);
        p.WaitForExit(20000);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out int process);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetWindowText(nint window, char[] text, int max);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint after, string? name, string? title);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(nint window);
}
