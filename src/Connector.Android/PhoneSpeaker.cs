using System.Net;
using Android.Content;
using Android.Media;
using Connector.Platform.Audio;
using Stream = Android.Media.Stream;

namespace Connector.Android;

/// <summary>Plays what comes in wherever Android plays media: the phone, headphones or a Bluetooth speaker.</summary>
sealed class PhoneSpeaker : SoundReceiver
{
    const int Rate = 48000, Frames = Rate / 200;
    /// <summary>After this long without a sound other players may have the speaker, and the hardware rests.</summary>
    const int QuietMs = 10_000;

    readonly AudioManager _audio;
    readonly AudioAttributes _kind = new AudioAttributes.Builder().SetUsage(AudioUsageKind.Media)!.SetContentType(AudioContentType.Music)!.Build()!;
    readonly AudioFocusRequestClass _focus;
    readonly Action _changed;
    readonly Thread _thread;
    volatile bool _stop, _yielded, _askAgain;
    volatile int _bufferedFrames;

    /// <param name="changed">Whether it <see cref="Yielded"/>. Raised on any thread.</param>
    public PhoneSpeaker(Context context, int port, byte[] key, IPAddress from, Action changed) : base(port, key, from)
    {
        _audio = (AudioManager)context.GetSystemService(Context.AudioService)!;
        _changed = changed;
        _focus = new AudioFocusRequestClass.Builder(AudioFocus.Gain).SetAudioAttributes(_kind)!.SetOnAudioFocusChangeListener(new Listener(this))!.Build()!;
        _thread = new(Play) { IsBackground = true, Name = "Speaker" };
        _thread.Start();
    }

    protected override double PlayerMs => _bufferedFrames * 1000.0 / Rate;
    /// <summary>A call or another player has the speaker, so this one is silent.</summary>
    public bool Yielded => _yielded;
    /// <summary>The user wants to hear this one after all.</summary>
    public void TakeBack() => _askAgain = true;

    void Yield(bool yes)
    {
        if (_yielded == yes) return;
        _yielded = yes;
        _changed();
    }

    sealed class Listener(PhoneSpeaker owner) : Java.Lang.Object, AudioManager.IOnAudioFocusChangeListener
    {
        public void OnAudioFocusChange(AudioFocus change)
        {
            if (change is AudioFocus.Loss or AudioFocus.LossTransient) owner.Yield(true);
            else if (change is AudioFocus.Gain) owner.Yield(false);
        } // Android makes it quieter by itself when a short sound asks for that
    }

    void Play()
    {
        global::Android.OS.Process.SetThreadPriority(global::Android.OS.ThreadPriority.UrgentAudio);
        while (!_stop)
        {
            try { PlayOn(); }
            catch (Exception e) when (e is Java.Lang.Exception or InvalidOperationException) { global::Android.Util.Log.Warn("Deskmate", "Speaker: " + e.Message); }
            if (!_stop) Thread.Sleep(500);
        }
        _audio.AbandonAudioFocusRequest(_focus);
    }

    /// <summary>Until it stops or Android takes this output away, for example when headphones are unplugged.</summary>
    void PlayOn()
    {
        int burst = int.TryParse(_audio.GetProperty(AudioManager.PropertyOutputFramesPerBuffer), out int b) && b > 0 ? b : Frames;
        int room = Math.Max(AudioTrack.GetMinBufferSize(Rate, ChannelOut.Stereo, Encoding.Pcm16bit), Rate / 10 * 4);
        using var track = new AudioTrack.Builder().SetAudioAttributes(_kind)!
            .SetAudioFormat(new AudioFormat.Builder().SetEncoding(Encoding.Pcm16bit)!.SetSampleRate(Rate)!.SetChannelMask(ChannelOut.Stereo)!.Build()!)!
            .SetPerformanceMode(AudioTrackPerformanceMode.LowLatency)!.SetBufferSizeInBytes(room)!.Build()!;
        try
        {
            if (track.State != AudioTrackState.Initialized) throw new InvalidOperationException("No output.");
            // As little as this phone can do; more each time it runs dry.
            _bufferedFrames = track.SetBufferSizeInFrames(Math.Max(2 * burst, 2 * Frames));
            int dry = 0;
            var pcm = new short[2 * Frames];
            bool playing = false, silent = false;
            long heard = 0;
            while (!_stop)
            {
                Buffer.Read(pcm);
                long now = Environment.TickCount64;
                if (pcm.AsSpan().ContainsAnyExcept((short)0)) heard = now;
                if (heard == 0 || now - heard > QuietMs)
                {
                    if (playing)
                    {
                        track.Pause(); track.Flush();
                        playing = false;
                        _audio.AbandonAudioFocusRequest(_focus);
                        Yield(false);
                    }
                    Thread.Sleep(5);
                    continue;
                }
                if (!playing || _askAgain)
                {
                    _askAgain = false;
                    Yield(_audio.RequestAudioFocus(_focus) != AudioFocusRequest.Granted);
                    if (!playing) track.Play();
                    playing = true;
                }
                if (_yielded != silent) { silent = _yielded; track.SetVolume(silent ? 0 : 1); }
                int written = track.Write(pcm, 0, pcm.Length, WriteMode.Blocking);
                if (written < 0) return;
                if (track.UnderrunCount is var n && n > dry)
                {
                    dry = n;
                    _bufferedFrames = track.SetBufferSizeInFrames(Math.Min(track.BufferCapacityInFrames, track.BufferSizeInFrames + burst));
                }
            }
        }
        finally { track.Release(); }
    }

    public override void Dispose()
    {
        _stop = true;
        base.Dispose();
        _thread.Join(2000);
    }
}
