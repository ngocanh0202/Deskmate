using Connector.Core;
using Connector.Platform.Os;
using Connector.Platform.Sessions;

namespace Connector.Platform.Input;

/// <summary>Shares the PC's mouse and keyboard: keeps the switching engine in step with the session, settings and monitors.</summary>
public sealed class PcInput : IDisposable
{
    readonly PcSession _session;
    readonly ILayoutSource _layout;
    readonly SwitchEngine _engine;
    readonly SessionWatcher _windows = new();

    public PcInput(PcSession session, ILayoutSource layout) : this(session, layout, (e, send) => new InputHook(e, send)) { }

    internal PcInput(PcSession session, ILayoutSource layout, Func<SwitchEngine, Action<InputMessage>, IInputHook> createHook)
    {
        (_session, _layout) = (session, layout);
        _engine = new(layout.Current);
        _engine.Changed += () => Changed?.Invoke();
        Hook = createHook(_engine, session.Send);
        _session.Changed += Update;
        _session.Settings.Changed += Update;
        _layout.Changed += Update;
        _windows.Locked += OnPcLocked;
        Update();
    }

    public IInputHook Hook { get; }
    public Owner Owner => _engine.Owner;
    public bool Locked => _engine.Locked;
    /// <summary>The owner or the lock changed. Raised on the hook thread: return quickly.</summary>
    public event Action? Changed;

    void Update() => Hook.Invoke(() =>
    {
        var s = _session.Settings.Current;
        var laptop = _session.State == LinkState.Connected ? _session.LaptopLayout : null;
        bool enabled = s.InputEnabled && _session.LaptopAllowsControl;
        if (laptop is null || !enabled || s.LaptopSide != _engine.LaptopSide) Hook.Apply(_engine.ForceReturn());
        _engine.LaptopSide = s.LaptopSide;
        _engine.PcLayout = _layout.Current;
        _engine.LaptopLayout = laptop;
        _engine.Enabled = enabled;
    });

    public void ForceReturn() => Hook.Invoke(() => Hook.Apply(_engine.ForceReturn()));
    public void ToggleLock() => Hook.Invoke(_engine.ToggleLock);

    /// <summary>Key-ups on the lock screen are never seen, so start clean.</summary>
    internal void OnPcLocked() => Hook.Invoke(() => { Hook.Apply(_engine.ForceReturn()); _engine.ForgetHeld(); });

    public void Dispose()
    {
        _session.Changed -= Update;
        _session.Settings.Changed -= Update;
        _layout.Changed -= Update;
        _windows.Dispose();
        ForceReturn();
        Hook.Dispose();
    }
}
