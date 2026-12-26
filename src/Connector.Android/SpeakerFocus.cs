using Android.Content;
using Android.Media;

namespace Connector.Android;

/// <summary>
/// Whether the PC's sound may be heard now. Whatever the user plays on the phone, and calls, come first; the PC's sound returns when that is over.
/// Outlives each <see cref="PhoneSpeaker"/>, because the PC starts anew after every interruption.
/// </summary>
sealed class SpeakerFocus : Java.Lang.Object, AudioManager.IOnAudioFocusChangeListener
{
    const int AskEveryMs = 1000, CalmMs = 3000;
    enum Has { Nothing, Focus, /* Android gives it back by itself */ Interrupted, /* asked, or lost for good */ Waiting }

    readonly AudioManager _audio;
    readonly AudioFocusRequestClass _request;
    readonly Action _changed;
    volatile Has _has;
    volatile bool _now;
    long _askAt, _busyAt;

    public SpeakerFocus(Context context, Action changed)
    {
        _audio = (AudioManager)context.GetSystemService(Context.AudioService)!;
        _changed = changed;
        _request = new AudioFocusRequestClass.Builder(AudioFocus.Gain).SetAudioAttributes(Kind)!.SetOnAudioFocusChangeListener(this)!.Build()!;
    }

    public static AudioAttributes Kind { get; } = new AudioAttributes.Builder().SetUsage(AudioUsageKind.Media)!.SetContentType(AudioContentType.Music)!.Build()!;

    /// <summary>The PC has something to play, but something else is being heard.</summary>
    public bool Yielded => _has is Has.Interrupted or Has.Waiting;
    /// <summary>The user wants to hear the PC, whatever else plays.</summary>
    public void TakeBack() => _now = true;

    /// <summary>To be asked again and again while there is sound to play. From one thread; the speaker must not be playing while the answer is no.</summary>
    public bool MayPlay()
    {
        if (_has == Has.Focus) return true;
        long now = Environment.TickCount64;
        if (!_now)
        {
            if (_has == Has.Interrupted || now < _askAt) return false;
            _askAt = now + AskEveryMs;
            // Asking would end the user's music for good, so not before it has been quiet for a moment.
            if (_audio.IsMusicActive) _busyAt = now;
            if (_busyAt != 0 && now - _busyAt < CalmMs) { Become(Has.Waiting); return false; }
        }
        _now = false;
        _busyAt = 0;
        Become(_audio.RequestAudioFocus(_request) == AudioFocusRequest.Granted ? Has.Focus : Has.Waiting); // refused during a call
        return _has == Has.Focus;
    }

    /// <summary>Nothing to play any more.</summary>
    public void Rest()
    {
        if (_has == Has.Nothing) return;
        _audio.AbandonAudioFocusRequest(_request);
        Become(Has.Nothing);
    }

    public void OnAudioFocusChange(AudioFocus change)
    {
        if (_has is Has.Nothing) return;
        if (change is AudioFocus.Loss) { _busyAt = _askAt = Environment.TickCount64; Become(Has.Waiting); }
        else if (change is AudioFocus.LossTransient) Become(Has.Interrupted);
        else if (change is AudioFocus.Gain) Become(Has.Focus);
    } // Android makes it quieter by itself when a short sound asks for that

    void Become(Has next)
    {
        bool was = Yielded;
        _has = next;
        if (was != Yielded) _changed();
    }
}
