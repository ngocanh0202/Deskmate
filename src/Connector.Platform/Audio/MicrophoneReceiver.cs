using System.Net.Sockets;
using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Audio;

/// <summary>Plays another machine's microphone into a virtual cable, so that programs here can record it. One machine at a time: the first stays until it stops.</summary>
public sealed class MicrophoneReceiver : IDisposable
{
    readonly List<Action> _unsubscribe = [];
    readonly Func<VirtualCable?> _cable;
    readonly bool _play;
    readonly Lock _gate = new();
    readonly Timer _check;
    AudioReceiver? _receiver;
    Session? _from, _refused;

    public MicrophoneReceiver(Session session, Session? second = null) : this(session, VirtualCable.Find, play: true, second) { }
    internal MicrophoneReceiver(Session session, Func<VirtualCable?> cable, bool play, Session? second = null)
    {
        (_cable, _play) = (cable, play);
        foreach (var s in second is null ? (Session[])[session] : [session, second])
        {
            void Got(ControlMessage m) { if (m is MicrophoneStart start) Begin(s, start); else if (m is MicrophoneStop) End(s); }
            void Down() => End(s);
            s.Message += Got; s.LinkDown += Down;
            _unsubscribe.Add(() => { s.Message -= Got; s.LinkDown -= Down; });
        }
        _check = new(_ => CheckCable(), null, 1000, 1000);
    }

    /// <summary>Raised on any thread.</summary>
    public event Action? Changed;
    /// <summary>The name of the microphone to choose in other programs, while another machine's microphone is coming in.</summary>
    public string? Microphone { get { lock (_gate) if (_receiver is null) return null; return _cable()?.Microphone; } }
    /// <summary>Another machine offers its microphone, but there is no free virtual cable here.</summary>
    public bool NeedsCable { get { lock (_gate) return _refused is not null; } }
    internal Core.Audio.JitterBuffer? Buffer { get { lock (_gate) return _receiver?.Buffer; } }

    /// <summary>The cable may be removed, or become the speaker Windows plays on. Then the other machine must close its microphone.</summary>
    void CheckCable()
    {
        Session? from;
        lock (_gate) from = _from;
        if (from is null || _cable() is not null) return;
        lock (_gate)
        {
            if (_from != from) return;
            _receiver?.Dispose();
            (_receiver, _from, _refused) = (null, null, from);
        }
        from.Send(new MicrophoneReady(false));
        Changed?.Invoke();
    }

    void Begin(Session session, MicrophoneStart start)
    {
        bool ok = false;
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
        Changed?.Invoke();
    }

    void End(Session session)
    {
        lock (_gate)
        {
            if (session == _refused) _refused = null;
            if (session == _from) { _receiver?.Dispose(); (_receiver, _from) = (null, null); }
        }
        Changed?.Invoke();
    }

    public void Dispose()
    {
        foreach (var u in _unsubscribe) u();
        _check.Dispose();
        lock (_gate) { _receiver?.Dispose(); (_receiver, _from) = (null, null); }
    }
}
