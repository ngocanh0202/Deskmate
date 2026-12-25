using System.Net;
using System.Net.Sockets;
using Connector.Core;
using Connector.Platform.Net;
using Connector.Platform.Sessions;
using Connector.Platform.Os;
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

public sealed class SessionTests : IAsyncLifetime
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(8);
    static readonly ScreenLayout LaptopScreen = new([new(0, 0, 1600, 900)]);

    readonly string _dir = Path.Combine(Path.GetTempPath(), "connector-tests", "session-" + Guid.NewGuid().ToString("N"));
    readonly Ports _ports = new(FreeTcp(), FreeUdp(), FreeUdp());
    readonly FakeDevices _laptopDevices = new("Loa laptop");
    SettingsService _pcSettings = null!, _laptopSettings = null!;
    PcSession _pc = null!;
    LaptopSession _laptop = null!;

    public ValueTask InitializeAsync()
    {
        _pcSettings = new(new(Path.Combine(_dir, "pc")));
        _laptopSettings = new(new(Path.Combine(_dir, "laptop")));
        _pc = new(_pcSettings, MachineCertificate.LoadOrCreate(Path.Combine(_dir, "pc")), "PC", new FakeDevices("Loa PC"), _ports);
        _laptop = NewLaptop();
        return ValueTask.CompletedTask;
    }

    LaptopSession NewLaptop() => new(_laptopSettings, MachineCertificate.LoadOrCreate(Path.Combine(_dir, "laptop")), "Laptop",
        _laptopDevices, new FakeLayout(LaptopScreen), _ports);

    public async ValueTask DisposeAsync()
    {
        await _pc.DisposeAsync(); await _laptop.DisposeAsync();
        Directory.Delete(_dir, true);
    }

    void PairDirectly(string? lastAddress = "127.0.0.1")
    {
        string pc = MachineCertificate.Sha256Hex(MachineCertificate.LoadOrCreate(Path.Combine(_dir, "pc")));
        string laptop = MachineCertificate.Sha256Hex(MachineCertificate.LoadOrCreate(Path.Combine(_dir, "laptop")));
        _pcSettings.Update(s => s with { Peer = new("Laptop", laptop, lastAddress) });
        _laptopSettings.Update(s => s with { Peer = new("PC", pc, null) });
    }

    static async Task Until(Func<bool> ok, TimeSpan? limit = null)
    {
        var end = DateTime.UtcNow + (limit ?? Wait);
        while (!ok()) { Assert.True(DateTime.UtcNow < end, "Timed out waiting for the condition."); await Task.Delay(20, Ct); }
    }
    bool BothConnected => _pc.State == LinkState.Connected && _laptop.State == LinkState.Connected;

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

    static int FreeTcp() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
    static int FreeUdp() { using var u = new UdpClient(0); return ((IPEndPoint)u.Client.LocalEndPoint!).Port; }
}

public class SettingsServiceTests
{
    [Fact]
    public void Update_saves_and_notifies_only_on_change()
    {
        var dir = Path.Combine(Path.GetTempPath(), "connector-tests", Guid.NewGuid().ToString("N"));
        var s = new SettingsService(new(dir)); int n = 0; s.Changed += () => n++;
        s.Update(x => x with { LaptopVolume = 40 }); s.Update(x => x with { LaptopVolume = 40 });
        Assert.Equal(1, n);
        Assert.Equal(40, new SettingsStore(dir).Load().LaptopVolume);
        Directory.Delete(dir, true);
    }
}
