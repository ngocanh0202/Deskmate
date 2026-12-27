using Connector.Core;
using Connector.Core.Screen;
namespace Connector.Tests;

public class ScreenModeTests
{
    [Theory]
    [InlineData(1920, 1200, 1920, 1200), InlineData(1366, 768, 1366, 768), InlineData(3840, 2160, 3840, 2160)]
    [InlineData(2000, 1300, 1920, 1280)] // not in the list: the largest that fits
    [InlineData(800, 600, 1280, 720)] // nothing fits: the smallest, shown smaller
    public void Uses_the_other_screens_own_size_when_it_can(int w, int h, int modeW, int modeH) => Assert.Equal((modeW, modeH), ScreenModes.Choose(w, h));

    [Fact] public void Every_mode_can_be_encoded() => Assert.All(ScreenModes.All, m => Assert.True(m.Width % 2 == 0 && m.Height % 2 == 0 && m.Width <= ScreenModes.MaxWidth && m.Height <= ScreenModes.MaxHeight));

    static readonly ScreenLayout Two = new([new(0, 0, 1920, 1080), new(1920, 300, 3200, 1324)]);
    [Fact] public void Goes_beside_the_monitor_at_that_edge() => Assert.Equal((new RectI(-1366, 0, 0, 768), new RectI(3200, 300, 4566, 1068)), (Two.Beside(Side.Left, 1366, 768), Two.Beside(Side.Right, 1366, 768)));
    [Fact] public void Goes_above_or_below_it_too() => Assert.Equal((new RectI(0, -768, 1366, 0), new RectI(1920, 1324, 3286, 2092)), (Two.Beside(Side.Top, 1366, 768), Two.Beside(Side.Bottom, 1366, 768)));
}

public class ScreenRecordTests
{
    readonly byte[] _key = [.. Enumerable.Repeat((byte)7, 32)];

    [Fact]
    public void Only_the_expected_record_opens()
    {
        using var a = new ScreenRecords(_key); using var other = new ScreenRecords([.. Enumerable.Repeat((byte)8, 32)]);
        var record = a.Seal(ScreenDirection.Picture, 5, [1, 2, 3]);
        Assert.Equal(record.Length - 4, ScreenRecords.Length(record));
        var body = record.AsSpan(4).ToArray();
        Assert.Equal([1, 2, 3], a.Open(ScreenDirection.Picture, 5, body)!);
        Assert.Null(a.Open(ScreenDirection.Picture, 6, body)); // out of order or repeated
        Assert.Null(a.Open(ScreenDirection.Answer, 5, body)); // sent back
        Assert.Null(other.Open(ScreenDirection.Picture, 5, body));
        body[0] ^= 1;
        Assert.Null(a.Open(ScreenDirection.Picture, 5, body));
        Assert.Null(a.Open(ScreenDirection.Picture, 5, [1, 2]));
        Assert.Equal([], a.Open(ScreenDirection.Answer, 0, a.Seal(ScreenDirection.Answer, 0, []).AsSpan(4))!);
    }

    [Theory, InlineData(0u), InlineData(15u), InlineData(uint.MaxValue)]
    public void Impossible_lengths_are_refused(uint n) => Assert.Throws<InvalidDataException>(() => ScreenRecords.Length(BitConverter.GetBytes(n)));
}

public class BitrateControlTests
{
    static void Second(BitrateControl c, ref long now, int sent, int skipped)
    {
        for (int i = 0; i < sent + skipped; i++) c.Frame(i < sent, now + i * 1000 / (sent + skipped));
        now += 1000;
        c.Frame(true, now);
    }

    [Fact]
    public void Gives_way_quickly_and_comes_back_slowly()
    {
        long now = 1000; var c = new BitrateControl(); int start = c.Bits;
        Second(c, ref now, 30, 30);
        int less = c.Bits; Assert.InRange(less, start / 2, start * 8 / 10);
        Second(c, ref now, 60, 0);
        Assert.InRange(c.Bits, less + 1, less * 12 / 10);
        for (int i = 0; i < 60; i++) Second(c, ref now, 10, 50);
        Assert.Equal(2_000_000, c.Bits);
        for (int i = 0; i < 100; i++) Second(c, ref now, 60, 0);
        Assert.Equal(40_000_000, c.Bits);
    }

    [Fact]
    public void One_late_frame_changes_nothing_for_the_worse()
    {
        long now = 1000; var c = new BitrateControl(); int start = c.Bits;
        Second(c, ref now, 59, 1);
        Assert.True(c.Bits >= start);
    }

    [Fact]
    public void A_still_picture_says_nothing_about_the_network()
    {
        long now = 1000; var c = new BitrateControl(); int start = c.Bits;
        for (int i = 0; i < 20; i++) Second(c, ref now, 1, 0);
        Assert.Equal(start, c.Bits);
    }
}
