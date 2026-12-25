using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Connector.Core.Audio;
using NAudio.Wave;

namespace Connector.Platform.Audio;

/// <summary>Receives the other machine's sound and plays it on this machine's default speaker, whichever that is at the moment, or on one that is given.</summary>
public sealed class AudioReceiver : IDisposable
{
    const int PlayerMs = 30;
    readonly Func<string?>? _speaker;
    readonly UdpClient _udp;
    readonly CancellationTokenSource _stop = new();
    readonly Task _playing = Task.CompletedTask;

    /// <param name="speaker">The device to play on, asked again and again because it may change. Null for the default one.</param>
    /// <exception cref="SocketException">The port is in use.</exception>
    public AudioReceiver(int port, byte[] key, IPAddress from, bool play = true, Func<string?>? speaker = null)
    {
        _speaker = speaker;
        _udp = new(new IPEndPoint(IPAddress.Any, port));
        _udp.Client.ReceiveBufferSize = 1 << 20;
        new Thread(() => Receive(key, from)) { IsBackground = true, Name = "Audio receive", Priority = ThreadPriority.AboveNormal }.Start();
        if (play) _playing = Task.Run(PlayLoop);
    }

    /// <summary>Of what comes in.</summary>
    public LevelMeter Level { get; } = new();
    internal JitterBuffer Buffer { get; } = new();
    public bool LowDelay { get => Buffer.LowDelay; set => Buffer.LowDelay = value; }
    /// <summary>About how long sound takes from leaving the other machine to being heard, without the network itself.</summary>
    public double LatencyMs => Buffer.BufferedMs + PlayerMs;

    void Receive(byte[] key, IPAddress from)
    {
        using var codec = new AudioPacketCodec(key);
        var packet = new byte[2048];
        var pcm = new byte[AudioPacketCodec.FrameBytes];
        EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
        while (!_stop.IsCancellationRequested)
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

    async Task PlayLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                string? id = _speaker?.Invoke();
                if (_speaker is not null && id is null) throw new InvalidOperationException("Nothing to play on.");
                using var devices = new NAudio.CoreAudioApi.MMDeviceEnumerator();
                using var device = id is null ? null : devices.GetDevice(id);
                var builder = new WasapiPlayerBuilder();
                using var player = await (device is null ? builder.WithDefaultDeviceStreamRouting() : builder.WithDevice(device)).WithLatency(PlayerMs)
                    .WithMmcssThreadPriority("Pro Audio").BuildAsync().ConfigureAwait(false);
                var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                player.PlaybackStopped += (_, _) => ended.TrySetResult();
                player.Init(new Source(Buffer));
                player.Play();
                do
                    try { await ended.Task.WaitAsync(TimeSpan.FromSeconds(2), _stop.Token).ConfigureAwait(false); }
                    catch (TimeoutException) { }
                while (!ended.Task.IsCompleted && (_speaker is null || _speaker() == id));
                if (!ended.Task.IsCompleted) continue; // it should play on another one now
            }
            catch (OperationCanceledException) { return; }
            catch (Exception) { } // no speaker right now
            try { await Task.Delay(2000, _stop.Token).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
        }
    }

    sealed class Source(JitterBuffer buffer) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = new(48000, 16, 2);
        public int Read(Span<byte> b) { buffer.Read(MemoryMarshal.Cast<byte, short>(b)); return b.Length; }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _udp.Dispose();
        _playing.Wait(2000);
    }
}
