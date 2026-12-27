using Connector.Core;
namespace Connector.Tests;

public class MessageCodecTests
{
    static readonly byte[] B32 = [.. Enumerable.Range(0, 32).Select(i => (byte)i)];

    public static TheoryData<ControlMessage> All =>
    [
        new Hello(1, "Máy của Ánh"), new LayoutMsg([new(-1280, 200, 0, 1224), new(0, 0, 1920, 1080)]),
        new DevicesMsg(new(["Chuột"], [], ["Loa", "Tai nghe"])), new ControlAllowed(true), new AdminWindowActive(false),
        new AudioStart(B32), new AudioStop(), new Ping(),
        new PairCommit(B32), new PairNonce(B32), new PairConfirm(true),
        new MouseMoveTo(-5, 70000), new MouseButtonMsg(MouseButton.X2, true), new MouseWheel(-120, true),
        new KeyMsg(0x1D, true, false), new ReleaseAll(),
        new ClipboardStart(ClipboardKind.Image, 123456), new ClipboardPart([1, 2, 3]),
        new FilesOffer(long.MinValue + 5), new FilesWanted(7, -8), new FilesHello(9, 0),
        new MicrophoneStart(B32), new MicrophoneStop(), new MicrophoneReady(true),
        new ScreenStart(B32, 1920, 1200), new ScreenReady(false), new ScreenStop(),
        new TabGrabbed(), new TabCarry(), new TabOpen("msedge", "https://example.com/tìm?a=1"), new TabOpened(true),
        new RemoteInfo(true, "https://example.com/00112233445566778899aabbccddeeff"), new RemoteInfo(false, ""), new RemoteScreen(1366, 768),
    ];

    static ControlMessage RoundTrip(ControlMessage m) => MessageCodec.Decode(MessageCodec.Encode(m).AsSpan(2));

    [Theory, MemberData(nameof(All))]
    public void Every_message_round_trips(ControlMessage m)
    {
        var back = RoundTrip(m);
        Assert.IsType(m.GetType(), back);
        Assert.Equal(MessageCodec.Encode(m), MessageCodec.Encode(back));
    }

    [Theory, InlineData(0, 1080), InlineData(1920, -2), InlineData(1921, 1080), InlineData(9000, 1080)]
    public void Impossible_screens_are_rejected(int width, int height) => Assert.Throws<InvalidDataException>(() => RoundTrip(new ScreenStart(B32, width, height)));
    [Theory, InlineData(0, 1080), InlineData(1921, 1080), InlineData(9000, 1080)]
    public void Impossible_remote_screens_are_rejected(int width, int height) => Assert.Throws<InvalidDataException>(() => RoundTrip(new RemoteScreen(width, height)));

    [Fact] public void Vietnamese_names_survive() => Assert.Equal("Máy của Ánh", ((Hello)RoundTrip(new Hello(1, "Máy của Ánh"))).MachineName);
    [Fact] public void Key_fields_survive() => Assert.Equal(new KeyMsg(0x1D, true, false), RoundTrip(new KeyMsg(0x1D, true, false)));

    [Theory, MemberData(nameof(All))]
    public void Truncated_or_padded_bodies_are_rejected(ControlMessage m)
    {
        var frame = MessageCodec.Encode(m)[2..];
        Assert.Throws<InvalidDataException>(() => MessageCodec.Decode([.. frame, 0]));
        Assert.Throws<InvalidDataException>(() => MessageCodec.Decode(frame.AsSpan(0, frame.Length - 1)));
    }

    [Fact] public void Unknown_type_is_rejected() => Assert.Throws<InvalidDataException>(() => MessageCodec.Decode([250]));

    [Fact]
    public void Huge_list_count_is_rejected()
    {
        var f = MessageCodec.Encode(new LayoutMsg([new(0, 0, 1, 1)]))[2..];
        f[1] = 255; f[2] = 255;
        Assert.Throws<InvalidDataException>(() => MessageCodec.Decode(f));
    }

    [Fact]
    public void Layouts_that_cannot_exist_are_rejected()
    {
        Assert.Throws<InvalidDataException>(() => RoundTrip(new LayoutMsg([])));
        Assert.Throws<InvalidDataException>(() => RoundTrip(new LayoutMsg([new(10, 0, 10, 5)])));
        Assert.Throws<InvalidDataException>(() => RoundTrip(new LayoutMsg([new(int.MinValue, 0, int.MaxValue, 5)])));
    }

    [Fact]
    public void Random_bytes_only_ever_throw_InvalidData()
    {
        var rng = new Random(1);
        for (int i = 0; i < 10_000; i++)
        {
            var b = new byte[rng.Next(0, 80)];
            rng.NextBytes(b);
            if (b.Length > 0) b[0] %= 24;
            try { MessageCodec.Decode(b); } catch (InvalidDataException) { }
        }
    }

    [Fact]
    public async Task Stream_reading_handles_ends_and_limits()
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] two = [.. MessageCodec.Encode(new Ping()), .. MessageCodec.Encode(new KeyMsg(30, false, true))];
        var s = new MemoryStream(two);
        Assert.IsType<Ping>(await MessageCodec.ReadAsync(s, ct));
        Assert.Equal(new KeyMsg(30, false, true), await MessageCodec.ReadAsync(s, ct));
        Assert.Null(await MessageCodec.ReadAsync(s, ct));
        await Assert.ThrowsAsync<InvalidDataException>(() => MessageCodec.ReadAsync(new MemoryStream(two[..^1][3..]), ct));
        await Assert.ThrowsAsync<InvalidDataException>(() => MessageCodec.ReadAsync(new MemoryStream([255, 255, 1]), ct));
    }
}
