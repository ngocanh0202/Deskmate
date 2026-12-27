using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Connector.Core.Audio;

namespace Connector.Platform.Audio;

/// <summary>Receives another machine's sound into <see cref="Buffer"/>. Playing it is up to each system's own kind.
/// Several can listen on one port, each to its own machine.</summary>
public class SoundReceiver : IDisposable
{
    readonly IPAddress _from;
    readonly AudioPacketCodec _codec;
    readonly byte[] _pcm = new byte[AudioPacketCodec.FrameBytes];
    readonly SoundPort _port;

    /// <exception cref="SocketException">The port is in use by another program.</exception>
    public SoundReceiver(int port, byte[] key, IPAddress from)
    {
        _from = from;
        _codec = new(key);
        try { _port = SoundPort.Join(port, this); }
        catch { _codec.Dispose(); throw; }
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

    /// <summary>Only from the port's thread.</summary>
    /// <returns>False when the packet is not from this one's machine.</returns>
    internal bool Take(IPAddress from, ReadOnlySpan<byte> packet)
    {
        if (!from.Equals(_from) || !_codec.TryOpen(packet, _pcm, out uint seq)) return false;
        var pcm = MemoryMarshal.Cast<byte, short>(_pcm.AsSpan());
        Buffer.Push(seq, pcm);
        Level.Feed(pcm);
        return true;
    }

    public virtual void Dispose()
    {
        Stop.Cancel();
        _port.Leave(this);
        _codec.Dispose();
        GC.SuppressFinalize(this);
    }
}
