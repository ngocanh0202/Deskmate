using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Audio;

/// <summary>
/// Keeps this machine's speakers silent while its sound plays on the other one, and always puts back what was there.
/// The original state is on disk before anything is muted, so another process can restore it after a crash.
/// </summary>
public sealed class PcMuteGuard(IEndpointMute mute, SettingsService settings)
{
    readonly Lock _gate = new();

    /// <summary>Call it again now and then: it follows a new default device and undoes outside unmuting.</summary>
    public void Engage()
    {
        lock (_gate)
        {
            var current = mute.DefaultDeviceId();
            Restore(except: current);
            if (current is null || mute.GetMute(current) is not { } muted) return;
            // A device that is already listed may still carry our own mute, so what it says now is not the original.
            if (settings.Current.PendingMutes.All(p => p.DeviceId != current))
                settings.Update(s => s with { PendingMutes = [.. s.PendingMutes, new(current, muted)] });
            if (!muted && settings.Saved) mute.SetMute(current, true);
        }
    }

    /// <summary>Call it again now and then: a device that is unplugged gets its state back when it returns.</summary>
    public void Release() { lock (_gate) Restore(except: null); }

    /// <summary>Undoes what an earlier process left behind.</summary>
    public void RestorePending() => Release();

    void Restore(string? except)
    {
        var pending = settings.Current.PendingMutes;
        MuteState[] left = [.. pending.Where(p => p.DeviceId == except || !mute.SetMute(p.DeviceId, p.WasMuted))];
        if (left.Length != pending.Count) settings.Update(s => s with { PendingMutes = left });
    }
}
