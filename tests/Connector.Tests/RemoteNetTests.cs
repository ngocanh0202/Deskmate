using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using Connector.Core;
using Connector.Platform.Net;
namespace Connector.Tests;

/// <summary>Both ends of a remote connection, straight or through the gateway that a tunnel would talk to.</summary>
public abstract class RemoteNetBase : NetTestBase, IDisposable
{
    protected const string Token = "00112233445566778899aabbccddeeff";
    protected WebGateway? _gateway;
    protected readonly List<RemoteLink> _links = [];

    protected Task<RemoteLink> NextRemote()
    {
        var t = new TaskCompletionSource<RemoteLink>();
        _listener.RemoteConnected += l => { lock (_links) _links.Add(l); t.TrySetResult(l); };
        return t.Task.WaitAsync(Wait, Ct);
    }
    protected Uri Gateway(string token = Token)
    {
        _gateway ??= new(() => Token, _listener.AcceptRemote);
        return new($"http://127.0.0.1:{_gateway.Port}/{token}");
    }
    protected async Task<RemoteLink> Open(IPEndPoint ep, bool web)
    {
        var l = web ? await _pc.OpenRemoteAsync(Gateway(), LaptopHash, Ct) : await _pc.OpenRemoteAsync(ep, LaptopHash, Ct);
        lock (_links) _links.Add(l);
        return l;
    }
    void IDisposable.Dispose() { foreach (var l in _links) l.Dispose(); _gateway?.Dispose(); base.Dispose(); }
}

public sealed class RemoteNetTests : RemoteNetBase
{
    [Theory, InlineData(false), InlineData(true)]
    public async Task Pictures_go_one_way_and_input_the_other(bool web)
    {
        var ep = StartListener(); _listener.RemoteAllowed = true;
        var next = NextRemote();
        var pc = await Open(ep, web); var laptop = await next;
        Assert.Equal((!web, !web), (pc.IsDirect, laptop.IsDirect));
        var there = new List<object>(); var here = new List<object>();
        laptop.Received += m => { lock (there) there.Add(m); };
        pc.Received += m => { lock (here) here.Add(m); };
        pc.Picture += p => { lock (here) here.Add(p); };
        laptop.Start(); pc.Start();
        var picture = new byte[700_000]; new Random(1).NextBytes(picture);
        laptop.Send(new RemoteScreen(1366, 768)); await Task.Delay(50, Ct);
        laptop.SendPicture(picture); laptop.SendPicture([1, 2]);
        pc.Send(new KeyMsg(30, false, true)); pc.Send(new KeyMsg(30, false, false));
        await Until(() => { lock (here) lock (there) return here.Count == 3 && there.Count == 2; });
        Assert.Equal(new RemoteScreen(1366, 768), here[0]); Assert.Equal(picture, here[1]); Assert.Equal(new byte[] { 1, 2 }, here[2]);
        Assert.Equal(new KeyMsg(30, false, true), there[0]);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task Each_side_hears_when_the_other_leaves(bool web)
    {
        var ep = StartListener(); _listener.RemoteAllowed = true;
        var next = NextRemote();
        var pc = await Open(ep, web); var laptop = await next;
        int closed = 0; laptop.Closed += () => Interlocked.Increment(ref closed);
        laptop.Start(); pc.Start();
        pc.Dispose();
        await Until(() => closed == 1);
        Assert.Throws<IOException>(() => laptop.SendPicture([1]));
    }

    [Fact]
    public async Task While_switched_off_the_pc_is_let_go_at_once()
    {
        var ep = StartListener(); bool connected = false; _listener.RemoteConnected += _ => connected = true;
        var pc = await Open(ep, web: false);
        bool closed = false; pc.Closed += () => closed = true; pc.Start();
        await Until(() => closed);
        Assert.False(connected);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task A_stranger_does_not_get_in(bool web)
    {
        var ep = StartListener(); _listener.RemoteAllowed = true; bool connected = false; _listener.RemoteConnected += _ => connected = true;
        var stranger = new PcConnector(StrangerCert.Value, "PC");
        await Assert.ThrowsAsync<IOException>(() => web ? stranger.OpenRemoteAsync(Gateway(), LaptopHash, Ct) : stranger.OpenRemoteAsync(ep, LaptopHash, Ct));
        Assert.False(connected);
    }

    [Fact]
    public async Task Another_machine_behind_the_link_is_refused()
    {
        StartListener(); _listener.RemoteAllowed = true;
        await Assert.ThrowsAsync<IOException>(() => _pc.OpenRemoteAsync(Gateway(), MachineCertificate.Sha256Hex(StrangerCert.Value), Ct));
    }

    [Fact]
    public async Task The_link_is_not_a_way_to_pair_or_to_connect_as_usual()
    {
        StartListener(pairing: true); _listener.RemoteAllowed = true;
        bool any = false; _listener.PairingStarted += _ => any = true; _listener.Connected += _ => any = true;
        foreach (var purpose in new[] { Handshake.Pair, Handshake.Control })
        {
            var s = await WebLink.ConnectAsync(Gateway(), Ct);
            await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                var ssl = await Handshake.ClientAsync(s, PcCert.Value, purpose, Ct);
                await Handshake.HelloAsync(ssl, IPAddress.Loopback, MessageCodec.ProtocolVersion, "PC", Ct);
            });
        }
        Assert.False(any);
    }

    [Fact]
    public async Task Strangers_who_know_the_link_and_say_nothing_do_not_lock_the_pc_out()
    {
        StartListener(pairing: true); _listener.RemoteAllowed = true;
        var link = Gateway(); var silent = new List<Stream>();
        for (int i = 0; i < 100; i++) silent.Add(await WebLink.ConnectAsync(link, Ct));
        var next = NextRemote(); var t = System.Diagnostics.Stopwatch.StartNew();
        await Open(null!, web: true); await next;
        Assert.InRange(t.ElapsedMilliseconds, 0, 3000);
        foreach (var s in silent) s.Dispose();
    }

    [Fact]
    public async Task Closing_does_not_wait_for_a_peer_that_is_silent()
    {
        StartListener(); _listener.RemoteAllowed = true;
        var next = NextRemote(); await Open(null!, web: true); var laptop = await next; // the PC's end is never read
        laptop.Start(); await Task.Delay(100, Ct);
        var t = System.Diagnostics.Stopwatch.StartNew(); laptop.Dispose();
        Assert.InRange(t.ElapsedMilliseconds, 0, 300);
    }

    [Fact]
    public async Task Silent_strangers_on_the_network_do_not_keep_the_link_from_working()
    {
        var ep = StartListener(); _listener.RemoteAllowed = true;
        var silent = new List<TcpClient>();
        for (int i = 0; i < 6; i++) { var t = new TcpClient(); await t.ConnectAsync(ep, Ct); silent.Add(t); }
        for (int i = 0; i < 40; i++) { var t = new TcpClient(); await t.ConnectAsync(IPAddress.Loopback, Gateway().Port, Ct); silent.Add(t); }
        var next = NextRemote(); await Task.Delay(100, Ct);
        // The tunnel's own port is only reached through the tunnel; those that never ask anything are dropped after a while.
        for (int i = 0; ; i++) try { await Open(ep, web: true); break; } catch (IOException) when (i < 8) { await Task.Delay(1000, Ct); }
        await next;
        silent.ForEach(t => t.Dispose());
    }

    static async Task Until(Func<bool> ok)
    {
        for (var end = DateTime.UtcNow + Wait; !ok(); await Task.Delay(20, Ct)) Assert.True(DateTime.UtcNow < end, "It did not happen in time.");
    }
}

public sealed class WebGatewayTests : RemoteNetBase
{
    static readonly HttpClient Browser = new();

    [Fact]
    public async Task A_wrong_path_finds_nothing()
    {
        StartListener();
        Assert.Equal(HttpStatusCode.NotFound, (await Browser.GetAsync(Gateway("ff112233445566778899aabbccddeeff"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Browser.GetAsync(new Uri(Gateway(), "/"), Ct)).StatusCode);
        await Assert.ThrowsAsync<IOException>(() => _pc.OpenRemoteAsync(Gateway("ff112233445566778899aabbccddeeff"), LaptopHash, Ct));
    }

    [Fact]
    public async Task A_browser_is_told_to_use_Deskmate()
    {
        StartListener();
        var r = await Browser.GetAsync(Gateway(), Ct);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("Deskmate", await r.Content.ReadAsStringAsync(Ct));
    }

    [Theory, InlineData("\r\n\r\n"), InlineData("GET\r\n\r\n"), InlineData("\0\0\0\r\n\r\n"), InlineData("GET /x HTTP/1.1\r\nno colon\r\n\r\n")]
    public async Task Nonsense_does_not_stop_it(string sent)
    {
        StartListener(); var link = Gateway();
        using (var t = new TcpClient()) { await t.ConnectAsync(IPAddress.Loopback, link.Port, Ct); await t.GetStream().WriteAsync(Encoding.ASCII.GetBytes(sent), Ct); }
        using (var t = new TcpClient()) { await t.ConnectAsync(IPAddress.Loopback, link.Port, Ct); try { await t.GetStream().WriteAsync(new byte[100_000], Ct); } catch (IOException) { } }
        Assert.Equal(HttpStatusCode.OK, (await Browser.GetAsync(link, Ct)).StatusCode);
    }

    [Fact]
    public async Task Only_this_machine_can_reach_it()
    {
        StartListener(); Gateway();
        var own = Dns.GetHostAddresses(Dns.GetHostName()).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        if (own is null) return;
        using var t = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => t.ConnectAsync(own, _gateway!.Port, Ct).AsTask());
    }
}

public sealed class RemoteSessionTests : SessionTestBase
{
    [Fact]
    public async Task The_pc_learns_and_keeps_the_link()
    {
        const string link = "https://a.trycloudflare.com/00112233445566778899aabbccddeeff";
        PairDirectly(); _laptop.Start(); _pc.Start();
        await Until(() => BothConnected);
        Assert.False(_pc.RemoteAllowed);
        _laptop.Remote = new(true, link);
        await Until(() => _pc.RemoteAllowed && _pcSettings.Current.Peer!.RemoteLink == link);
        _pc.Pause();
        Assert.Equal(link, _pcSettings.Current.Peer!.RemoteLink);
        _pc.Start(); await Until(() => BothConnected && _pc.RemoteAllowed); // said again
        _laptop.Remote = new(true, ""); await Task.Delay(300, Ct); // starting, or failing for now
        Assert.True(_pc.RemoteAllowed); Assert.Equal(link, _pcSettings.Current.Peer!.RemoteLink);
        _laptop.Remote = new(false, "");
        await Until(() => !_pc.RemoteAllowed && _pcSettings.Current.Peer!.RemoteLink is null);
    }

    [Fact]
    public async Task The_pc_remembers_which_machine_is_a_phone()
    {
        PairDirectly(); _laptopDevices.Set(new([], [], ["Loa"])); _laptop.Start(); _pc.Start();
        await Until(() => BothConnected && _pcSettings.Current.Peer!.IsSpeakerOnly == _pc.PeerDevices?.IsSpeakerOnly);
        Assert.True(_pcSettings.Current.Peer!.IsSpeakerOnly);
        _pc.Pause(); Assert.True(_pcSettings.Current.Peer!.IsSpeakerOnly);
    }

    [Fact]
    public async Task Forgetting_the_pc_ends_remote_control_and_its_link()
    {
        PairDirectly(); _laptop.Start();
        _laptopSettings.Update(s => s with { AllowRemote = true, RemoteInternet = true, RemoteToken = "x" });
        _laptop.ForgetPeer();
        var s = _laptopSettings.Current;
        Assert.Equal((false, false, null), (s.AllowRemote, s.RemoteInternet, s.RemoteToken));
        await Task.CompletedTask;
    }
}
