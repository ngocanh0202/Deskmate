namespace Connector.Core;

public enum Owner { Pc, Laptop }

/// <summary>What the hook must do with one event.</summary>
public sealed record EngineResult(
    bool Swallow, IReadOnlyList<InputMessage> ToLaptop,
    IReadOnlyList<InputMessage> InjectOnPc, PointI? SetPcCursor)
{
    public static readonly EngineResult Pass = new(false, [], [], null);
    public static readonly EngineResult Drop = new(true, [], [], null);
    public static EngineResult Send(InputMessage m) => new(true, [m], [], null);
}

/// <summary>
/// Decides which machine owns the mouse and keyboard. Not thread safe: use it from the hook thread only.
/// While the laptop owns input the PC cursor stays at <see cref="Park"/> and only the distance of each move counts.
/// </summary>
public sealed class SwitchEngine(ScreenLayout pc)
{
    const ushort ScanCtrl = 0x1D, ScanAlt = 0x38, ScanF11 = 0x57, ScanF12 = 0x58;

    /// <summary>Tracks which machine saw each press, so the release goes to the same one.</summary>
    sealed class Held<T>
    {
        public readonly HashSet<T> Pc = [], Laptop = [];
        /// <summary>Still physically down, but already released on the machine that saw the press.</summary>
        public readonly HashSet<T> Orphans = [];
        public bool Any => Pc.Count + Laptop.Count + Orphans.Count > 0;
        public void Orphan(HashSet<T> from) { Orphans.UnionWith(from); from.Clear(); }
        public void Clear() { Pc.Clear(); Laptop.Clear(); Orphans.Clear(); }
    }

    readonly Held<(ushort Scan, bool Extended)> _keys = new();
    readonly Held<MouseButton> _buttons = new();
    readonly HashSet<(ushort Scan, bool Extended)> _modifiers = [];
    PointI _laptopPos;

    public Side LaptopSide { get; set; }
    public ScreenLayout PcLayout { get; set; } = pc;
    /// <summary>Null while disconnected. Call <see cref="ForceReturn"/> before clearing it.</summary>
    public ScreenLayout? LaptopLayout { get; set; }
    public bool Enabled { get; set; }
    public bool Locked { get; private set; }
    public Owner Owner { get; private set; }
    public PointI Park => new((PcLayout.Monitors[0].Left + PcLayout.Monitors[0].Right) / 2,
                              (PcLayout.Monitors[0].Top + PcLayout.Monitors[0].Bottom) / 2);
    public event Action? Changed;

    Side LaptopInnerSide => LaptopSide == Side.Left ? Side.Right : Side.Left;

    /// <param name="cursor">Where the PC cursor was before this move. Null means at <see cref="Park"/>.</param>
    public EngineResult MouseMove(int x, int y, PointI? cursor = null)
    {
        bool maySwitch = !Locked && !_buttons.Any;
        if (Owner == Owner.Pc)
        {
            if (!maySwitch || !Enabled || LaptopLayout is null || !PcLayout.IsBeyond(LaptopSide, x)) return EngineResult.Pass;
            _laptopPos = LaptopLayout.Entry(LaptopInnerSide, PcLayout.FractionY(y));
            InputMessage[] release = [.. _keys.Pc.Select(k => new KeyMsg(k.Scan, k.Extended, false))];
            _keys.Orphan(_keys.Pc);
            SetOwner(Owner.Laptop);
            return new(true, [new MouseMoveTo(_laptopPos.X, _laptopPos.Y)], release, Park);
        }

        // Another program, a game or a new monitor layout can move the cursor away from its place.
        var from = cursor ?? Park;
        PointI? putBack = from == Park ? null : Park;
        int dx = x - from.X, dy = y - from.Y;
        if (dx == 0 && dy == 0) return EngineResult.Drop with { SetPcCursor = putBack };
        var target = new PointI(_laptopPos.X + dx, _laptopPos.Y + dy);
        if (maySwitch && LaptopLayout!.IsBeyond(LaptopInnerSide, target.X))
        {
            _laptopPos = LaptopLayout.Clamp(target);
            return ForceReturn();
        }
        _laptopPos = LaptopLayout!.Clamp(target);
        return EngineResult.Send(new MouseMoveTo(_laptopPos.X, _laptopPos.Y)) with { SetPcCursor = putBack };
    }

    public EngineResult Button(MouseButton b, bool down) => Press(_buttons, b, down, new MouseButtonMsg(b, down));

    public EngineResult Wheel(int delta, bool horizontal) =>
        Owner == Owner.Pc ? EngineResult.Pass : EngineResult.Send(new MouseWheel(delta, horizontal));

    public EngineResult Key(ushort scan, bool extended, bool down)
    {
        var key = (scan, extended);
        if (scan is ScanCtrl or ScanAlt) { if (down) _modifiers.Add(key); else _modifiers.Remove(key); }

        if (down && !extended && !_keys.Orphans.Contains(key)
            && _modifiers.Any(m => m.Scan == ScanCtrl) && _modifiers.Any(m => m.Scan == ScanAlt))
        {
            if (scan == ScanF11)
            {
                _keys.Orphans.Add(key);
                ToggleLock();
                return EngineResult.Drop;
            }
            if (scan == ScanF12 && Owner == Owner.Laptop)
            {
                _keys.Orphans.Add(key);
                return ForceReturn();
            }
        }
        return Press(_keys, key, down, new KeyMsg(scan, extended, down));
    }

    /// <summary>Gives input back to the PC. Does nothing when the PC already has it.</summary>
    public EngineResult ForceReturn()
    {
        if (Owner == Owner.Pc) return EngineResult.Pass;
        _keys.Orphan(_keys.Laptop);
        _buttons.Orphan(_buttons.Laptop);
        var cursor = PcLayout.Entry(LaptopSide, LaptopLayout!.FractionY(_laptopPos.Y));
        SetOwner(Owner.Pc);
        return new(true, [new ReleaseAll()], [], cursor);
    }

    public bool NothingHeld => !_keys.Any && !_buttons.Any && _modifiers.Count == 0;

    /// <summary>Forgets what is held. For when key-ups may have been missed, such as after the PC was locked.</summary>
    public void ForgetHeld() { _keys.Clear(); _buttons.Clear(); _modifiers.Clear(); }

    EngineResult Press<T>(Held<T> held, T id, bool down, InputMessage message)
    {
        if (down)
        {
            if (held.Orphans.Contains(id)) return EngineResult.Drop;
            if (Owner == Owner.Pc) { held.Pc.Add(id); return EngineResult.Pass; }
            held.Laptop.Add(id);
            return EngineResult.Send(message);
        }
        if (held.Orphans.Remove(id)) return EngineResult.Drop;
        if (held.Laptop.Remove(id)) return EngineResult.Send(message);
        held.Pc.Remove(id);
        return Owner == Owner.Pc ? EngineResult.Pass : EngineResult.Drop;
    }

    public void ToggleLock() { Locked = !Locked; Changed?.Invoke(); }

    void SetOwner(Owner o) { Owner = o; Changed?.Invoke(); }
}
