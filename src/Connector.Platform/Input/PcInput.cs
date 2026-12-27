using Connector.Core;
using Connector.Platform.Os;
using Connector.Platform.Sessions;

namespace Connector.Platform.Input;

/// <summary>Shares the PC's mouse and keyboard: keeps the switching engine in step with the session, settings and monitors.</summary>
public sealed class PcInput : IDisposable
{
    readonly PcSession _session;
    readonly PcSession? _second;
    readonly Action<ControlMessage> _onFirst, _onSecond;
    readonly ILayoutSource _layout;
    readonly SwitchEngine _engine;
    readonly SessionWatcher _windows = new();

    public PcInput(PcSession session, ILayoutSource layout, PcSession? second = null) : this(session, layout, (e, send) => new InputHook(e, send), second) { }

    internal PcInput(PcSession session, ILayoutSource layout, Func<SwitchEngine, Action<InputMessage, bool>, IInputHook> createHook, PcSession? second = null)
    {
        (_session, _layout, _second) = (session, layout, second);
        (_onFirst, _onSecond) = (m => OnMessage(m, false), m => OnMessage(m, true));
        _engine = new(layout.Current);
        _engine.Changed += () => Changed?.Invoke();
        Hook = createHook(_engine, (m, toSecond) => (toSecond ? second! : session).Send(m));
        _session.Message += _onFirst;
        _session.Changed += Update;
        if (second is not null) { second.Message += _onSecond; second.Changed += Update; }
        _session.Settings.Changed += Update;
        _layout.Changed += Update;
        _windows.Locked += OnPcLocked;
        Update();
    }

    bool _adminWindow;
    /// <summary>
    /// Set while an admin program is active on the PC. The hook cannot keep keys away from it,
    /// so switching stops until another window is active.
    /// </summary>
    public bool AdminWindowActive
    {
        get => _adminWindow;
        set { if (_adminWindow == value) return; _adminWindow = value; Update(); }
    }

    bool _firstIsScreen;
    /// <summary>The first machine shows an extra monitor of this one, so the cursor gets there by itself.</summary>
    public bool FirstIsScreen
    {
        get => _firstIsScreen;
        set { if (_firstIsScreen == value) return; _firstIsScreen = value; Update(); }
    }

    bool _remote;
    /// <summary>A window that shows another machine is being used, or not any more: then keys go there, and the cursor does not leave this machine.</summary>
    public void UseRemote(RemoteKeys keys, bool active)
    {
        Hook.Invoke(() =>
        {
            if (Hook.Remote is { } other && other != keys) other.Active = false;
            Hook.Remote = keys;
            keys.Active = active;
        });
        _remote = active;
        Update();
    }

    public IInputHook Hook { get; }
    public Owner Owner => _engine.Owner;
    /// <summary>While <see cref="Owner"/> is the laptop: it is the second machine.</summary>
    public bool OnSecond => _engine.OnSecond;
    public bool Locked => _engine.Locked;
    /// <summary>The owner or the lock changed. Raised on the hook thread: return quickly.</summary>
    public event Action? Changed;

    /// <summary>The left button went down on a tab and dragging it may cross. The check runs where no new press can come in between.</summary>
    /// <param name="there">Null for this machine; otherwise whether the press was on the second machine.</param>
    public void TabHeld(bool? there, Func<bool> stillPressed) => Hook.Invoke(() =>
    {
        bool sameMachine = there is null ? _engine.Owner == Owner.Pc : _engine.Owner == Owner.Laptop && _engine.OnSecond == there;
        if (sameMachine && stillPressed()) _engine.TabHeld();
    });

    void Update() => Hook.Invoke(() =>
    {
        var s = _session.Settings.Current;
        var laptop = _session.State == LinkState.Connected && !_firstIsScreen ? _session.LaptopLayout : null;
        bool share = s.InputEnabled && !_adminWindow && !_remote, enabled = share && _session.LaptopAllowsControl;
        var second = share && _second is { State: LinkState.Connected, LaptopAllowsControl: true } ? _second.LaptopLayout : null;
        bool lost = _engine.OnSecond ? second is null : laptop is null || !enabled;
        if (lost || (_engine.OnSecond ? s.SecondSide != _engine.SecondSide : s.LaptopSide != _engine.LaptopSide)) Hook.Apply(_engine.ForceReturn());
        (_engine.LaptopSide, _engine.SecondSide) = (s.LaptopSide, s.SecondSide);
        _engine.PcLayout = _layout.Current;
        _engine.LaptopLayout = laptop;
        _engine.SecondLayout = second;
        _engine.Enabled = enabled;
    });

    // Injected input does not reach an admin window there. The user may still go back to click elsewhere.
    void OnMessage(ControlMessage m, bool second)
    {
        if (m is AdminWindowActive { Active: true }) Hook.Invoke(() => { if (_engine.OnSecond == second) Hook.Apply(_engine.ForceReturn()); });
    }

    public void ForceReturn() => Hook.Invoke(() => Hook.Apply(_engine.ForceReturn()));
    public void ToggleLock() => Hook.Invoke(_engine.ToggleLock);

    /// <summary>Key-ups on the lock screen are never seen, so start clean.</summary>
    internal void OnPcLocked() => Hook.Invoke(() => { Hook.Apply(_engine.ForceReturn()); _engine.ForgetHeld(); Hook.Remote?.Forget(); });

    public void Dispose()
    {
        _session.Message -= _onFirst;
        _session.Changed -= Update;
        if (_second is not null) { _second.Message -= _onSecond; _second.Changed -= Update; }
        _session.Settings.Changed -= Update;
        _layout.Changed -= Update;
        _windows.Dispose();
        ForceReturn();
        Hook.Dispose();
    }
}
