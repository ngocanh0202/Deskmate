using System.Diagnostics;
using System.Runtime.InteropServices;
using Connector.Core;

namespace Connector.Platform.Screen;

/// <summary>The monitor <see cref="DisplayDriver"/> makes. Making it part of the desktop, or not, needs no admin.</summary>
public sealed class VirtualDisplay : IExtraMonitor
{
    const string Maker = "Virtual Display Driver";
    const uint Position = 0x20, Extent = 0x180000, Rate = 0x400000, Attached = 1, Primary = 4;
    const uint Later = 0x10000001, MakePrimary = 0x10; // CDS_UPDATEREGISTRY | CDS_NORESET, CDS_SET_PRIMARY

    public bool Installed => DisplayDriver.IsInstalled && Find() is not null;
    public bool IsAttached => Size is not null;
    public (int Width, int Height)? Size
    {
        get
        {
            var m = NewMode();
            return Find() is { } d && (d.Flags & Attached) != 0 && EnumDisplaySettingsExW(d.Name, -1, ref m, 0) ? ((int)m.Width, (int)m.Height) : null;
        }
    }

    static IEnumerable<Device> All()
    {
        for (uint i = 0; ; i++)
        {
            var d = new Device { Bytes = Marshal.SizeOf<Device>() };
            if (!EnumDisplayDevicesW(null, i, ref d, 0)) yield break;
            yield return d;
        }
    }

    /// <summary>Its name, such as \\.\DISPLAY5, can change, so it is looked up each time. One that another program installed is not ours to touch.</summary>
    static Device? Find() => !DisplayDriver.IsOurs ? null : All().Where(d => d.Description == Maker).Select(d => (Device?)d).FirstOrDefault();

    static Mode NewMode() => new() { Bytes = (ushort)Marshal.SizeOf<Mode>() };

    static List<(string Name, RectI Place, bool Primary)> Others()
    {
        var found = new List<(string, RectI, bool)>();
        foreach (var d in All().Where(d => (d.Flags & Attached) != 0 && d.Description != Maker))
        {
            var m = NewMode();
            if (EnumDisplaySettingsExW(d.Name, -1, ref m, 0)) found.Add((d.Name, new(m.X, m.Y, m.X + (int)m.Width, m.Y + (int)m.Height), (d.Flags & Primary) != 0));
        }
        return found;
    }

    public bool Attach(Side side, int width, int height)
    {
        var others = Others();
        if (Find() is not { } d || others.Count == 0) return false;
        var place = new ScreenLayout([.. others.Select(o => o.Place)]).Beside(side, width, height);
        var m = NewMode();
        (m.Fields, m.X, m.Y, m.Width, m.Height, m.Frequency) = (Position | Extent | Rate, place.Left, place.Top, (uint)width, (uint)height, 60);
        int asked = ChangeDisplaySettingsExW(d.Name, ref m, 0, Later, 0), done = ChangeDisplaySettingsExW(null, 0, 0, 0, 0);
        for (int i = 0; i < 40; i++)
        {
            if (Size == (width, height)) return true;
            Thread.Sleep(50);
        }
        Trace.TraceWarning($"The extra monitor was not attached: {asked}, {done}");
        return false;
    }

    public void Detach()
    {
        if (Find() is not { } d || (d.Flags & Attached) == 0) return;
        // The user may have made it the main one, and that one cannot be taken away.
        if ((d.Flags & Primary) != 0 && Others() is [var other, ..])
        {
            var p = NewMode();
            p.Fields = Position;
            ChangeDisplaySettingsExW(other.Name, ref p, 0, Later | MakePrimary, 0);
        }
        var m = NewMode();
        m.Fields = Position | Extent; // no size: not part of the desktop
        int asked = ChangeDisplaySettingsExW(d.Name, ref m, 0, Later, 0), done = ChangeDisplaySettingsExW(null, 0, 0, 0, 0);
        if ((asked | done) != 0) Trace.TraceWarning($"The extra monitor was not detached: {asked}, {done}");
    }

    public IPictureSource Open(int width, int height) => new DesktopCapture(Find()?.Name ?? throw new PictureLostException("There is no extra monitor."), width, height);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Device
    {
        public int Bytes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    /// <summary>DEVMODEW, as it is for displays.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Mode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public ushort Version, DriverVersion, Bytes, Extra;
        public uint Fields;
        public int X, Y;
        public uint Orientation, FixedOutput;
        public short Color, Duplex, YResolution, TrueType, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public ushort LogPixels;
        public uint BitsPerPixel, Width, Height, Flags, Frequency, R1, R2, R3, R4, R5, R6, R7, R8;
    }

    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string? name, uint index, ref Device device, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsExW(string name, int index, ref Mode mode, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string name, ref Mode mode, nint window, uint flags, nint more);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string? name, nint mode, nint window, uint flags, nint more);
}
