using Connector.Core;
using static Connector.Platform.Native;

namespace Connector.Platform.Input;

internal interface IInputSink { void Send(INPUT input); }

/// <param name="mark">Goes with every event, for a hook to recognise.</param>
internal sealed unsafe class WindowsInputSink(nint mark = 0) : IInputSink
{
    // Fails quietly when an admin window or the lock screen has focus; nothing useful can be done here.
    public void Send(INPUT input)
    {
        if (input.Type == INPUT_MOUSE) input.Mouse.Extra = mark; else input.Keyboard.Extra = mark;
        SendInput(1, &input, sizeof(INPUT));
    }
}

/// <summary>Plays messages as real mouse and keyboard input on this machine, and remembers what it is holding down.</summary>
public sealed class InputInjector
{
    const ushort ScanPauseOrNumLock = 0x45, VkPause = 0x13, VkNumLock = 0x90;

    readonly IInputSink _sink;
    readonly Func<ScreenLayout> _layout;
    readonly HashSet<InputMessage> _held = [];

    public InputInjector(Func<ScreenLayout> layout) : this(new WindowsInputSink(), layout) { }
    internal InputInjector(IInputSink sink, Func<ScreenLayout> layout) { _sink = sink; _layout = layout; }

    public void Apply(InputMessage m)
    {
        switch (m)
        {
            case MouseMoveTo p: Move(p); break;
            case MouseWheel w: Mouse(w.Horizontal ? MOUSEEVENTF_HWHEEL : MOUSEEVENTF_WHEEL, w.Delta); break;
            case MouseButtonMsg b: Track(b with { Down = true }, b.Down); Button(b); break;
            case KeyMsg k: Track(k with { Down = true }, k.Down); Key(k); break;
            case Core.ReleaseAll: ReleaseAll(); break;
        }
    }

    /// <summary>Puts the cursor out of sight. It is back with the next move, from either machine.</summary>
    public void HideCursor() { var p = _layout().HidingPlace; Move(new(p.X, p.Y)); }

    /// <summary>Counts as activity on this machine without moving anything.</summary>
    public void Nudge() => Mouse(MOUSEEVENTF_MOVE, 0);

    public void ReleaseAll()
    {
        foreach (var m in _held)
        {
            if (m is KeyMsg k) Key(k with { Down = false });
            else if (m is MouseButtonMsg b) Button(b with { Down = false });
        }
        _held.Clear();
    }

    void Track(InputMessage pressed, bool down) { if (down) _held.Add(pressed); else _held.Remove(pressed); }

    void Move(MouseMoveTo p)
    {
        var b = _layout().Bounds;
        // Windows maps 0..65535 over the whole desktop and rounds down, so aim at the middle of the pixel.
        static int Normalise(int value, int from, int to) => (int)((((long)Math.Clamp(value, from, to - 1) - from) * 65536 + 32768) / (to - from));
        Mouse(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK, 0, Normalise(p.X, b.Left, b.Right), Normalise(p.Y, b.Top, b.Bottom));
    }

    void Button(MouseButtonMsg b)
    {
        var (flag, data) = (b.Button, b.Down) switch
        {
            (MouseButton.Left, true) => (MOUSEEVENTF_LEFTDOWN, 0),
            (MouseButton.Left, false) => (MOUSEEVENTF_LEFTUP, 0),
            (MouseButton.Right, true) => (MOUSEEVENTF_RIGHTDOWN, 0),
            (MouseButton.Right, false) => (MOUSEEVENTF_RIGHTUP, 0),
            (MouseButton.Middle, true) => (MOUSEEVENTF_MIDDLEDOWN, 0),
            (MouseButton.Middle, false) => (MOUSEEVENTF_MIDDLEUP, 0),
            (var x, true) => (MOUSEEVENTF_XDOWN, x == MouseButton.X1 ? 1 : 2),
            (var x, false) => (MOUSEEVENTF_XUP, x == MouseButton.X1 ? 1 : 2),
        };
        Mouse(flag, data);
    }

    void Mouse(uint flags, int data, int dx = 0, int dy = 0) =>
        _sink.Send(new INPUT { Type = INPUT_MOUSE, Mouse = new() { Flags = flags, Data = data, Dx = dx, Dy = dy } });

    void Key(KeyMsg k)
    {
        uint flags = k.Down ? 0 : KEYEVENTF_KEYUP;
        var key = k.Scan == ScanPauseOrNumLock // these two share a scan code, so only the virtual key tells them apart
            ? new KEYBDINPUT { Vk = k.Extended ? VkNumLock : VkPause, Scan = k.Scan, Flags = flags }
            : new KEYBDINPUT { Scan = k.Scan, Flags = flags | KEYEVENTF_SCANCODE | (k.Extended ? KEYEVENTF_EXTENDEDKEY : 0) };
        _sink.Send(new INPUT { Type = INPUT_KEYBOARD, Keyboard = key });
    }
}
