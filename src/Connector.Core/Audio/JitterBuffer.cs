namespace Connector.Core.Audio;

/// <summary>
/// Turns packets that arrive unevenly into steady sound, with as little delay as the network allows.
/// It also follows the small difference between the two machines' audio clocks. Thread safe.
/// </summary>
public sealed class JitterBuffer
{
    const int Rate = 48000, SamplesPerFrame = 240, FrameMs = 5, Capacity = 512;
    const double MaxRatioChange = 0.005;
    const int ConcealSamples = Rate * 15 / 1000, SmoothSamples = Rate * 25 / 10000;
    const int UnderrunGapSamples = Rate / 2, CalmSamples = Rate * 30;

    /// <summary>All in milliseconds. TooMuch is how far above the target it may grow before sound is skipped.</summary>
    sealed record Limits(double Start, double Min, double Max, double TooMuch);
    static readonly Limits Smooth = new(60, 30, 120, 100), Quick = new(30, 20, 60, 40);

    readonly Lock _gate = new();
    Limits _limits = Smooth;
    readonly short[][] _frames = new short[Capacity][];
    readonly long[] _seqs = new long[Capacity];

    // Frames _next.._last are buffered; _next is the one to take after the current frame.
    long _next, _last = -1, _floor;
    bool _playing;
    int _waited, _gap = int.MaxValue, _calm;
    double _target = Smooth.Start, _level = Smooth.Start;

    short[] _current = new short[SamplesPerFrame * 2];
    int _index = SamplesPerFrame;
    bool _concealing = true;
    int _concealLeft;

    // Fades out any jump where one piece of sound meets another.
    float _jumpL, _jumpR;
    int _jumpLeft;
    (float L, float R) _a, _b, _lastSource;
    double _fraction;

    public JitterBuffer() => Array.Fill(_seqs, -1);

    /// <summary>Less delay, at the price of more dropouts when the network is uneven.</summary>
    public bool LowDelay
    {
        get { lock (_gate) return _limits == Quick; }
        set
        {
            lock (_gate)
            {
                var next = value ? Quick : Smooth;
                if (next == _limits) return;
                _limits = next;
                _target = next.Start;
                _calm = 0;
                if (value && _playing && Level() > _target) DropToTarget();
            }
        }
    }

    public double TargetMs { get { lock (_gate) return _target; } }
    public double BufferedMs { get { lock (_gate) return Level(); } }

    double Level() => Math.Max(0, _last + 1 - _next) * FrameMs
        + (_playing && !_concealing ? (SamplesPerFrame - _index) * 1000.0 / Rate : 0);

    /// <param name="frame">5 ms of interleaved stereo samples. It is copied.</param>
    public void Push(uint sequence, ReadOnlySpan<short> frame)
    {
        lock (_gate)
        {
            long seq = sequence;
            bool empty = _last < _next;
            if (seq < _floor) return;
            if (!_playing && empty) { _next = seq; _waited = 0; }
            else if (!_playing && seq < _next) _next = seq; // the first packets arrived out of order
            else if (seq < _next) return;
            // A wild jump: start over, and do not blame the network's timing for it.
            if (seq - _next >= Capacity) { _next = seq; _last = seq - 1; _playing = false; _waited = 0; _gap = int.MaxValue; }
            if (_last - _next >= Capacity) _next = _last - Capacity + 1;

            int slot = (int)(seq % Capacity);
            _frames[slot] ??= new short[SamplesPerFrame * 2];
            frame.CopyTo(_frames[slot]);
            _seqs[slot] = seq;
            _last = Math.Max(_last, seq);
        }
    }

    /// <summary>Always fills the output, with silence if there is nothing to play.</summary>
    public void Read(Span<short> output)
    {
        lock (_gate)
        {
            int samples = output.Length / 2;
            if (_playing && Level() > _target + _limits.TooMuch) DropToTarget();
            if (!_playing) TryStart(samples);

            _level += (Level() - _level) * 0.02;
            double ratio = _playing ? 1 + Math.Clamp((_level - _target) / _target, -1, 1) * MaxRatioChange : 1;
            for (int i = 0; i < samples; i++)
            {
                for (_fraction += ratio; _fraction >= 1; _fraction--) { _a = _b; _b = NextSource(); }
                output[2 * i] = ToShort(_a.L + (_b.L - _a.L) * _fraction);
                output[2 * i + 1] = ToShort(_a.R + (_b.R - _a.R) * _fraction);
            }

            if (_playing)
            {
                _calm += samples;
                if (_calm >= CalmSamples) { _target = Math.Max(_limits.Min, _target - 5); _calm = 0; }
            }
            else if (_gap < int.MaxValue - samples) _gap += samples;
        }
    }

    void TryStart(int samples)
    {
        if (_last < _next) return;
        _waited += samples;
        // Waiting is bounded, so a sound shorter than the target still plays.
        if (Level() < _target && _waited < _target * Rate / 1000) return;
        // A short gap means the network was late. A long one means nothing was playing.
        if (_gap < UnderrunGapSamples) { _target = Math.Min(_limits.Max, _target + 10); _calm = 0; }
        _playing = true;
        _level = _target;
        if (Level() > _target) DropToTarget();
        _index = SamplesPerFrame;
    }

    void DropToTarget()
    {
        _next = Math.Max(_next, _last + 1 - (long)(_target / FrameMs));
        _index = SamplesPerFrame;
        _level = _target;
    }

    (float L, float R) NextSource()
    {
        if (_index >= SamplesPerFrame) NextFrame();
        float gain = 1;
        if (_concealing)
        {
            if (_concealLeft == 0) gain = 0;
            else gain = _concealLeft-- / (float)ConcealSamples;
        }
        float l = _current[2 * _index] * gain, r = _current[2 * _index + 1] * gain;
        if (_index == 0) { _jumpL = _lastSource.L - l; _jumpR = _lastSource.R - r; _jumpLeft = Continues ? 0 : SmoothSamples; }
        _index++;
        if (_jumpLeft > 0)
        {
            float left = _jumpLeft-- / (float)SmoothSamples;
            l += _jumpL * left; r += _jumpR * left;
        }
        return _lastSource = (l, r);
    }

    /// <summary>The current frame directly follows the one before it.</summary>
    bool Continues { get; set; }
    long _playedSeq = -2;

    void NextFrame()
    {
        _index = 0;
        if (_playing && _next > _last) { _playing = false; _gap = 0; }
        if (!_playing) { Conceal(); return; }

        long seq = _next++;
        _floor = _next;
        int slot = (int)(seq % Capacity);
        if (_seqs[slot] != seq) { Conceal(); return; }
        (_current, _frames[slot]) = (_frames[slot], _current);
        _seqs[slot] = -1;
        Continues = _playedSeq == seq - 1 && !_concealing;
        _playedSeq = seq;
        _concealing = false;
    }

    /// <summary>Repeats the last good frame while fading to silence.</summary>
    void Conceal()
    {
        if (!_concealing) _concealLeft = ConcealSamples;
        _concealing = true;
        Continues = false;
    }

    static short ToShort(double v) => (short)Math.Clamp(Math.Round(v), short.MinValue, short.MaxValue);
}
