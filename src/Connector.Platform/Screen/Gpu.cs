using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Connector.Platform.Screen;

/// <summary>A graphics card, or Windows' software one, and changing colours on it. Use it from one thread at a time.</summary>
public sealed unsafe class Gpu : IDisposable
{
    readonly ID3D11VideoDevice? _video;
    readonly ID3D11VideoContext1? _videoContext;
    readonly Dictionary<(int, int, int, int, ColorSpaceType, ColorSpaceType), (ID3D11VideoProcessorEnumerator Formats, ID3D11VideoProcessor Processor)> _processors = [];
    ID3D11Texture2D? _staging;

    Gpu(ID3D11Device device)
    {
        Device = device;
        Context = device.ImmediateContext;
        using (var m = device.QueryInterface<ID3D11Multithread>()) m.SetMultithreadProtected(true); // Media Foundation uses it from its own threads
        _video = device.QueryInterfaceOrNull<ID3D11VideoDevice>();
        if (_video is not null) _videoContext = Context.QueryInterfaceOrNull<ID3D11VideoContext1>();
    }

    public ID3D11Device Device { get; }
    public ID3D11DeviceContext Context { get; }
    /// <summary>It can change colours for video itself.</summary>
    public bool CanVideo => _videoContext is not null;

    /// <param name="adapter">The card a monitor is on, or null for the main one.</param>
    /// <param name="software">Do without a card.</param>
    public static Gpu Create(IDXGIAdapter? adapter, bool software = false)
    {
        const DeviceCreationFlags video = DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport;
        if (!software && D3D11.D3D11CreateDevice(adapter, adapter is null ? DriverType.Hardware : DriverType.Unknown, video, null!, out ID3D11Device? d).Success) return new(d!);
        // A monitor can only be copied with a device of its own adapter, even if that is the software one.
        if (adapter is not null && D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, null!, out d).Success) return new(d!);
        D3D11.D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport, null!, out d).CheckError();
        return new(d!);
    }

    public ID3D11Texture2D NewTexture(int width, int height, Format format = Format.B8G8R8A8_UNorm) =>
        Device.CreateTexture2D(new Texture2DDescription(format, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));

    /// <summary>Between BGRA and NV12, for pictures whose upper left corner has this size.</summary>
    /// <param name="slice">Which picture of an array to read.</param>
    public void Convert(ID3D11Texture2D from, uint slice, ID3D11Texture2D to, int width, int height, bool toVideo) =>
        Process(from, slice, width, height, toVideo ? Rgb : Yuv, to, width, height, toVideo ? Yuv : Rgb);

    /// <summary>Copies a BGRA picture into one of another size.</summary>
    public void Scale(ID3D11Texture2D from, int width, int height, ID3D11Texture2D to, int toWidth, int toHeight)
    {
        if (CanVideo) { Process(from, 0, width, height, Rgb, to, toWidth, toHeight, Rgb); return; }
        var small = new byte[toWidth * toHeight * 4];
        Map(from, (p, stride) => Parallel.For(0, toHeight, y =>
        {
            // The average of what each pixel covers.
            int top = (int)((long)y * height / toHeight), bottom = Math.Max(top + 1, (int)((long)(y + 1) * height / toHeight));
            for (int x = 0; x < toWidth; x++)
            {
                int left = (int)((long)x * width / toWidth), right = Math.Max(left + 1, (int)((long)(x + 1) * width / toWidth)), n = (bottom - top) * (right - left);
                int blue = 0, green = 0, red = 0;
                for (int v = top; v < bottom; v++)
                    for (byte* q = (byte*)p + (long)v * stride + left * 4, end = q + (right - left) * 4; q < end; q += 4) { blue += q[0]; green += q[1]; red += q[2]; }
                int at = (y * toWidth + x) * 4;
                (small[at], small[at + 1], small[at + 2], small[at + 3]) = ((byte)(blue / n), (byte)(green / n), (byte)(red / n), 255);
            }
        }));
        Write(to, small, toWidth, toHeight);
    }

    const ColorSpaceType Rgb = ColorSpaceType.RgbFullG22NoneP709, Yuv = ColorSpaceType.YcbcrStudioG22LeftP709;

    void Process(ID3D11Texture2D from, uint slice, int width, int height, ColorSpaceType fromColours, ID3D11Texture2D to, int toWidth, int toHeight, ColorSpaceType toColours)
    {
        var kind = (width, height, toWidth, toHeight, fromColours, toColours);
        if (!_processors.TryGetValue(kind, out var p))
        {
            p.Formats = _video!.CreateVideoProcessorEnumerator(new VideoProcessorContentDescription
            {
                InputFrameFormat = VideoFrameFormat.Progressive, InputFrameRate = new(60, 1), OutputFrameRate = new(60, 1),
                InputWidth = (uint)width, InputHeight = (uint)height, OutputWidth = (uint)toWidth, OutputHeight = (uint)toHeight, Usage = VideoUsage.OptimalSpeed,
            });
            p.Processor = _video.CreateVideoProcessor(p.Formats, 0);
            Vortice.RawRect all = new(0, 0, width, height), target = new(0, 0, toWidth, toHeight);
            _videoContext!.VideoProcessorSetStreamAutoProcessingMode(p.Processor, 0, false);
            _videoContext.VideoProcessorSetStreamSourceRect(p.Processor, 0, true, all);
            _videoContext.VideoProcessorSetStreamDestRect(p.Processor, 0, true, target);
            _videoContext.VideoProcessorSetOutputTargetRect(p.Processor, true, target);
            _videoContext.VideoProcessorSetStreamColorSpace1(p.Processor, 0, fromColours);
            _videoContext.VideoProcessorSetOutputColorSpace1(p.Processor, toColours);
            _processors[kind] = p;
        }
        using var input = _video!.CreateVideoProcessorInputView(from, p.Formats, new() { ViewDimension = VideoProcessorInputViewDimension.Texture2D, Texture2D = new() { ArraySlice = slice } });
        using var output = _video.CreateVideoProcessorOutputView(to, p.Formats, new() { ViewDimension = VideoProcessorOutputViewDimension.Texture2D });
        _videoContext!.VideoProcessorBlt(p.Processor, output, 0, [new VideoProcessorStream { Enable = true, InputSurface = input }]).CheckError();
    }

    /// <summary>Gives a texture's pixels to the processor.</summary>
    internal void Map(ID3D11Texture2D texture, Action<nint, int> use)
    {
        var d = texture.Description;
        if (_staging is null || _staging.Description.Width != d.Width || _staging.Description.Height != d.Height)
        {
            _staging?.Dispose();
            _staging = Device.CreateTexture2D(new Texture2DDescription(d.Format, d.Width, d.Height, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
        }
        Context.CopyResource(_staging, texture);
        var m = Context.Map(_staging, 0, MapMode.Read);
        try { use(m.DataPointer, (int)m.RowPitch); }
        finally { Context.Unmap(_staging, 0); }
    }

    /// <summary>BGRA without gaps, for tests.</summary>
    internal byte[] Read(ID3D11Texture2D texture, int width, int height)
    {
        var all = new byte[width * height * 4];
        Map(texture, (p, stride) => { for (int y = 0; y < height; y++) new ReadOnlySpan<byte>((byte*)p + y * stride, width * 4).CopyTo(all.AsSpan(y * width * 4)); });
        return all;
    }

    /// <param name="bgra">Without gaps.</param>
    internal void Write(ID3D11Texture2D texture, byte[] bgra, int width, int height)
    {
        fixed (byte* p = bgra) Context.UpdateSubresource(texture, 0, new Vortice.Mathematics.Box(0, 0, 0, width, height, 1), (nint)p, (uint)width * 4, 0);
    }

    public void Dispose()
    {
        foreach (var p in _processors.Values) { p.Processor.Dispose(); p.Formats.Dispose(); }
        _staging?.Dispose(); _videoContext?.Dispose(); _video?.Dispose(); Context.Dispose(); Device.Dispose();
    }
}
