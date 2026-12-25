using System.Net;
using System.Net.Sockets;
using Connector.Core;
using Connector.Platform.Input;
using Connector.Platform.Net;
using Connector.Platform.Sessions;
using Connector.Platform.Os;
using static Connector.Platform.Native;
namespace Connector.Tests;

public sealed class FakeDevices(params string[] speakers) : IDeviceSource
{
    public DeviceSnapshot Current { get; private set; } = new(["M"], ["K"], speakers);
    public event Action? Changed;
    public void Set(DeviceSnapshot d) { Current = d; Changed?.Invoke(); }
}
public sealed class FakeLayout(ScreenLayout l) : ILayoutSource
{
    public ScreenLayout Current => l;
    public event Action? Changed { add { } remove { } }
}

public abstract class SessionTestBase : IAsyncLifetime
{
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;
    protected static readonly TimeSpan Wait = TimeSpan.FromSeconds(8);
    protected static readonly ScreenLayout LaptopScreen = new([new(0, 0, 1600, 900)]);

    readonly string _dir = Path.Combine(Path.GetTempPath(), "connector-tests", "session-" + Guid.NewGuid().ToString("N"));
    readonly Ports _ports = new(FreeTcp(), FreeUdp(), FreeUdp());
    readonly int _laptopAudio = FreeUdp(); // two real machines never compete for one port
    protected readonly FakeDevices _laptopDevices = new("Loa laptop");
    protected SettingsService _pcSettings = null!, _laptopSettings = null!;
    protected PcSession _pc = null!;
    protected LaptopSession _laptop = null!;

    public ValueTask InitializeAsync()
    {
        _pcSettings = new(new(Path.Combine(_dir, "pc")));
        _laptopSettings = new(new(Path.Combine(_dir, "laptop")));
        _pc = new(_pcSettings, MachineCertificate.LoadOrCreate(Path.Combine(_dir, "pc")), "PC", new FakeDevices("Loa PC"), _ports);
        _laptop = NewLaptop();
        return ValueTask.CompletedTask;
    }

    protected LaptopSession NewLaptop() => new(_laptopSettings, MachineCertificate.LoadOrCreate(Path.Combine(_dir, "laptop")), "Laptop",
        _laptopDevices, new FakeLayout(LaptopScreen), _ports with { Audio = _laptopAudio });

    public async ValueTask DisposeAsync()
    {
        await _pc.DisposeAsync(); await _laptop.DisposeAsync();
        Directory.Delete(_dir, true);
    }

    protected void PairDirectly(string? lastAddress = "127.0.0.1")
    {
        string pc = MachineCertificate.Sha256Hex(MachineCertificate.LoadOrCreate(Path.Combine(_dir, "pc")));
        string laptop = MachineCertificate.Sha256Hex(MachineCertificate.LoadOrCreate(Path.Combine(_dir, "laptop")));
        _pcSettings.Update(s => s with { Peer = new("Laptop", laptop, lastAddress) });
        _laptopSettings.Update(s => s with { Peer = new("PC", pc, null) });
    }

    protected static async Task Until(Func<bool> ok, TimeSpan? limit = null)
    {
        var end = DateTime.UtcNow + (limit ?? Wait);
        while (!ok()) { Assert.True(DateTime.UtcNow < end, "Timed out waiting for the condition."); await Task.Delay(20, Ct); }
    }
    protected bool BothConnected => _pc.State == LinkState.Connected && _laptop.State == LinkState.Connected;

    static int FreeTcp() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
    static int FreeUdp() { using var u = new UdpClient(0); return ((IPEndPoint)u.Client.LocalEndPoint!).Port; }
}

public sealed class SessionTests : SessionTestBase
{
    [Fact]
    public async Task Pairing_through_the_sessions_connects_and_exchanges_details()
    {
        _laptop.Start(); _laptop.PairingOpen = true; _pc.Start();
        Assert.Equal(LinkState.Disconnected, _pc.State);
        var incoming = new TaskCompletionSource<PairingSession>();
        _laptop.PairingStarted += s => incoming.TrySetResult(s);
        var a = await _pc.BeginPairAsync(IPAddress.Loopback, Ct);
        var b = await incoming.Task.WaitAsync(Wait, Ct);
        Assert.Equal(a.Code, b.Code);
        var results = await Task.WhenAll(_pc.ConfirmPairAsync(a, true, Ct), _laptop.ConfirmPairAsync(b, true, Ct));
        Assert.Equal([true, true], results);
        await Until(() => BothConnected && _pc.PeerDevices is not null && _laptop.PeerDevices is not null && _pc.LaptopLayout is not null);
        Assert.Equal(["Loa laptop"], _pc.PeerDevices!.Speakers);
        Assert.Equal(["Loa PC"], _laptop.PeerDevices!.Speakers);
        Assert.Equal(LaptopScreen.Bounds, _pc.LaptopLayout!.Bounds);
        Assert.Equal("Laptop", _pc.PeerName);
        Assert.Equal("127.0.0.1", _pcSettings.Current.Peer!.LastAddress);
    }

    [Fact]
    public async Task Rejected_pairing_saves_nothing()
    {
        _laptop.Start(); _laptop.PairingOpen = true;
        var incoming = new TaskCompletionSource<PairingSession>();
        _laptop.PairingStarted += s => incoming.TrySetResult(s);
        var a = await _pc.BeginPairAsync(IPAddress.Loopback, Ct);
        var b = await incoming.Task.WaitAsync(Wait, Ct);
        var results = await Task.WhenAll(_pc.ConfirmPairAsync(a, true, Ct), _laptop.ConfirmPairAsync(b, false, Ct));
        Assert.Equal([false, false], results);
        Assert.Null(_pcSettings.Current.Peer);
        Assert.Null(_laptopSettings.Current.Peer);
    }

    [Fact]
    public async Task Device_changes_reach_the_other_machine()
    {
        PairDirectly(); _laptop.Start(); _pc.Start();
        await Until(() => _pc.PeerDevices is not null);
        _laptopDevices.Set(new([], [], []));
        await Until(() => _pc.PeerDevices!.Speakers.Count == 0);
    }

    [Fact]
    public async Task Pc_reconnects_after_the_laptop_restarts()
    {
        PairDirectly(); _laptop.Start(); _pc.Start();
        await Until(() => BothConnected);
        await _laptop.DisposeAsync();
        await Until(() => _pc.State != LinkState.Connected);
        _laptop = NewLaptop(); _laptop.Start();
        await Until(() => BothConnected, TimeSpan.FromSeconds(7));
    }

    [Fact]
    public async Task Discovery_finds_a_laptop_whose_address_changed()
    {
        PairDirectly(lastAddress: "192.0.2.1"); // reserved, never answers
        _laptop.Start(); _pc.Start();
        await Until(() => BothConnected);
        Assert.NotEqual("192.0.2.1", _pcSettings.Current.Peer!.LastAddress);
    }

    [Fact]
    public async Task An_unexpected_error_does_not_end_reconnecting()
    {
        PairDirectly(lastAddress: null); // so connecting changes the settings
        int failed = 0;
        _pcSettings.Changed += () => { if (Interlocked.Exchange(ref failed, 1) == 0) throw new InvalidOperationException("test"); };
        _laptop.Start(); _pc.Start();
        await Until(() => BothConnected);
        Assert.Equal(1, failed);
    }

    [Fact]
    public async Task Moves_to_the_laptops_network_cable_when_there_is_one()
    {
        PairDirectly();
        var cable = System.Net.IPAddress.Parse("127.0.0.2");
        IPAddress[] wired = [];
        _laptop.Wired = () => wired;
        _pc.WireEvery = TimeSpan.FromMilliseconds(200);
        _laptop.Start(); _pc.Start();
        await Until(() => BothConnected);
        await Task.Delay(1500, Ct);
        Assert.False(_pc.IsWired);
        Assert.NotEqual(cable, _pc.PeerAddress);

        wired = [IPAddress.Parse("127.0.0.3"), cable]; // either answers here; the first one does
        await Until(() => BothConnected && _pc.IsWired);
        Assert.Contains(_pc.PeerAddress, wired);
        await Until(() => _pcSettings.Current.Peer!.LastAddress == _pc.PeerAddress!.ToString());
        int changes = 0; _pc.LinkDown += () => changes++;
        await Task.Delay(1500, Ct);
        Assert.Equal(0, changes); // and it stays there
    }

    [Fact]
    public async Task Reconnects_when_the_link_drops_during_a_failing_try_of_the_cable()
    {
        PairDirectly();
        var asked = new TaskCompletionSource();
        _laptop.Wired = () => { asked.TrySetResult(); return [IPAddress.Parse("10.255.255.1")]; }; // nobody there
        _pc.WireEvery = TimeSpan.FromMilliseconds(200);
        _laptop.Start(); _pc.Start();
        await asked.Task.WaitAsync(Wait, Ct);
        await Task.Delay(1500, Ct); // it collects answers for a second, then tries the address for two
        await _laptop.DisposeAsync();
        await Until(() => _pc.State != LinkState.Connected);
        _laptop = NewLaptop(); _laptop.Start();
        await Until(() => BothConnected);
    }

    [Fact]
    public async Task Pausing_wins_over_a_connection_that_is_just_starting()
    {
        PairDirectly(); _laptop.Start();
        for (int i = 0; i < 25; i++)
        {
            _pc.Start();
            if (i > 0) await Task.Delay(i * 2, Ct);
            _pc.Pause();
            await Task.Delay(40, Ct);
            Assert.Equal(LinkState.Disconnected, _pc.State);
        }
        _pc.Start();
        await Until(() => BothConnected);
    }

    [Fact]
    public async Task Forgetting_the_peer_stops_reconnecting()
    {
        PairDirectly(); _laptop.Start(); _pc.Start();
        await Until(() => BothConnected);
        _pc.ForgetPeer();
        await Until(() => _pc.State == LinkState.Disconnected && _laptop.State != LinkState.Connected);
        Assert.Null(_pcSettings.Current.Peer);
        await Task.Delay(2500, Ct);
        Assert.Equal(LinkState.Disconnected, _pc.State);
    }
}

public class SettingsServiceTests
{
    [Fact]
    public void Update_saves_and_notifies_only_on_change()
    {
        var dir = Path.Combine(Path.GetTempPath(), "connector-tests", Guid.NewGuid().ToString("N"));
        var s = new SettingsService(new(dir)); int n = 0; s.Changed += () => n++;
        s.Update(x => x with { OtherVolume = 40 }); s.Update(x => x with { OtherVolume = 40 });
        Assert.Equal(1, n);
        Assert.Equal(40, new SettingsStore(dir).Load().OtherVolume);
        Directory.Delete(dir, true);
    }
}

public class SettingsServiceTroubleTests
{
    [Fact]
    public async Task A_failed_save_keeps_the_value_and_is_repeated()
    {
        var dir = Path.Combine(Path.GetTempPath(), "connector-tests", Guid.NewGuid().ToString("N"));
        var store = new SettingsStore(dir);
        var s = new SettingsService(store);
        s.Update(x => x with { OtherVolume = 40 });
        using (new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            s.Update(x => x with { OtherVolume = 30 });
            Assert.Equal(30, s.Current.OtherVolume);
            Assert.False(s.Saved);
        }
        for (int i = 0; i < 100 && !s.Saved; i++) await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(30, new SettingsStore(dir).Load().OtherVolume);
        Directory.Delete(dir, true);
    }
}

public class SessionWatcherTests
{
    [Fact(Explicit = true)] // needs a normal, unlocked desktop
    public void The_normal_desktop_is_not_secure() => Assert.False(SessionWatcher.IsSecureDesktop());

    [Fact]
    public async Task A_secure_screen_counts_as_locking_once_each_time()
    {
        var ct = TestContext.Current.CancellationToken;
        bool secure = false; int locked = 0;
        using var w = new SessionWatcher(() => Volatile.Read(ref secure), TimeSpan.FromMilliseconds(10));
        w.Locked += () => Interlocked.Increment(ref locked);
        await Task.Delay(100, ct); Assert.Equal(0, locked);
        Volatile.Write(ref secure, true); await Task.Delay(200, ct); Assert.Equal(1, locked);
        Volatile.Write(ref secure, false); await Task.Delay(200, ct); Assert.Equal(1, locked);
        Volatile.Write(ref secure, true); await Task.Delay(200, ct); Assert.Equal(2, locked);
    }
}

public sealed class SharedInputTests : SessionTestBase
{
    /// <summary>Runs everything at once on the calling thread and records what would reach Windows.</summary>
    sealed class FakeHook(SwitchEngine engine, Action<InputMessage> toLaptop) : IInputHook
    {
        public SwitchEngine Engine => engine;
        public void Invoke(Action a) { lock (engine) a(); }
        public void Apply(EngineResult r) { foreach (var m in r.ToLaptop) toLaptop(m); }
        public void Dispose() { }
    }

    readonly FakeSink _sink = new();
    TimeSpan _idle;
    FakeHook _hook = null!;

    async Task<(PcInput, LaptopInput)> Connect()
    {
        PairDirectly();
        var laptop = new LaptopInput(_laptop, new InputInjector(_sink, () => LaptopScreen), () => _idle);
        var pc = new PcInput(_pc, new FakeLayout(new([new(0, 0, 1920, 1080)])), (e, send) => _hook = new(e, send));
        _laptop.Start(); _pc.Start();
        await Until(() => BothConnected && _hook.Engine is { LaptopLayout: not null, Enabled: true });
        return (pc, laptop);
    }
    void Push(int x, int y) => _hook.Invoke(() => _hook.Apply(_hook.Engine.MouseMove(x, y)));
    void Key(ushort scan, bool down) => _hook.Invoke(() => _hook.Apply(_hook.Engine.Key(scan, false, down)));

    [Fact]
    public async Task Crossing_moves_and_types_on_the_laptop()
    {
        var (pc, laptop) = await Connect(); using var a = pc; using var b = laptop;
        Push(-1, 540); Key(0x1E, true);
        await Until(() => _sink.Sent.Count >= 2);
        Assert.Equal(INPUT_MOUSE, _sink.Sent[0].Type);
        Assert.Equal(0x1E, _sink.Sent[1].Keyboard.Scan);
    }

    static bool IsHiding(INPUT i) => i.Type == INPUT_MOUSE && i.Mouse.Dx > 65500; // the last column of pixels

    [Fact]
    public async Task The_laptops_cursor_hides_when_the_pc_takes_over_again()
    {
        var (pc, laptop) = await Connect(); using var a = pc; using var b = laptop;
        Assert.Empty(_sink.Sent); // somebody was just using the laptop, so its cursor stayed
        Push(-1, 540); Push(1919 - 300, 540);
        await Until(() => _sink.Sent.Count >= 1 && !IsHiding(_sink.Sent[^1]));
        pc.ForceReturn();
        await Until(() => IsHiding(_sink.Sent[^1]));
    }

    [Fact]
    public async Task An_unused_laptop_hides_its_cursor_on_connecting()
    {
        _idle = TimeSpan.FromMinutes(1);
        var (pc, laptop) = await Connect(); using var a = pc; using var b = laptop;
        await Until(() => _sink.Sent.Count == 1 && IsHiding(_sink.Sent[0]));
    }

    [Fact]
    public async Task Losing_the_laptop_gives_input_back_and_releases_keys_there()
    {
        var (pc, laptop) = await Connect(); using var a = pc; using var b = laptop;
        Push(-1, 540); Key(0x1E, true);
        await Until(() => _sink.Sent.Count >= 2);
        await _laptop.DisposeAsync();
        await Until(() => _hook.Engine is { Owner: Owner.Pc, LaptopLayout: null }, TimeSpan.FromSeconds(3));
        Assert.Contains(_sink.Sent, s => s.Type == INPUT_KEYBOARD && (s.Keyboard.Flags & KEYEVENTF_KEYUP) != 0);
        Push(-1, 540);
        Assert.Equal(Owner.Pc, _hook.Engine.Owner);
    }

    [Fact]
    public async Task Turning_off_control_on_the_laptop_works_at_once()
    {
        var (pc, laptop) = await Connect(); using var a = pc; using var b = laptop;
        Push(-1, 540); Key(0x1E, true);
        await Until(() => _sink.Sent.Count >= 2);
        _laptopSettings.Update(s => s with { AllowControl = false });
        Assert.Equal(3, _sink.Sent.Count); // the held key was released before Update returned
        laptop.Receive(new KeyMsg(0x20, false, true));
        Assert.Equal(3, _sink.Sent.Count);
        await Until(() => _hook.Engine is { Owner: Owner.Pc, Enabled: false });
        _laptopSettings.Update(s => s with { AllowControl = true });
        await Until(() => _hook.Engine.Enabled);
    }

    [Fact]
    public async Task Turning_off_sharing_on_the_pc_returns_input()
    {
        var (pc, laptop) = await Connect(); using var a = pc; using var b = laptop;
        Push(-1, 540);
        _pcSettings.Update(s => s with { InputEnabled = false });
        Assert.Equal(Owner.Pc, _hook.Engine.Owner);
    }

    [Fact]
    public async Task Locking_the_pc_returns_input_and_forgets_held_keys()
    {
        var (pc, laptop) = await Connect(); using var a = pc; using var b = laptop;
        Key(0x1D, true); Key(0x38, true);
        Push(-1, 540);
        pc.OnPcLocked();
        Assert.Equal(Owner.Pc, _hook.Engine.Owner);
        Assert.True(_hook.Engine.NothingHeld);
    }

    [Fact]
    public async Task Admin_window_on_the_pc_returns_input_and_blocks_crossing()
    {
        var (pc, laptop) = await Connect(); using var a = pc; using var b = laptop;
        Push(-1, 540);
        pc.AdminWindowActive = true;
        Assert.Equal(Owner.Pc, _hook.Engine.Owner);
        Push(-1, 540);
        Assert.Equal(Owner.Pc, _hook.Engine.Owner);
        pc.AdminWindowActive = false;
        Push(-1, 540);
        Assert.Equal(Owner.Laptop, _hook.Engine.Owner);
    }

    [Fact]
    public async Task Admin_window_on_the_laptop_returns_input_once()
    {
        var (pc, laptop) = await Connect(); using var a = pc; using var b = laptop;
        Push(-1, 540);
        _laptop.Send(new AdminWindowActive(true));
        await Until(() => _hook.Engine.Owner == Owner.Pc);
        Push(-1, 540);
        Assert.Equal(Owner.Laptop, _hook.Engine.Owner);
    }
}
