using System.Net.Sockets;
using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Audio;

/// <summary>Plays the PC's sound when the PC asks for it.</summary>
public sealed class LaptopAudio : IDisposable
{
    readonly LaptopSession _session;
    readonly bool _play;
    readonly Lock _gate = new();
    AudioReceiver? _receiver;

    public LaptopAudio(LaptopSession session) : this(session, play: true) { }
    internal LaptopAudio(LaptopSession session, bool play)
    {
        (_session, _play) = (session, play);
        _session.Message += OnMessage;
        _session.LinkDown += Stop;
    }

    public bool IsReceiving { get { lock (_gate) return _receiver is not null; } }
    /// <summary>Null when no sound is coming in.</summary>
    public double? LatencyMs { get { lock (_gate) return _receiver?.LatencyMs; } }

    void OnMessage(ControlMessage m)
    {
        if (m is AudioStop) Stop();
        if (m is not AudioStart start || _session.PeerAddress is not { } pc) return;
        lock (_gate)
        {
            _receiver?.Dispose();
            _receiver = null;
            try { _receiver = new(_session.Ports.Audio, start.Key, pc, _play); }
            catch (SocketException) { } // another program has the port
        }
    }

    void Stop() { lock (_gate) { _receiver?.Dispose(); _receiver = null; } }

    public void Dispose()
    {
        _session.Message -= OnMessage;
        _session.LinkDown -= Stop;
        Stop();
    }
}
