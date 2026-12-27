using Connector.Core;
namespace Connector.Tests;

public class SwitchEngineTests
{
    const ushort Ctrl = 0x1D, Alt = 0x38, F11 = 0x57, F12 = 0x58, A = 0x1E;
    static readonly ScreenLayout Pc = new([new(0, 0, 1920, 1080)]);
    static readonly ScreenLayout Laptop = new([new(0, 0, 1600, 900)]);

    static SwitchEngine New(Side side = Side.Left) => new(Pc) { LaptopSide = side, SecondSide = side.Opposite(), LaptopLayout = Laptop, Enabled = true };
    static SwitchEngine Crossed() { var e = New(); e.MouseMove(-1, 540); Assert.Equal(Owner.Laptop, e.Owner); return e; }

    [Fact]
    public void Pushing_past_the_left_edge_crosses()
    {
        var e = New();
        var r = e.MouseMove(-1, 540);
        Assert.Equal(Owner.Laptop, e.Owner);
        Assert.True(r.Swallow);
        Assert.Equal(new MouseMoveTo(1599, 450), Assert.Single(r.ToLaptop));
        Assert.Equal(new PointI(1919, 540), e.Park);
        Assert.Equal(e.Park, r.SetPcCursor);
    }

    [Fact]
    public void Touching_the_edge_is_not_enough()
    {
        var e = New();
        Assert.False(e.MouseMove(0, 540).Swallow);
        Assert.Equal(Owner.Pc, e.Owner);
    }

    [Fact]
    public void Moves_on_the_laptop_are_relative_and_clamped()
    {
        var e = Crossed();
        var r = e.MouseMove(e.Park.X - 100, e.Park.Y + 10);
        Assert.True(r.Swallow);
        Assert.Equal(new MouseMoveTo(1499, 460), Assert.Single(r.ToLaptop));
        r = e.MouseMove(e.Park.X - 5000, e.Park.Y - 5000);
        Assert.Equal(new MouseMoveTo(0, 0), Assert.Single(r.ToLaptop));
    }

    [Fact]
    public void A_cursor_that_left_its_place_is_put_back_and_moves_stay_true()
    {
        var e = Crossed();
        for (int i = 1; i <= 3; i++) // something holds it 300 pixels off, so putting it back does not help
        {
            var r = e.MouseMove(e.Park.X + 300 - 10, e.Park.Y, new(e.Park.X + 300, e.Park.Y));
            Assert.Equal(new MouseMoveTo(1599 - 10 * i, 450), Assert.Single(r.ToLaptop));
            Assert.Equal(e.Park, r.SetPcCursor);
        }
        Assert.Null(e.MouseMove(e.Park.X - 1, e.Park.Y, e.Park).SetPcCursor);
    }

    [Fact]
    public void Pushing_past_the_laptops_inner_edge_returns()
    {
        var e = Crossed();
        var r = e.MouseMove(e.Park.X + 5, e.Park.Y);
        Assert.Equal(Owner.Pc, e.Owner);
        Assert.True(r.Swallow);
        Assert.Equal(new PointI(0, 540), r.SetPcCursor);
        Assert.Contains(new ReleaseAll(), r.ToLaptop);
    }

    [Fact]
    public void Right_side_mirrors()
    {
        var e = New(Side.Right);
        var r = e.MouseMove(1920, 540);
        Assert.Equal(new MouseMoveTo(0, 450), Assert.Single(r.ToLaptop));
        r = e.MouseMove(e.Park.X - 5, e.Park.Y);
        Assert.Equal(Owner.Pc, e.Owner);
        Assert.Equal(new PointI(1919, 540), r.SetPcCursor);
    }

    static readonly ScreenLayout Second = new([new(0, 0, 1280, 720)]);

    [Theory, InlineData(Side.Left), InlineData(Side.Right)]
    public void A_second_machine_sits_on_the_opposite_side(Side firstSide)
    {
        var e = New(firstSide); e.SecondLayout = Second;
        bool secondRight = firstSide == Side.Left;
        int beyondFirst = secondRight ? -1 : 1920, beyondSecond = secondRight ? 1920 : -1, back = secondRight ? -5 : 5;

        var r = e.MouseMove(beyondSecond, 540);
        Assert.True(r.ToSecond); Assert.True(e.OnSecond);
        Assert.Equal(new MouseMoveTo(secondRight ? 0 : 1279, 360), Assert.Single(r.ToLaptop));
        Assert.True(e.Key(A, false, true).ToSecond);
        Assert.True(e.Button(MouseButton.Right, true).ToSecond); Assert.True(e.Button(MouseButton.Right, false).ToSecond);
        Assert.True(e.Wheel(120, false).ToSecond);
        r = e.MouseMove(e.Park.X + back, e.Park.Y);
        Assert.Equal(Owner.Pc, e.Owner);
        Assert.True(r.ToSecond); Assert.Contains(new ReleaseAll(), r.ToLaptop);
        Assert.Equal(new PointI(secondRight ? 1919 : 0, 540), r.SetPcCursor);
        Assert.False(e.Key(A, false, false).ToSecond && e.OnSecond);

        r = e.MouseMove(beyondFirst, 540);
        Assert.False(r.ToSecond); Assert.False(e.OnSecond);
        Assert.Equal(new MouseMoveTo(secondRight ? 1599 : 0, 450), Assert.Single(r.ToLaptop));
        Assert.False(e.ForceReturn().ToSecond);
    }

    [Fact]
    public void The_second_machine_works_without_the_first()
    {
        var e = New(); e.LaptopLayout = null; e.Enabled = false; e.SecondLayout = Second;
        e.MouseMove(-1, 540); Assert.Equal(Owner.Pc, e.Owner);
        e.MouseMove(1920, 540); Assert.Equal(Owner.Laptop, e.Owner);
    }

    [Fact]
    public void Dragging_does_not_cross_either_way()
    {
        var e = New();
        e.Button(MouseButton.Left, true);
        e.MouseMove(-1, 540);
        Assert.Equal(Owner.Pc, e.Owner);
        e.Button(MouseButton.Left, false);
        e.MouseMove(-1, 540);
        e.Button(MouseButton.Left, true);
        var r = e.MouseMove(e.Park.X + 5, e.Park.Y);
        Assert.Equal(Owner.Laptop, e.Owner);
        Assert.Equal(new MouseMoveTo(1599, 450), Assert.Single(r.ToLaptop));
    }

    [Fact]
    public void Disabled_or_disconnected_never_crosses()
    {
        var e = New(); e.Enabled = false; e.MouseMove(-1, 540);
        Assert.Equal(Owner.Pc, e.Owner);
        e = New(); e.LaptopLayout = null; e.MouseMove(-1, 540);
        Assert.Equal(Owner.Pc, e.Owner);
    }

    [Fact]
    public void Key_held_while_crossing_is_released_on_the_pc_only()
    {
        var e = New();
        Assert.False(e.Key(Ctrl, true, true).Swallow);
        var r = e.MouseMove(-1, 540);
        Assert.Contains(new KeyMsg(Ctrl, true, false), r.InjectOnPc);
        r = e.Key(Ctrl, true, false);
        Assert.True(r.Swallow);
        Assert.Empty(r.ToLaptop);
    }

    [Fact]
    public void Auto_repeat_of_a_key_held_while_crossing_stays_off_the_laptop()
    {
        var e = New();
        e.Key(A, false, true);
        e.MouseMove(-1, 540);
        var r = e.Key(A, false, true);
        Assert.True(r.Swallow);
        Assert.Empty(r.ToLaptop);
    }

    [Fact]
    public void Key_held_on_return_is_released_on_the_laptop_only()
    {
        var e = Crossed();
        Assert.Equal(new KeyMsg(A, false, true), Assert.Single(e.Key(A, false, true).ToLaptop));
        Assert.Contains(new ReleaseAll(), e.ForceReturn().ToLaptop);
        var r = e.Key(A, false, false);
        Assert.True(r.Swallow);
        Assert.Empty(r.ToLaptop);
        Assert.False(e.Key(A, false, true).Swallow);
    }

    [Fact]
    public void Buttons_wheel_and_keys_go_to_the_owner()
    {
        var e = Crossed();
        Assert.Equal(new MouseButtonMsg(MouseButton.Right, true), Assert.Single(e.Button(MouseButton.Right, true).ToLaptop));
        Assert.Equal(new MouseWheel(-120, false), Assert.Single(e.Wheel(-120, false).ToLaptop));
        e = New();
        Assert.False(e.Button(MouseButton.Right, true).Swallow);
        Assert.False(e.Wheel(-120, false).Swallow);
    }

    [Fact]
    public void Ctrl_alt_f12_returns()
    {
        var e = Crossed();
        e.Key(Ctrl, false, true); e.Key(Alt, false, true);
        var r = e.Key(F12, false, true);
        Assert.Equal(Owner.Pc, e.Owner);
        Assert.True(r.Swallow);
        Assert.DoesNotContain(r.ToLaptop, m => m is KeyMsg);
        Assert.True(e.Key(F12, false, false).Swallow);
    }

    [Fact]
    public void F12_without_modifiers_or_on_the_pc_is_an_ordinary_key()
    {
        var e = Crossed();
        Assert.Equal(new KeyMsg(F12, false, true), Assert.Single(e.Key(F12, false, true).ToLaptop));
        e = New();
        e.Key(Ctrl, false, true); e.Key(Alt, false, true);
        Assert.False(e.Key(F12, false, true).Swallow);
    }

    [Fact]
    public void Ctrl_alt_f11_toggles_the_lock_once_per_press()
    {
        var e = New();
        int changes = 0; e.Changed += () => changes++;
        e.Key(Ctrl, false, true); e.Key(Alt, true, true);
        Assert.True(e.Key(F11, false, true).Swallow);
        e.Key(F11, false, true); // auto-repeat
        Assert.True(e.Locked);
        Assert.Equal(1, changes);
        e.Key(F11, false, false);
        e.MouseMove(-1, 540);
        Assert.Equal(Owner.Pc, e.Owner);
        e.Key(F11, false, true);
        Assert.False(e.Locked);
    }

    [Fact]
    public void Locked_on_the_laptop_stays_there()
    {
        var e = Crossed();
        e.Key(Ctrl, false, true); e.Key(Alt, false, true); e.Key(F11, false, true);
        e.MouseMove(e.Park.X + 5, e.Park.Y);
        Assert.Equal(Owner.Laptop, e.Owner);
    }

    [Fact] public void Force_return_on_the_pc_does_nothing() => Assert.Equal(EngineResult.Pass, New().ForceReturn());

    [Fact]
    public void Force_return_puts_the_cursor_back_at_the_edge()
    {
        var r = Crossed().ForceReturn();
        Assert.Equal(new PointI(0, 540), r.SetPcCursor);
    }

    // ---- Dragging a browser tab
    const ushort Esc = 0x01;
    static SwitchEngine Dragging() { var e = New(); e.Button(MouseButton.Left, true); e.TabHeld(); return e; }

    [Fact]
    public void A_dragged_tab_crosses_after_a_firm_push_and_is_let_go_here()
    {
        var e = Dragging();
        Assert.False(e.MouseMove(-120, 540).Swallow); // dragging a tab to the edge has a meaning in Windows too
        var r = e.MouseMove(-120, 540);
        Assert.Equal(Owner.Laptop, e.Owner);
        Assert.True(r.Carried);
        Assert.Equal([new KeyMsg(Esc, false, true), new KeyMsg(Esc, false, false), new MouseButtonMsg(MouseButton.Left, false)], r.InjectOnPc);
        Assert.Equal(new MouseMoveTo(1599, 450), Assert.Single(r.ToLaptop));
        Assert.Equal(EngineResult.Drop, e.Button(MouseButton.Left, false)); // already let go on the PC, never pressed on the laptop
        Assert.True(e.NothingHeld);
    }

    [Fact]
    public void Moving_back_from_the_edge_starts_the_push_again()
    {
        var e = Dragging();
        e.MouseMove(-150, 540); e.MouseMove(20, 540);
        Assert.Equal(EngineResult.Pass, e.MouseMove(-150, 540));
    }

    [Fact]
    public void A_dragged_tab_comes_back_from_the_laptop()
    {
        var e = Crossed();
        e.MouseMove(e.Park.X - 50, e.Park.Y);
        e.Button(MouseButton.Left, true); e.TabHeld();
        e.MouseMove(e.Park.X + 150, e.Park.Y);
        Assert.Equal(Owner.Laptop, e.Owner);
        var r = e.MouseMove(e.Park.X + 150, e.Park.Y);
        Assert.Equal(Owner.Pc, e.Owner);
        Assert.True(r.Carried);
        Assert.Equal([new TabCarry(), new KeyMsg(Esc, false, true), new KeyMsg(Esc, false, false), new ReleaseAll()], r.ToLaptop);
        Assert.Equal(EngineResult.Drop, e.Button(MouseButton.Left, false));
    }

    [Fact]
    public void A_tab_is_carried_to_the_second_machine_too()
    {
        var e = New(); e.SecondLayout = Second;
        e.Button(MouseButton.Left, true); e.TabHeld();
        var r = e.MouseMove(1919 + 300, 540);
        Assert.True(r.Carried); Assert.True(r.ToSecond);
    }

    [Fact]
    public void A_release_that_windows_never_reported_costs_neither_a_click_nor_the_way_back()
    {
        var e = Dragging();
        Assert.True(e.MouseMove(-300, 540).Carried); // the browser may keep the release to itself
        e.MouseMove(e.Park.X + 50, e.Park.Y);
        Assert.Equal(Owner.Pc, e.Owner);
        Assert.Equal(EngineResult.Pass, e.Button(MouseButton.Left, true));
        Assert.Equal(EngineResult.Pass, e.Button(MouseButton.Left, false));
        Assert.True(e.NothingHeld);
    }

    [Fact]
    public void Only_a_plain_drag_of_a_tab_crosses()
    {
        var e = New();
        e.TabHeld(); // too late: the button is already up
        e.Button(MouseButton.Left, true);
        Assert.Equal(EngineResult.Pass, e.MouseMove(-500, 540));
        e.TabHeld(); e.Button(MouseButton.Left, false); e.Button(MouseButton.Left, true);
        Assert.Equal(EngineResult.Pass, e.MouseMove(-500, 540)); // another press, not of a tab

        e = Dragging(); e.Button(MouseButton.Right, true);
        Assert.Equal(EngineResult.Pass, e.MouseMove(-500, 540));
        e = Dragging(); e.Key(Ctrl, false, true); // Ctrl+Esc would open the Start menu
        Assert.Equal(EngineResult.Pass, e.MouseMove(-500, 540));
        e = Dragging(); e.ToggleLock();
        Assert.Equal(EngineResult.Pass, e.MouseMove(-500, 540));
        e = Dragging(); e.Enabled = false;
        Assert.Equal(EngineResult.Pass, e.MouseMove(-500, 540));
    }

    // ---- Above and below
    long _now = 1000;
    SwitchEngine At(Side side) { var e = New(side); e.Clock = () => _now; return e; }
    /// <summary>Moves by the same distance every 10 ms, the way Windows tells it: from the pixel at the edge.</summary>
    EngineResult Push(SwitchEngine e, int dx, int dy, int ms, PointI? from = null)
    {
        EngineResult r = EngineResult.Pass;
        for (int t = 0; t < ms; t += 10)
        {
            var owner = e.Owner; var start = from ?? e.Park;
            _now += 10;
            r = e.MouseMove(start.X + dx, start.Y + dy, start);
            if (e.Owner != owner) break;
        }
        return r;
    }

    [Theory, InlineData(Side.Top, 0, -3, 899, 0), InlineData(Side.Bottom, 1079, 3, 0, 1079)]
    public void Above_and_below_take_a_short_push_both_ways(Side side, int edge, int dy, int entryY, int backY)
    {
        var e = At(side); PointI at = new(480, edge);
        Push(e, 0, dy, 200, at);
        Assert.Equal(Owner.Pc, e.Owner);
        var r = Push(e, 0, dy, 200, at);
        Assert.Equal(Owner.Laptop, e.Owner);
        Assert.Equal(new MouseMoveTo(400, entryY), Assert.Single(r.ToLaptop));
        Push(e, 0, -dy, 200);
        Assert.Equal(Owner.Laptop, e.Owner);
        r = Push(e, 0, -dy, 200);
        Assert.Equal(Owner.Pc, e.Owner);
        Assert.Equal(new PointI(480, backY), r.SetPcCursor);
    }

    [Fact]
    public void A_flick_to_the_top_stays_here_however_hard()
    {
        var e = At(Side.Top);
        for (int i = 0; i < 5; i++) { Push(e, 0, -400, 100, new(480, 0)); _now += 400; }
        Assert.Equal(Owner.Pc, e.Owner);
    }

    [Fact]
    public void Leaving_the_edge_starts_the_push_again()
    {
        var e = At(Side.Top);
        Push(e, 0, -3, 200, new(480, 0));
        _now += 10; e.MouseMove(480, 20, new(480, 0));
        Push(e, 0, -3, 200, new(480, 0));
        Assert.Equal(Owner.Pc, e.Owner);
    }

    [Fact]
    public void Sliding_along_the_top_stays_here()
    {
        var e = At(Side.Top);
        for (int i = 0; i < 100; i++) { Push(e, 6, -2, 20, new(480, 0)); Push(e, 0, -1, 10, new(480, 0)); }
        Assert.Equal(Owner.Pc, e.Owner);
    }

    [Fact]
    public void A_shaky_push_still_crosses()
    {
        var e = At(Side.Top);
        for (int i = 0; i < 20 && e.Owner == Owner.Pc; i++) { Push(e, 1, -3, 30, new(480, 0)); _now += 2; e.MouseMove(480, 1, new(480, 0)); }
        Assert.Equal(Owner.Laptop, e.Owner);
    }

    [Fact]
    public void A_push_does_not_count_while_a_button_is_down()
    {
        var e = At(Side.Top);
        e.Button(MouseButton.Left, true);
        Push(e, 0, -3, 1000, new(480, 0));
        e.Button(MouseButton.Left, false);
        Push(e, 0, -3, 50, new(480, 0));
        Assert.Equal(Owner.Pc, e.Owner);
    }

    [Fact]
    public void The_sides_do_not_wait_when_another_machine_is_above()
    {
        var e = At(Side.Top); e.SecondLayout = Second; e.SecondSide = Side.Left;
        var r = Push(e, -5, -5, 10, new(0, 0)); // both edges at once
        Assert.True(r.ToSecond); Assert.Equal(Owner.Laptop, e.Owner);
    }

    [Fact]
    public void Two_machines_above_and_below()
    {
        var e = At(Side.Top); e.SecondLayout = Second; e.SecondSide = Side.Bottom;
        Assert.True(Push(e, 0, 3, 400, new(960, 1079)).ToSecond);
        Assert.Equal(Owner.Laptop, e.Owner);
        Push(e, 0, -3, 400);
        Assert.Equal(Owner.Pc, e.Owner);
        Assert.False(Push(e, 0, -3, 400, new(960, 0)).ToSecond);
        Assert.Equal(Owner.Laptop, e.Owner);
    }

    [Fact]
    public void A_tab_is_dragged_up_after_a_firm_and_lasting_push()
    {
        var e = At(Side.Top);
        e.Button(MouseButton.Left, true); e.TabHeld();
        Push(e, 0, -100, 100, new(480, 0));
        Assert.Equal(Owner.Pc, e.Owner);
        Assert.True(Push(e, 0, -100, 300, new(480, 0)).Carried);
    }
}

public class SwitchEngineForgetTests
{
    [Fact]
    public void Missed_key_ups_do_not_leave_the_shortcut_half_pressed()
    {
        var e = new SwitchEngine(new([new(0, 0, 1920, 1080)]));
        e.Key(0x1D, false, true); e.Key(0x38, false, true); // Ctrl+Alt+Del: the ups never arrive
        e.ForgetHeld();
        Assert.False(e.Key(0x57, false, true).Swallow);
        Assert.False(e.Locked);
    }
}
