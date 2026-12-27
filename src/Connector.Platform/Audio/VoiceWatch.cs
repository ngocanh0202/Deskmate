namespace Connector.Platform.Audio;

/// <summary>Tells when an open microphone has not brought a voice yet, because it is muted or the wrong one. Once a voice came it says no more: people also listen.</summary>
public sealed class VoiceWatch
{
    /// <summary>How long the user gets to say something.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(8);
    long? _since;
    bool _heard;

    /// <param name="open">The microphone is open.</param>
    /// <param name="level">How loud it was since the last look, 0 to 100.</param>
    /// <returns>Whether nothing has been heard for too long.</returns>
    public bool Look(bool open, double level, long nowMs)
    {
        if (!open) { (_since, _heard) = (null, false); return false; }
        _since ??= nowMs;
        _heard |= level >= MicrophoneTest.Something;
        return !_heard && nowMs - _since >= Patience.TotalMilliseconds;
    }
}
