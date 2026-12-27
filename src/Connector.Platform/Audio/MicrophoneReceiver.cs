using System.Net.Sockets;
using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Audio;

/// <summary>Plays another machine's microphone into a virtual cable, so that programs here can record it. One machine at a time: the first stays until it stops.</summary>
public sealed class MicrophoneReceiver : IDisposable
{
    readonly List<Action> _unsubscribe = [];
    readonly Func<VirtualCable?> _cable;
    readonly IDefaultDevices _devices;
    readonly MicrophoneDefaults _defaults;
    readonly Lock _taking = new();
    bool _disposed;
    readonly bool _play;
    readonly Lock _gate = new();
    readonly Timer _check;
    AudioReceiver? _receiver;
    Session? _from, _refused;

    public MicrophoneReceiver(Session session, Session? second = null) : this(session, VirtualCable.Find, new WindowsDefaultDevices(), play: true, second) { }
    internal MicrophoneReceiver(Session session, Func<VirtualCable?> cable, IDefaultDevices devices, bool play, Session? second = null)
    {
        (_cable, _devices, _play) = (cable, devices, play);
        _defaults = new(devices, session.Settings);
        _defaults.Release(); // an earlier run may have crashed
        foreach (var s in second is null ? (Session[])[session] : [session, second])
        {
            void Got(ControlMessage m) { if (m is MicrophoneStart start) Begin(s, start); else if (m is MicrophoneStop) End(s); }
            void Down() => End(s);
            s.Message += Got; s.LinkDown += Down;
            _unsubscribe.Add(() => { s.Message -= Got; s.LinkDown -= Down; });
        }
        _check = new(_ => CheckCable(), null, 1000, 1000);
    }

    /// <summary>About to change Windows' default microphone, which must be put back even if this process dies.</summary>
    public event Action? Taking;
    /// <summary>Programs that use the default microphone get the other machine's.</summary>
    public bool IsDefault { get; private set; }
    /// <summary>How loud the other machine's microphone was since the last look, 0 to 100.</summary>
    public double Level { get { lock (_gate) return _receiver?.Level.Take() ?? 0; } }
    /// <summary>Raised on any thread.</summary>
    public event Action? Changed;
    /// <summary>The name of the microphone to choose in other programs, while another machine's microphone is coming in.</summary>
    public string? Microphone { get { lock (_gate) if (_receiver is null) return null; return _cable()?.Microphone; } }
    /// <summary>The device id of that microphone.</summary>
    public string? MicrophoneId { get { lock (_gate) if (_receiver is null) return null; return _cable()?.MicrophoneId; } }
    /// <summary>Another machine offers its microphone, but there is no free virtual cable here.</summary>
    public bool NeedsCable { get { lock (_gate) return _refused is not null; } }
    /// <summary>The machine whose microphone is coming in, or waits for a cable here.</summary>
    public Session? From { get { lock (_gate) return _from ?? _refused; } }
    internal Core.Audio.JitterBuffer? Buffer { get { lock (_gate) return _receiver?.Buffer; } }

    /// <summary>Takes or gives back the default microphone, as needed now.</summary>
    void Defaults()
    {
        bool was = IsDefault;
        lock (_taking)
        {
            bool coming; lock (_gate) coming = _receiver is not null && !_disposed;
            if (coming && _cable() is { } cable)
            {
                if (!was) Taking?.Invoke();
                IsDefault = _defaults.Engage(cable.MicrophoneId);
            }
            else { _defaults.Release(); IsDefault = false; }
        }
        if (IsDefault != was) Changed?.Invoke();
    }

    /// <summary>The cable may be removed, or become the speaker Windows plays on. Then the other machine must close its microphone.</summary>
    void CheckCable()
    {
        Session? from;
        lock (_gate) from = _from;
        if (from is null) return;
        if (_cable() is not null || (DefaultsBefore.JoinSpeakers(_devices) && _cable() is not null)) { Defaults(); return; }
        lock (_gate)
        {
            if (_from != from) return;
            _receiver?.Dispose();
            (_receiver, _from, _refused) = (null, null, from);
        }
        from.Send(new MicrophoneReady(false));
        Defaults();
        Changed?.Invoke();
    }

    void Begin(Session session, MicrophoneStart start)
    {
        bool ok = false;
        if (_cable() is null) DefaultsBefore.JoinSpeakers(_devices);
        lock (_gate)
        {
            if (_from is not null && _from != session) { }
            else if (session.PeerAddress is { } from && _cable() is not null)
            {
                _receiver?.Dispose();
                (_receiver, _from) = (null, null);
                try
                {
                    _receiver = new(session.Ports.Microphone, start.Key, from, _play, () => _cable()?.Speaker) { LowDelay = true };
                    (_from, ok) = (session, true);
                }
                catch (SocketException) { } // another program has the port
                _refused = null;
            }
            else _refused = session;
        }
        session.Send(new MicrophoneReady(ok));
        Defaults();
        Changed?.Invoke();
    }

    void End(Session session)
    {
        lock (_gate)
        {
            if (session == _refused) _refused = null;
            if (session == _from) { _receiver?.Dispose(); (_receiver, _from) = (null, null); }
        }
        Defaults();
        Changed?.Invoke();
    }

    public void Dispose()
    {
        foreach (var u in _unsubscribe) u();
        _check.Dispose();
        lock (_gate) { _receiver?.Dispose(); (_receiver, _from, _disposed) = (null, null, true); }
        Defaults();
    }
}
