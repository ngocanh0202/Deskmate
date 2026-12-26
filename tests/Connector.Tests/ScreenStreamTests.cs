using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Connector.Core.Screen;
using Connector.Platform.Screen;
using Vortice.Direct3D11;
namespace Connector.Tests;

/// <summary>A drawn picture of one colour, which changes when told to.</summary>
sealed class DrawnSource(int width, int height) : IPictureSource
{
    readonly ConcurrentQueue<uint> _next = new([0x204060u]);
    ID3D11Texture2D? _texture;
    public Func<uint>? Always;
    public volatile bool Broken;
    public Gpu Gpu { get; } = Gpu.Create(null, software: true);
    public void Draw(uint colour) => _next.Enqueue(colour);
    public ID3D11Texture2D Picture => _texture ??= Gpu.NewTexture(width, height);
    public bool Wait(TimeSpan limit)
    {
        if (Broken) throw new PictureLostException("Told to.");
        if (!_next.TryDequeue(out uint colour)) { Thread.Sleep(Always is null ? limit : TimeSpan.FromMilliseconds(5)); if (Always is null) return false; colour = Always(); }
        var pixels = new uint[width * height]; pixels.AsSpan().Fill(colour | 0xFF000000);
        Gpu.Write(Picture, [.. System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan())], width, height);
        return true;
    }
    public void Dispose() { _texture?.Dispose(); Gpu.Dispose(); }
}

sealed class SeenPictures(int width, int height) : IPictureTarget
{
    public Gpu Gpu { get; } = Gpu.Create(null, software: true);
    ID3D11Texture2D? _texture;
    public int Count; public volatile uint Colour; public int SlowMs;
    public ID3D11Texture2D Picture => _texture ??= Gpu.NewTexture(width, height);
    public void Show() { Colour = BitConverter.ToUInt32(Gpu.Read(Picture, width, height), (height / 2 * width + width / 2) * 4) & 0xFFFFFF; Interlocked.Increment(ref Count); Thread.Sleep(SlowMs); }
    public void Dispose() { _texture?.Dispose(); Gpu.Dispose(); }
    public bool Shows(uint colour) => Enumerable.Range(0, 3).All(i => Math.Abs((int)(Colour >> i * 8 & 0xFF) - (int)(colour >> i * 8 & 0xFF)) <= 10);
}

public sealed class ScreenStreamTests
{
    const int W = 1280, H = 720;
    readonly byte[] _key = [.. Enumerable.Repeat((byte)3, 32)];
    readonly DrawnSource _source = new(W, H);
    readonly SeenPictures _seen = new(W, H);
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
    static async Task Until(Func<bool> ok, int seconds = 10)
    {
        for (var end = DateTime.UtcNow.AddSeconds(seconds); !ok(); await Task.Delay(20, Ct)) Assert.True(DateTime.UtcNow < end, "It did not happen in time.");
    }
    ScreenViewer View(int port, byte[]? key = null) => new(port, key ?? _key, IPAddress.Loopback, W, H, _seen);
    ScreenStreamer Stream(int port) => new(new(IPAddress.Loopback, port), _key, W, H, () => _source, hardware: false);

    [Fact]
    public async Task What_is_drawn_is_shown_and_then_it_rests()
    {
        int port = FreePort();
        using var viewer = View(port); using var streamer = Stream(port);
        await Until(() => _seen.Shows(0x204060));
        _source.Draw(0xC08040); await Until(() => _seen.Shows(0xC08040));
        int count = 0; // the last picture is sent a few more times, to get sharp; on a busy machine that takes a while
        for (int i = 0; i < 20 && count != _seen.Count; i++) { count = _seen.Count; await Task.Delay(500, Ct); }
        Assert.InRange(count, 3, 60);
        await Task.Delay(600, Ct); Assert.Equal(count, _seen.Count);
        _source.Draw(0x10D010); await Until(() => _seen.Shows(0x10D010));
    }

    [Fact]
    public async Task One_that_ended_at_once_still_says_so()
    {
        int port = FreePort();
        using var viewer = View(port);
        using var streamer = new ScreenStreamer(new(IPAddress.Loopback, port), _key, W, H, () => throw new PictureLostException("Not there."), hardware: false);
        await Until(() => streamer.HasEnded); // nobody listened to Ended
    }

    [Fact]
    public async Task Somebody_else_connecting_first_does_not_get_in_the_way()
    {
        int port = FreePort();
        using var viewer = View(port);
        using var silent = new TcpClient(); await silent.ConnectAsync(IPAddress.Loopback, port, Ct);
        using var wrong = new TcpClient(); await wrong.ConnectAsync(IPAddress.Loopback, port, Ct);
        using (var other = new ScreenRecords([.. Enumerable.Repeat((byte)4, 32)])) await wrong.GetStream().WriteAsync(other.Seal(ScreenDirection.Picture, 0, []), Ct);
        using var streamer = Stream(port);
        await Until(() => _seen.Shows(0x204060));
    }

    [Fact]
    public async Task A_slow_machine_gets_fewer_pictures_not_older_ones()
    {
        int port = FreePort(); uint n = 0; long drawn = 0;
        _seen.SlowMs = 60;
        using var viewer = View(port); using var streamer = Stream(port);
        await Until(() => _seen.Count > 0);
        _source.Always = () => { Interlocked.Exchange(ref drawn, Environment.TickCount64); return n++ % 2 == 0 ? 0x303030u : 0x909090u; };
        int bits = streamer.Bits;
        await Until(() => streamer.Bits < bits);
        _source.Always = null; _source.Draw(0xE01010);
        long t = Environment.TickCount64;
        await Until(() => _seen.Shows(0xE01010));
        Assert.InRange(Environment.TickCount64 - t, 0, 1200); // a queue would take far longer
    }

    [Fact]
    public async Task Both_sides_hear_when_it_ends()
    {
        int port = FreePort(); int viewerEnded = 0, streamerEnded = 0;
        using var viewer = View(port); viewer.Ended += () => Interlocked.Increment(ref viewerEnded);
        using var streamer = Stream(port); streamer.Ended += () => Interlocked.Increment(ref streamerEnded);
        await Until(() => _seen.Count > 0);
        Assert.Equal((0, 0), (viewerEnded, streamerEnded));
        _source.Broken = true;
        await Until(() => (viewerEnded, streamerEnded) == (1, 1));
        streamer.Dispose(); viewer.Dispose();
        Assert.Equal((1, 1), (viewerEnded, streamerEnded));
    }

    [Fact]
    public async Task Nobody_there_ends_it_too()
    {
        int ended = 0;
        using var streamer = Stream(FreePort()); streamer.Ended += () => Interlocked.Increment(ref ended);
        await Until(() => ended == 1);
    }
}
