using System.Net.Sockets;
using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Audio;

/// <summary>Plays another machine's sound when it asks for that.</summary>
public sealed class SoundPlayer : IDisposable
{
    readonly SettingsService _settings;
    readonly List<Action> _unsubscribe = [];
    readonly Func<Session, Session?, bool> _otherStarts;
    readonly Func<int, byte[], System.Net.IPAddress, SoundReceiver> _receive;
    /// <summary>Two machines may ask at the same moment, on two threads. One must be playing before the other is judged.</summary>
    readonly Lock _deciding = new();
    readonly Lock _gate = new();
    SoundReceiver? _receiver;
    Session? _from;

    /// <param name="otherStarts">Whether the first machine's sound may be played here now, while the second's, if any, is.</param>
    /// <param name="receive">Makes what plays it, from a port, a key and the sender's address.</param>
    public SoundPlayer(Session session, Func<Session, Session?, bool> otherStarts, Func<int, byte[], System.Net.IPAddress, SoundReceiver> receive, Session? second = null)
    {
        (_settings, _otherStarts, _receive) = (session.Settings, otherStarts, receive);
        foreach (var s in second is null ? (Session[])[session] : [session, second])
        {
            void Got(ControlMessage m) => OnMessage(s, m);
            void Down() => Stop(s);
            s.Message += Got; s.LinkDown += Down;
            _unsubscribe.Add(() => { s.Message -= Got; s.LinkDown -= Down; });
        }
        _settings.Changed += OnSettings;
    }

    /// <summary>Started or stopped. Raised on any thread.</summary>
    public event Action? Changed;
    public bool IsReceiving { get { lock (_gate) return _receiver is not null; } }
    /// <summary>Null when no sound is coming in.</summary>
    public double? LatencyMs { get { lock (_gate) return _receiver?.LatencyMs; } }

    void OnMessage(Session session, ControlMessage m)
    {
        if (m is AudioStop) Stop(session);
        if (m is not AudioStart start || session.PeerAddress is not { } from) return;
        lock (_deciding) if (!Begin(session, start, from)) return;
        Changed?.Invoke();
    }

    bool Begin(Session session, AudioStart start, System.Net.IPAddress from)
    {
        Session? playing;
        lock (_gate) playing = _from;
        if (!_otherStarts(session, playing)) return false;
        lock (_gate)
        {
            _receiver?.Dispose();
            (_receiver, _from) = (null, null);
            try { _receiver = _receive(session.Ports.Audio, start.Key, from); _receiver.LowDelay = _settings.Current.LowDelay; _from = session; }
            catch (SocketException) { } // another program has the port
        }
        return true;
    }

    void OnSettings() { lock (_gate) if (_receiver is not null) _receiver.LowDelay = _settings.Current.LowDelay; }

    /// <param name="from">Only if this one is being played. Null for any.</param>
    void Stop(Session? from)
    {
        lock (_gate)
        {
            if (_receiver is null || (from is not null && from != _from)) return;
            _receiver.Dispose();
            (_receiver, _from) = (null, null);
        }
        Changed?.Invoke();
    }

    public void Dispose()
    {
        foreach (var u in _unsubscribe) u();
        _settings.Changed -= OnSettings;
        Stop(null);
    }
}
