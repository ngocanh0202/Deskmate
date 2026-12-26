namespace Connector.Core.Screen;

/// <summary>The sizes an extra monitor can have. They are written into the driver's settings when it is installed, which needs an admin, so the list has to do for any laptop.</summary>
public static class ScreenModes
{
    /// <summary>The most one H.264 stream is sure to carry.</summary>
    public const int MaxWidth = 3840, MaxHeight = 2400;

    public static readonly IReadOnlyList<(int Width, int Height)> All =
    [
        (1280, 720), (1280, 800), (1366, 768), (1440, 900), (1536, 864), (1600, 900), (1680, 1050), (1920, 1080), (1920, 1200), (1920, 1280),
        (2160, 1350), (2160, 1440), (2240, 1400), (2256, 1504), (2304, 1440), (2496, 1664), (2520, 1680), (2560, 1440), (2560, 1600), (2736, 1824),
        (2880, 1620), (2880, 1800), (2880, 1920), (3000, 2000), (3072, 1920), (3200, 1800), (3200, 2000), (3240, 2160), (3456, 2160), (3840, 2160), (3840, 2400),
    ];

    /// <summary>The same size as the other screen if possible; otherwise the largest that fits in it.</summary>
    public static (int Width, int Height) Choose(int width, int height) =>
        All.Where(m => m.Width <= width && m.Height <= height).DefaultIfEmpty(All[0]).MaxBy(m => m.Width * m.Height);
}
