using Connector.Core.Audio;
namespace Connector.Tests;

public class AudioPacketTests
{
    static readonly byte[] Key = [.. Enumerable.Range(1, 32).Select(i => (byte)i)];
    static readonly byte[] Pcm = [.. Enumerable.Range(0, 960).Select(i => (byte)(i * 7))];

    [Fact]
    public void Round_trips_at_980_bytes()
    {
        var p = new AudioPacketCodec(Key).Seal(77, Pcm);
        Assert.Equal(980, p.Length);
        var back = new byte[960];
        Assert.True(new AudioPacketCodec(Key).TryOpen(p, back, out var seq));
        Assert.Equal(77u, seq);
        Assert.Equal(Pcm, back);
    }

    [Theory, InlineData(0), InlineData(500), InlineData(979)]
    public void Any_changed_byte_is_refused(int at)
    {
        var c = new AudioPacketCodec(Key);
        var p = c.Seal(77, Pcm);
        p[at] ^= 1;
        Assert.False(c.TryOpen(p, new byte[960], out _));
    }

    [Fact]
    public void Wrong_key_or_length_is_refused()
    {
        var p = new AudioPacketCodec(Key).Seal(1, Pcm);
        Assert.False(new AudioPacketCodec(new byte[32]).TryOpen(p, new byte[960], out _));
        Assert.False(new AudioPacketCodec(Key).TryOpen(p.AsSpan(1), new byte[960], out _));
        Assert.False(new AudioPacketCodec(Key).TryOpen([], new byte[960], out _));
    }
}

public class JitterBufferTests
{
    const int Rate = 48000, PerFrame = 240;
    readonly JitterBuffer _b = new();
    readonly List<short> _left = [];
    readonly short[] _out = new short[480]; // 5 ms, stereo

    static short[] Sine(uint seq)
    {
        var f = new short[480];
        for (int i = 0; i < PerFrame; i++)
            f[2 * i] = f[2 * i + 1] = (short)(16000 * Math.Sin(2 * Math.PI * 440 * (seq * PerFrame + i) / Rate));
        return f;
    }
    static short[] Level(short v) { var f = new short[480]; Array.Fill(f, v); return f; }
    void Read(bool keep = true) { _b.Read(_out); if (keep) for (int i = 0; i < _out.Length; i += 2) _left.Add(_out[i]); }
    double OffTarget => Math.Abs(_b.BufferedMs - _b.TargetMs);
    int BiggestJump() { int m = 0; for (int i = 1; i < _left.Count; i++) m = Math.Max(m, Math.Abs(_left[i] - _left[i - 1])); return m; }

    [Fact]
    public void Silent_until_the_target_is_buffered()
    {
        Assert.Equal(60, _b.TargetMs);
        for (uint i = 0; i < 11; i++) _b.Push(i, Level(1000));
        Read();
        Assert.All(_left, s => Assert.Equal(0, s));
        _b.Push(11, Level(1000));
        for (int i = 0; i < 4; i++) Read();
        Assert.Equal(1000, _left[^1]);
    }

    [Fact]
    public void A_very_short_sound_still_plays()
    {
        _b.Push(0, Level(1000)); _b.Push(1, Level(1000));
        for (int i = 0; i < 20; i++) Read();
        Assert.Contains((short)1000, _left);
    }

    [Fact]
    public void Swapped_frames_come_out_in_order()
    {
        for (uint i = 0; i < 40; i++) _b.Push(i ^ 1, Level((short)(i ^ 1)));
        for (int i = 0; i < 11; i++) Read(); // stays within the 60 ms that is kept
        for (int i = 1; i < _left.Count; i++) Assert.True(_left[i] >= _left[i - 1], $"went back at {i}");
        Assert.True(_left[^1] > 15);
    }

    [Fact]
    public void Lost_and_duplicate_frames_do_not_click()
    {
        for (uint i = 0; i < 200; i++)
        {
            if (i is not (60 or 100 or 101 or 150)) _b.Push(i, Sine(i));
            if (i % 9 == 0) _b.Push(i, Sine(i));
            Read();
        }
        Assert.True(BiggestJump() < 32768 / 4, $"jump of {BiggestJump()}");
        Assert.True(_left.Skip(20000).Max() > 14000);
    }

    [Fact]
    public void Clock_drift_for_30_minutes_keeps_the_delay_steady()
    {
        var level = Level(100);
        double due = 0; uint seq = 0;
        for (int step = 0; step < 360_000; step++)
        {
            for (due += 1.0002; due >= 1; due--) _b.Push(seq++, level);
            Read(keep: false);
            if (step > 2000) Assert.True(OffTarget < 20, $"{_b.BufferedMs} ms at step {step}");
        }
        Assert.True(_b.TargetMs < 60); // a calm network earns a shorter delay
    }

    [Fact]
    public void Resumes_cleanly_after_ten_seconds_of_silence()
    {
        uint seq = 0;
        for (int i = 0; i < 200; i++) { _b.Push(seq++, Sine(seq)); Read(); }
        for (int i = 0; i < 2000; i++) Read();
        Assert.Equal(0, _left[^1]);
        double target = _b.TargetMs;
        for (int i = 0; i < 100; i++) { _b.Push(seq++, Sine(seq)); Read(); }
        Assert.True(OffTarget < 20, $"{_b.BufferedMs}");
        Assert.Equal(target, _b.TargetMs);
        Assert.True(BiggestJump() < 32768 / 4);
    }

    [Fact]
    public void A_one_second_stall_then_a_burst_leaves_no_extra_delay()
    {
        uint seq = 0;
        for (int i = 0; i < 200; i++) { _b.Push(seq++, Sine(seq)); Read(); }
        for (int i = 0; i < 200; i++) Read();
        for (int i = 0; i < 200; i++) _b.Push(seq++, Sine(seq));
        for (int i = 0; i < 40; i++) { _b.Push(seq++, Sine(seq)); Read(); }
        Assert.True(OffTarget < 20, $"{_b.BufferedMs}");
    }

    [Fact]
    public void Repeated_short_stalls_raise_the_target_up_to_120()
    {
        uint seq = 0;
        for (int round = 0; round < 30; round++)
        {
            for (int i = 0; i < 100; i++) { _b.Push(seq++, Level(100)); Read(false); }
            for (int i = 0; i < 26; i++) Read(false); // 130 ms without data, then all of it at once
            for (int i = 0; i < 26; i++) _b.Push(seq++, Level(100));
        }
        Assert.Equal(120, _b.TargetMs);
    }

    [Fact]
    public void Low_delay_can_be_switched_on_and_off_while_playing()
    {
        uint seq = 0;
        void Play(int frames) { for (int i = 0; i < frames; i++) { _b.Push(seq++, Sine(seq)); Read(); } }
        Play(200);
        Assert.InRange(_b.BufferedMs, 45, 80);
        _b.LowDelay = true;
        Play(100);
        Assert.InRange(_b.BufferedMs, 15, 40);
        _b.LowDelay = false;
        Assert.Equal(60, _b.TargetMs);
        Play(6000); // it slows down a little until the longer delay is there again
        Assert.True(OffTarget < 20, $"{_b.BufferedMs}");
        Assert.True(BiggestJump() < 32768 / 4, $"jump of {BiggestJump()}");
    }

    [Fact]
    public void Low_delay_never_waits_more_than_60_ms_on_a_bad_network()
    {
        _b.LowDelay = true;
        uint seq = 0;
        for (int round = 0; round < 30; round++)
        {
            for (int i = 0; i < 100; i++) { _b.Push(seq++, Level(100)); Read(false); }
            for (int i = 0; i < 26; i++) Read(false);
            for (int i = 0; i < 26; i++) _b.Push(seq++, Level(100));
        }
        Assert.Equal(60, _b.TargetMs);
    }

    [Fact]
    public void Old_frames_and_wild_jumps_are_survived()
    {
        for (uint i = 1000; i < 1100; i++) { _b.Push(i, Level(100)); Read(false); }
        _b.Push(3, Level(9999));
        for (uint i = 900_000; i < 900_100; i++) { _b.Push(i, Level(200)); Read(); }
        Assert.DoesNotContain((short)9999, _left);
        Assert.Equal(200, _left[^1]);
        Assert.True(OffTarget < 20);
    }
}
