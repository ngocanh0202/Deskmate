using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Connector.Core.Audio;

namespace Connector.Platform.Audio;

/// <summary>Cuts captured sound into 5 ms packets, applies the volume, and sends them. One instance per key.
/// Feed it from one thread at a time.</summary>
public sealed class AudioFrameSender : IDisposable
{
    const int SilentFramesBeforePause = 1000; // 5 s

    readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    readonly AudioPacketCodec _codec;
    readonly byte[] _frame = new byte[AudioPacketCodec.FrameBytes];
    readonly Lock _gate = new();
    int _filled, _silent;
    uint _seq;
    long _heard;
    bool _disposed;

    public AudioFrameSender(IPEndPoint laptop, byte[] key)
    {
        _codec = new(key);
        _socket.Connect(laptop);
    }

    /// <summary>Of what goes out, after the volume.</summary>
    public LevelMeter Level { get; } = new();
    public volatile int VolumePercent = 100;
    public volatile bool Muted;
    /// <summary>Something was played on this machine in the last 3 seconds, whatever the volume here.</summary>
    public bool HearsSound => Interlocked.Read(ref _heard) is > 0 and var t && Environment.TickCount64 - t < 3000;

    /// <param name="pcm">48 kHz, 16 bit, stereo; any length.</param>
    public void Feed(ReadOnlySpan<byte> pcm)
    {
        lock (_gate)
        {
            if (_disposed) return;
            while (pcm.Length > 0)
            {
                int n = Math.Min(pcm.Length, _frame.Length - _filled);
                pcm[..n].CopyTo(_frame.AsSpan(_filled));
                pcm = pcm[n..];
                if ((_filled += n) < _frame.Length) return;
                _filled = 0;
                SendFrame();
            }
        }
    }

    void SendFrame()
    {
        if (_frame.AsSpan().ContainsAnyExcept((byte)0)) Interlocked.Exchange(ref _heard, Environment.TickCount64);
        // Loudness is heard roughly as the square root of amplitude, so 50% should sound like half.
        float gain = Muted ? 0 : VolumePercent * VolumePercent / 10_000f;
        if (gain != 1) foreach (ref short s in MemoryMarshal.Cast<byte, short>(_frame.AsSpan())) s = (short)(s * gain);

        Level.Feed(MemoryMarshal.Cast<byte, short>(_frame.AsSpan()));
        _silent = _frame.AsSpan().ContainsAnyExcept((byte)0) ? 0 : _silent + 1;
        if (_silent > SilentFramesBeforePause) return;
        try { _socket.Send(_codec.Seal(_seq++, _frame)); }
        catch (SocketException) { } // a lost packet; the control channel notices a lost laptop
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _socket.Dispose();
            _codec.Dispose();
        }
    }
}
