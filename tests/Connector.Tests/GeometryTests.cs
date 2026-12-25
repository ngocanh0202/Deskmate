using Connector.Core;
namespace Connector.Tests;

public class GeometryTests
{
    static readonly ScreenLayout Two = new([new(-1280, 200, 0, 1224), new(0, 0, 1920, 1080)]);

    [Fact] public void Bounds_cover_all() => Assert.Equal(new RectI(-1280, 0, 1920, 1224), Two.Bounds);

    [Fact]
    public void Only_outer_edge_counts()
    {
        Assert.False(Two.IsBeyond(Side.Left, -1));
        Assert.False(Two.IsBeyond(Side.Left, -1280));
        Assert.True(Two.IsBeyond(Side.Left, -1281));
        Assert.False(Two.IsBeyond(Side.Right, 1919));
        Assert.True(Two.IsBeyond(Side.Right, 1920));
    }

    [Fact] public void Entry_avoids_dead_area() => Assert.Equal(new PointI(-1280, 200), Two.Entry(Side.Left, 0.0));
    [Fact] public void Entry_right_uses_last_pixel() => Assert.Equal(new PointI(1919, 1079), Two.Entry(Side.Right, 1.0));
    [Fact] public void Clamp_moves_to_nearest_monitor() => Assert.Equal(new PointI(-1000, 200), Two.Clamp(new(-1000, 100)));
    [Fact] public void Clamp_keeps_points_on_a_monitor() => Assert.Equal(new PointI(5, 5), Two.Clamp(new(5, 5)));
}
