using System.Net;
using System.Net.Sockets;
using Connector.Core;
using Connector.Platform;
using Connector.Platform.Input;
using Connector.Platform.Net;
using Connector.Platform.Remote;
using Connector.Platform.Screen;
using Connector.Platform.Sessions;
using static Connector.Platform.Native;
namespace Connector.Tests;

public sealed class ScaledSourceTests
{
    [Theory, InlineData(1280, 720, 1920, 1080, 1280, 720), InlineData(2880, 1800, 1920, 1080, 1728, 1080), InlineData(1366, 768, 1920, 1080, 1366, 768), InlineData(1080, 1920, 1920, 1080, 608, 1080)]
    public void It_fits_and_keeps_its_shape(int w, int h, int mw, int mh, int ew, int eh) => Assert.Equal((ew, eh), ScaledSource.Fit(w, h, mw, mh));

    [Fact]
    public void The_picture_gets_smaller()
    {
        using var s = new ScaledSource(new DrawnSource(640, 400), 640, 400, 320, 200);
        Assert.True(s.Wait(TimeSpan.Zero));
        var p = s.Gpu.Read(s.Picture, 320, 200);
        foreach (int at in (int[])[0, 100 * 320 + 160, 320 * 200 - 1]) Assert.Equal((0x60, 0x40, 0x20), (p[at * 4], p[at * 4 + 1], p[at * 4 + 2]));
    }
}

sealed class SentInput : IInputSink
{
    public readonly List<INPUT> All = [];
    public void Send(INPUT i) { lock (All) All.Add(i); }
    public int Count(Func<INPUT, bool> f) { lock (All) return All.Count(f); }
    public static bool IsKey(INPUT i, ushort scan, bool down) => i.Type == INPUT_KEYBOARD && i.Keyboard.Scan == scan && (i.Keyboard.Flags & KEYEVENTF_KEYUP) == 0 == down;
}

public sealed class RemoteTests : SessionTestBase, IAsyncDisposable
{
    const int W = 1600, H = 900;
    readonly SentInput _input = new();
    readonly List<SeenPictures> _seen = [];
    DrawnSource? _source;
    volatile bool _locked, _cannotOpen;
    (int W, int H) _size = (W, H);
    RemoteHost? _host;
    RemoteViewer? _viewer;
    WebGateway? _gateway;

    async ValueTask IAsyncDisposable.DisposeAsync() { _viewer?.Dispose(); _host?.Dispose(); _gateway?.Dispose(); await base.DisposeAsync(); }

    RemoteHost Host() => _host = new(_laptop, new InputInjector(_input, () => LaptopScreen), () => { if (_cannotOpen) throw new PictureLostException("Told to."); var s = _source = new DrawnSource(_size.W, _size.H); return (s, _size.W, _size.H); }, () => _locked, hardware: false);
    RemoteViewer Viewer()
    {
        _viewer = new(_pc, (w, h) => { var t = new SeenPictures(w, h); lock (_seen) _seen.Add(t); return t; }) { Retry = TimeSpan.FromMilliseconds(200) };
        return _viewer;
    }
    bool Shows(uint colour) { lock (_seen) return _seen.Count > 0 && _seen[^1].Shows(colour); }

    async Task Start(bool allow = true)
    {
        PairDirectly();
        _laptopSettings.Update(s => s with { AllowRemote = allow });
        _laptop.Start(); Host(); _pc.Start();
        await Until(() => BothConnected && _pc.RemoteAllowed == allow);
        Viewer();
    }

    [Fact]
    public async Task The_screen_is_seen_and_the_mouse_and_keys_arrive()
    {
        await Start();
        await Until(() => _viewer!.State == RemoteState.Showing && Shows(0x204060));
        Assert.True(_host!.IsControlled); Assert.True(_viewer!.IsDirect);
        _source!.Draw(0xC08040); await Until(() => Shows(0xC08040));
        _viewer.Send(new MouseMoveTo(800, 450)); _viewer.Send(new MouseButtonMsg(MouseButton.Left, true)); _viewer.Send(new KeyMsg(30, false, true));
        await Until(() => _input.Count(i => SentInput.IsKey(i, 30, true)) == 1);
        Assert.Equal(1, _input.Count(i => i.Type == INPUT_MOUSE && (i.Mouse.Flags & MOUSEEVENTF_LEFTDOWN) != 0));
        Assert.Equal(1, _input.Count(i => i.Type == INPUT_MOUSE && Math.Abs(i.Mouse.Dx - 32768) < 60 && Math.Abs(i.Mouse.Dy - 32768) < 60));
    }

    [Fact]
    public async Task Whatever_was_held_is_let_go_when_the_window_closes()
    {
        await Start(); await Until(() => _viewer!.State == RemoteState.Showing);
        _viewer!.Send(new KeyMsg(42, false, true)); await Until(() => _input.Count(i => SentInput.IsKey(i, 42, true)) == 1);
        _viewer.Dispose();
        await Until(() => _input.Count(i => SentInput.IsKey(i, 42, false)) == 1 && !_host!.IsControlled);
    }

    [Fact]
    public async Task Switched_off_there_it_says_so_and_goes_on_once_switched_on()
    {
        await Start(allow: false);
        await Until(() => _viewer!.State == RemoteState.Refused);
        _laptopSettings.Update(s => s with { AllowRemote = true });
        await Until(() => _viewer!.State == RemoteState.Showing);
    }

    [Fact]
    public async Task Stop_ends_it_for_good()
    {
        await Start(); await Until(() => _viewer!.State == RemoteState.Showing);
        _host!.Stop();
        Assert.False(_laptopSettings.Current.AllowRemote);
        await Until(() => !_host.IsControlled && _viewer!.State == RemoteState.Refused);
    }

    [Fact]
    public async Task Forgetting_the_pc_ends_it_at_once()
    {
        await Start(); await Until(() => _viewer!.State == RemoteState.Showing);
        _laptop.ForgetPeer();
        await Until(() => !_host!.IsControlled);
        await Until(() => _viewer!.State != RemoteState.Showing);
    }

    [Fact]
    public async Task While_the_other_machine_is_locked_it_says_so()
    {
        await Start(); await Until(() => _viewer!.State == RemoteState.Showing);
        _locked = true; await Until(() => _viewer!.State == RemoteState.Hidden);
        _locked = false; await Until(() => _viewer!.State == RemoteState.Showing);
    }

    [Fact]
    public async Task Keys_let_go_during_the_lock_screen_do_not_stay_down()
    {
        await Start(); await Until(() => _viewer!.State == RemoteState.Showing);
        _viewer!.Send(new KeyMsg(29, false, true)); _viewer.Send(new MouseButtonMsg(MouseButton.Left, true));
        await Until(() => _input.Count(i => i.Type == INPUT_MOUSE && (i.Mouse.Flags & MOUSEEVENTF_LEFTDOWN) != 0) == 1);
        _locked = true; await Until(() => _viewer.State == RemoteState.Hidden);
        _viewer.Send(new KeyMsg(29, false, false)); await Task.Delay(200, Ct);
        Assert.Equal(0, _input.Count(i => SentInput.IsKey(i, 29, false))); // Windows would take nothing now
        _locked = false;
        await Until(() => _input.Count(i => SentInput.IsKey(i, 29, false)) == 1 && _input.Count(i => i.Type == INPUT_MOUSE && (i.Mouse.Flags & MOUSEEVENTF_LEFTUP) != 0) == 1);
    }

    [Fact]
    public async Task Locked_from_the_start_it_still_shows_later()
    {
        _locked = true; _cannotOpen = true;
        await Start(); await Until(() => _viewer!.State == RemoteState.Hidden);
        _locked = false; await Task.Delay(700, Ct); _cannotOpen = false;
        await Until(() => _viewer!.State == RemoteState.Showing && Shows(0x204060));
    }

    [Fact]
    public async Task A_screen_that_cannot_be_copied_is_said()
    {
        _cannotOpen = true; await Start();
        await Until(() => _viewer!.State == RemoteState.Hidden);
        _cannotOpen = false; await Until(() => _viewer!.State == RemoteState.Showing);
    }

    [Fact]
    public async Task An_admin_window_there_is_said()
    {
        await Start(); _host!.AdminWindowActive = true;
        await Until(() => _viewer!.State == RemoteState.Showing && _viewer.AdminWindowActive);
        _host.AdminWindowActive = false; await Until(() => !_viewer!.AdminWindowActive);
    }

    [Fact]
    public async Task Another_size_or_a_lost_monitor_is_followed()
    {
        await Start(); await Until(() => Shows(0x204060));
        _size = (1280, 720); _source!.Broken = true;
        await Until(() => { lock (_seen) return _seen.Count == 2 && _seen[1].Shows(0x204060); });
        Assert.Equal((1280, 720), (_viewer!.Width, _viewer.Height));
        _source.Draw(0x10D010); await Until(() => Shows(0x10D010));
    }

    [Fact]
    public async Task It_comes_back_after_the_connection_breaks()
    {
        await Start(); await Until(() => _viewer!.State == RemoteState.Showing);
        _host!.Dispose(); await Until(() => _viewer!.State != RemoteState.Showing);
        Host(); await Until(() => _viewer!.State == RemoteState.Showing && _host.IsControlled);
    }

    [Fact]
    public async Task From_another_network_it_goes_through_the_link_and_large_screens_get_smaller()
    {
        PairDirectly(lastAddress: null); _size = (2880, 1800);
        _laptopSettings.Update(s => s with { AllowRemote = true });
        _laptop.Start(); Host();
        _gateway = new(() => "00112233445566778899aabbccddeeff", _laptop.AcceptRemote);
        using var slow = new SlowWay(_gateway.Port, TimeSpan.FromMilliseconds(60));
        _pcSettings.Update(s => s with { Peer = s.Peer! with { RemoteLink = $"http://127.0.0.1:{slow.Port}/00112233445566778899aabbccddeeff" } });
        Viewer(); // the ordinary connection is not there
        await Until(() => _viewer!.State == RemoteState.Showing && Shows(0x204060), TimeSpan.FromSeconds(15));
        Assert.False(_viewer!.IsDirect); Assert.Equal((1728, 1080), (_viewer.Width, _viewer.Height));
        _viewer.Send(new MouseMoveTo(1727, 1079));
        await Until(() => _input.Count(i => i.Type == INPUT_MOUSE && i.Mouse.Dx > 65400 && i.Mouse.Dy > 65400) == 1);
    }

    [Fact]
    public async Task A_long_way_does_not_make_it_jerky()
    {
        PairDirectly(lastAddress: null); _size = (640, 360);
        _laptopSettings.Update(s => s with { AllowRemote = true });
        _laptop.Start(); Host();
        _gateway = new(() => "00112233445566778899aabbccddeeff", _laptop.AcceptRemote);
        using var slow = new SlowWay(_gateway.Port, TimeSpan.FromMilliseconds(100));
        _pcSettings.Update(s => s with { Peer = s.Peer! with { RemoteLink = $"http://127.0.0.1:{slow.Port}/00112233445566778899aabbccddeeff" } });
        Viewer(); await Until(() => Shows(0x204060), TimeSpan.FromSeconds(15));
        uint n = 0; _source!.Always = () => n++ % 2 == 0 ? 0x303030u : 0x909090u;
        await Task.Delay(1500, Ct);
        int before = _seen[^1].Count; await Task.Delay(3000, Ct);
        Assert.InRange((_seen[^1].Count - before) / 3.0, 20, 31); // three at a time would give 15
    }
}

/// <summary>Passes bytes on, later.</summary>
sealed class SlowWay : IDisposable
{
    readonly TcpListener _tcp = new(IPAddress.Loopback, 0);
    public int Port => ((IPEndPoint)_tcp.LocalEndpoint).Port;
    public SlowWay(int to, TimeSpan delay)
    {
        _tcp.Start();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var a = await _tcp.AcceptTcpClientAsync(); var b = new TcpClient { NoDelay = true }; a.NoDelay = true;
                await b.ConnectAsync(IPAddress.Loopback, to);
                _ = Pass(a, b, delay); _ = Pass(b, a, delay);
            }
        });
    }
    static async Task Pass(TcpClient from, TcpClient to, TimeSpan delay)
    {
        var queue = System.Threading.Channels.Channel.CreateUnbounded<(long At, byte[] Data)>();
        _ = Task.Run(async () =>
        {
            try
            {
                await foreach (var (at, data) in queue.Reader.ReadAllAsync())
                {
                    long wait = at - Environment.TickCount64; if (wait > 0) await Task.Delay((int)wait);
                    await to.GetStream().WriteAsync(data);
                }
            }
            catch (Exception) { }
            to.Dispose();
        });
        var buffer = new byte[65536];
        try { for (int n; (n = await from.GetStream().ReadAsync(buffer)) > 0;) queue.Writer.TryWrite((Environment.TickCount64 + (long)delay.TotalMilliseconds, buffer[..n])); }
        catch (Exception) { }
        queue.Writer.TryComplete();
    }
    public void Dispose() => _tcp.Dispose();
}
