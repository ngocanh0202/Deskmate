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
    /// <summary>Does nothing when the device is gone.</summary>
    void SetMute(string id, bool m);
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
    public void SetMute(string id, bool m) => With<bool?>(id, d => d.AudioEndpointVolume.Mute = m);

    static T? With<T>(string id, Func<MMDevice, T> use)
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            using var d = e.GetDevice(id);
            return use(d);
        }
        catch (Exception x) when (x is COMException or ArgumentException) { return default; } // unplugged
    }
}
