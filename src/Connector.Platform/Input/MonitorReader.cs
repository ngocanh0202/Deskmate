using System.Runtime.InteropServices;
using Connector.Core;
using Connector.Platform.Os;
using Microsoft.Win32;

namespace Connector.Platform.Input;

/// <summary>This machine's monitors, primary first, in physical pixels. The process must be per-monitor DPI aware.</summary>
public sealed unsafe class MonitorReader : ILayoutSource, IDisposable
{
    public MonitorReader()
    {
        Current = Read();
        SystemEvents.DisplaySettingsChanged += OnChanged;
    }

    public ScreenLayout Current { get; private set; }
    public event Action? Changed;

    void OnChanged(object? s, EventArgs e) { Current = Read(); Changed?.Invoke(); }

    static ScreenLayout Read()
    {
        var found = new List<(RectI Rect, bool Primary)>();
        var handle = GCHandle.Alloc(found);
        try { Native.EnumDisplayMonitors(0, 0, &OnMonitor, GCHandle.ToIntPtr(handle)); }
        finally { handle.Free(); }
        // With every display asleep Windows may report none. Keep something valid.
        return found.Count == 0 ? new([new(0, 0, 1920, 1080)]) : new([.. found.OrderByDescending(m => m.Primary).Select(m => m.Rect)]);
    }

    [UnmanagedCallersOnly]
    static int OnMonitor(nint monitor, nint dc, Native.RECT* rect, nint data)
    {
        var info = new Native.MONITORINFO { Size = (uint)sizeof(Native.MONITORINFO) };
        if (Native.GetMonitorInfo(monitor, ref info))
            ((List<(RectI, bool)>)GCHandle.FromIntPtr(data).Target!).Add(
                (new(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom), (info.Flags & 1) != 0));
        return 1;
    }

    public void Dispose() => SystemEvents.DisplaySettingsChanged -= OnChanged;
}
