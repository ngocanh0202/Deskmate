namespace Connector.Core;

public enum Side { Left, Right, Top, Bottom }
public static class Sides
{
    public static Side Opposite(this Side s) => s switch { Side.Left => Side.Right, Side.Right => Side.Left, Side.Top => Side.Bottom, _ => Side.Top };
    public static bool IsUpright(this Side s) => s is Side.Left or Side.Right;
}
public readonly record struct PointI(int X, int Y);
/// <summary>Right and Bottom are exclusive.</summary>
public readonly record struct RectI(int Left, int Top, int Right, int Bottom);

/// <summary>The monitors of one machine, in virtual desktop pixels.</summary>
public sealed record ScreenLayout(IReadOnlyList<RectI> Monitors)
{
    public RectI Bounds { get; } = new(
        Monitors.Min(m => m.Left), Monitors.Min(m => m.Top),
        Monitors.Max(m => m.Right), Monitors.Max(m => m.Bottom));

    /// <summary>How far a point is past this edge. 0 is the last pixel before it, less is inside.
    /// Left and right are the outermost edges of all monitors. Monitors side by side often differ in height, so each has its own top and bottom.</summary>
    public int Past(Side side, PointI p) => side switch
    {
        Side.Left => Bounds.Left - p.X,
        Side.Right => p.X - (Bounds.Right - 1),
        Side.Top => Column(p.X).Min(m => m.Top) - p.Y,
        _ => p.Y - (Column(p.X).Max(m => m.Bottom) - 1),
    };

    /// <summary>The monitors above and below each other here, or the nearest one.</summary>
    IReadOnlyList<RectI> Column(int x)
    {
        List<RectI> here = [.. Monitors.Where(m => x >= m.Left && x < m.Right)];
        return here.Count > 0 ? here : [Monitors.MinBy(m => Math.Abs(x - Math.Clamp(x, m.Left, m.Right - 1)))];
    }

    /// <summary>Where a point is along an edge, from 0 to 1.</summary>
    public double Fraction(Side side, PointI p) => Math.Clamp(side.IsUpright()
        ? (p.Y - Bounds.Top) / (double)(Bounds.Bottom - Bounds.Top)
        : (p.X - Bounds.Left) / (double)(Bounds.Right - Bounds.Left), 0, 1);

    /// <summary>The point where the cursor appears when it comes in through this side.</summary>
    public PointI Entry(Side side, double fraction)
    {
        if (side.IsUpright())
        {
            int y = Bounds.Top + (int)Math.Round(fraction * (Bounds.Bottom - Bounds.Top));
            return side == Side.Left ? Nearest(Monitors.Where(m => m.Left == Bounds.Left), new(Bounds.Left, y))
                : Nearest(Monitors.Where(m => m.Right == Bounds.Right), new(Bounds.Right - 1, y));
        }
        int x = Bounds.Left + (int)Math.Round(fraction * (Bounds.Right - Bounds.Left));
        var column = Column(x);
        var at = side == Side.Top ? column.MinBy(m => m.Top) : column.MaxBy(m => m.Bottom);
        return new(Math.Clamp(x, at.Left, at.Right - 1), side == Side.Top ? at.Top : at.Bottom - 1);
    }

    /// <summary>Where a cursor nobody is using goes: only its first column of pixels still fits on the screen.</summary>
    public PointI HidingPlace
    {
        get { var m = Monitors.MaxBy(m => m.Right); return new(m.Right - 1, (m.Top + m.Bottom) / 2); }
    }

    /// <summary>Where one more monitor of this size goes: against the monitor at that edge, tops or left sides level.</summary>
    public RectI Beside(Side side, int width, int height)
    {
        var (x, y) = side switch
        {
            Side.Left => (Monitors.Min(m => m.Left) - width, Monitors.MinBy(m => m.Left).Top),
            Side.Right => (Monitors.Max(m => m.Right), Monitors.MaxBy(m => m.Right).Top),
            Side.Top => (Monitors.MinBy(m => m.Top).Left, Monitors.Min(m => m.Top) - height),
            _ => (Monitors.MaxBy(m => m.Bottom).Left, Monitors.Max(m => m.Bottom)),
        };
        return new(x, y, x + width, y + height);
    }

    public PointI Clamp(PointI p) => Nearest(Monitors, p);

    static PointI Nearest(IEnumerable<RectI> monitors, PointI p) => monitors
        .Select(m => new PointI(Math.Clamp(p.X, m.Left, m.Right - 1), Math.Clamp(p.Y, m.Top, m.Bottom - 1)))
        .MinBy(c => Math.Pow(c.X - p.X, 2) + Math.Pow(c.Y - p.Y, 2));
}
