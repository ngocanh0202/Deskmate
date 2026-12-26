using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Connector.Core;
using static Connector.Platform.Native;

namespace Connector.Platform.Input;

public interface IInputHook : IDisposable
{
    /// <summary>Runs an action on the thread that owns the engine, and waits for it.</summary>
    void Invoke(Action a);
    /// <summary>Carries out an engine result. Call it only inside <see cref="Invoke"/>.</summary>
    void Apply(EngineResult r);
    /// <summary>The left button went down on this machine, here. Called on the hook thread: return quickly.</summary>
    Action<int, int>? LeftDown { get; set; }
    /// <summary>A drag of a tab left this machine, for the second machine when true. Called on the hook thread.</summary>
    Action<bool>? TabCarried { get; set; }
    /// <summary>Gets each key before the engine does. Use it and set it only inside <see cref="Invoke"/>.</summary>
    RemoteKeys? Remote { get; set; }
}

/// <summary>
/// Sees every mouse and keyboard event on this machine before other programs do, and asks the engine what to do.
/// Windows waits for the callback, so it only runs the engine, moves the cursor and queues messages.
/// </summary>
public sealed unsafe class InputHook : IInputHook
{
    const uint LLMHF_INJECTED = 1, LLKHF_EXTENDED = 1, LLKHF_INJECTED = 0x10, LLKHF_UP = 0x80;
    /// <summary>Marks input made by this class, which must never come back to the engine.</summary>
    internal const nint Own = 0x6B53_4D44;
    const uint ReinstallMs = 10_000, NudgeMs = 20_000;
    static InputHook? _current;

    readonly SwitchEngine _engine;
    readonly Action<InputMessage, bool> _toLaptop;
    readonly InputInjector _local;
    readonly ConcurrentQueue<Action> _work = new();
    readonly Thread _thread;
    uint _threadId;
    nint _mouse, _keyboard;
    long _nudged;

    /// <summary>For the manual hook test only: treat input made by programs like real input.</summary>
    internal bool AcceptInjected { get; init; }

    /// <summary>Given a volume key (VK 0xAD mute, 0xAE down, 0xAF up). True means it was used and Windows must not see it.</summary>
    public Func<ushort, bool>? VolumeKey { get; set; }

    public Action<int, int>? LeftDown { get; set; }
    public Action<bool>? TabCarried { get; set; }
    public RemoteKeys? Remote { get; set; }

    /// <param name="toLaptop">Sends a message, to the second machine when true.</param>
    /// <exception cref="Win32Exception">Windows refused the hooks.</exception>
    public InputHook(SwitchEngine engine, Action<InputMessage, bool> toLaptop)
    {
        if (Interlocked.CompareExchange(ref _current, this, null) is not null) throw new InvalidOperationException("Only one input hook can run.");
        (_engine, _toLaptop) = (engine, toLaptop);
        _local = new(new WindowsInputSink(Own), () => engine.PcLayout);
        using var ready = new ManualResetEventSlim();
        Exception? error = null;
        _thread = new(() => Loop(ready, ref error)) { IsBackground = true, Name = "Input hook", Priority = ThreadPriority.Highest };
        _thread.Start();
        ready.Wait();
        if (error is not null) { _current = null; throw error; }
    }

    void Loop(ManualResetEventSlim ready, ref Exception? error)
    {
        _threadId = GetCurrentThreadId();
        PeekMessage(out _, 0, 0, 0, 0); // creates the message queue before anyone posts to it
        if (!Install()) { error = new Win32Exception(); Uninstall(); }
        ready.Set();
        if (error is not null) return;
        SetTimer(0, 0, ReinstallMs, 0);
        while (GetMessage(out var m, 0, 0, 0) > 0)
        {
            if (m.Message == WM_TIMER) Reinstall();
            while (_work.TryDequeue(out var a)) a();
        }
        Uninstall();
    }

    bool Install()
    {
        nint module = GetModuleHandle(null);
        _mouse = SetWindowsHookEx(WH_MOUSE_LL, &OnMouse, module, 0);
        _keyboard = SetWindowsHookEx(WH_KEYBOARD_LL, &OnKeyboard, module, 0);
        return _mouse != 0 && _keyboard != 0;
    }

    void Uninstall()
    {
        if (_mouse != 0) UnhookWindowsHookEx(_mouse);
        if (_keyboard != 0) UnhookWindowsHookEx(_keyboard);
        _mouse = _keyboard = 0;
    }

    /// <summary>Windows drops a hook that was ever too slow, without saying so. Installing it again costs nothing.</summary>
    internal void Reinstall()
    {
        // The new ones go in before the old ones leave, so no input slips past while the laptop has it.
        var (mouse, keyboard) = (_mouse, _keyboard);
        if (!Install())
        {
            Uninstall();
            (_mouse, _keyboard) = (mouse, keyboard);
            return;
        }
        UnhookWindowsHookEx(mouse);
        UnhookWindowsHookEx(keyboard);
    }

    internal (nint Mouse, nint Keyboard) Handles => (_mouse, _keyboard);

    public void Invoke(Action a)
    {
        if (GetCurrentThreadId() == _threadId) { a(); return; }
        using var done = new ManualResetEventSlim();
        Exception? error = null;
        Post(() => { try { a(); } catch (Exception e) { error = e; } finally { done.Set(); } });
        while (!done.Wait(100)) if (!_thread.IsAlive) return;
        if (error is not null) throw error;
    }

    void Post(Action a) { _work.Enqueue(a); PostThreadMessage(_threadId, WM_APP, 0, 0); }

    public void Apply(EngineResult r)
    {
        // At once: the next event's position is relative to wherever the cursor is now.
        if (r.SetPcCursor is { } p) SetCursorPos(p.X, p.Y);
        foreach (var m in r.ToLaptop) _toLaptop(m, r.ToSecond);
        // After the callback returns: injecting calls the hooks again.
        if (r.InjectOnPc.Count > 0) Post(() => { foreach (var m in r.InjectOnPc) _local.Apply(m); });
        if (r.Carried && _engine.Owner == Owner.Laptop) TabCarried?.Invoke(r.ToSecond);
    }

    /// <summary>Input that is kept from Windows does not count as activity, and this PC would lock or sleep while its user works on the laptop.</summary>
    bool Swallowed(bool swallow)
    {
        if (swallow && (_engine.Owner == Owner.Laptop || Remote?.Active == true) && Environment.TickCount64 - _nudged > NudgeMs)
        {
            _nudged = Environment.TickCount64;
            Post(_local.Nudge);
        }
        return swallow;
    }

    [UnmanagedCallersOnly]
    static nint OnMouse(int code, nuint message, nint data)
    {
        if (code == 0 && _current is { } h && h.Mouse((uint)message, in *(MSLLHOOKSTRUCT*)data)) return 1;
        return CallNextHookEx(0, code, message, data);
    }

    [UnmanagedCallersOnly]
    static nint OnKeyboard(int code, nuint message, nint data)
    {
        if (code == 0 && _current is { } h && h.Keyboard(in *(KBDLLHOOKSTRUCT*)data)) return 1;
        return CallNextHookEx(0, code, message, data);
    }

    internal bool Mouse(uint message, in MSLLHOOKSTRUCT e)
    {
        // Mouse software often takes over the wheel and makes its own scrolling, which must follow the mouse too.
        bool scrolling = message is 0x20A or 0x20E;
        if (e.Extra == unchecked((nuint)Own)) return false;
        if ((e.Flags & LLMHF_INJECTED) != 0 && !AcceptInjected && !scrolling) return false;
        short high = (short)(e.MouseData >> 16);
        var x = high == 1 ? MouseButton.X1 : MouseButton.X2;
        var r = message switch
        {
            // Windows has not moved the cursor yet, so this is where the move started.
            0x200 => _engine.MouseMove(e.Point.X, e.Point.Y, GetCursorPos(out var c) ? new(c.X, c.Y) : null),
            0x201 => _engine.Button(MouseButton.Left, true),
            0x202 => _engine.Button(MouseButton.Left, false),
            0x204 => _engine.Button(MouseButton.Right, true),
            0x205 => _engine.Button(MouseButton.Right, false),
            0x207 => _engine.Button(MouseButton.Middle, true),
            0x208 => _engine.Button(MouseButton.Middle, false),
            0x20A => _engine.Wheel(high, false),
            0x20B => _engine.Button(x, true),
            0x20C => _engine.Button(x, false),
            0x20E => _engine.Wheel(high, true),
            _ => EngineResult.Pass,
        };
        Apply(r);
        if (message == 0x201 && !r.Swallow) LeftDown?.Invoke(e.Point.X, e.Point.Y);
        return Swallowed(r.Swallow);
    }

    internal bool Keyboard(in KBDLLHOOKSTRUCT e)
    {
        if (e.Extra == unchecked((nuint)Own)) return false;
        if ((e.Flags & LLKHF_INJECTED) != 0 && !AcceptInjected) return false;
        if (e.Vk is >= 0xAD and <= 0xAF && VolumeKey is { } volume)
            return (e.Flags & LLKHF_UP) != 0 ? false : volume((ushort)e.Vk);
        if (e.Scan == 0) return false; // some media keys have no physical code to send
        if (e.Scan > 0xFF) return _engine.Owner == Owner.Laptop || (Remote?.Active == true && !_engine.IsHeldHere(0x38, true)); // the extra Ctrl that AltGr makes; the laptop makes its own
        const uint rightShift = 0x36; // reported as extended here, but it is not
        var k = new KeyMsg((ushort)e.Scan, (e.Flags & LLKHF_EXTENDED) != 0 && e.Scan != rightShift, (e.Flags & LLKHF_UP) == 0);
        if (Remote?.Key(k, _engine.IsHeldHere(k.Scan, k.Extended)) == true) return Swallowed(true);
        var r = _engine.Key(k.Scan, k.Extended, k.Down);
        Apply(r);
        return Swallowed(r.Swallow);
    }

    public void Dispose()
    {
        PostThreadMessage(_threadId, WM_QUIT, 0, 0);
        _thread.Join(2000);
        Interlocked.CompareExchange(ref _current, null, this);
    }
}
