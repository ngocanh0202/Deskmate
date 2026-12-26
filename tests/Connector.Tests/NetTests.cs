using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Connector.Core;
using Connector.Platform.Net;
namespace Connector.Tests;

public abstract class NetTestBase : IDisposable
{
    protected static readonly string Dir = Path.Combine(Path.GetTempPath(), "connector-tests", "net-" + Guid.NewGuid().ToString("N"));
    protected static readonly Lazy<X509Certificate2> PcCert = new(() => MachineCertificate.LoadOrCreate(Path.Combine(Dir, "pc")));
    protected static readonly Lazy<X509Certificate2> LaptopCert = new(() => MachineCertificate.LoadOrCreate(Path.Combine(Dir, "laptop")));
    protected static readonly Lazy<X509Certificate2> StrangerCert = new(() => MachineCertificate.LoadOrCreate(Path.Combine(Dir, "stranger")));

    protected readonly LaptopListener _listener = new(LaptopCert.Value, "Laptop Ánh", 0);
    protected readonly PcConnector _pc = new(PcCert.Value, "PC");
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;
    protected static readonly TimeSpan Wait = TimeSpan.FromSeconds(8);
    protected static string LaptopHash => MachineCertificate.Sha256Hex(LaptopCert.Value);

    public void Dispose() => _listener.Dispose();

    protected IPEndPoint StartListener(bool paired = true, bool pairing = false)
    {
        if (paired) _listener.PairedCert = MachineCertificate.Sha256Hex(PcCert.Value);
        _listener.PairingOpen = pairing;
        _listener.Start();
        return new(IPAddress.Loopback, _listener.LocalPort);
    }

    protected Task<ControlChannel> NextConnection()
    {
        var t = new TaskCompletionSource<ControlChannel>();
        _listener.Connected += c => t.TrySetResult(c);
        return t.Task.WaitAsync(Wait, Ct);
    }

    protected async Task<(PairingSession Pc, PairingSession Laptop)> Pair()
    {
        var ep = StartListener(paired: false, pairing: true);
        var t = new TaskCompletionSource<PairingSession>();
        _listener.PairingStarted += s => t.TrySetResult(s);
        var pc = await _pc.PairAsync(ep, Ct).WaitAsync(Wait, Ct);
        return (pc, await t.Task.WaitAsync(Wait, Ct));
    }
}

public sealed class PairingNetTests : NetTestBase
{
    [Fact]
    public async Task After_the_pc_refuses_it_can_pair_again_at_once()
    {
        var (pc, laptop) = await Pair();
        await pc.ConfirmAsync(false, Ct);
        await laptop.PeerRejected.WaitAsync(Wait, Ct); // its user has not answered
        await Task.Delay(300, Ct);
        using var again = await _pc.PairAsync(new(IPAddress.Loopback, _listener.LocalPort), Ct).WaitAsync(Wait, Ct);
        Assert.Equal(6, again.Code.Length);
    }

    [Fact] // as an old phone that has only just started the app
    public async Task A_machine_that_answers_slowly_can_still_be_paired()
    {
        var ep = StartListener(paired: false, pairing: true);
        using var slow = new TcpListener(IPAddress.Loopback, 0);
        slow.Start();
        var pairing = _pc.PairAsync((IPEndPoint)slow.LocalEndpoint, Ct);
        using var pc = await slow.AcceptTcpClientAsync(Ct);
        await Task.Delay(6000, Ct);
        using var laptop = new TcpClient();
        await laptop.ConnectAsync(ep, Ct);
        _ = pc.GetStream().CopyToAsync(laptop.GetStream(), Ct);
        _ = laptop.GetStream().CopyToAsync(pc.GetStream(), Ct);
        using var done = await pairing.WaitAsync(Wait, Ct);
        Assert.Equal(6, done.Code.Length);
    }

    [Fact]
    public void Certificate_is_the_same_after_reloading()
    {
        var d = Path.Combine(Dir, "reload");
        using var a = MachineCertificate.LoadOrCreate(d);
        using var b = MachineCertificate.LoadOrCreate(d);
        Assert.Equal(MachineCertificate.Sha256Hex(a), MachineCertificate.Sha256Hex(b));
        Assert.Equal(64, MachineCertificate.Sha256Hex(a).Length);
    }

    [Fact]
    public async Task Pairing_shows_one_code_and_needs_both_to_accept()
    {
        var (pc, laptop) = await Pair();
        Assert.Matches("^[0-9]{6}$", pc.Code);
        Assert.Equal(pc.Code, laptop.Code);
        Assert.Equal("Laptop Ánh", pc.PeerName);
        Assert.Equal(LaptopHash, pc.PeerCertSha256Hex);
        Assert.Equal(MachineCertificate.Sha256Hex(PcCert.Value), laptop.PeerCertSha256Hex);
        var a = pc.ConfirmAsync(true, Ct);
        Assert.False(a.IsCompleted);
        var b = laptop.ConfirmAsync(true, Ct);
        Assert.True(await a.WaitAsync(Wait, Ct));
        Assert.True(await b.WaitAsync(Wait, Ct));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task One_rejection_fails_both(bool pcRejects)
    {
        var (pc, laptop) = await Pair();
        var a = pc.ConfirmAsync(!pcRejects, Ct);
        var b = laptop.ConfirmAsync(pcRejects, Ct);
        Assert.False(await a.WaitAsync(Wait, Ct));
        Assert.False(await b.WaitAsync(Wait, Ct));
    }

    [Fact]
    public async Task Rejection_is_seen_before_the_other_side_answers()
    {
        var (pc, laptop) = await Pair();
        await laptop.ConfirmAsync(false, Ct);
        await pc.PeerRejected.WaitAsync(Wait, Ct);
    }

    [Fact]
    public async Task Pairing_is_refused_when_not_open()
    {
        var ep = StartListener(paired: false);
        await Assert.ThrowsAnyAsync<IOException>(() => _pc.PairAsync(ep, Ct).WaitAsync(Wait, Ct));
    }

    [Fact]
    public async Task Changing_the_nonce_after_committing_is_refused()
    {
        var ep = StartListener(paired: false, pairing: true);
        int started = 0; _listener.PairingStarted += _ => started++;
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(ep, Ct);
        await using var ssl = await Handshake.ClientAsync(tcp.GetStream(), StrangerCert.Value, Handshake.Pair, Ct);
        await Handshake.HelloAsync(ssl, IPAddress.Loopback, MessageCodec.ProtocolVersion, "X", Ct);
        await ssl.WriteAsync(MessageCodec.Encode(new PairCommit(new byte[32])), Ct);
        await Handshake.ExpectAsync<PairNonce>(ssl, Ct);
        await ssl.WriteAsync(MessageCodec.Encode(new PairNonce(new byte[32])), Ct);
        await Assert.ThrowsAnyAsync<IOException>(() => Handshake.ExpectAsync<PairConfirm>(ssl, Ct).WaitAsync(Wait, Ct));
        Assert.Equal(0, started);
    }
}

public sealed class ChannelNetTests : NetTestBase
{
    [Fact]
    public async Task Paired_channel_delivers_in_order()
    {
        var ep = StartListener();
        var next = NextConnection();
        await using var pc = await _pc.ConnectAsync(ep, LaptopHash, Ct).WaitAsync(Wait, Ct);
        await using var laptop = await next;
        Assert.Equal("PC", laptop.PeerName);
        var got = new List<ControlMessage>(); var done = new TaskCompletionSource();
        laptop.Received += m => { got.Add(m); if (m is ReleaseAll) done.TrySetResult(); };
        for (ushort i = 0; i < 200; i++) pc.Send(new KeyMsg(i, false, true));
        pc.Send(new ReleaseAll());
        laptop.Start(); pc.Start();
        await done.Task.WaitAsync(Wait, Ct);
        Assert.Equal(Enumerable.Range(0, 200), got.OfType<KeyMsg>().Select(k => (int)k.Scan));
    }

    [Fact]
    public async Task Queued_moves_collapse_but_never_across_a_click()
    {
        var ep = StartListener();
        var next = NextConnection();
        await using var pc = await _pc.ConnectAsync(ep, LaptopHash, Ct).WaitAsync(Wait, Ct);
        await using var laptop = await next;
        var got = new List<ControlMessage>(); var done = new TaskCompletionSource();
        laptop.Received += m => { if (m is InputMessage) got.Add(m); if (m is ReleaseAll) done.TrySetResult(); };
        // Nothing is written before Start, so all of this is queued together.
        pc.Send(new MouseMoveTo(1, 1)); pc.Send(new MouseMoveTo(2, 2));
        pc.Send(new MouseButtonMsg(MouseButton.Left, true));
        pc.Send(new MouseMoveTo(3, 3)); pc.Send(new MouseMoveTo(4, 4)); pc.Send(new ReleaseAll());
        pc.Start(); laptop.Start();
        await done.Task.WaitAsync(Wait, Ct);
        Assert.Equal([new MouseMoveTo(2, 2), new MouseButtonMsg(MouseButton.Left, true), new MouseMoveTo(4, 4), new ReleaseAll()], got);
    }

    [Fact]
    public async Task Stranger_is_refused_and_the_pc_can_still_connect()
    {
        var ep = StartListener();
        int connected = 0; _listener.Connected += _ => connected++;
        await Assert.ThrowsAnyAsync<IOException>(() => new PcConnector(StrangerCert.Value, "X").ConnectAsync(ep, LaptopHash, Ct).WaitAsync(Wait, Ct));
        Assert.Equal(0, connected);
        var next = NextConnection();
        await using var pc = await _pc.ConnectAsync(ep, LaptopHash, Ct).WaitAsync(Wait, Ct);
        await using var l = await next;
    }

    [Fact]
    public async Task Pc_refuses_a_laptop_with_the_wrong_certificate()
    {
        var ep = StartListener();
        await Assert.ThrowsAnyAsync<IOException>(() => _pc.ConnectAsync(ep, new string('0', 64), Ct).WaitAsync(Wait, Ct));
    }

    [Fact]
    public async Task One_machine_cannot_keep_the_others_out()
    {
        var ep = StartListener();
        var hogs = new List<TcpClient>();
        for (int i = 0; i < 12; i++)
        {
            var hog = new TcpClient(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 0));
            await hog.ConnectAsync(ep, Ct);
            hogs.Add(hog);
        }
        await Task.Delay(100, Ct);
        await using (await _pc.ConnectAsync(ep, LaptopHash, Ct).WaitAsync(Wait, Ct)) { }
        hogs.ForEach(h => h.Dispose());
    }

    [Fact]
    public async Task Junk_is_dropped_and_the_pc_can_still_connect()
    {
        var ep = StartListener();
        var junk = new byte[1024]; new Random(1).NextBytes(junk);
        for (int i = 0; i < 6; i++)
        {
            using var c = new TcpClient();
            await c.ConnectAsync(ep, Ct);
            await c.GetStream().WriteAsync(junk, Ct);
        }
        await Task.Delay(300, Ct);
        var next = NextConnection();
        await using var pc = await _pc.ConnectAsync(ep, LaptopHash, Ct).WaitAsync(Wait, Ct);
        await using var l = await next;
    }
}

public sealed class TimeoutNetTests : NetTestBase
{
    [Fact]
    public async Task Silent_connections_are_dropped_after_five_seconds()
    {
        var ep = StartListener();
        using var c = new TcpClient();
        await c.ConnectAsync(ep, Ct);
        int n = -1;
        try { n = await c.GetStream().ReadAsync(new byte[1], Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(7), Ct); } catch (IOException) { n = 0; }
        Assert.Equal(0, n);
    }

    [Fact]
    public async Task Different_version_is_reported_on_both_ends()
    {
        var ep = StartListener();
        var refused = new TaskCompletionSource<string>();
        _listener.Refused += r => refused.TrySetResult(r);
        _pc.Version = 99;
        await Assert.ThrowsAsync<VersionMismatchException>(() => _pc.ConnectAsync(ep, LaptopHash, Ct).WaitAsync(Wait, Ct));
        Assert.Equal("version", await refused.Task.WaitAsync(Wait, Ct));
    }

    [Fact]
    public async Task Silent_peer_closes_the_channel_within_three_seconds()
    {
        var ep = StartListener();
        var next = NextConnection();
        await using var pc = await _pc.ConnectAsync(ep, LaptopHash, Ct).WaitAsync(Wait, Ct);
        await using var laptop = await next; // never started, so it never pings
        var closed = new TaskCompletionSource<string>();
        pc.Closed += r => closed.TrySetResult(r);
        pc.Start();
        Assert.Equal("timeout", await closed.Task.WaitAsync(TimeSpan.FromSeconds(3), Ct));
    }

    [Fact]
    public async Task Closing_one_end_closes_the_other_quickly()
    {
        var ep = StartListener();
        var next = NextConnection();
        await using var pc = await _pc.ConnectAsync(ep, LaptopHash, Ct).WaitAsync(Wait, Ct);
        var laptop = await next;
        var closed = new TaskCompletionSource<string>();
        pc.Closed += r => closed.TrySetResult(r);
        pc.Start(); laptop.Start();
        await laptop.DisposeAsync();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(1), Ct);
    }

    [Theory, InlineData("192.168.1.5", true), InlineData("169.254.3.4", true), InlineData("172.31.0.1", true), InlineData("172.32.0.1", false), InlineData("8.8.8.8", false), InlineData("::1", false)]
    public void Only_home_addresses_are_tried(string address, bool ok) => Assert.Equal(ok, Discovery.IsLocal(IPAddress.Parse(address)));

    [Theory, InlineData("Intel(R) Ethernet Connection (18) I219-V", false), InlineData("Realtek PCIe GbE Family Controller", false)]
    [InlineData("Hyper-V Virtual Ethernet Adapter #2", true), InlineData("Bluetooth Device (Personal Area Network)", true)]
    public void Knows_real_network_sockets(string adapter, bool madeUp) => Assert.Equal(madeUp, Discovery.IsMadeUp(adapter));

    [Fact]
    public async Task Discovery_finds_the_laptop()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        int port = FreeUdpPort();
        var responder = Discovery.RespondAsync("Laptop Ánh", port, stop.Token);
        FoundLaptop? found = null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct); limit.CancelAfter(Wait);
        await foreach (var f in Discovery.SearchAsync(port, limit.Token)) { found = f; break; }
        Assert.Equal("Laptop Ánh", found?.Name);
        stop.Cancel();
        await responder; // ends quietly when cancelled
    }

    [Fact]
    public async Task Discovery_survives_an_error_reading_the_network_adapters()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        int port = FreeUdpPort();
        bool broken = true;
        var cable = IPAddress.Parse("192.168.7.7");
        var responder = Discovery.RespondAsync("Laptop", port, stop.Token, () => broken ? throw new System.Net.NetworkInformation.NetworkInformationException() : [cable]);
        Assert.Empty(await Discovery.AskWiredAsync(port, TimeSpan.FromSeconds(1), Ct));
        broken = false;
        Assert.Equal([cable], await Discovery.AskWiredAsync(port, TimeSpan.FromSeconds(1), Ct));
        stop.Cancel();
        await responder;
    }

    static int FreeUdpPort() { using var u = new UdpClient(0); return ((IPEndPoint)u.Client.LocalEndPoint!).Port; }
}
