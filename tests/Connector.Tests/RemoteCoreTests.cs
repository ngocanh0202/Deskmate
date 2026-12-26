using Connector.Core;
using Connector.Core.Screen;
namespace Connector.Tests;

public sealed class RemoteAddressTests
{
    const string Token = "00112233445566778899aabbccddeeff";

    [Fact]
    public void A_link_is_the_tunnel_and_the_secret_path()
    {
        string link = RemoteAddress.Make("https://a-b.trycloudflare.com", Token);
        Assert.Equal("https://a-b.trycloudflare.com/" + Token, link);
        Assert.Equal(new Uri(link), RemoteAddress.Parse(link));
        Assert.Equal(new Uri(link), RemoteAddress.Parse($"  {link}/ \n")); // as people paste
    }

    [Theory]
    [InlineData(""), InlineData("abc"), InlineData("http://a.com/" + Token), InlineData("https://a.com/"), InlineData("https://a.com/123"), InlineData("https://u:p@a.com/" + Token)]
    [InlineData("https://a.com/" + Token + "?x=1"), InlineData("https://a.com/x/" + Token), InlineData("file:///" + Token), InlineData("https://a.com/zz112233445566778899aabbccddeeff")]
    public void Anything_else_is_refused(string text) => Assert.Null(RemoteAddress.Parse(text));

    [Fact]
    public void Every_secret_is_new_and_fits()
    {
        Assert.NotEqual(RemoteAddress.NewToken(), RemoteAddress.NewToken());
        Assert.NotNull(RemoteAddress.Parse(RemoteAddress.Make("https://a.com/", RemoteAddress.NewToken())));
    }
}

public sealed class RemoteKeysTests
{
    static readonly KeyMsg A = new(0x1E, false, true), AUp = A with { Down = false }, Ctrl = new(0x1D, false, true);
    readonly List<InputMessage> _sent = [];
    readonly RemoteKeys _keys;
    public RemoteKeysTests() => _keys = new(_sent.Add);

    [Fact]
    public void Only_while_the_window_is_used()
    {
        Assert.False(_keys.Key(A)); Assert.False(_keys.Key(AUp)); Assert.Empty(_sent);
        _keys.Active = true;
        Assert.True(_keys.Key(A)); Assert.True(_keys.Key(AUp));
        Assert.Equal([A, AUp], _sent);
    }

    [Fact]
    public void A_key_pressed_before_is_let_go_where_it_was_pressed()
    {
        _keys.Key(Ctrl); _keys.Active = true;
        Assert.False(_keys.Key(Ctrl with { Down = false })); Assert.Empty(_sent);
    }

    [Fact]
    public void Leaving_lets_go_of_everything_there_and_this_machine_never_sees_the_rest_of_the_press()
    {
        _keys.Active = true; _keys.Key(A);
        _keys.Active = false;
        Assert.Equal([A, new ReleaseAll()], _sent);
        Assert.True(_keys.Key(A)); // it repeats while held
        Assert.True(_keys.Key(AUp)); Assert.Equal(2, _sent.Count);
        Assert.False(_keys.Key(A)); // a new press is this machine's
    }

    [Fact]
    public void One_that_repeats_while_the_window_is_entered_stays_here_too()
    {
        _keys.Active = true;
        Assert.False(_keys.Key(Ctrl, heldHere: true)); Assert.False(_keys.Key(Ctrl with { Down = false }, heldHere: true));
        Assert.Empty(_sent);
        Assert.True(_keys.Key(Ctrl)); Assert.True(_keys.Key(Ctrl with { Down = false })); // the next press is for the other machine
    }

    [Fact]
    public void When_key_ups_were_never_seen_it_starts_anew()
    {
        _keys.Active = true; _keys.Key(Ctrl);
        _keys.Forget();
        Assert.Equal([Ctrl, new ReleaseAll()], _sent);
        _keys.Active = false;
        Assert.False(_keys.Key(Ctrl)); // this machine's again
    }

    [Fact]
    public void A_repeat_is_sent_too()
    {
        _keys.Active = true; _keys.Key(A); _keys.Key(A);
        Assert.Equal([A, A], _sent);
    }
}

public sealed class RemoteSettingsTests
{
    [Fact]
    public void A_narrow_way_keeps_within_its_limits()
    {
        var c = new BitrateControl(1_000_000, 3_000_000, 2_000_000); long now = 0;
        Assert.Equal(2_000_000, c.Bits);
        for (int s = 0; s < 20; s++) for (int i = 0; i < 30; i++) c.Frame(true, now += 33);
        Assert.Equal(3_000_000, c.Bits);
        for (int s = 0; s < 20; s++) for (int i = 0; i < 30; i++) c.Frame(false, now += 33);
        Assert.Equal(1_000_000, c.Bits);
    }

    [Fact]
    public void Remote_control_is_off_at_first()
    {
        var s = new AppSettings();
        Assert.False(s.AllowRemote); Assert.False(s.RemoteInternet); Assert.Null(s.RemoteToken);
    }

    [Fact]
    public void Each_machine_keeps_its_own_link_when_they_change_places()
    {
        var s = new AppSettings { Peer = new("A", "a", null, "https://a"), Peer2 = new("B", "b", null, "https://b") }.Swapped();
        Assert.Equal(("https://b", "https://a"), (s.Peer!.RemoteLink, s.Peer2!.RemoteLink));
    }
}
