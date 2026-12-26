using Connector.Core;
using Connector.Core.Screen;
using Connector.Platform.Screen;
using Connector.Platform.Sessions;
namespace Connector.Tests;

public sealed class SecondScreenTests : SessionTestBase
{
    /// <summary>Stands in for the driver.</summary>
    sealed class FakeMonitor : IExtraMonitor
    {
        public volatile bool IsInstalled = true, CanAttach = true;
        public volatile object? Attached; public int Attachments; public volatile DrawnSource? Source; (int W, int H) _size;
        public bool Installed => IsInstalled;
        public bool Attach(Side side, int width, int height) { if (!CanAttach) return false; _size = (width, height); Attached = (side, width, height); Interlocked.Increment(ref Attachments); return true; }
        public void Detach() => Attached = null;
        public IPictureSource Open(int width, int height) => Source = new(_size.W, _size.H);
    }
    readonly FakeMonitor _monitor = new();
    volatile SeenPictures? _seen;

    SecondScreen Screen() => new(_pc, _monitor) { Grace = TimeSpan.FromMilliseconds(300), Hardware = false };
    ScreenReceiver Receiver() => new(_laptop, (w, h) => _seen = new(w, h)) { Grace = TimeSpan.FromMilliseconds(500) };
    async Task Connected()
    {
        PairDirectly(); _laptop.Start(); _pc.Start();
        await Until(() => BothConnected && _pc.LaptopLayout is not null);
    }
    void Want(bool on) => _pcSettings.Update(s => s with { SecondScreen = on });

    [Fact]
    public async Task Shows_the_extra_monitor_while_wanted()
    {
        using var screen = Screen(); using var laptop = Receiver();
        await Connected();
        await Task.Delay(200, Ct);
        Assert.Equal((SecondScreenState.Off, null, null), (screen.State, _monitor.Attached, laptop.Viewer));
        Want(true);
        await Until(() => screen.State == SecondScreenState.Showing && _seen!.Shows(0x204060));
        Assert.Equal((Side.Left, 1600, 900), _monitor.Attached); // the laptop's own size, on its side
        Assert.True(screen.IsAttached);
        _monitor.Source!.Draw(0xA0B0C0); await Until(() => _seen!.Shows(0xA0B0C0));
        Want(false);
        await Until(() => screen.State == SecondScreenState.Off && _monitor.Attached is null && laptop.Viewer is null && !screen.IsAttached);
    }

    [Fact]
    public void The_next_machine_does_not_become_a_monitor_by_itself()
    {
        PairDirectly(); Want(true);
        _pc.ForgetPeer();
        Assert.False(_pcSettings.Current.SecondScreen);
    }

    [Fact]
    public async Task Leaving_on_the_laptop_turns_it_off_for_good()
    {
        using var screen = Screen(); using var laptop = Receiver();
        await Connected(); Want(true);
        await Until(() => screen.State == SecondScreenState.Showing);
        laptop.Leave();
        await Until(() => laptop.Viewer is null && _monitor.Attached is null && !_pcSettings.Current.SecondScreen);
        await Task.Delay(500, Ct);
        Assert.Null(laptop.Viewer);
    }

    [Fact]
    public async Task Without_a_connection_no_window_stays_out_of_sight_and_it_comes_back()
    {
        using var screen = Screen(); using var laptop = Receiver();
        await Connected(); Want(true);
        await Until(() => screen.State == SecondScreenState.Showing);
        _pc.Pause();
        await Until(() => _monitor.Attached is null && laptop.Viewer is null && screen.State == SecondScreenState.NotConnected);
        _pc.Start();
        await Until(() => screen.State == SecondScreenState.Showing);
    }

    [Fact]
    public async Task A_short_interruption_leaves_the_windows_where_they_are()
    {
        using var screen = new SecondScreen(_pc, _monitor) { Grace = TimeSpan.FromSeconds(20), Hardware = false }; using var laptop = Receiver();
        await Connected(); Want(true);
        await Until(() => screen.State == SecondScreenState.Showing);
        _pc.Start(); // connects anew
        await Until(() => _monitor.Source is { } s && screen.State != SecondScreenState.Showing);
        await Until(() => screen.State == SecondScreenState.Showing);
        Assert.Equal(1, _monitor.Attachments);
    }

    [Fact]
    public async Task A_picture_that_breaks_starts_again()
    {
        using var screen = Screen(); using var laptop = Receiver();
        await Connected(); Want(true);
        await Until(() => screen.State == SecondScreenState.Showing);
        var first = _monitor.Source!; first.Broken = true;
        await Until(() => _monitor.Source != first && screen.State == SecondScreenState.Showing);
    }

    [Fact]
    public async Task The_laptop_may_say_no_and_change_its_mind()
    {
        _laptopSettings.Update(s => s with { AllowControl = false });
        using var screen = Screen(); using var laptop = Receiver();
        await Connected(); Want(true);
        await Until(() => screen.State == SecondScreenState.Refused);
        Assert.Null(_monitor.Attached);
        _laptopSettings.Update(s => s with { AllowControl = true });
        await Until(() => screen.State == SecondScreenState.Showing);
        _laptopSettings.Update(s => s with { AllowControl = false });
        await Until(() => screen.State == SecondScreenState.Refused && _monitor.Attached is null && laptop.Viewer is null);
    }

    [Fact]
    public async Task Says_what_is_missing()
    {
        _monitor.IsInstalled = false;
        using var screen = Screen(); using var laptop = Receiver();
        await Connected(); Want(true);
        await Until(() => screen.State == SecondScreenState.NotInstalled);
        (_monitor.CanAttach, _monitor.IsInstalled) = (false, true); screen.Look();
        await Until(() => screen.State == SecondScreenState.Failed);
        _monitor.CanAttach = true;
        await Until(() => screen.State == SecondScreenState.Showing);
    }

    [Fact]
    public async Task The_watchdog_is_there_first_and_closing_the_app_takes_the_monitor_away()
    {
        bool early = false;
        using var laptop = Receiver();
        var screen = Screen(); screen.Attaching += () => early = _monitor.Attached is null;
        await Connected(); Want(true);
        await Until(() => screen.State == SecondScreenState.Showing);
        screen.Dispose();
        Assert.True(early); Assert.Null(_monitor.Attached);
        Assert.True(_pcSettings.Current.SecondScreen); // it was not the user who ended it
        await Until(() => laptop.Viewer is null);
    }
}
