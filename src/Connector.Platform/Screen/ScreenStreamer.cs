using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Connector.Core.Screen;
using SharpGen.Runtime;
using Vortice.Direct3D11;

namespace Connector.Platform.Screen;

/// <summary>The monitor is gone, or it has another size or graphics card now.</summary>
public sealed class PictureLostException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Something whose picture changes. Used from one thread.</summary>
public interface IPictureSource : IDisposable
{
    Gpu Gpu { get; }
    /// <summary>The latest picture, in BGRA.</summary>
    ID3D11Texture2D Picture { get; }
    /// <returns>True once <see cref="Picture"/> changed.</returns>
    /// <exception cref="PictureLostException"/>
    bool Wait(TimeSpan limit);
}

/// <summary>Records on a stream, numbered on each side.</summary>
static class ScreenWire
{
    /// <returns>Null when the stream ends.</returns>
    /// <exception cref="InvalidDataException">Not sealed by the other side, or out of order.</exception>
    public static byte[]? Read(Stream s, ScreenRecords records, ScreenDirection direction, ulong number)
    {
        var head = new byte[4];
        if (s.ReadAtLeast(head, 4, throwOnEndOfStream: false) < 4) return null;
        var body = new byte[ScreenRecords.Length(head)];
        if (s.ReadAtLeast(body, body.Length, throwOnEndOfStream: false) < body.Length) return null;
        return records.Open(direction, number, body) ?? throw new InvalidDataException("Not the expected record.");
    }
}

/// <summary>Sends pictures to a <see cref="ScreenViewer"/> as they change. When that falls behind, pictures are left out rather than queued.</summary>
public sealed class ScreenStreamer : IDisposable
{
    const int MostUnanswered = 3;
    /// <summary>How often the last picture is sent again, so that the encoder can fill in what it left out while things moved.</summary>
    const int Refinements = 15;
    static readonly TimeSpan Still = TimeSpan.FromMilliseconds(33), Idle = TimeSpan.FromMilliseconds(250), ConnectLimit = TimeSpan.FromSeconds(5), AnswerLimit = TimeSpan.FromSeconds(5);

    readonly TcpClient _tcp = new() { NoDelay = true };
    readonly ScreenRecords _records;
    readonly BitrateControl _bitrate = new();
    readonly ConcurrentQueue<long> _unanswered = new();
    readonly AutoResetEvent _answered = new(false);
    readonly Thread _thread;
    volatile bool _stop, _needsKey, _over;
    int _ended;

    public ScreenStreamer(IPEndPoint viewer, byte[] key, int width, int height, Func<IPictureSource> open, bool hardware = true)
    {
        _records = new(key);
        _thread = new(() =>
        {
            try { Run(viewer, width, height, open, hardware); }
            catch (Exception e) { if (!_stop) Trace.TraceWarning("Second screen: " + e); } // whatever it was, the owner starts anew
            finally { _tcp.Dispose(); _over = true; End(); }
        }) { IsBackground = true, Name = "Screen", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>It stopped. That can be before anyone could listen to <see cref="Ended"/>.</summary>
    public bool HasEnded => _over;
    /// <summary>It stopped by itself. Raised once, on a background thread, and not after <see cref="Dispose"/>.</summary>
    public event Action? Ended;
    /// <summary>The first picture was shown there.</summary>
    public bool IsShowing { get; private set; }
    public int Bits => _bitrate.Bits;
    /// <summary>From taking a picture until the other side said it was shown, in milliseconds.</summary>
    public double DelayMs { get; private set; }
    public string Encoder { get; private set; } = "";

    void Run(IPEndPoint viewer, int width, int height, Func<IPictureSource> open, bool hardware)
    {
        using (var limit = new CancellationTokenSource(ConnectLimit)) _tcp.ConnectAsync(viewer, limit.Token).AsTask().GetAwaiter().GetResult();
        var stream = _tcp.GetStream();
        ulong number = 0;
        stream.Write(_records.Seal(ScreenDirection.Picture, number++, [])); // says who we are
        new Thread(() => ReadAnswers(stream)) { IsBackground = true, Name = "Screen answers" }.Start();

        using var source = open();
        var encoder = VideoEncoder.Create(source.Gpu, width, height, _bitrate.Bits, hardware);
        try
        {
            int again = Refinements;
            bool key = true;
            while (!_stop)
            {
                Encoder = encoder.Name;
                if (!WaitForAnswers()) return;
                try
                {
                    encoder.WaitUntilReady();
                    if (source.Wait(again < Refinements ? Still : Idle)) again = 0;
                    else if (_needsKey) { }
                    else if (again++ >= Refinements) continue;
                    if (_stop) return;
                    if (_needsKey) { _needsKey = false; key = true; }
                    long taken = Stopwatch.GetTimestamp();
                    encoder.Bits = _bitrate.Bits;
                    var frame = encoder.Encode(source.Picture, key);
                    key = false;
                    _unanswered.Enqueue(taken);
                    stream.Write(_records.Seal(ScreenDirection.Picture, number++, frame));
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
        while (_unanswered.Count >= MostUnanswered && !_stop)
        {
            _bitrate.Frame(false, Environment.TickCount64);
            if (!_answered.WaitOne(16) && Environment.TickCount64 - since > AnswerLimit.TotalMilliseconds) return false;
        }
        return true;
    }

    void ReadAnswers(Stream stream)
    {
        try
        {
            for (ulong n = 0; ScreenWire.Read(stream, _records, ScreenDirection.Answer, n) is { } answer; n++)
            {
                if (_unanswered.TryDequeue(out long taken)) DelayMs = DelayMs * 0.9 + Stopwatch.GetElapsedTime(taken).TotalMilliseconds * (DelayMs == 0 ? 1 : 0.1);
                if (answer.Length > 0) _needsKey = true; else IsShowing = true;
                _answered.Set();
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ObjectDisposedException or System.Security.Cryptography.CryptographicException) { }
        _stop = true; // nobody is looking any more
        _answered.Set();
    }

    void End() { if (Interlocked.Exchange(ref _ended, 1) == 0) Ended?.Invoke(); }

    public void Dispose()
    {
        Interlocked.Exchange(ref _ended, 1);
        _stop = true;
        _tcp.Dispose();
        _answered.Set();
        if (Thread.CurrentThread != _thread) _thread.Join(5000);
    }
}
