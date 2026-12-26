using System.Numerics;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Connector.Platform.Screen;

/// <summary>Pictures for a SwapChainPanel. The window that has the panel gets the swap chain with <see cref="Use"/>.</summary>
public sealed class SwapChainTarget : IPictureTarget
{
    readonly IDXGISwapChain1 _chain;
    readonly IDXGISwapChain2 _chain2;

    public SwapChainTarget(int width, int height)
    {
        (Width, Height) = (width, height);
        Gpu = Gpu.Create(null);
        Picture = Gpu.NewTexture(width, height);
        using var device = Gpu.Device.QueryInterface<IDXGIDevice>();
        using var adapter = device.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();
        _chain = factory.CreateSwapChainForComposition(Gpu.Device, new SwapChainDescription1
        {
            Width = (uint)width, Height = (uint)height, Format = Format.B8G8R8A8_UNorm, BufferCount = 2, BufferUsage = Usage.RenderTargetOutput,
            SampleDescription = new(1, 0), Scaling = Scaling.Stretch, SwapEffect = SwapEffect.FlipSequential, AlphaMode = AlphaMode.Ignore,
        });
        _chain2 = _chain.QueryInterface<IDXGISwapChain2>();
    }

    public int Width { get; }
    public int Height { get; }
    public Gpu Gpu { get; }
    public ID3D11Texture2D Picture { get; }
    /// <summary>Hands out the IDXGISwapChain, which cannot go away meanwhile.</summary>
    /// <returns>False once this is disposed.</returns>
    public bool Use(Action<nint> what)
    {
        lock (_chain)
        {
            if (_chain.NativePointer == 0) return false;
            what(_chain.NativePointer);
            return true;
        }
    }

    /// <param name="scale">Size on the panel, in its own units, for one pixel.</param>
    public void SetScale(float scale) { lock (_chain) if (_chain2.NativePointer != 0) _chain2.MatrixTransform = Matrix3x2.CreateScale(scale); }

    public void Show()
    {
        using (var back = _chain.GetBuffer<ID3D11Texture2D>(0)) Gpu.Context.CopyResource(back, Picture);
        _chain.Present(0, PresentFlags.None).CheckError();
    }

    public void Dispose()
    {
        lock (_chain) { _chain2.Dispose(); _chain.Dispose(); }
        Picture.Dispose();
        Gpu.Dispose();
    }
}
