using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Connector.Core;
using Connector.Core.Screen;
using Connector.Platform.Os;
using Connector.Platform.Screen;
namespace Connector.Tests;

public sealed class DisplayDriverTests
{
    sealed class Site(byte[] file) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file) });
    }

    [Fact]
    public async Task A_changed_package_is_refused_and_nothing_is_left()
    {
        var dir = Path.Combine(Path.GetTempPath(), "connector-tests", Guid.NewGuid().ToString("N"));
        await Assert.ThrowsAsync<DownloadException>(() => new DisplayDriver(new Site([1, 2, 3]), dir).InstallAsync(TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFileSystemEntries(dir));
        Directory.Delete(dir);
    }

    [Fact]
    public void Nothing_else_can_be_asked_of_the_admin_copy()
    {
        foreach (string[] what in (string[][])[[], ["install"], ["install", "a", "b"], ["format"]]) Assert.Equal((int)DisplaySetupResult.Failed, DisplayDriver.RunSetup(what));
    }

    [Fact]
    public void The_drivers_settings_get_our_sizes_and_the_cursor_in_the_picture()
    {
        var x = XDocument.Parse(DisplayDriver.Settings("""
            <vdd_settings><monitors><count>1</count></monitors>
            <global><g_refresh_rate>60</g_refresh_rate><g_refresh_rate>90</g_refresh_rate></global>
            <resolutions><resolution><width>1</width><height>1</height><refresh_rate>60</refresh_rate></resolution></resolutions>
            <logging><SendLogsThroughPipe>true</SendLogsThroughPipe></logging><cursor><HardwareCursor>true</HardwareCursor><CursorMaxX>128</CursorMaxX></cursor></vdd_settings>
            """)).Root!;
        Assert.Equal(ScreenModes.All, x.Element("resolutions")!.Elements().Select(r => ((int)r.Element("width")!, (int)r.Element("height")!)));
        Assert.Equal(["60"], x.Element("global")!.Elements().Select(e => e.Value));
        Assert.Equal(("false", "false", "1"), (x.Element("cursor")!.Element("HardwareCursor")!.Value, x.Element("logging")!.Element("SendLogsThroughPipe")!.Value, x.Element("monitors")!.Element("count")!.Value));
    }
}

/// <summary>Installs the driver and changes the desktop, so only for a machine nobody uses. In this order.</summary>
[TestMethodOrderer(typeof(ByName))]
public sealed class RealScreenTests : SessionTestBase
{
    public sealed class ByName : Xunit.v3.ITestMethodOrderer
    {
        public IReadOnlyCollection<T?> OrderTestMethods<T>(IReadOnlyCollection<T?> methods) where T : notnull, Xunit.Sdk.ITestMethod => [.. methods.OrderBy(m => m!.MethodName, StringComparer.Ordinal)];
    }
    static void Say(string s) => TestContext.Current.SendDiagnosticMessage(s);
    static DisplayDriver Driver() => new(new HttpClientHandler(), Path.Combine(Path.GetTempPath(), "connector-tests", "display"), Environment.GetEnvironmentVariable("DESKMATE_EXE"));

    [Fact(Explicit = true)]
    public async Task Step1_the_app_installs_the_driver_and_shows_nothing_yet()
    {
        Assert.False(DisplayDriver.IsInstalled);
        var w = Stopwatch.StartNew();
        Assert.Equal(DisplaySetupResult.Done, await Driver().InstallAsync(Ct));
        Say($"Installed in {w.ElapsedMilliseconds} ms");
        var d = new VirtualDisplay();
        Assert.True(d.Installed); Assert.False(d.IsAttached);
        await Task.Delay(3000, Ct);
        Assert.False(d.IsAttached); // Windows does not bring it back by itself
    }

    [Fact(Explicit = true)]
    public async Task Step2_every_size_can_be_attached_on_either_side()
    {
        var d = new VirtualDisplay();
        try
        {
            var refused = new List<string>();
            foreach (var (w, h) in ScreenModes.All) if (!d.Attach(w % 4 == 0 ? Side.Left : Side.Right, w, h)) refused.Add($"{w}x{h}");
            Assert.Empty(refused);
            Assert.False(d.Attach(Side.Left, 1234, 567));
        }
        finally { d.Detach(); }
        await Until(() => !d.IsAttached);
    }

    [Fact(Explicit = true)]
    public async Task Step3_a_window_and_the_cursor_there_are_seen_on_the_other_machine()
    {
        using var monitors = new Platform.Input.MonitorReader();
        var main = Assert.Single(monitors.Current.Monitors);
        SeenPictures? seen = null;
        var display = new Watched();
        using var screen = new SecondScreen(_pc, display); using var laptop = new ScreenReceiver(_laptop, (w, h) => seen = new(w, h));
        PairDirectly(); _laptop.Start(); _pc.Start();
        await Until(() => BothConnected);
        _pcSettings.Update(s => s with { SecondScreen = true });
        await Until(() => screen.State == SecondScreenState.Showing, TimeSpan.FromSeconds(20));

        // A grey window over the middle of the extra monitor, which is 1600 x 900 and left of the main one.
        using (new GreyWindow(-1200, 200, 800, 500))
        {
            MoveTo(100, 100);
            await Until(() => seen!.Shows(Grey));
            Say($"Encoder: {screen.Encoder}, {screen.DelayMs:F0} ms, {screen.Bits / 1_000_000.0:F1} Mbit/s");

            // The white inside of the arrow over the pixel that is looked at.
            bool cursor = false;
            for (int i = 0; i < 50 && !cursor; i++) { MoveTo(-803 + i % 2, 441); await Task.Delay(50, Ct); cursor = (seen!.Colour & 0xFF) > 200; }
            var info = new CursorInfo { Bytes = Marshal.SizeOf<CursorInfo>() };
            GetCursorInfo(ref info);
            Say($"Cursor in the picture: {cursor}; Windows shows it: {info.Flags}; at {info.At.X},{info.At.Y}; mouse present: {GetSystemMetrics(19)}; reported apart: {display.Last?.PointerApart}; colour {seen!.Colour:X6}");
            Assert.True(cursor);
            MoveTo(-1100, 250);
            await Until(() => seen!.Shows(Grey));

            _pcSettings.Update(s => s with { SecondScreen = false });
            await Until(() => screen.State == SecondScreenState.Off && monitors.Current.Monitors.Count == 1);
            Assert.Equal(main, monitors.Current.Monitors[0]);
            await Until(() => { GetCursorPos(out var p); return p.X >= 0; });
        }
    }

    const uint Grey = 0x646464; // Windows' colour for a window's frame, which a "black" rectangle has
    /// <summary>Windows hides the cursor until a mouse was really moved.</summary>
    static void MoveTo(int x, int y) { SetCursorPos(x - 1, y); mouse_event(1, 1, 0, 0, 0); SetCursorPos(x, y); }

    /// <summary>Remembers the copy that was opened last.</summary>
    sealed class Watched : IExtraMonitor
    {
        readonly VirtualDisplay _real = new();
        public DesktopCapture? Last;
        public bool Installed => _real.Installed;
        public bool Attach(Side side, int width, int height) => _real.Attach(side, width, height);
        public void Detach() => _real.Detach();
        public IPictureSource Open(int width, int height) => Last = (DesktopCapture)_real.Open(width, height);
    }

    /// <summary>With a thread of its own that answers Windows, as a real program has.</summary>
    sealed class GreyWindow : IDisposable
    {
        readonly Thread _thread;
        volatile bool _stop;
        public GreyWindow(int x, int y, int w, int h)
        {
            _thread = new(() =>
            {
                nint window = CreateWindowExW(8, "STATIC", null, 0x90000004, x, y, w, h, 0, 0, 0, 0);
                while (!_stop) { while (PeekMessageW(out var m, 0, 0, 0, 1)) DispatchMessageW(in m); Thread.Sleep(5); }
                DestroyWindow(window);
            });
            _thread.Start();
        }
        public void Dispose() { _stop = true; _thread.Join(); }
    }

    [Fact(Explicit = true)]
    public async Task Step4_the_main_monitor_can_be_given_back()
    {
        var d = new VirtualDisplay();
        Assert.True(d.Attach(Side.Right, 1280, 800));
        // As a user can in Windows' settings.
        var p = Process.Start(new ProcessStartInfo("powershell", ["-NoProfile", "-Command", MakePrimary]) { UseShellExecute = false })!;
        await p.WaitForExitAsync(Ct);
        using (var monitors = new Platform.Input.MonitorReader()) Assert.Equal(new RectI(0, 0, 1280, 800), monitors.Current.Monitors[0]);
        d.Detach();
        await Until(() => !d.IsAttached);
        using (var monitors = new Platform.Input.MonitorReader()) Assert.Equal((0, 0), (Assert.Single(monitors.Current.Monitors).Left, monitors.Current.Monitors[0].Top));
    }
    const string MakePrimary = """
        Add-Type 'using System; using System.Runtime.InteropServices; public static class D {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] public struct DD { public int cb; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string N; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string S; public uint F; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string I; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string K; }
        [DllImport("user32", CharSet=CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string n, uint i, ref DD d, uint f);
        [DllImport("user32", CharSet=CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string n, byte[] m, IntPtr w, uint f, IntPtr l);
        [DllImport("user32", CharSet=CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string n, IntPtr m, IntPtr w, uint f, IntPtr l);
        public static void Go() { string v = null, o = null; for (uint i = 0; ; i++) { var d = new DD(); d.cb = Marshal.SizeOf(typeof(DD)); if (!EnumDisplayDevicesW(null, i, ref d, 0)) break; if ((d.F & 1) == 0) continue; if (d.S == "Virtual Display Driver") v = d.N; else o = d.N; }
        Console.WriteLine(ChangeDisplaySettingsExW(v, At(0), IntPtr.Zero, 0x10000011, IntPtr.Zero) + " " + ChangeDisplaySettingsExW(o, At(1280), IntPtr.Zero, 0x10000001, IntPtr.Zero) + " " + ChangeDisplaySettingsExW(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero)); }
        static byte[] At(int x) { var m = new byte[220]; m[68] = 220; m[72] = 0x20; BitConverter.GetBytes(x).CopyTo(m, 76); return m; } }'
        [D]::Go()
        """;

    [Fact(Explicit = true)]
    public async Task Step5_the_app_removes_all_of_it()
    {
        Assert.Equal(DisplaySetupResult.Done, await Driver().RemoveAsync(Ct));
        Assert.False(DisplayDriver.IsInstalled);
        Assert.False(File.Exists(Path.Combine(Environment.SystemDirectory, "drivers", "UMDF", "MttVDD.dll")));
        Assert.False(Directory.Exists(DisplayDriver.Folder));
        Assert.Empty(Directory.GetDirectories(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Deskmate setup *"));
    }

    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Msg { public nint Window; public uint Id; public nint W, L; public uint Time; public Point At; }
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern nint CreateWindowExW(uint more, string type, string? name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint module, nint data);
    [DllImport("user32")] static extern bool DestroyWindow(nint window);
    [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
    [StructLayout(LayoutKind.Sequential)] struct CursorInfo { public int Bytes; public uint Flags; public nint Cursor; public Point At; }
    [DllImport("user32")] static extern void mouse_event(uint flags, int x, int y, uint data, nint more);
    [DllImport("user32")] static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32")] static extern int GetSystemMetrics(int what);
    [DllImport("user32")] static extern bool GetCursorPos(out Point p);
    [DllImport("user32")] static extern bool PeekMessageW(out Msg m, nint window, uint from, uint to, uint remove);
    [DllImport("user32")] static extern nint DispatchMessageW(in Msg m);
}
