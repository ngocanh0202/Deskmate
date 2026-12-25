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
        using var hook = new InputHook(engine, sent.Add) { AcceptInjected = true };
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
