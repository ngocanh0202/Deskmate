namespace Connector.Core;

public enum Side { Left, Right }
public static class Sides { public static Side Opposite(this Side s) => s == Side.Left ? Side.Right : Side.Left; }
public readonly record struct PointI(int X, int Y);
/// <summary>Right and Bottom are exclusive.</summary>
public readonly record struct RectI(int Left, int Top, int Right, int Bottom);

/// <summary>The monitors of one machine, in virtual desktop pixels.</summary>
public sealed record ScreenLayout(IReadOnlyList<RectI> Monitors)
{
    public RectI Bounds { get; } = new(
        Monitors.Min(m => m.Left), Monitors.Min(m => m.Top),
        Monitors.Max(m => m.Right), Monitors.Max(m => m.Bottom));

    public bool IsBeyond(Side side, int x) => side == Side.Left ? x < Bounds.Left : x >= Bounds.Right;

    public double FractionY(int y) =>
        Math.Clamp((y - Bounds.Top) / (double)(Bounds.Bottom - Bounds.Top), 0, 1);

    /// <summary>The point where the cursor appears when it comes in through this side.</summary>
    public PointI Entry(Side side, double fractionY)
    {
        int x = side == Side.Left ? Bounds.Left : Bounds.Right - 1;
        int y = Bounds.Top + (int)Math.Round(fractionY * (Bounds.Bottom - Bounds.Top));
        return Nearest(Monitors.Where(m => side == Side.Left ? m.Left == Bounds.Left : m.Right == Bounds.Right), new(x, y));
    }

    /// <summary>Where a cursor nobody is using goes: only its first column of pixels still fits on the screen.</summary>
    public PointI HidingPlace
    {
        get { var m = Monitors.MaxBy(m => m.Right); return new(m.Right - 1, (m.Top + m.Bottom) / 2); }
    }

    /// <summary>Where one more monitor of this size goes: against the monitor at that edge, tops level.</summary>
    public RectI Beside(Side side, int width, int height)
    {
        var m = side == Side.Left ? Monitors.MinBy(m => m.Left) : Monitors.MaxBy(m => m.Right);
        int x = side == Side.Left ? m.Left - width : m.Right;
        return new(x, m.Top, x + width, m.Top + height);
    }

    public PointI Clamp(PointI p) => Nearest(Monitors, p);

    static PointI Nearest(IEnumerable<RectI> monitors, PointI p) => monitors
        .Select(m => new PointI(Math.Clamp(p.X, m.Left, m.Right - 1), Math.Clamp(p.Y, m.Top, m.Bottom - 1)))
        .MinBy(c => Math.Pow(c.X - p.X, 2) + Math.Pow(c.Y - p.Y, 2));
}
