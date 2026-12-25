using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Input;

/// <summary>Plays the PC's input on the laptop while the laptop's user allows it.</summary>
public sealed class LaptopInput : IDisposable
{
    readonly LaptopSession _session;
    readonly InputInjector _injector;
    readonly Lock _gate = new();
    bool _allowed;

    public LaptopInput(LaptopSession session, InputInjector injector)
    {
        (_session, _injector) = (session, injector);
        _allowed = session.Settings.Current.AllowControl;
        _session.Message += Receive;
        _session.LinkUp += SendAllowed;
        _session.LinkDown += Release;
        _session.Settings.Changed += OnSettings;
    }

    internal void Receive(ControlMessage m)
    {
        if (m is not InputMessage i) return;
        lock (_gate) if (_allowed) _injector.Apply(i);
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
        _session.LinkDown -= Release;
        _session.Settings.Changed -= OnSettings;
        Release();
    }
}
