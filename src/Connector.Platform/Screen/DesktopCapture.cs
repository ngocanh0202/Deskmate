using System.Diagnostics;
using Vortice.Direct3D11;
using Vortice.DXGI;
using ResultCode = Vortice.DXGI.ResultCode;

namespace Connector.Platform.Screen;

/// <summary>Copies what Windows shows on one monitor, on the graphics card that monitor belongs to.</summary>
public sealed class DesktopCapture : IPictureSource
{
    /// <summary>Windows allows no copy while it asks for an admin or is locked. That can take the user a while.</summary>
    static readonly TimeSpan Retry = TimeSpan.FromMilliseconds(200);

    readonly string _name;
    readonly int _width, _height;
    readonly long _adapter;
    IDXGIOutputDuplication? _copy;
    bool _first;

    /// <param name="name">Windows' name, such as \\.\DISPLAY2.</param>
    /// <exception cref="PictureLostException">There is no such monitor, or it has another size.</exception>
    public DesktopCapture(string name, int width, int height)
    {
        (_name, _width, _height) = (name, width, height);
        using var output = Find(out var adapter);
        using (adapter)
        {
            _adapter = adapter.Description1.Luid;
            Gpu = Gpu.Create(adapter);
        }
        Picture = Gpu.NewTexture(width, height);
        Begin();
    }

    public Gpu Gpu { get; }
    public ID3D11Texture2D Picture { get; }
    /// <summary>Windows leaves the cursor out of the picture and reports it by itself.</summary>
    internal bool PointerApart { get; private set; }

    IDXGIOutput1 Find(out IDXGIAdapter1 adapter)
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint i = 0; factory.EnumAdapters1(i, out var a).Success; i++)
        {
            for (uint j = 0; a.EnumOutputs(j, out var o).Success; j++)
                using (o)
                {
                    var d = o.Description;
                    if (d.DeviceName != _name || !d.AttachedToDesktop) continue;
                    var r = d.DesktopCoordinates;
                    if (r.Right - r.Left != _width || r.Bottom - r.Top != _height) { a.Dispose(); throw new PictureLostException("The monitor has another size."); }
                    adapter = a;
                    return o.QueryInterface<IDXGIOutput1>();
                }
            a.Dispose();
        }
        throw new PictureLostException("The monitor is not there.");
    }

    /// <returns>False if it is not allowed right now.</returns>
    bool Begin()
    {
        using var output = Find(out var adapter);
        using (adapter) if (adapter.Description1.Luid != _adapter) throw new PictureLostException("The monitor moved to another graphics card.");
        try { _copy = output.DuplicateOutput(Gpu.Device); }
        catch (SharpGen.Runtime.SharpGenException e)
        {
            if (Gpu.Device.DeviceRemovedReason.Failure) throw new PictureLostException("The graphics card is gone.", e);
            Trace.TraceInformation("The desktop cannot be copied now: " + e.Message);
            return false;
        }
        return _first = true;
    }

    public bool Wait(TimeSpan limit)
    {
        if (_copy is null && !Begin()) { Thread.Sleep(Retry); return false; }
        var r = _copy!.AcquireNextFrame((uint)limit.TotalMilliseconds, out var info, out var resource);
        if (r == ResultCode.WaitTimeout) return false;
        if (r.Failure) { _copy.Dispose(); _copy = null; return false; }
        using (resource)
        {
            if (info.LastMouseUpdateTime != 0) PointerApart = info.PointerPosition.Visible;
            bool changed = _first || info.LastPresentTime != 0; // otherwise only the cursor's own data
            if (changed) using (var t = resource!.QueryInterface<ID3D11Texture2D>()) Gpu.Context.CopyResource(Picture, t);
            _first = false;
            if (_copy.ReleaseFrame().Failure) { _copy.Dispose(); _copy = null; }
            return changed;
        }
    }

    public void Dispose() { _copy?.Dispose(); Picture.Dispose(); Gpu.Dispose(); }
}
