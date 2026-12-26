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
    readonly SpeakerFocus _focus;
    readonly Thread _thread;
    volatile bool _stop;
    volatile int _bufferedFrames;

    public PhoneSpeaker(Context context, SpeakerFocus focus, int port, byte[] key, IPAddress from) : base(port, key, from)
    {
        _audio = (AudioManager)context.GetSystemService(Context.AudioService)!;
        _focus = focus;
        _thread = new(Play) { IsBackground = true, Name = "Speaker" };
        _thread.Start();
    }

    protected override double PlayerMs => _bufferedFrames * 1000.0 / Rate;

    void Play()
    {
        global::Android.OS.Process.SetThreadPriority(global::Android.OS.ThreadPriority.UrgentAudio);
        while (!_stop)
        {
            try { PlayOn(); }
            catch (Exception e) when (e is Java.Lang.Exception or InvalidOperationException) { global::Android.Util.Log.Warn("Deskmate", "Speaker: " + e.Message); }
            if (!_stop) Thread.Sleep(500);
        }
        _focus.Rest();
    }

    /// <summary>Until it stops or Android takes this output away, for example when headphones are unplugged.</summary>
    void PlayOn()
    {
        int burst = int.TryParse(_audio.GetProperty(AudioManager.PropertyOutputFramesPerBuffer), out int b) && b > 0 ? b : Frames;
        int room = Math.Max(AudioTrack.GetMinBufferSize(Rate, ChannelOut.Stereo, Encoding.Pcm16bit), Rate / 10 * 4);
        using var track = new AudioTrack.Builder().SetAudioAttributes(SpeakerFocus.Kind)!
            .SetAudioFormat(new AudioFormat.Builder().SetEncoding(Encoding.Pcm16bit)!.SetSampleRate(Rate)!.SetChannelMask(ChannelOut.Stereo)!.Build()!)!
            .SetPerformanceMode(AudioTrackPerformanceMode.LowLatency)!.SetBufferSizeInBytes(room)!.Build()!;
        try
        {
            if (track.State != AudioTrackState.Initialized) throw new InvalidOperationException("No output.");
            // As little as this phone can do; more each time it runs dry.
            _bufferedFrames = track.SetBufferSizeInFrames(Math.Max(2 * burst, 2 * Frames));
            int dry = 0;
            var pcm = new short[2 * Frames];
            bool playing = false;
            long heard = 0;
            while (!_stop)
            {
                Buffer.Read(pcm);
                long now = Environment.TickCount64;
                if (pcm.AsSpan().ContainsAnyExcept((short)0)) heard = now;
                bool quiet = heard == 0 || now - heard > QuietMs;
                if (quiet || !_focus.MayPlay())
                {
                    if (playing) { track.Pause(); track.Flush(); }
                    playing = false;
                    if (quiet) _focus.Rest();
                    Thread.Sleep(5);
                    continue;
                }
                if (!playing) track.Play();
                playing = true;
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
