using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Connector.Platform.Audio;

/// <summary>The mute switch of this machine's speakers.</summary>
public interface IEndpointMute
{
    /// <summary>Null when there is nothing to play sound on.</summary>
    string? DefaultDeviceId();
    /// <summary>Null when the device is gone.</summary>
    bool? GetMute(string id);
    /// <returns>False when the device is gone.</returns>
    bool SetMute(string id, bool m);
    /// <summary>True for a speaker nobody can hear, which needs no muting.</summary>
    bool IsVirtual(string id);
}

public sealed class WindowsEndpointMute : IEndpointMute
{
    public string? DefaultDeviceId()
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            if (!e.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return null;
            using var d = e.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return d.ID;
        }
        catch (COMException) { return null; }
    }

    public bool? GetMute(string id) => With<bool?>(id, d => d.AudioEndpointVolume.Mute);
    public bool SetMute(string id, bool m) => With<bool?>(id, d => d.AudioEndpointVolume.Mute = m) is not null;

    public bool IsVirtual(string id) => With<bool?>(id, d => Os.VirtualSpeaker.IsVirtual(d.FriendlyName)) == true;

    static T? With<T>(string id, Func<MMDevice, T> use)
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            using var d = e.GetDevice(id);
            return d.State == DeviceState.Active ? use(d) : default; // Windows still knows unplugged ones
        }
        catch (Exception x) when (x is COMException or ArgumentException) { return default; } // unplugged
    }
}
