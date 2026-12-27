using System.Net;
using System.Net.Sockets;

namespace Connector.Platform.Audio;

/// <summary>One UDP port for all receivers in this process that listen on it, because every machine sends its sound to the same one.</summary>
sealed class SoundPort
{
    static readonly Lock Gate = new();
    static readonly Dictionary<int, SoundPort> Open = [];

    readonly int _port;
    readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveBufferSize = 1 << 20 };
    readonly Lock _reading = new();
    /// <summary>Replaced, never changed.</summary>
    SoundReceiver[] _receivers = [];
    volatile bool _closed;

    SoundPort(int port)
    {
        _port = port;
        try { _socket.Bind(new IPEndPoint(IPAddress.Any, port)); }
        catch { _socket.Dispose(); throw; }
        new Thread(Receive) { IsBackground = true, Name = "Audio receive", Priority = ThreadPriority.AboveNormal }.Start();
    }

    /// <exception cref="SocketException">Another program has the port.</exception>
    public static SoundPort Join(int port, SoundReceiver r)
    {
        lock (Gate)
        {
            if (!Open.TryGetValue(port, out var p)) Open[port] = p = new(port);
            lock (p._reading) p._receivers = [.. p._receivers, r];
            return p;
        }
    }

    /// <summary>Once this returns, the receiver gets nothing more. The last one closes the port.</summary>
    public void Leave(SoundReceiver r)
    {
        lock (Gate)
        {
            lock (_reading) _receivers = [.. _receivers.Where(x => x != r)];
            if (_receivers.Length > 0 || _closed) return;
            _closed = true;
            Open.Remove(_port);
            _socket.Dispose();
        }
    }

    void Receive()
    {
        var packet = new byte[2048];
        EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
        while (!_closed)
        {
            try
            {
                int n = _socket.ReceiveFrom(packet, ref sender);
                var from = ((IPEndPoint)sender).Address;
                lock (_reading)
                    foreach (var r in _receivers)
                        if (r.Take(from, packet.AsSpan(0, n))) break;
            }
            catch (SocketException) { } // too large, or closing
            catch (ObjectDisposedException) { return; }
        }
    }
}
