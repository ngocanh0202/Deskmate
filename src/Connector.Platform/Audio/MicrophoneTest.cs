using System.Runtime.InteropServices;
using Connector.Core.Audio;
using NAudio.Wave;

namespace Connector.Platform.Audio;

public enum MicrophoneVerdict
{
    Good, Quiet, Silent,
    /// <summary>The other machine sends nothing that can be heard.</summary>
    NothingArrived,
    /// <summary>It came from the other machine, but not out of the cable where other programs record it.</summary>
    LostInCable,
    /// <summary>There is none, or Windows does not let programs use it.</summary>
    NoMicrophone,
}

/// <summary>Records for a moment the way a calling program would, so that the user can hear and see whether it works.</summary>
public static class MicrophoneTest
{
    const int PerLevel = 9600; // samples in a tenth of a second
    const double Speech = 35; // on the scale of LevelMeter
    /// <summary>Less than this is a quiet room, or a microphone that is off.</summary>
    internal const double Something = 20;

    sealed class CableEnd : Recorder { protected override WasapiRecorderBuilder Source(WasapiRecorderBuilder b) => b; }

    /// <param name="cable">The end of the cable the other machine's microphone comes out of. Null to use this machine's own microphone.</param>
    /// <param name="level">Told how loud it is, 0 to 100, ten times a second.</param>
    /// <param name="settings">See <see cref="WindowsMicrophone"/>.</param>
    /// <returns>48 kHz stereo, or null if the microphone does not open.</returns>
    public static async Task<short[]?> RecordAsync(string? cable, TimeSpan time, Action<double> level, CancellationToken ct = default, Sessions.SettingsService? settings = null)
    {
        var own = new WindowsMicrophone(settings);
        string[] devices = cable is not null ? [cable] : await Task.Run(own.Devices, ct).ConfigureAwait(false);
        Recorder recorder = cable is null ? own : new CableEnd();
        var heard = new List<short>();
        var meter = new LevelMeter();
        try
        {
            void Heard(ReadOnlySpan<byte> pcm)
            {
                var samples = MemoryMarshal.Cast<byte, short>(pcm);
                meter.Feed(samples);
                lock (heard) heard.AddRange(samples);
            }
            await Task.Run(() => { foreach (var d in devices) { recorder.Start(d, Heard); if (recorder.Running) break; } }, ct).ConfigureAwait(false);
            if (!recorder.Running) return null;
            for (var end = DateTime.UtcNow + time; DateTime.UtcNow < end && recorder.Running;)
            {
                await Task.Delay(100, ct).ConfigureAwait(false);
                level(meter.Take());
            }
        }
        finally { await Task.Run(recorder.Stop, CancellationToken.None).ConfigureAwait(false); }
        // A cable begins with a scrap of what it carried before.
        lock (heard) return [.. heard.Skip(2 * PerLevel)];
    }

    /// <param name="arrivedLevels">How loud the other machine's microphone was meanwhile, 0 to 100, ten times a second. Null when this machine's own was tried.</param>
    public static MicrophoneVerdict Judge(short[]? recorded, IReadOnlyCollection<double>? arrivedLevels)
    {
        var meter = new LevelMeter();
        double level = Lasting((recorded ?? []).Chunk(PerLevel).Select(part => { meter.Feed(part); return meter.Take(); }));
        double? arrived = arrivedLevels is null ? null : Lasting(arrivedLevels);
        if (level >= Speech) return MicrophoneVerdict.Good;
        if (arrived >= Speech && level < Something) return MicrophoneVerdict.LostInCable;
        if (recorded is null) return arrived is null ? MicrophoneVerdict.NoMicrophone : MicrophoneVerdict.LostInCable;
        return level >= Something ? MicrophoneVerdict.Quiet : arrived is null ? MicrophoneVerdict.Silent : MicrophoneVerdict.NothingArrived;
    }

    /// <summary>The level that was reached during about 0.3 seconds. Speech does, a click does not.</summary>
    static double Lasting(IEnumerable<double> levels) => levels.OrderDescending().ElementAtOrDefault(2);

    /// <summary>Plays it on the default speaker, and returns when it is over.</summary>
    /// <returns>False when there is nothing to play on.</returns>
    public static async Task<bool> PlayAsync(short[] recorded, CancellationToken ct = default)
    {
        try
        {
            using var player = await new WasapiPlayerBuilder().WithDefaultDeviceStreamRouting().WithLatency(50).BuildAsync().ConfigureAwait(false);
            player.Init(new Once(recorded));
            player.Play();
            await Task.Delay(TimeSpan.FromSeconds(recorded.Length / 96000.0 + 0.2), ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or ArgumentException) { return false; }
    }

    sealed class Once(short[] sound) : IWaveProvider
    {
        int _at;
        public WaveFormat WaveFormat { get; } = new(48000, 16, 2);
        public int Read(Span<byte> b)
        {
            var bytes = MemoryMarshal.AsBytes(sound.AsSpan());
            int n = Math.Min(b.Length, bytes.Length - _at);
            bytes.Slice(_at, n).CopyTo(b);
            b[n..].Clear(); // silence until it is stopped
            _at += n;
            return b.Length;
        }
    }
}
