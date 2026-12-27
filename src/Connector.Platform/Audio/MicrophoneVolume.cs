using System.Runtime.InteropServices;
using Connector.Core;
using Connector.Platform.Sessions;
using NAudio.CoreAudioApi;

namespace Connector.Platform.Audio;

/// <summary>The volume Windows keeps for each microphone, 0 to 1.</summary>
public interface IMicrophoneVolumes
{
    /// <summary>Null when the microphone is gone.</summary>
    double? Get(string id);
    void Set(string id, double volume);
}

public sealed class WindowsMicrophoneVolumes : IMicrophoneVolumes
{
    public double? Get(string id)
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            using var d = e.GetDevice(id);
            return d.State == DeviceState.Active ? d.AudioEndpointVolume.MasterVolumeLevelScalar : null;
        }
        catch (Exception x) when (x is COMException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    public void Set(string id, double volume)
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            using var d = e.GetDevice(id);
            d.AudioEndpointVolume.MasterVolumeLevelScalar = (float)volume;
        }
        catch (Exception x) when (x is COMException or ArgumentException or UnauthorizedAccessException) { } // the caller looks again
    }
}

/// <summary>
/// Raises the volume of a microphone that is too low to be understood while it is sent, and puts it back.
/// What was there is on disk first, so the next start can put it back after a crash.
/// </summary>
public sealed class MicrophoneVolume(IMicrophoneVolumes volumes, SettingsService settings)
{
    internal const double Low = 0.5, Good = 0.8, Same = 0.03;

    public void Raise(string device)
    {
        if (settings.Current.PendingVolume?.Device == device) return;
        PutBack();
        if (settings.Current.OwnVolume == device || volumes.Get(device) is not { } was || was >= Low) return;
        settings.Update(s => s with { PendingVolume = new(device, was, Good) });
        if (settings.Saved) volumes.Set(device, Good);
        if (volumes.Get(device) is not { } now || Math.Abs(now - Good) > Same) settings.Update(s => s with { PendingVolume = null });
    }

    /// <summary>Also undoes what an earlier process left behind. A microphone that is unplugged gets its volume when it is back.</summary>
    public void PutBack()
    {
        if (settings.Current.PendingVolume is not { } p || volumes.Get(p.Device) is not { } now) return;
        bool ours = Math.Abs(now - p.Ours) <= Same;
        if (ours) volumes.Set(p.Device, p.Was);
        settings.Update(s => s with { PendingVolume = null, OwnVolume = ours ? s.OwnVolume : p.Device });
    }
}
