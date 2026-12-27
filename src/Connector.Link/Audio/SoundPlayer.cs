using System.Net.Sockets;
using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Audio;

/// <summary>Plays the sound of other machines when they ask for that, of several at once if need be. Each has a player of its own, which the system mixes.</summary>
public sealed class SoundPlayer : IDisposable
{
    readonly SettingsService _settings;
    readonly List<Action> _unsubscribe = [];
    readonly Func<Session, bool> _otherStarts;
    readonly Func<int, byte[], System.Net.IPAddress, SoundReceiver> _receive;
    readonly Lock _gate = new();
    readonly Dictionary<Session, SoundReceiver> _receivers = [];

    /// <param name="otherStarts">Whether this machine's sound may be played here now.</param>
    /// <param name="receive">Makes what plays it, from a port, a key and the sender's address.</param>
    public SoundPlayer(Session session, Func<Session, bool> otherStarts, Func<int, byte[], System.Net.IPAddress, SoundReceiver> receive, Session? second = null)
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
    /// <summary>The machines that are being played.</summary>
    public IReadOnlyList<Session> Playing { get { lock (_gate) return [.. _receivers.Keys]; } }
    public int Receiving { get { lock (_gate) return _receivers.Count; } }
    public bool IsReceiving => Receiving > 0;
    /// <summary>The longest one. Null when no sound is coming in.</summary>
    public double? LatencyMs { get { lock (_gate) return _receivers.Count == 0 ? null : _receivers.Values.Max(r => r.LatencyMs); } }

    void OnMessage(Session session, ControlMessage m)
    {
        if (m is AudioStop) Stop(session);
        if (m is not AudioStart start || session.PeerAddress is not { } from) return;
        if (!_otherStarts(session)) return;
        Begin(session, start, from);
        Changed?.Invoke();
    }

    void Begin(Session session, AudioStart start, System.Net.IPAddress from)
    {
        lock (_gate)
        {
            if (_receivers.Remove(session, out var old)) old.Dispose();
            try
            {
                var r = _receive(session.Ports.Audio, start.Key, from);
                r.LowDelay = _settings.Current.LowDelay;
                _receivers[session] = r;
            }
            catch (SocketException) { } // another program has the port
        }
    }

    void OnSettings() { lock (_gate) foreach (var r in _receivers.Values) r.LowDelay = _settings.Current.LowDelay; }

    void Stop(Session from)
    {
        lock (_gate)
        {
            if (!_receivers.Remove(from, out var r)) return;
            r.Dispose();
        }
        Changed?.Invoke();
    }

    public void Dispose()
    {
        foreach (var u in _unsubscribe) u();
        _settings.Changed -= OnSettings;
        Session[] playing;
        lock (_gate) playing = [.. _receivers.Keys];
        foreach (var s in playing) Stop(s);
    }
}
