using Connector.Platform.Screen;
namespace Connector.Tests;

/// <summary>Drawn pictures only: nothing on the real screen is looked at or changed.</summary>
public sealed class VideoTests
{
    /// <summary>Four coloured quarters, BGRA.</summary>
    static byte[] Picture(int w, int h, params uint[] colours)
    {
        var p = new uint[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) p[y * w + x] = colours[(y < h / 2 ? 0 : 2) + (x < w / 2 ? 0 : 1)] | 0xFF000000;
        return [.. System.Runtime.InteropServices.MemoryMarshal.AsBytes(p.AsSpan())];
    }
    static readonly uint[] First = [0xD02020, 0x20B040, 0x2040D0, 0xF0F0F0], Then = [0x101010, 0xE0C020, 0x808080, 0xB020B0];

    static void AssertShows(byte[] expected, byte[] got, int w, int h)
    {
        foreach (var (x, y) in ((int, int)[])[(w / 4, h / 4), (w * 3 / 4, h / 4), (w / 4, h * 3 / 4), (w * 3 / 4, h * 3 / 4), (4, 4), (w - 5, h - 5)])
            for (int c = 0; c < 3; c++)
            {
                int i = (y * w + x) * 4 + c;
                Assert.True(Math.Abs(expected[i] - got[i]) <= 10, $"At {x},{y} channel {c}: {expected[i]} became {got[i]}");
            }
    }

    [Theory, InlineData(false, 1366, 768), InlineData(false, 1920, 1200), InlineData(true, 1366, 768), InlineData(true, 1920, 1200)]
    public void A_picture_survives_the_trip(bool hardware, int w, int h)
    {
        using var gpu = Gpu.Create(null, software: !hardware);
        if (hardware && !gpu.CanVideo) Assert.Skip("No graphics card here.");
        using var encoder = VideoEncoder.Create(gpu, w, h, 15_000_000, hardware);
        TestContext.Current.SendDiagnosticMessage($"{w}x{h}: {encoder.Name}");
        // A virtual card has no encoder, and then the one in Windows has to do. With a real one it must not go unused unnoticed.
        if (hardware && Environment.GetEnvironmentVariable("CI") is null) Assert.True(encoder.IsHardware);
        using var decoder = new VideoDecoder(gpu, w, h);
        using var from = gpu.NewTexture(w, h); using var to = gpu.NewTexture(w, h);

        int shown = 0, bytes = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        void Send(byte[] picture, int times, bool key = false)
        {
            gpu.Write(from, picture, w, h);
            for (int i = 0; i < times; i++)
            {
                var data = encoder.Encode(from, key && i == 0);
                bytes += data.Length;
                Assert.Equal(shown == 0 || (key && i == 0), VideoEncoder.IsKeyFrame(data));
                if (decoder.Decode(data, to)) shown++;
            }
        }
        var (a, b) = (Picture(w, h, First), Picture(w, h, Then));
        Send(a, 10); AssertShows(a, gpu.Read(to, w, h), w, h);
        encoder.Bits = 4_000_000;
        Send(b, 10); AssertShows(b, gpu.Read(to, w, h), w, h);
        Send(a, 5, key: true); AssertShows(a, gpu.Read(to, w, h), w, h);
        Assert.Equal(25, shown); // each frame comes out at once, none waits for the next
        TestContext.Current.SendDiagnosticMessage($"  {clock.ElapsedMilliseconds / 25.0:F1} ms a frame there and back, {bytes / 25} bytes");
    }

    [Fact]
    public void A_decoder_can_start_again_at_a_key_frame()
    {
        using var gpu = Gpu.Create(null, software: true);
        using var encoder = VideoEncoder.Create(gpu, 1280, 720, 8_000_000, hardware: false);
        using var from = gpu.NewTexture(1280, 720); using var to = gpu.NewTexture(1280, 720);
        var a = Picture(1280, 720, First);
        gpu.Write(from, a, 1280, 720);
        for (int i = 0; i < 5; i++) encoder.Encode(from, false);
        using var late = new VideoDecoder(gpu, 1280, 720);
        for (int i = 0; i < 5; i++) late.Decode(encoder.Encode(from, i == 0), to);
        AssertShows(a, gpu.Read(to, 1280, 720), 1280, 720);
    }
}
