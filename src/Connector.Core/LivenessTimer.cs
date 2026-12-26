namespace Connector.Core;

/// <summary>Says when the other machine has been silent for too long. Safe to use from several threads.</summary>
public sealed class LivenessTimer(TimeProvider time, TimeSpan? limit = null)
{
    readonly TimeSpan _limit = limit ?? TimeSpan.FromSeconds(2);
    long _last = time.GetTimestamp();

    public void Seen() => Volatile.Write(ref _last, time.GetTimestamp());
    public bool IsDead => time.GetElapsedTime(Volatile.Read(ref _last)) >= _limit;
}
