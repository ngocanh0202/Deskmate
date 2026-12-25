using System.Collections.Concurrent;
using Connector.Core;
using Connector.Platform.Input;
using Connector.Platform.Sessions;
using Connector.Platform.Tabs;
namespace Connector.Tests;

public sealed class TabSharingTests : SessionTestBase
{
    sealed class FakeTabs : IBrowserTabs
    {
        public volatile BrowserTab? Under;
        public bool CanOpen = true;
        public readonly ConcurrentQueue<string> Log = new();
        public void Prepare() { }
        public BrowserTab? At(PointI p, nint front, Func<bool> wanted) => Under;
        public bool Open(string browser, Uri url) { Log.Enqueue($"open {browser} {url.AbsoluteUri}"); return CanOpen; }
        public void Close(BrowserTab tab) => Log.Enqueue("close " + tab.Url);
        public PointI Cursor => default;
        public nint Front => 0;
    }

    static readonly BrowserTab Page = new("msedge", "https://example.com/a?b=1#c", "Example", 0, 0);
    readonly FakeTabs _pcTabs = new(), _laptopTabs = new(), _thirdTabs = new();
    SharedInputTests.FakeHook _hook = null!;
    PcInput _input = null!;
    LaptopInput _laptopInput = null!;
    TabSharing _pcSharing = null!, _laptopSharing = null!;

    async Task Connect(bool third = false)
    {
        PairDirectly();
        if (third) AddThird();
        _laptopInput = new(_laptop, new InputInjector(new FakeSink(), () => LaptopScreen), () => default);
        _input = new(_pc, new FakeLayout(new([new(0, 0, 1920, 1080)])), (e, send) => _hook = new(e, send), third ? _pc2 : null);
        _pcSharing = new(_pc, _pcTabs, _input, third ? _pc2 : null); _laptopSharing = new(_laptop, _laptopTabs);
        _laptop.Start(); _pc.Start();
        if (third) { _third.Start(); _pc2.Start(); }
        await Until(() => BothConnected && _hook.Engine is { LaptopLayout: not null, Enabled: true });
        if (third) await Until(() => AllConnected && _hook.Engine.SecondLayout is not null);
    }
    void Done() { _pcSharing.Dispose(); _laptopSharing.Dispose(); _input.Dispose(); _laptopInput.Dispose(); }

    void Push(int x, int y) => _hook.Invoke(() => _hook.Apply(_hook.Engine.MouseMove(x, y)));
    void Left(bool down) => _hook.Invoke(() =>
    {
        var r = _hook.Engine.Button(MouseButton.Left, down); _hook.Apply(r);
        if (down && !r.Swallow) _hook.LeftDown?.Invoke(5, 5);
    });
    bool Crosses(int x) { Push(x, 540); return _hook.Engine.Owner == Owner.Laptop; }

    [Fact]
    public async Task A_tab_dragged_across_opens_there_and_then_closes_here()
    {
        await Connect();
        _pcTabs.Under = Page;
        Left(true); await Until(() => Crosses(-60)); Left(false);
        await Until(() => _pcTabs.Log.Contains("close " + Page.Url));
        Assert.Equal(["open msedge " + Page.Url], _laptopTabs.Log);
        Done();
    }

    [Fact]
    public async Task A_tab_that_could_not_open_there_stays_here()
    {
        await Connect();
        (_pcTabs.Under, _laptopTabs.CanOpen) = (Page, false);
        Left(true); await Until(() => Crosses(-60));
        await Until(() => !_laptopTabs.Log.IsEmpty); await Task.Delay(300, Ct);
        Assert.Empty(_pcTabs.Log);
        Done();
    }

    [Fact]
    public async Task A_tab_dragged_on_the_laptop_comes_to_the_pc()
    {
        await Connect();
        Push(-1, 540); Assert.Equal(Owner.Laptop, _hook.Engine.Owner);
        _laptopTabs.Under = Page;
        Left(true); await Until(() => !Crosses(_hook.Engine.Park.X + 60)); Left(false);
        await Until(() => _laptopTabs.Log.Contains("close " + Page.Url));
        Assert.Equal(["open msedge " + Page.Url], _pcTabs.Log);
        Done();
    }

    [Fact]
    public async Task An_address_too_long_to_send_stays_and_keeps_the_connection()
    {
        await Connect();
        _pcTabs.Under = Page with { Url = "https://example.com/#" + new string('a', 20_000) };
        Left(true); await Task.Delay(300, Ct);
        Assert.False(Crosses(-500));
        await Task.Delay(300, Ct);
        Assert.True(BothConnected);
        Done();
    }

    [Fact]
    public async Task Only_the_machine_the_tab_went_to_opens_it()
    {
        await Connect(third: true);
        using var third = new TabSharing(_third, _thirdTabs);
        _pcTabs.Under = Page;
        Left(true); await Until(() => Crosses(1920 + 60));
        await Until(() => !_pcTabs.Log.IsEmpty);
        Assert.Single(_thirdTabs.Log); Assert.Empty(_laptopTabs.Log);
        Done();
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Turned_off_nothing_moves(bool onPc)
    {
        await Connect();
        (onPc ? _pcSettings : _laptopSettings).Update(s => s with { ShareTabs = false });
        _pcTabs.Under = Page;
        Left(true); await Task.Delay(300, Ct);
        Assert.Equal(!onPc, Crosses(-500));
        await Task.Delay(300, Ct);
        Assert.Empty(_pcTabs.Log); Assert.Empty(_laptopTabs.Log);
        Done();
    }

    [Theory, InlineData("file:///C:/Windows/win.ini"), InlineData("javascript:alert(1)"), InlineData("--app=https://example.com"), InlineData("ms-settings:"), InlineData("")]
    public async Task Only_web_pages_are_opened(string url)
    {
        await Connect();
        var answer = new TaskCompletionSource<bool>();
        _laptop.Message += m => { if (m is TabOpened o) answer.TrySetResult(o.Ok); };
        _laptop.Send(new TabOpen("msedge", url));
        Assert.False(await answer.Task.WaitAsync(Wait, Ct));
        Assert.Empty(_pcTabs.Log);
        Done();
    }

    [Fact]
    public async Task An_answer_nobody_waits_for_closes_nothing()
    {
        await Connect();
        _pcTabs.Under = Page; Left(true); await Task.Delay(200, Ct);
        _laptop.Send(new TabOpened(true)); await Task.Delay(300, Ct);
        Assert.Empty(_pcTabs.Log);
        Done();
    }
}

public class BrowserTabTextTests
{
    [Theory]
    [InlineData("New issue · GitHub", "New issue · GitHub", true), InlineData("Docs - Memory usage - 120 MB", "Docs", true)]
    [InlineData("Docs", "Mail", false), InlineData("Docs", "", false), InlineData("Docsify", "Docs", false)]
    public void Knows_which_page_belongs_to_a_tab(string tab, string page, bool same) => Assert.Equal(same, BrowserTabs.Belongs(tab, page));

    [Fact]
    public void A_remark_after_the_title_means_a_private_window_in_any_language()
    {
        Assert.True(BrowserTabs.AddsRemark("Example - Brave", "Example - Brave (Privé)"));
        Assert.False(BrowserTabs.AddsRemark("Example - Google Chrome", "Example - Google Chrome"));
        Assert.False(BrowserTabs.AddsRemark("Example - Google Chrome", "Example - Google Chrome - Ánh"));
    }

    [Theory]
    [InlineData("Example - Google Chrome (Incognito)", true), InlineData("Example - Google Chrome (Ẩn danh)", true), InlineData("Example - Google Chrome (Navigation privée)", true), InlineData("Chrome (web browser) - Google Chrome", false), InlineData("Example - [InPrivate] - Microsoft Edge", true)]
    [InlineData("Example — Mozilla Firefox Private Browsing", true), InlineData("Example - Microsoft Edge", false)]
    public void Knows_a_private_window(string title, bool isPrivate) => Assert.Equal(isPrivate, BrowserTabs.IsPrivate(title));
}
