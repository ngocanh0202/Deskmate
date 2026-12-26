namespace Connector.Platform.Screen;

/// <summary>Changing colours without a graphics card: BT.709, brightness 16 to 235, one colour for each 2 by 2 pixels.</summary>
static unsafe class Nv12
{
    /// <summary>Rows shared out over the processors, always in pairs.</summary>
    static void Rows(int height, Action<int, int> part)
    {
        int parts = Math.Min(Environment.ProcessorCount, 8), size = (height / parts + 2) & ~1;
        Parallel.For(0, parts, i => { int from = i * size; if (from < height) part(from, Math.Min(height, from + size)); });
    }

    /// <param name="to">Width × height bytes of brightness, then half as many of colour.</param>
    public static void FromBgra(nint bgra, int stride, int width, int height, nint to) => Rows(height, (first, end) =>
    {
        byte* target = (byte*)to;
        for (int y = first; y < end; y += 2)
        {
            byte* a = (byte*)bgra + (long)y * stride, b = a + stride, ya = target + (long)y * width, yb = ya + width, uv = target + (long)width * height + (long)y / 2 * width;
            for (int x = 0; x < width; x += 2, a += 8, b += 8)
            {
                ya[x] = Y(a); ya[x + 1] = Y(a + 4); yb[x] = Y(b); yb[x + 1] = Y(b + 4);
                int blue = a[0] + a[4] + b[0] + b[4], green = a[1] + a[5] + b[1] + b[5], red = a[2] + a[6] + b[2] + b[6];
                uv[x] = (byte)(((-6596 * red - 22189 * green + 28785 * blue + (1 << 17)) >> 18) + 128);
                uv[x + 1] = (byte)(((28785 * red - 26145 * green - 2640 * blue + (1 << 17)) >> 18) + 128);
            }
        }
    });
    static byte Y(byte* p) => (byte)(((11966 * p[2] + 40254 * p[1] + 4064 * p[0] + (1 << 15)) >> 16) + 16);

    /// <param name="rows">Rows of brightness before the colours start.</param>
    public static void ToBgra(nint from, int fromStride, int rows, nint bgra, int stride, int width, int height) => Rows(height, (first, end) =>
    {
        for (int y = first; y < end; y++)
        {
            byte* light = (byte*)from + (long)y * fromStride, uv = (byte*)from + (long)rows * fromStride + (long)y / 2 * fromStride, to = (byte*)bgra + (long)y * stride;
            for (int x = 0; x < width; x++, to += 4)
            {
                int l = (light[x] - 16) * 76309 + (1 << 15), u = uv[x & ~1] - 128, v = uv[x | 1] - 128;
                to[0] = Clip((l + 138438 * u) >> 16); to[1] = Clip((l - 13975 * u - 34925 * v) >> 16); to[2] = Clip((l + 117489 * v) >> 16); to[3] = 255;
            }
        }
    });
    static byte Clip(int v) => (byte)Math.Clamp(v, 0, 255);
}
