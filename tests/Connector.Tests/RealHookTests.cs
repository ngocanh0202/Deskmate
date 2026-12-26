using Connector.Core;
using Connector.Platform.Input;
using static Connector.Platform.Native;
namespace Connector.Tests;

/// <summary>Takes over this machine's mouse and keyboard for half a second, so run it only when nobody is typing: Connector.Tests.exe -explicit only</summary>
public class RealHookTests
{
    [Fact(Explicit = true)]
    public unsafe void Real_mouse_events_cross_and_come_back()
    {
        SetThreadDpi(-4); // per-monitor v2, like the app
        GetCursorPos(out var before);
        var sent = new List<InputMessage>();
        var engine = new SwitchEngine(new MonitorReader().Current) { LaptopLayout = new([new(0, 0, 1600, 900)]), Enabled = true };
        using var hook = new InputHook(engine, (m, _) => sent.Add(m)) { AcceptInjected = true };
        try
        {
            SetCursorPos(engine.PcLayout.Bounds.Left + 3, 300);
            Move(-40, 0); Thread.Sleep(50);
            Assert.Equal(Owner.Laptop, engine.Owner);
            GetCursorPos(out var parked);
            Assert.Equal((engine.Park.X, engine.Park.Y), (parked.X, parked.Y));
            int n = sent.Count;
            for (int i = 0; i < 10; i++) Move(-10, 0);
            Thread.Sleep(50);
            Assert.Equal(10, sent.Skip(n).Count(m => m is MouseMoveTo));
            GetCursorPos(out parked);
            Assert.Equal((engine.Park.X, engine.Park.Y), (parked.X, parked.Y));
            var wheel = new INPUT { Type = INPUT_MOUSE, Mouse = new() { Data = -120, Flags = MOUSEEVENTF_WHEEL } };
            SendInput(1, &wheel, sizeof(INPUT));
            Thread.Sleep(50);
            Assert.Contains(new MouseWheel(-120, false), sent);
            var key = new INPUT { Type = INPUT_KEYBOARD, Keyboard = new() { Vk = 0x87, Scan = 0x76 } }; // F24
            SendInput(1, &key, sizeof(INPUT));
            Thread.Sleep(50);
            Assert.Contains(new KeyMsg(0x76, false, true), sent);
            for (int i = 0; i < 80 && engine.Owner == Owner.Laptop; i++) { Move(60, 0); Thread.Sleep(5); }
            Assert.Equal(Owner.Pc, engine.Owner);
        }
        finally { hook.Invoke(() => hook.Apply(engine.ForceReturn())); SetCursorPos(before.X, before.Y); }
    }

    static unsafe void Move(int dx, int dy)
    {
        var i = new INPUT { Type = INPUT_MOUSE, Mouse = new() { Dx = dx, Dy = dy, Flags = MOUSEEVENTF_MOVE } };
        SendInput(1, &i, sizeof(INPUT));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetThreadDpiAwarenessContext")] static extern nint SetThreadDpi(nint context);
}

/// <summary>These touch real Windows input but never hold anything back or move the cursor.</summary>
public class HarmlessHookTests
{
    [Fact]
    public void Hooks_are_renewed_even_while_the_laptop_has_input()
    {
        var engine = new SwitchEngine(new([new(0, 0, 1920, 1080)])) { LaptopLayout = new([new(0, 0, 1600, 900)]), Enabled = true };
        using var hook = new InputHook(engine, (_, _) => { });
        hook.Invoke(() => // real input waits these few milliseconds, so it never meets the crossed engine
        {
            engine.MouseMove(-1, 500);
            var before = hook.Handles;
            hook.Reinstall();
            var after = hook.Handles;
            engine.ForceReturn(); engine.Enabled = false;
            Assert.NotEqual(before.Mouse, after.Mouse); Assert.NotEqual(before.Keyboard, after.Keyboard);
            Assert.NotEqual(0, after.Mouse); Assert.NotEqual(0, after.Keyboard);
        });
    }

    [Fact]
    public void Scrolling_made_by_mouse_software_goes_to_the_machine_in_use()
    {
        var sent = new List<InputMessage>();
        var engine = new SwitchEngine(new([new(0, 0, 1920, 1080)])) { LaptopLayout = new([new(0, 0, 1600, 900)]), Enabled = true };
        using var hook = new InputHook(engine, (m, _) => sent.Add(m));
        hook.Invoke(() =>
        {
            const uint injected = 1, wheel = 0x20A, move = 0x200;
            var down = new MSLLHOOKSTRUCT { MouseData = unchecked((uint)(-120 << 16)), Flags = injected };
            Assert.False(hook.Mouse(wheel, down)); // this machine is in use: Windows scrolls here
            engine.MouseMove(-1, 500);
            Assert.True(hook.Mouse(wheel, down));
            Assert.False(hook.Mouse(move, new() { Flags = injected })); // anything else made by programs stays here
            engine.ForceReturn(); engine.Enabled = false;
        });
        Assert.Equal([new MouseWheel(-120, false)], sent);
    }

    [Fact]
    public void Keys_go_to_a_remote_window_while_it_is_used()
    {
        var sent = new List<InputMessage>();
        var engine = new SwitchEngine(new([new(0, 0, 1920, 1080)]));
        using var hook = new InputHook(engine, (_, _) => { });
        hook.Invoke(() =>
        {
            KBDLLHOOKSTRUCT tab = new() { Vk = 9, Scan = 15 }, altGr = new() { Vk = 0xA2, Scan = 0x21D };
            Assert.False(hook.Keyboard(tab)); Assert.False(hook.Keyboard(tab with { Flags = 0x80 }));
            var keys = hook.Remote = new RemoteKeys(sent.Add); keys.Active = true;
            Assert.True(hook.Keyboard(tab)); Assert.True(hook.Keyboard(tab with { Flags = 0x80 }));
            KBDLLHOOKSTRUCT shift = new() { Vk = 0xA0, Scan = 0x2A }; engine.Key(0x2A, false, true); // held since before
            Assert.False(hook.Keyboard(shift)); Assert.False(hook.Keyboard(shift with { Flags = 0x80 }));
            engine.Key(0x38, true, true); Assert.False(hook.Keyboard(altGr with { Flags = 0x80 })); engine.Key(0x38, true, false);
            Assert.True(hook.Keyboard(altGr)); // the other machine makes its own
            keys.Active = false;
            Assert.False(hook.Keyboard(altGr)); Assert.False(hook.Keyboard(tab)); Assert.False(hook.Keyboard(tab with { Flags = 0x80 }));
        });
        Assert.Equal([new KeyMsg(15, false, true), new KeyMsg(15, false, false), new ReleaseAll()], sent);
    }

    [Fact(Explicit = true)] // needs a normal, unlocked desktop
    public void A_nudge_resets_the_idle_time()
    {
        var info = new LastInput { Size = 8 };
        GetLastInputInfo(ref info);
        uint before = info.Time;
        Thread.Sleep(100);
        new InputInjector(() => new([new(0, 0, 1920, 1080)])).Nudge();
        Thread.Sleep(50);
        GetLastInputInfo(ref info);
        Assert.InRange(info.Time - before, 90u, uint.MaxValue / 2);
    }

    struct LastInput { public uint Size, Time; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
}
