using System.Runtime.InteropServices;
using Connector.Platform.Screen;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Connector.App;

static class SwapChainPanels
{
    /// <param name="chain">An IDXGISwapChain, or 0 to let go of the one before.</param>
    public static unsafe void SetSwapChain(this SwapChainPanel panel, nint chain)
    {
        var id = new Guid("63aad0b8-7c24-40ff-85a8-640d944cc325"); // ISwapChainPanelNative
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(((WinRT.IWinRTObject)panel).NativeObject.ThisPtr, in id, out var native));
        try { ((delegate* unmanaged[Stdcall]<nint, nint, int>)(*(nint**)native)[3])(native, chain); }
        finally { Marshal.Release(native); }
    }

    /// <summary>As large as fits, the rest stays black. The same size as the space is shown pixel for pixel.</summary>
    public static void Fit(this SwapChainPanel panel, FrameworkElement space, SwapChainTarget t)
    {
        if (space.ActualWidth == 0 || space.ActualHeight == 0) return;
        double scale = Math.Min(space.ActualWidth / t.Width, space.ActualHeight / t.Height), pixel = 1 / space.XamlRoot.RasterizationScale;
        if (Math.Abs(scale / pixel - 1) < 0.002) scale = pixel;
        (panel.Width, panel.Height) = (t.Width * scale, t.Height * scale);
        t.SetScale((float)scale);
    }
}
