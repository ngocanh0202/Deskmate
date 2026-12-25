using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Connector.Platform;

/// <summary>The Win32 calls this library needs.</summary>
internal static unsafe partial class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public uint Size; public RECT Monitor, Work; public uint Flags; }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnumDisplayMonitors(nint dc, nint clip, delegate* unmanaged<nint, nint, RECT*, nint, int> callback, nint data);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetMonitorInfo(nint monitor, ref MONITORINFO info);

    [StructLayout(LayoutKind.Sequential)] public struct RAWINPUTDEVICELIST { public nint Device; public uint Type; }
    public const uint RIM_TYPEMOUSE = 0, RIM_TYPEKEYBOARD = 1, RIDI_DEVICENAME = 0x20000007;
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial uint GetRawInputDeviceList(RAWINPUTDEVICELIST* list, ref uint count, uint size);
    [LibraryImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
    public static partial uint GetRawInputDeviceInfo(nint device, uint command, char* data, ref uint size);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool HidD_GetProductString(SafeFileHandle device, char* buffer, uint bytes);

    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEM_POWER_STATUS { public byte AcLine, BatteryFlag, Percent, Saver; public int Life, FullLife; }
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
}
