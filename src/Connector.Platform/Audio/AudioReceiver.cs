using System.Net;
using System.Runtime.InteropServices;
using Connector.Core.Audio;
using NAudio.Wave;

namespace Connector.Platform.Audio;

/// <summary>Plays the other machine's sound on this machine's default speaker, whichever that is at the moment, or on one that is given.</summary>
public sealed class AudioReceiver : SoundReceiver
{
    const int DeviceMs = 30;
    readonly Func<string?>? _speaker;
    readonly Task _playing = Task.CompletedTask;

    /// <param name="speaker">The device to play on, asked again and again because it may change. Null for the default one.</param>
    /// <exception cref="System.Net.Sockets.SocketException">The port is in use.</exception>
    public AudioReceiver(int port, byte[] key, IPAddress from, bool play = true, Func<string?>? speaker = null) : base(port, key, from)
    {
        _speaker = speaker;
        if (play) _playing = Task.Run(PlayLoop);
    }

    protected override double PlayerMs => DeviceMs;

    async Task PlayLoop()
    {
        while (!Stop.IsCancellationRequested)
        {
            try
            {
                string? id = _speaker?.Invoke();
                if (_speaker is not null && id is null) throw new InvalidOperationException("Nothing to play on.");
                using var devices = new NAudio.CoreAudioApi.MMDeviceEnumerator();
                using var device = id is null ? null : devices.GetDevice(id);
                var builder = new WasapiPlayerBuilder();
                using var player = await (device is null ? builder.WithDefaultDeviceStreamRouting() : builder.WithDevice(device)).WithLatency(DeviceMs)
                    .WithMmcssThreadPriority("Pro Audio").BuildAsync().ConfigureAwait(false);
                var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                player.PlaybackStopped += (_, _) => ended.TrySetResult();
                player.Init(new Source(Buffer));
                player.Play();
                do
                    try { await ended.Task.WaitAsync(TimeSpan.FromSeconds(2), Stop.Token).ConfigureAwait(false); }
                    catch (TimeoutException) { }
                while (!ended.Task.IsCompleted && (_speaker is null || _speaker() == id));
                if (!ended.Task.IsCompleted) continue; // it should play on another one now
            }
            catch (OperationCanceledException) { return; }
            catch (Exception) { } // no speaker right now
            try { await Task.Delay(2000, Stop.Token).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
        }
    }

    sealed class Source(JitterBuffer buffer) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = new(48000, 16, 2);
        public int Read(Span<byte> b) { buffer.Read(MemoryMarshal.Cast<byte, short>(b)); return b.Length; }
    }

    public override void Dispose()
    {
        base.Dispose();
        _playing.Wait(2000);
    }
}
