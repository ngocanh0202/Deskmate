using Connector.Core;
namespace Connector.Tests;

public class GeometryTests
{
    static readonly ScreenLayout Two = new([new(-1280, 200, 0, 1224), new(0, 0, 1920, 1080)]);

    [Fact] public void Bounds_cover_all() => Assert.Equal(new RectI(-1280, 0, 1920, 1224), Two.Bounds);

    [Theory]
    [InlineData(Side.Left, -1, 540, false), InlineData(Side.Left, -1280, 540, false), InlineData(Side.Left, -1281, 540, true)]
    [InlineData(Side.Right, 1919, 540, false), InlineData(Side.Right, 1920, 540, true)]
    public void Only_the_outer_edge_counts_at_the_sides(Side side, int x, int y, bool beyond) => Assert.Equal(beyond, Two.Past(side, new(x, y)) > 0);

    [Theory]
    [InlineData(Side.Top, 100, 0, 0), InlineData(Side.Top, 100, -5, 5), InlineData(Side.Top, -100, 200, 0), InlineData(Side.Top, -100, 190, 10)]
    [InlineData(Side.Bottom, 100, 1079, 0), InlineData(Side.Bottom, 100, 1080, 1), InlineData(Side.Bottom, -100, 1080, -143), InlineData(Side.Bottom, -100, 1224, 1)]
    [InlineData(Side.Top, 5000, -5, 5)] // past a corner
    public void Each_monitor_has_its_own_top_and_bottom_edge(Side side, int x, int y, int past) => Assert.Equal(past, Two.Past(side, new(x, y)));

    [Fact]
    public void The_edge_between_monitors_on_top_of_each_other_does_not_count()
    {
        var stacked = new ScreenLayout([new(0, 0, 1920, 1080), new(200, -900, 1800, 0)]);
        Assert.True(stacked.Past(Side.Top, new(960, -1)) < 0);
        Assert.Equal(1, stacked.Past(Side.Top, new(100, -1))); // nothing above here
    }

    [Theory, InlineData(Side.Top, 0.0, -1280, 200), InlineData(Side.Top, 0.5, 320, 0), InlineData(Side.Bottom, 0.0, -1280, 1223), InlineData(Side.Bottom, 1.0, 1919, 1079)]
    public void Entry_from_above_or_below_lands_on_the_monitor_there(Side side, double fraction, int x, int y) => Assert.Equal(new PointI(x, y), Two.Entry(side, fraction));

    [Fact]
    public void Entry_lands_on_a_monitor_when_there_is_a_gap()
    {
        var gap = new ScreenLayout([new(0, 0, 100, 100), new(300, 50, 400, 150)]);
        Assert.Equal(new PointI(300, 50), gap.Entry(Side.Top, 0.6));
    }

    [Theory, InlineData(Side.Left, 0.5), InlineData(Side.Top, 0.25)]
    public void The_place_along_an_edge_is_a_share_of_its_length(Side side, double expected) =>
        Assert.Equal(expected, new ScreenLayout([new(0, 0, 1000, 800)]).Fraction(side, new(250, 400)));

    [Fact] public void Opposites() => Assert.Equal([Side.Right, Side.Left, Side.Bottom, Side.Top], new[] { Side.Left, Side.Right, Side.Top, Side.Bottom }.Select(x => x.Opposite()));

    [Fact] public void Entry_avoids_dead_area() => Assert.Equal(new PointI(-1280, 200), Two.Entry(Side.Left, 0.0));
    [Fact] public void Entry_right_uses_last_pixel() => Assert.Equal(new PointI(1919, 1079), Two.Entry(Side.Right, 1.0));
    [Fact] public void Clamp_moves_to_nearest_monitor() => Assert.Equal(new PointI(-1000, 200), Two.Clamp(new(-1000, 100)));
    [Fact] public void Clamp_keeps_points_on_a_monitor() => Assert.Equal(new PointI(5, 5), Two.Clamp(new(5, 5)));
}
