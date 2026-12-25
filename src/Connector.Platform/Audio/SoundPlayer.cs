using System.Net.Sockets;
using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Audio;

/// <summary>Plays the other machine's sound when it asks for that.</summary>
public sealed class SoundPlayer : IDisposable
{
    readonly Session _session;
    readonly Func<bool> _otherStarts;
    readonly bool _play;
    readonly Lock _gate = new();
    AudioReceiver? _receiver;

    public SoundPlayer(Session session, Func<bool> otherStarts) : this(session, otherStarts, play: true) { }
    internal SoundPlayer(Session session, Func<bool> otherStarts, bool play)
    {
        (_session, _otherStarts, _play) = (session, otherStarts, play);
        _session.Message += OnMessage;
        _session.LinkDown += Stop;
        _session.Settings.Changed += OnSettings;
    }

    /// <summary>Started or stopped. Raised on any thread.</summary>
    public event Action? Changed;
    public bool IsReceiving { get { lock (_gate) return _receiver is not null; } }
    /// <summary>Null when no sound is coming in.</summary>
    public double? LatencyMs { get { lock (_gate) return _receiver?.LatencyMs; } }

    void OnMessage(ControlMessage m)
    {
        if (m is AudioStop) Stop();
        if (m is not AudioStart start || _session.PeerAddress is not { } from || !_otherStarts()) return;
        lock (_gate)
        {
            _receiver?.Dispose();
            _receiver = null;
            try { _receiver = new(_session.Ports.Audio, start.Key, from, _play) { LowDelay = _session.Settings.Current.LowDelay }; }
            catch (SocketException) { } // another program has the port
        }
        Changed?.Invoke();
    }

    void OnSettings() { lock (_gate) if (_receiver is not null) _receiver.LowDelay = _session.Settings.Current.LowDelay; }

    void Stop()
    {
        lock (_gate)
        {
            if (_receiver is null) return;
            _receiver.Dispose();
            _receiver = null;
        }
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _session.Message -= OnMessage;
        _session.LinkDown -= Stop;
        _session.Settings.Changed -= OnSettings;
        Stop();
    }
}
