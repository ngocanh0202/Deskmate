using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Connector.Core.Screen;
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
    static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(5);

    readonly TcpClient _tcp = new() { NoDelay = true };
    readonly ScreenRecords _records;
    readonly PictureSender _pictures;
    readonly Thread _thread;
    volatile bool _over;
    int _ended;

    public ScreenStreamer(IPEndPoint viewer, byte[] key, int width, int height, Func<IPictureSource> open, bool hardware = true)
    {
        _records = new(key);
        _pictures = new(Pace.Near, hardware);
        _thread = new(() =>
        {
            try { Run(viewer, width, height, open); }
            catch (Exception e) { if (!_pictures.IsStopped) Trace.TraceWarning("Second screen: " + e); } // whatever it was, the owner starts anew
            finally { _tcp.Dispose(); _over = true; End(); }
        }) { IsBackground = true, Name = "Screen", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>It stopped. That can be before anyone could listen to <see cref="Ended"/>.</summary>
    public bool HasEnded => _over;
    /// <summary>It stopped by itself. Raised once, on a background thread, and not after <see cref="Dispose"/>.</summary>
    public event Action? Ended;
    /// <summary>The first picture was shown there.</summary>
    public bool IsShowing => _pictures.IsShowing;
    public int Bits => _pictures.Bits;
    /// <summary>From taking a picture until the other side said it was shown, in milliseconds.</summary>
    public double DelayMs => _pictures.DelayMs;
    public string Encoder => _pictures.Encoder;

    void Run(IPEndPoint viewer, int width, int height, Func<IPictureSource> open)
    {
        using (var limit = new CancellationTokenSource(ConnectLimit)) _tcp.ConnectAsync(viewer, limit.Token).AsTask().GetAwaiter().GetResult();
        var stream = _tcp.GetStream();
        ulong number = 0;
        stream.Write(_records.Seal(ScreenDirection.Picture, number++, [])); // says who we are
        new Thread(() => ReadAnswers(stream)) { IsBackground = true, Name = "Screen answers" }.Start();

        using var source = open();
        _pictures.Run(source, width, height, frame => stream.Write(_records.Seal(ScreenDirection.Picture, number++, frame)));
    }

    void ReadAnswers(Stream stream)
    {
        try
        {
            for (ulong n = 0; ScreenWire.Read(stream, _records, ScreenDirection.Answer, n) is { } answer; n++) _pictures.Answered(answer.Length == 0);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ObjectDisposedException or System.Security.Cryptography.CryptographicException) { }
        _pictures.Stop(); // nobody is looking any more
    }

    void End() { if (Interlocked.Exchange(ref _ended, 1) == 0) Ended?.Invoke(); }

    public void Dispose()
    {
        Interlocked.Exchange(ref _ended, 1);
        _pictures.Stop();
        _tcp.Dispose();
        if (Thread.CurrentThread != _thread) _thread.Join(5000);
    }
}
