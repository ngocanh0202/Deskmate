using Android.Content;
using Connector.Core;
using Connector.Platform.Os;
using AndroidSettings = Android.Provider.Settings;

namespace Connector.Android;

/// <summary>What this phone tells the PC about itself: a speaker, and nothing to point or type with.</summary>
sealed class Phone : IDeviceSource, ILayoutSource
{
    public static string Name(Context c) =>
        AndroidSettings.Global.GetString(c.ContentResolver, "device_name") is { Length: > 0 } name ? name : global::Android.OS.Build.Model ?? "Android";

    DeviceSnapshot IDeviceSource.Current { get; } = new([], [], ["Loa điện thoại"]);
    ScreenLayout ILayoutSource.Current { get; } = new([new(0, 0, 1080, 1920)]); // the PC never shows or points at anything here
    event Action? IDeviceSource.Changed { add { } remove { } }
    event Action? ILayoutSource.Changed { add { } remove { } }

    /// <summary>For typing it on the PC when that does not find the phone.</summary>
    public static string Addresses(Context c)
    {
        var net = (global::Android.Net.ConnectivityManager)c.GetSystemService(Context.ConnectivityService)!;
        var found = net.GetLinkProperties(net.ActiveNetwork)?.LinkAddresses.Select(a => a.Address).OfType<Java.Net.Inet4Address>().Select(a => a.HostAddress);
        return string.Join(", ", found ?? []);
    }
}
