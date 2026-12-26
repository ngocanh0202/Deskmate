using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Connector.Core.Audio;

namespace Connector.Platform.Audio;

/// <summary>Receives another machine's sound into <see cref="Buffer"/>. Playing it is up to each system's own kind.</summary>
public class SoundReceiver : IDisposable
{
    readonly UdpClient _udp;

    /// <exception cref="SocketException">The port is in use.</exception>
    public SoundReceiver(int port, byte[] key, IPAddress from)
    {
        _udp = new(new IPEndPoint(IPAddress.Any, port));
        _udp.Client.ReceiveBufferSize = 1 << 20;
        new Thread(() => Receive(key, from)) { IsBackground = true, Name = "Audio receive", Priority = ThreadPriority.AboveNormal }.Start();
    }

    protected CancellationTokenSource Stop { get; } = new();
    /// <summary>Of what comes in.</summary>
    public LevelMeter Level { get; } = new();
    public JitterBuffer Buffer { get; } = new();
    public bool LowDelay { get => Buffer.LowDelay; set => Buffer.LowDelay = value; }
    /// <summary>What the player adds.</summary>
    protected virtual double PlayerMs => 0;
    /// <summary>About how long sound takes from leaving the other machine to being heard, without the network itself.</summary>
    public double LatencyMs => Buffer.BufferedMs + PlayerMs;

    void Receive(byte[] key, IPAddress from)
    {
        using var codec = new AudioPacketCodec(key);
        var packet = new byte[2048];
        var pcm = new byte[AudioPacketCodec.FrameBytes];
        EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
        while (!Stop.IsCancellationRequested)
        {
            try
            {
                int n = _udp.Client.ReceiveFrom(packet, ref sender);
                if (((IPEndPoint)sender).Address.Equals(from) && codec.TryOpen(packet.AsSpan(0, n), pcm, out uint seq))
                {
                    Buffer.Push(seq, MemoryMarshal.Cast<byte, short>(pcm.AsSpan()));
                    Level.Feed(MemoryMarshal.Cast<byte, short>(pcm.AsSpan()));
                }
            }
            catch (SocketException) { } // too large, or closing
            catch (ObjectDisposedException) { return; }
        }
    }

    public virtual void Dispose()
    {
        Stop.Cancel();
        _udp.Dispose();
        GC.SuppressFinalize(this);
    }
}
