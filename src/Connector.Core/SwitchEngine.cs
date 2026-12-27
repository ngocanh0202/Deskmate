namespace Connector.Core;

public enum Owner { Pc, Laptop }

/// <summary>What the hook must do with one event.</summary>
public sealed record EngineResult(
    bool Swallow, IReadOnlyList<InputMessage> ToLaptop,
    IReadOnlyList<InputMessage> InjectOnPc, PointI? SetPcCursor)
{
    /// <summary>The messages are for the second machine, not the first.</summary>
    public bool ToSecond { get; init; }
    /// <summary>The input moved to the other machine while dragging a tab, which should follow.</summary>
    public bool Carried { get; init; }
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
    /// <summary>How far, in pixels, a dragged tab is pushed past the edge before it crosses. Windows uses the edge itself to arrange windows.</summary>
    const int TabPush = 200;
    /// <summary>How long, in milliseconds, the mouse is pushed against the top or bottom before it crosses. Tabs, close buttons and the taskbar are there,
    /// and a quick move to them goes hundreds of pixels past the edge, so only time tells the two apart.</summary>
    const int EdgePush = 250;
    /// <summary>A rest this long, in milliseconds, ends a push.</summary>
    const int PushRest = 300;
    const ushort ScanEsc = 0x01, ScanCtrl = 0x1D, ScanAlt = 0x38, ScanF11 = 0x57, ScanF12 = 0x58;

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
    readonly Push _toFirst = new(), _toSecond = new();
    PointI _laptopPos;
    bool _tabHeld;

    /// <summary>The mouse pushing against the edge between here and one machine.</summary>
    sealed class Push
    {
        int _distance;
        long _time, _last;
        public void Clear() => (_distance, _time) = (0, 0);

        /// <param name="along">How far this move went along a top or bottom edge.</param>
        /// <returns>The move is enough to cross.</returns>
        public bool Crosses(ScreenLayout from, Side side, PointI to, int along, bool carry, long now)
        {
            int past = from.Past(side, to);
            long passed = now - _last;
            _last = now;
            _distance = past > 0 ? _distance + past : 0;
            if (past < -3 || passed > PushRest) _time = 0; // a hand is never quite still
            else if (past > along) _time += Math.Min(passed, 50);
            else if (along > 0) _time = Math.Max(0, _time - passed);
            return past > 0 && (!carry || _distance >= TabPush) && (side.IsUpright() || _time >= EdgePush);
        }
    }

    /// <summary>Milliseconds, for telling a push from a quick move.</summary>
    internal Func<long> Clock { get; set; } = () => Environment.TickCount64;
    public Side LaptopSide { get; set; }
    /// <summary>Never the same as <see cref="LaptopSide"/>.</summary>
    public Side SecondSide { get; set; } = Side.Right;
    public ScreenLayout PcLayout { get; set; } = pc;
    /// <summary>Null while disconnected. Call <see cref="ForceReturn"/> before clearing it or <see cref="SecondLayout"/>.</summary>
    public ScreenLayout? LaptopLayout { get; set; }
    /// <summary>The second machine, at <see cref="SecondSide"/>. Null while input may not go there.</summary>
    public ScreenLayout? SecondLayout { get; set; }
    /// <summary>While <see cref="Owner"/> is the laptop: it is the second machine that has input.</summary>
    public bool OnSecond { get; private set; }
    public bool Enabled { get; set; }
    public bool Locked { get; private set; }
    public Owner Owner { get; private set; }
    /// <summary>Moves past the edge are still reported in full, so the cursor can wait where it is hidden.</summary>
    public PointI Park => PcLayout.HidingPlace;
    public event Action? Changed;

    /// <summary>The machine that has input: where it stands, and its monitors.</summary>
    Side ThereSide => OnSecond ? SecondSide : LaptopSide;
    ScreenLayout There => (OnSecond ? SecondLayout : LaptopLayout)!;
    EngineResult Send(InputMessage m) => EngineResult.Send(m) with { ToSecond = OnSecond };

    /// <param name="cursor">Where the PC cursor was before this move. Null means at <see cref="Park"/>.</param>
    public EngineResult MouseMove(int x, int y, PointI? cursor = null)
    {
        bool carry = MayCarry, maySwitch = !Locked && (_buttons.Pc.Count + _buttons.Laptop.Count == 0 || carry);
        long now = Clock();
        if (!maySwitch) StopPushing();
        if (Owner == Owner.Pc)
        {
            var to = new PointI(x, y);
            int along = cursor is { } was ? Math.Abs(x - was.X) : 0;
            bool first = maySwitch && Enabled && LaptopLayout is not null && _toFirst.Crosses(PcLayout, LaptopSide, to, along, carry, now);
            bool second = maySwitch && SecondLayout is not null && _toSecond.Crosses(PcLayout, SecondSide, to, along, carry, now) && !first;
            if (!(first || second)) return EngineResult.Pass;
            OnSecond = second;
            _laptopPos = There.Entry(ThereSide.Opposite(), PcLayout.Fraction(ThereSide, to));
            InputMessage[] release = carry ? [.. LetGo, new MouseButtonMsg(MouseButton.Left, false)]
                : [.. _keys.Pc.Select(k => new KeyMsg(k.Scan, k.Extended, false))];
            _keys.Orphan(_keys.Pc);
            _buttons.Orphan(_buttons.Pc);
            _tabHeld = false;
            SetOwner(Owner.Laptop);
            return new(true, [new MouseMoveTo(_laptopPos.X, _laptopPos.Y)], release, Park) { ToSecond = OnSecond, Carried = carry };
        }

        // Another program, a game or a new monitor layout can move the cursor away from its place.
        var from = cursor ?? Park;
        PointI? putBack = from == Park ? null : Park;
        int dx = x - from.X, dy = y - from.Y;
        if (dx == 0 && dy == 0) return EngineResult.Drop with { SetPcCursor = putBack };
        var target = new PointI(_laptopPos.X + dx, _laptopPos.Y + dy);
        bool back = maySwitch && (OnSecond ? _toSecond : _toFirst).Crosses(There, ThereSide.Opposite(), target, Math.Abs(dx), carry, now);
        _laptopPos = There.Clamp(target);
        if (back)
        {
            var r = ForceReturn();
            return carry ? r with { ToLaptop = [new TabCarry(), .. LetGo, .. r.ToLaptop], Carried = true } : r;
        }
        return Send(new MouseMoveTo(_laptopPos.X, _laptopPos.Y)) with { SetPcCursor = putBack };
    }

    /// <summary>Ends the drag, which puts the tab back in its window.</summary>
    static readonly InputMessage[] LetGo = [new KeyMsg(ScanEsc, false, true), new KeyMsg(ScanEsc, false, false)];

    /// <summary>Nothing but the left button is held. With a key, letting go would mean something else, such as Ctrl+Esc.</summary>
    bool MayCarry => _tabHeld && !_keys.Any && _buttons.Orphans.Count == 0 && _buttons.Pc.Count + _buttons.Laptop.Count == 1;

    void StopPushing() { _toFirst.Clear(); _toSecond.Clear(); }

    public EngineResult Button(MouseButton b, bool down)
    {
        // A button cannot go down twice, so its release was missed. A browser that is being dragged can keep that from us.
        if (down) _buttons.Orphans.Remove(b);
        if (b == MouseButton.Left) { _tabHeld = false; StopPushing(); }
        return Press(_buttons, b, down, new MouseButtonMsg(b, down));
    }

    public EngineResult Wheel(int delta, bool horizontal) =>
        Owner == Owner.Pc ? EngineResult.Pass : Send(new MouseWheel(delta, horizontal));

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

    /// <summary>The key went down on this machine and has not come up.</summary>
    public bool IsHeldHere(ushort scan, bool extended) => _keys.Pc.Contains((scan, extended));

    /// <summary>Gives input back to the PC. Does nothing when the PC already has it.</summary>
    public EngineResult ForceReturn()
    {
        if (Owner == Owner.Pc) return EngineResult.Pass;
        _keys.Orphan(_keys.Laptop);
        _buttons.Orphan(_buttons.Laptop);
        _tabHeld = false;
        var cursor = PcLayout.Entry(ThereSide, There.Fraction(ThereSide.Opposite(), _laptopPos));
        var result = new EngineResult(true, [new ReleaseAll()], [], cursor) { ToSecond = OnSecond };
        OnSecond = false;
        SetOwner(Owner.Pc);
        return result;
    }

    /// <summary>The left button is down on a browser tab, so dragging may cross.</summary>
    public void TabHeld() => _tabHeld = (Owner == Owner.Pc ? _buttons.Pc : _buttons.Laptop).Contains(MouseButton.Left);

    /// <summary>What is held, for tests.</summary>
    internal string HeldNow => string.Join(" ", ((string[])[.. _keys.Pc.Select(k => $"key {k.Scan:X} here"), .. _keys.Laptop.Select(k => $"key {k.Scan:X} there"), .. _keys.Orphans.Select(k => $"key {k.Scan:X} let go"),
        .. _buttons.Pc.Select(b => $"{b} here"), .. _buttons.Laptop.Select(b => $"{b} there"), .. _buttons.Orphans.Select(b => $"{b} let go"), .. _modifiers.Select(k => $"modifier {k.Scan:X}")]));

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
            return Send(message);
        }
        if (held.Orphans.Remove(id)) return EngineResult.Drop;
        if (held.Laptop.Remove(id)) return Send(message);
        held.Pc.Remove(id);
        return Owner == Owner.Pc ? EngineResult.Pass : EngineResult.Drop;
    }

    public void ToggleLock() { Locked = !Locked; Changed?.Invoke(); }

    void SetOwner(Owner o) { Owner = o; StopPushing(); Changed?.Invoke(); }
}
