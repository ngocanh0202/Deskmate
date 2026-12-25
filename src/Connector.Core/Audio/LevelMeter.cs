namespace Connector.Core.Audio;

/// <summary>How loud the sound was since the last look, for a bar on the screen. Fed by one thread, read by another.</summary>
public sealed class LevelMeter
{
    int _peak;

    public void Feed(ReadOnlySpan<short> pcm)
    {
        int peak = 0;
        foreach (short s in pcm) peak = Math.Max(peak, Math.Abs((int)s));
        for (int now = Volatile.Read(ref _peak); peak > now;)
        {
            int seen = Interlocked.CompareExchange(ref _peak, peak, now);
            if (seen == now) return;
            now = seen;
        }
    }

    /// <summary>0 for -60 dB or less, 100 for the loudest possible.</summary>
    public double Take()
    {
        int peak = Interlocked.Exchange(ref _peak, 0);
        return peak == 0 ? 0 : Math.Clamp(100 + 20 * Math.Log10(peak / 32768.0) / 0.6, 0, 100);
    }
}
