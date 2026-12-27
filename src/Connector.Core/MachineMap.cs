namespace Connector.Core;

public readonly record struct MapBox(double X, double Y, double Width, double Height);

/// <summary>A drawing of this machine with others around it, one at each side, in an area of this size.</summary>
public sealed class MachineMap
{
    const double Gap = 8, Smallest = 24;
    readonly (double Width, double Height)[] _sizes;

    /// <param name="machines">The monitors of each machine. Null while not known yet.</param>
    public MachineMap(double width, double height, ScreenLayout? pc, IReadOnlyList<ScreenLayout?> machines)
    {
        var (w, h) = Size(pc);
        // No box is larger than this machine's either way, so boxes at two sides never meet at the corner.
        var real = machines.Select(Size).Select(m => (m, Math.Min(1, Math.Min(w / m.Width, h / m.Height)))).Select(m => (m.m.Width * m.Item2, m.m.Height * m.Item2)).ToArray();
        double scale = Math.Min(width / w, height / h) / 2;
        (double Width, double Height) Drawn((double, double) s) => (Math.Max(Smallest, s.Item1 * scale), Math.Max(Smallest, s.Item2 * scale));
        while (true)
        {
            var center = Drawn((w, h));
            _sizes = [.. real.Select(Drawn)];
            Center = new((width - center.Width) / 2, (height - center.Height) / 2, center.Width, center.Height);
            double wide = _sizes.Select(s => s.Width).DefaultIfEmpty().Max(), high = _sizes.Select(s => s.Height).DefaultIfEmpty().Max();
            if ((Center.X >= wide + Gap && Center.Y >= high + Gap) || scale < 1e-4) break;
            scale *= 0.98;
        }
    }

    static (double Width, double Height) Size(ScreenLayout? s) => s is { Bounds: var b } ? (b.Right - b.Left, b.Bottom - b.Top) : (1920, 1080);

    public MapBox Center { get; }

    public MapBox Place(int machine, Side side)
    {
        var (w, h) = _sizes[machine];
        double x = Center.X + (Center.Width - w) / 2, y = Center.Y + (Center.Height - h) / 2;
        return side switch
        {
            Side.Left => new(Center.X - Gap - w, y, w, h),
            Side.Right => new(Center.X + Center.Width + Gap, y, w, h),
            Side.Top => new(x, Center.Y - Gap - h, w, h),
            _ => new(x, Center.Y + Center.Height + Gap, w, h),
        };
    }

    /// <summary>The side a box is at when its middle is here. Null when it is on this machine.</summary>
    public Side? SideAt(double x, double y)
    {
        double dx = (x - Center.X - Center.Width / 2) / Center.Width, dy = (y - Center.Y - Center.Height / 2) / Center.Height;
        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) < 0.4) return null;
        return Math.Abs(dx) >= Math.Abs(dy) ? dx < 0 ? Side.Left : Side.Right : dy < 0 ? Side.Top : Side.Bottom;
    }
}
