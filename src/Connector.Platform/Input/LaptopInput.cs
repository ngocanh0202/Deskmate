using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Input;

/// <summary>Plays the PC's input on the laptop while the laptop's user allows it.</summary>
public sealed class LaptopInput : IDisposable
{
    readonly LaptopSession _session;
    readonly InputInjector _injector;
    readonly Lock _gate = new();
    readonly Func<TimeSpan> _idle;
    bool _allowed;

    public LaptopInput(LaptopSession session, InputInjector injector) : this(session, injector, Idle) { }
    internal LaptopInput(LaptopSession session, InputInjector injector, Func<TimeSpan> idle)
    {
        (_session, _injector, _idle) = (session, injector, idle);
        _allowed = session.Settings.Current.AllowControl;
        _session.Message += Receive;
        _session.LinkUp += SendAllowed;
        _session.LinkUp += HideUnused;
        _session.LinkDown += Release;
        _session.Settings.Changed += OnSettings;
    }

    internal void Receive(ControlMessage m)
    {
        if (m is not InputMessage i) return;
        lock (_gate)
        {
            if (!_allowed) return;
            _injector.Apply(i);
            if (i is ReleaseAll) _injector.HideCursor(); // the PC has its cursor back, so only one is seen
        }
    }

    /// <summary>At the start the PC has the cursor, but somebody may be using this machine's own touchpad.</summary>
    void HideUnused() { lock (_gate) if (_allowed && _idle() > TimeSpan.FromSeconds(10)) _injector.HideCursor(); }

    static unsafe TimeSpan Idle()
    {
        var info = new Native.LASTINPUTINFO { Size = (uint)sizeof(Native.LASTINPUTINFO) };
        return Native.GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds((uint)Environment.TickCount - info.Time) : default;
    }

    void OnSettings()
    {
        bool allow = _session.Settings.Current.AllowControl;
        lock (_gate)
        {
            if (allow == _allowed) return;
            _allowed = allow;
            if (!allow) _injector.ReleaseAll();
        }
        SendAllowed();
    }

    void SendAllowed() => _session.Send(new ControlAllowed(_session.Settings.Current.AllowControl));
    void Release() { lock (_gate) _injector.ReleaseAll(); }

    public void Dispose()
    {
        _session.Message -= Receive;
        _session.LinkUp -= SendAllowed;
        _session.LinkUp -= HideUnused;
        _session.LinkDown -= Release;
        _session.Settings.Changed -= OnSettings;
        Release();
    }
}
