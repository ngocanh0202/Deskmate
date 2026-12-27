using Connector.Core;
namespace Connector.Tests;

public class MachineMapTests
{
    static readonly ScreenLayout Pc = new([new(0, 0, 1920, 1080)]), Small = new([new(0, 0, 1366, 768)]), Tall = new([new(0, 0, 1080, 1920)]), Wide = new([new(0, 0, 7680, 1440)]);

    static bool Overlap(MapBox a, MapBox b) => a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    public static TheoryData<ScreenLayout?, ScreenLayout?, ScreenLayout?> Machines => new() { { Pc, Small, null }, { Pc, null, null }, { Pc, Tall, Wide }, { Wide, Small, Tall }, { Tall, Wide, Small }, { null, null, null } };

    [Theory, MemberData(nameof(Machines))]
    public void Everything_fits_and_nothing_overlaps(ScreenLayout? pc, ScreenLayout? first, ScreenLayout? second)
    {
        var map = new MachineMap(440, 260, pc, [first, second]);
        foreach (var side in Enum.GetValues<Side>())
            for (int m = 0; m < 2; m++)
            {
                var box = map.Place(m, side);
                Assert.True(box.X >= 0 && box.Y >= 0 && box.X + box.Width <= 440 && box.Y + box.Height <= 260, $"{side} {box}");
                Assert.False(Overlap(box, map.Center));
                Assert.True(box.Width >= 20 && box.Height >= 20, $"{box}");
                foreach (var other in Enum.GetValues<Side>()) if (other != side) Assert.False(Overlap(box, map.Place(1 - m, other)));
            }
    }

    [Fact]
    public void Boxes_have_the_shape_of_the_screens()
    {
        var map = new MachineMap(440, 260, Pc, [Small]);
        var box = map.Place(0, Side.Left);
        Assert.Equal(1366 / 768.0, box.Width / box.Height, 2);
        Assert.Equal(1366 / 1920.0, box.Width / map.Center.Width, 2);
    }

    [Theory, InlineData(Side.Left), InlineData(Side.Right), InlineData(Side.Top), InlineData(Side.Bottom)]
    public void A_box_dropped_at_a_side_is_at_that_side(Side side)
    {
        var map = new MachineMap(440, 260, Pc, [Small]);
        var b = map.Place(0, side);
        Assert.Equal(side, map.SideAt(b.X + b.Width / 2 + 9, b.Y + b.Height / 2 - 9));
    }

    [Fact]
    public void A_box_dropped_on_this_machine_goes_nowhere()
    {
        var map = new MachineMap(440, 260, Pc, [Small]);
        Assert.Null(map.SideAt(map.Center.X + map.Center.Width / 2 + 5, map.Center.Y + map.Center.Height / 2));
    }
}
