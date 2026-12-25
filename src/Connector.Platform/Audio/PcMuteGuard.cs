using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Audio;

/// <summary>
/// Keeps the PC's speakers silent while its sound plays on the laptop, and always puts back what was there.
/// The original state is on disk before anything is muted, so another process can restore it after a crash.
/// </summary>
public sealed class PcMuteGuard(IEndpointMute mute, SettingsService settings)
{
    readonly Lock _gate = new();
    string? _device;

    /// <summary>Call it again now and then: it follows a new default device and undoes outside unmuting.</summary>
    public void Engage()
    {
        lock (_gate)
        {
            var current = mute.DefaultDeviceId();
            if (current != _device) RestoreDevice();
            if (current is null || mute.GetMute(current) is not { } muted) return;
            if (_device is null)
            {
                settings.Update(s => s with { PendingMuteRestore = new(current, muted) });
                _device = current;
            }
            if (!muted) mute.SetMute(current, true);
        }
    }

    public void Release() { lock (_gate) RestoreDevice(); }

    /// <summary>Undoes what an earlier process left behind.</summary>
    public void RestorePending() => Release();

    void RestoreDevice()
    {
        _device = null;
        if (settings.Current.PendingMuteRestore is not { } p) return;
        mute.SetMute(p.DeviceId, p.WasMuted);
        settings.Update(s => s with { PendingMuteRestore = null });
    }
}
