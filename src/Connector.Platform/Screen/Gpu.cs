using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Connector.Platform.Screen;

/// <summary>A graphics card, or Windows' software one, and changing colours on it. Use it from one thread at a time.</summary>
public sealed unsafe class Gpu : IDisposable
{
    readonly ID3D11VideoDevice? _video;
    readonly ID3D11VideoContext1? _videoContext;
    readonly Dictionary<(int, int, bool), (ID3D11VideoProcessorEnumerator Formats, ID3D11VideoProcessor Processor)> _processors = [];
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
    public void Convert(ID3D11Texture2D from, uint slice, ID3D11Texture2D to, int width, int height, bool toVideo)
    {
        if (!_processors.TryGetValue((width, height, toVideo), out var p))
        {
            p.Formats = _video!.CreateVideoProcessorEnumerator(new VideoProcessorContentDescription
            {
                InputFrameFormat = VideoFrameFormat.Progressive, InputFrameRate = new(60, 1), OutputFrameRate = new(60, 1),
                InputWidth = (uint)width, InputHeight = (uint)height, OutputWidth = (uint)width, OutputHeight = (uint)height, Usage = VideoUsage.OptimalSpeed,
            });
            p.Processor = _video.CreateVideoProcessor(p.Formats, 0);
            var (rgb, yuv) = (ColorSpaceType.RgbFullG22NoneP709, ColorSpaceType.YcbcrStudioG22LeftP709);
            var all = new Vortice.RawRect(0, 0, width, height);
            _videoContext!.VideoProcessorSetStreamAutoProcessingMode(p.Processor, 0, false);
            _videoContext.VideoProcessorSetStreamSourceRect(p.Processor, 0, true, all);
            _videoContext.VideoProcessorSetStreamDestRect(p.Processor, 0, true, all);
            _videoContext.VideoProcessorSetOutputTargetRect(p.Processor, true, all);
            _videoContext.VideoProcessorSetStreamColorSpace1(p.Processor, 0, toVideo ? rgb : yuv);
            _videoContext.VideoProcessorSetOutputColorSpace1(p.Processor, toVideo ? yuv : rgb);
            _processors[(width, height, toVideo)] = p;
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
