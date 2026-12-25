using System.Net;
using System.Runtime.InteropServices;
using Connector.Platform.Audio;
namespace Connector.Tests;

/// <summary>Plays a faint tone on this machine's speaker for 3 seconds: Connector.Tests.exe -explicit only -class Connector.Tests.RealAudioTests</summary>
public class RealAudioTests
{
    [Fact(Explicit = true)]
    public void Real_playback_is_heard_by_real_capture()
    {
        byte[] key = new byte[32];
        using var speaker = new AudioReceiver(47911, key, IPAddress.Loopback);          // really plays
        using var result = new AudioReceiver(47912, key, IPAddress.Loopback, play: false);
        using var tone = new AudioFrameSender(new(IPAddress.Loopback, 47911), key);
        using var captured = new AudioFrameSender(new(IPAddress.Loopback, 47912), key);
        var capture = new LoopbackCapture();
        capture.Start(new WindowsEndpointMute().DefaultDeviceId()!, captured);
        Assert.True(capture.Running);
        var o = new short[960]; var heard = new List<double>(); double maxLatency = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; clock.ElapsedMilliseconds < 3000; i++)
        {
            var s = new short[960]; // 10 ms
            for (int n = 0; n < 480; n++) s[2 * n] = s[2 * n + 1] = (short)(600 * Math.Sin(2 * Math.PI * 440 * (i * 480 + n) / 48000));
            tone.Feed(MemoryMarshal.AsBytes<short>(s));
            while (clock.ElapsedMilliseconds < (i + 1) * 10) Thread.Sleep(1);
            result.Buffer.Read(o);
            if (clock.ElapsedMilliseconds > 1500) { heard.Add(Math.Sqrt(o.Average(v => (double)v * v))); maxLatency = Math.Max(maxLatency, speaker.LatencyMs); }
        }
        capture.Stop();
        Assert.False(capture.Running);
        TestContext.Current.TestOutputHelper!.WriteLine($"captured RMS {heard.Average():F0}, silent slices {heard.Count(h => h < 20)}/{heard.Count}, highest delay {maxLatency:F0} ms");
        Assert.True(heard.Average() > 100);
    }
}
