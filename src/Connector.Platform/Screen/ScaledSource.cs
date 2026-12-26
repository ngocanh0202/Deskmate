using Vortice.Direct3D11;

namespace Connector.Platform.Screen;

/// <summary>Another source's picture in a smaller size. Owns that source.</summary>
public sealed class ScaledSource(IPictureSource inner, int width, int height, int toWidth, int toHeight) : IPictureSource
{
    ID3D11Texture2D? _picture;

    /// <summary>The largest size of the same shape within these limits. Never larger than it is, and even, as video has to be.</summary>
    public static (int Width, int Height) Fit(int width, int height, int maxWidth, int maxHeight)
    {
        double scale = Math.Min(1, Math.Min((double)maxWidth / width, (double)maxHeight / height));
        return (Math.Max(2, (int)Math.Round(width * scale) & ~1), Math.Max(2, (int)Math.Round(height * scale) & ~1));
    }

    public Gpu Gpu => inner.Gpu;
    public ID3D11Texture2D Picture => _picture ??= Gpu.NewTexture(toWidth, toHeight);

    public bool Wait(TimeSpan limit)
    {
        if (!inner.Wait(limit)) return false;
        Gpu.Scale(inner.Picture, width, height, Picture, toWidth, toHeight);
        return true;
    }

    public void Dispose() { _picture?.Dispose(); inner.Dispose(); }
}
