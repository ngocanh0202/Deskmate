using System.Collections.Concurrent;
using System.Diagnostics;
using Connector.Core.Screen;
using SharpGen.Runtime;

namespace Connector.Platform.Screen;

/// <summary>How much a way to the other machine carries.</summary>
/// <param name="Between">At least this long from one picture to the next.</param>
/// <param name="AnswerLimit">No answer for so long means that nobody is there.</param>
/// <param name="Far">Answers take long to come back even when all is well, so more pictures may be on the way.</param>
public sealed record Pace(int MinBits, int MaxBits, int StartBits, TimeSpan Between, TimeSpan AnswerLimit, bool Far)
{
    public static readonly Pace Near = new(2_000_000, 40_000_000, 15_000_000, TimeSpan.Zero, TimeSpan.FromSeconds(5), false);
    /// <summary>Through a tunnel.</summary>
    /// <param name="maxBits">What the tunnel's owner lets through, or what one's plan is worth.</param>
    public static Pace Tunnel(int maxBits) => new(1_000_000, maxBits, 3_000_000, TimeSpan.FromMilliseconds(33), TimeSpan.FromSeconds(20), true);
}

/// <summary>Encodes pictures as they change and hands them over to be sent. When the other side falls behind, pictures are left out rather than queued.
/// It can run more than once, for one connection.</summary>
sealed class PictureSender(Pace pace, bool hardware)
{
    const int Few = 3, Most = 12;
    /// <summary>How often the last picture is sent again, so that the encoder can fill in what it left out while things moved.</summary>
    const int Refinements = 15;
    static readonly TimeSpan Still = TimeSpan.FromMilliseconds(33), Idle = TimeSpan.FromMilliseconds(250);

    readonly BitrateControl _bitrate = new(pace.MinBits, pace.MaxBits, pace.StartBits);
    readonly ConcurrentQueue<long> _unanswered = new();
    readonly AutoResetEvent _answered = new(false);
    double _least = double.MaxValue;
    volatile int _allowed = Few;
    volatile bool _stop, _needsKey;

    public bool IsStopped => _stop;
    /// <summary>The first picture was shown there.</summary>
    public bool IsShowing { get; private set; }
    public int Bits => _bitrate.Bits;
    /// <summary>From taking a picture until the other side said it was shown, in milliseconds.</summary>
    public double DelayMs { get; private set; }
    public string Encoder { get; private set; } = "";
    /// <summary>How many pictures may be on the way.</summary>
    internal int Allowed => _allowed;

    /// <summary>Returns once stopped, or when the other side does not answer any more. Whatever else goes wrong is thrown.</summary>
    /// <param name="send">Returns once the picture is on its way.</param>
    public void Run(IPictureSource source, int width, int height, Action<byte[]> send)
    {
        var encoder = VideoEncoder.Create(source.Gpu, width, height, _bitrate.Bits, hardware);
        try
        {
            int again = Refinements;
            bool key = true;
            long between = (long)(pace.Between.TotalSeconds * Stopwatch.Frequency), due = 0;
            while (!_stop)
            {
                Encoder = encoder.Name;
                if (!WaitForAnswers()) { Stop(); return; }
                try
                {
                    encoder.WaitUntilReady();
                    if (between > 0 && Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), due) is var early && early > TimeSpan.Zero) Thread.Sleep(early);
                    if (source.Wait(again < Refinements ? Still : Idle)) again = 0;
                    else if (_needsKey) { }
                    else if (again++ >= Refinements) continue;
                    if (_stop) return;
                    if (_needsKey) { _needsKey = false; key = true; }
                    long taken = Stopwatch.GetTimestamp();
                    due = Math.Max(due + between, taken - between); // Windows sleeps too long, which must not add up
                    encoder.Bits = _bitrate.Bits;
                    var frame = encoder.Encode(source.Picture, key);
                    key = false;
                    _unanswered.Enqueue(taken);
                    send(frame);
                    _bitrate.Frame(true, Environment.TickCount64);
                }
                catch (Exception e) when (encoder.IsHardware && e is SharpGenException or TimeoutException)
                {
                    Trace.TraceWarning("The graphics card's encoder failed: " + e.Message);
                    encoder.Dispose();
                    encoder = VideoEncoder.Create(source.Gpu, width, height, _bitrate.Bits, hardware: false);
                    key = true;
                }
            }
        }
        finally { encoder.Dispose(); }
    }

    /// <returns>False if the other side stopped answering.</returns>
    bool WaitForAnswers()
    {
        long since = Environment.TickCount64;
        while (_unanswered.Count >= _allowed && !_stop)
        {
            _bitrate.Frame(false, Environment.TickCount64);
            if (!_answered.WaitOne(16) && Environment.TickCount64 - since > pace.AnswerLimit.TotalMilliseconds) return false;
        }
        return true;
    }

    /// <summary>The other side dealt with one picture. Call it in order, from one thread at a time.</summary>
    /// <param name="shown">False if it needs one that a decoder can start at.</param>
    public void Answered(bool shown)
    {
        if (_unanswered.TryDequeue(out long taken))
        {
            double ms = Stopwatch.GetElapsedTime(taken).TotalMilliseconds;
            DelayMs = DelayMs * 0.9 + ms * (DelayMs == 0 ? 1 : 0.1);
            // The shortest delay is what the way itself takes. More than fits in that would only wait somewhere. It may grow, slowly.
            _least = Math.Min(_least * 1.005, ms);
            if (pace.Far) _allowed = Math.Min(Most, Few + (int)(_least / pace.Between.TotalMilliseconds));
        }
        if (!shown) _needsKey = true; else IsShowing = true;
        _answered.Set();
    }

    public void NeedKey() { _needsKey = true; }

    public void Stop() { _stop = true; _answered.Set(); }
}
