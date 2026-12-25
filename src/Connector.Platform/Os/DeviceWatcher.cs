using Connector.Core;
using NAudio.CoreAudioApi;

namespace Connector.Platform.Os;

/// <summary>The mice, keyboards and speakers on this machine, checked every 3 seconds.</summary>
public sealed unsafe class DeviceWatcher : IDeviceSource, IDisposable
{
    readonly Dictionary<string, string?> _productNames = [];
    readonly Timer _timer;

    public DeviceWatcher()
    {
        Current = Read();
        _timer = new(_ => Check(), null, 3000, Timeout.Infinite);
    }

    public DeviceSnapshot Current { get; private set; }
    public event Action? Changed;

    public static bool HasBattery() => Native.GetSystemPowerStatus(out var s) && s.BatteryFlag != 255 && (s.BatteryFlag & 128) == 0;

    void Check()
    {
        try
        {
            var next = Read();
            if (!Same(next, Current)) { Current = next; Changed?.Invoke(); }
        }
        finally { try { _timer.Change(3000, Timeout.Infinite); } catch (ObjectDisposedException) { } }
    }

    static bool Same(DeviceSnapshot a, DeviceSnapshot b) =>
        a.Mice.SequenceEqual(b.Mice) && a.Keyboards.SequenceEqual(b.Keyboards) && a.Speakers.SequenceEqual(b.Speakers);

    DeviceSnapshot Read()
    {
        var raw = RawDevices();
        return new(Names(raw, Native.RIM_TYPEMOUSE, "Chuột"), Names(raw, Native.RIM_TYPEKEYBOARD, "Bàn phím"), Speakers());
    }

    static string[] Speakers()
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            var names = new List<string>();
            foreach (var d in e.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                using (d) if (!VirtualSpeaker.IsVirtual(d.FriendlyName)) names.Add(d.FriendlyName); // nobody can hear those
            return [.. names.Take(16)];
        }
        catch (System.Runtime.InteropServices.COMException) { return []; } // the audio service is not running
    }

    string[] Names(List<(uint Type, string Path)> raw, uint type, string fallback) =>
        [.. raw.Where(d => d.Type == type)
               .Select(d => ProductName(d.Path) ?? (d.Path.Contains("ACPI", StringComparison.OrdinalIgnoreCase) ? $"{fallback} tích hợp" : fallback))
               .Distinct().Take(16)];

    static List<(uint Type, string Path)> RawDevices()
    {
        uint count = 0, size = (uint)sizeof(Native.RAWINPUTDEVICELIST);
        Native.GetRawInputDeviceList(null, ref count, size);
        var list = new Native.RAWINPUTDEVICELIST[count + 8]; // spare room in case one is plugged in right now
        count = (uint)list.Length;
        uint got;
        fixed (Native.RAWINPUTDEVICELIST* p = list) got = Native.GetRawInputDeviceList(p, ref count, size);
        var result = new List<(uint, string)>();
        if (got == uint.MaxValue) return result;
        char* name = stackalloc char[512];
        foreach (var d in list.AsSpan(0, (int)got))
        {
            uint length = 512;
            uint n = Native.GetRawInputDeviceInfo(d.Device, Native.RIDI_DEVICENAME, name, ref length);
            if (n is 0 or uint.MaxValue) continue;
            var path = new string(name);
            if (!path.Contains("ROOT#", StringComparison.OrdinalIgnoreCase)) result.Add((d.Type, path)); // skip Remote Desktop's virtual devices
        }
        return result;
    }

    string? ProductName(string path)
    {
        if (_productNames.TryGetValue(path, out var known)) return known;
        string? name = null;
        using (var h = Native.CreateFile(path, 0, 3, 0, 3, 0, 0))
        {
            char* buffer = stackalloc char[128];
            new Span<char>(buffer, 128).Clear();
            if (!h.IsInvalid && Native.HidD_GetProductString(h, buffer, 254)) name = new string(buffer).Trim();
        }
        // Built-in touchpads report the name of their wiring, which means nothing to a person.
        if (name?.Contains("I2C", StringComparison.OrdinalIgnoreCase) == true) name = "Touchpad";
        return _productNames[path] = string.IsNullOrEmpty(name) ? null : name.Length > 64 ? name[..64] : name;
    }

    public void Dispose() => _timer.Dispose();
}
