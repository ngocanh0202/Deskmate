using System.Diagnostics;
using Connector.Core;
using Connector.Platform.Input;
using Connector.Platform.Remote;
using Connector.Platform.Sessions;
namespace Connector.Tests;

public class TunnelOutputTests
{
    static TunnelOutput Read(TunnelKind kind, params string[] lines) { var o = new TunnelOutput(kind); foreach (var l in lines) o.Read(l); return o; }

    [Fact]
    public void Cloudflare_is_ready_once_its_link_is_connected()
    {
        string[] lines = ["2026-12-26T05:45:30Z INF |  https://helena-acceptance-constantly-competitive.trycloudflare.com                        |",
            "2026-12-26T05:45:31Z INF Registered tunnel connection connIndex=0 connection=2a01ebab ip=2606:4700:a0::9 location=hkg09 protocol=quic"];
        Assert.Null(Read(TunnelKind.Cloudflare, lines[0]).Address);
        Assert.Equal("https://helena-acceptance-constantly-competitive.trycloudflare.com", Read(TunnelKind.Cloudflare, lines).Address);
    }

    [Fact]
    public void The_service_that_hands_out_links_is_not_a_link()
    {
        var o = Read(TunnelKind.Cloudflare, """2026-12-26T05:45:30Z ERR failed to request quick Tunnel: Post "https://api.trycloudflare.com/tunnel": dial tcp: lookup api.trycloudflare.com: no such host""", "INF Registered tunnel connection");
        Assert.Null(o.Address);
    }

    [Fact] public void A_forgotten_quick_tunnel_has_to_start_anew() => Assert.True(Read(TunnelKind.Cloudflare, "2026-12-26T05:45:30Z ERR Register tunnel error from server side error=\"Unauthorized: Tunnel not found\"").IsOver);

    [Fact]
    public void Ngrok_says_its_link_in_its_log() => Assert.Equal("https://calm-fox.ngrok-free.app", Read(TunnelKind.Ngrok,
        """{"lvl":"info","msg":"no configuration paths supplied","t":"2026-12-26T12:00:00+07:00"}""", "not json", "{", "[1]",
        """{"addr":"http://127.0.0.1:5000","lvl":"info","msg":"started tunnel","name":"command_line","obj":"tunnels","t":"2026-12-26T12:00:01+07:00","url":"https://calm-fox.ngrok-free.app"}""").Address);

    [Theory, InlineData("ERR_NGROK_4018", true), InlineData("ERR_NGROK_105", true), InlineData("ERR_NGROK_107", true), InlineData("ERR_NGROK_108", false), InlineData("ERR_NGROK_1050", false)]
    public void Ngrok_says_when_it_needs_a_token(string code, bool token)
    {
        var o = Read(TunnelKind.Ngrok, "ERROR:  authentication failed", "ERROR:  Your authtoken: 2abcSECRET", "ERROR:  " + code, "ERROR:");
        Assert.Equal((token, code), (o.NeedsToken, o.Error));
    }
}

public class TunnelProgramTests
{
    [Fact]
    public void It_is_found_where_it_was_put_and_nowhere_else()
    {
        var dir = Directory.CreateTempSubdirectory("connector-tests").FullName;
        try
        {
            Assert.Null(TunnelProgram.Find("ngrok.exe", [dir, "", "relative", "C:\\bad|path"]));
            File.WriteAllText(Path.Combine(dir, "ngrok.exe"), "");
            Assert.Equal(Path.Combine(dir, "ngrok.exe"), TunnelProgram.Find("ngrok.exe", ["", ".", $"\"{dir}\""]));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory, InlineData("2abcDEF_123456789012345678901", true), InlineData("", false), InlineData("a b", false), InlineData("--help", false), InlineData("ngrok config add-authtoken 2abcDEF_123456789012345678901", true)]
    public void A_token_is_checked_and_the_whole_command_may_be_pasted(string text, bool ok) =>
        Assert.Equal(ok ? "2abcDEF_123456789012345678901" : null, TunnelProgram.CleanToken(text));
}

public sealed class RemoteTunnelTests : SessionTestBase, IAsyncDisposable
{
    const string Link = "https://a-b.trycloudflare.com";
    RemoteHost _host = null!;
    RemoteTunnel? _tunnel;
    int _started;
    async ValueTask IAsyncDisposable.DisposeAsync() { _tunnel?.Dispose(); _host?.Dispose(); await base.DisposeAsync(); }

    /// <summary>A program of Windows that says what the tunnel would.</summary>
    static TunnelCommand Says(string then, params string[] lines) => new("powershell.exe", ["-NoProfile", "-Command", string.Join("; ", lines.Select(l => $"[Console]::Error.WriteLine('{l}')")) + "; " + then]);
    static readonly TunnelCommand Works = Says("Start-Sleep 60", $"INF |  {Link}  |", "INF Registered tunnel connection");

    RemoteTunnel Tunnel(Func<TunnelCommand?> command, bool on = true)
    {
        PairDirectly();
        _laptopSettings.Update(s => s with { AllowRemote = true, RemoteInternet = on });
        _laptop.Start();
        _host = new(_laptop, new InputInjector(new SentInput(), () => LaptopScreen), () => throw new InvalidOperationException(), () => false, hardware: false);
        return _tunnel = new(_laptop, _host, (_, _) => { Interlocked.Increment(ref _started); return command(); }) { Again = _ => TimeSpan.FromMilliseconds(100) };
    }

    [Fact]
    public async Task Its_link_reaches_the_pc_and_goes_when_switched_off()
    {
        var t = Tunnel(() => Works, on: false);
        Assert.Equal((TunnelState.Off, 0), (t.State, _started));
        _pc.Start(); await Until(() => BothConnected && _pc.RemoteAllowed);
        _laptopSettings.Update(s => s with { RemoteInternet = true });
        await Until(() => _pcSettings.Current.Peer!.RemoteLink is not null);
        Assert.Equal(TunnelState.Ready, t.State);
        Assert.Equal(RemoteAddress.Make(Link, _laptopSettings.Current.RemoteToken!), _pcSettings.Current.Peer!.RemoteLink); Assert.Equal(t.Link, _pcSettings.Current.Peer.RemoteLink);
        int id = t.ProcessId; Assert.False(Process.GetProcessById(id).HasExited);
        _laptopSettings.Update(s => s with { AllowRemote = false });
        await Until(() => t.State == TunnelState.Off && !IsRunning(id));
        await Until(() => _pcSettings.Current.Peer!.RemoteLink is null);
        Assert.Equal("", t.Link);
    }

    [Fact]
    public async Task The_same_secret_is_kept()
    {
        var t = Tunnel(() => Works); await Until(() => t.State == TunnelState.Ready);
        var token = _laptopSettings.Current.RemoteToken; Assert.NotNull(token);
        _laptopSettings.Update(s => s with { RemoteInternet = false }); await Until(() => t.State == TunnelState.Off);
        _laptopSettings.Update(s => s with { RemoteInternet = true }); await Until(() => t.State == TunnelState.Ready);
        Assert.Equal(token, _laptopSettings.Current.RemoteToken);
    }

    [Fact]
    public async Task Without_the_program_it_says_so_and_looks_again_when_told()
    {
        TunnelCommand? c = null;
        var t = Tunnel(() => c);
        await Until(() => t.State == TunnelState.Missing);
        c = Works; t.Restart();
        await Until(() => t.State == TunnelState.Ready);
    }

    [Fact]
    public async Task One_that_ends_is_started_again()
    {
        int n = 0; var fails = Says("exit 1", "ERR nothing");
        var t = Tunnel(() => ++n < 3 ? fails : Works);
        await Until(() => t.State == TunnelState.Ready, TimeSpan.FromSeconds(20));
        Assert.Equal(3, _started);
    }

    [Fact]
    public async Task Without_a_token_it_waits_for_one()
    {
        var t = Tunnel(() => Says("exit 1", "ERROR:  ERR_NGROK_4018"));
        _laptopSettings.Update(s => s with { RemoteTunnel = TunnelKind.Ngrok });
        await Until(() => t.State == TunnelState.NeedsToken);
        int n = _started; await Task.Delay(600, Ct); Assert.Equal(n, _started);
    }

    [Fact]
    public async Task Nothing_is_left_running_when_it_is_disposed_of()
    {
        var t = Tunnel(() => Works); await Until(() => t.State == TunnelState.Ready);
        _pc.Start(); await Until(() => BothConnected && _pcSettings.Current.Peer!.RemoteLink == t.Link);
        var link = t.Link; int id = t.ProcessId; t.Dispose(); _host.Dispose(); await Task.Delay(300, Ct);
        Assert.Equal(link, _pcSettings.Current.Peer!.RemoteLink); // with ngrok it will be the same next time
        Assert.False(IsRunning(id)); Assert.Equal("", _host.Link);
    }

    static bool IsRunning(int id) { try { return !Process.GetProcessById(id).HasExited; } catch (ArgumentException) { return false; } }
}
