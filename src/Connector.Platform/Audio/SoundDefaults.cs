using System.Runtime.InteropServices;
using Connector.Core;
using Connector.Platform.Os;
using Connector.Platform.Sessions;
using NAudio.CoreAudioApi;
using Use = NAudio.CoreAudioApi.Role;

namespace Connector.Platform.Audio;

/// <summary>The devices Windows gives to programs that do not choose one themselves.</summary>
public interface IDefaultDevices
{
    /// <summary>Null when there is none.</summary>
    string? Get(DataFlow flow, Use use);
    /// <returns>False when the device is gone or Windows does not allow it.</returns>
    bool Set(string id, Use use);
    bool IsVirtual(string id);
}

public sealed class WindowsDefaultDevices : IDefaultDevices
{
    public string? Get(DataFlow flow, Use use)
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            if (!e.HasDefaultAudioEndpoint(flow, use)) return null;
            using var d = e.GetDefaultAudioEndpoint(flow, use);
            return d.ID;
        }
        catch (COMException) { return null; }
    }

    public bool Set(string id, Use use)
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            using var d = e.GetDevice(id);
            if (d.State != DeviceState.Active) return false;
            var policy = (IPolicyConfig)new PolicyConfig();
            try { return policy.SetDefaultEndpoint(id, use) >= 0 && Get(d.DataFlow, use) == id; }
            finally { Marshal.ReleaseComObject(policy); }
        }
        catch (Exception x) when (x is COMException or InvalidCastException or ArgumentException) { return false; }
    }

    public bool IsVirtual(string id) => new WindowsEndpointMute().IsVirtual(id);

    /// <summary>What Windows' own sound settings use. Microsoft does not document it, so a failure must always be expected.</summary>
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        void GetMixFormat(); void GetDeviceFormat(); void ResetDeviceFormat(); void SetDeviceFormat(); void GetProcessingPeriod();
        void SetProcessingPeriod(); void GetShareMode(); void SetShareMode(); void GetPropertyValue(); void SetPropertyValue(); // only here for their places
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, Use use);
    }
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfig;
}

/// <summary>
/// Makes the cable the default microphone while another machine's microphone comes in, and puts back what was there.
/// What was there is on disk first, so another process can put it back after a crash.
/// </summary>
public sealed class MicrophoneDefaults(IDefaultDevices devices, SettingsService settings)
{
    static readonly Use[] Uses = [Use.Console, Use.Multimedia, Use.Communications];
    readonly Lock _gate = new();
    string? _engaged;

    /// <summary>Call it again now and then. It takes the place once, so another choice made meanwhile stays.</summary>
    /// <returns>Whether programs that use the default now get this microphone.</returns>
    public bool Engage(string microphone)
    {
        lock (_gate)
        {
            if (_engaged != microphone)
            {
                PutBack();
                _engaged = microphone;
                PreviousMicrophone[] before = [.. Uses.Select(u => (u, was: devices.Get(DataFlow.Capture, u)))
                    .Where(x => x.was is not null && x.was != microphone).Select(x => new PreviousMicrophone((int)x.u, x.was!, microphone))];
                if (before.Length > 0) settings.Update(s => s with { PendingMicrophones = before });
                if (settings.Saved)
                    foreach (var b in before) devices.Set(microphone, (Use)b.Use);
                Forget(b => devices.Get(DataFlow.Capture, (Use)b.Use) != microphone);
            }
            return Uses.All(u => devices.Get(DataFlow.Capture, u) == microphone);
        }
    }

    /// <summary>Also undoes what an earlier process left behind.</summary>
    public void Release() { lock (_gate) { _engaged = null; PutBack(); } }

    void PutBack()
    {
        foreach (var p in settings.Current.PendingMicrophones)
            if (devices.Get(DataFlow.Capture, (Use)p.Use) == p.Ours) devices.Set(p.Was, (Use)p.Use);
        Forget(_ => true);
    }

    void Forget(Func<PreviousMicrophone, bool> which)
    {
        if (settings.Current.PendingMicrophones.Any(which))
            settings.Update(s => s with { PendingMicrophones = [.. s.PendingMicrophones.Where(p => !which(p))] });
    }
}

/// <summary>The default devices before the setup of a cable, which may put its own in their place.</summary>
public sealed class DefaultsBefore(IDefaultDevices devices)
{
    readonly (DataFlow Flow, Use Use, string? Id)[] _was = [.. from f in (DataFlow[])[DataFlow.Render, DataFlow.Capture]
                                                               from u in (Use[])[Use.Console, Use.Multimedia, Use.Communications]
                                                               select (f, u, devices.Get(f, u))];

    /// <summary>Only replaces virtual devices: a real one that is the default now was not put there by the setup.</summary>
    public void PutBack()
    {
        foreach (var (flow, use, id) in _was)
            if (id is not null && devices.Get(flow, use) is { } now && now != id && devices.IsVirtual(now)) devices.Set(id, use);
    }

    /// <summary>Two cables can both be taken, one for calls and one for all other sound. Then calls join the other sound, which frees one.</summary>
    /// <returns>Whether something changed.</returns>
    public static bool JoinSpeakers(IDefaultDevices devices) =>
        devices.Get(DataFlow.Render, Use.Multimedia) is { } main && devices.Get(DataFlow.Render, Use.Communications) is { } calls
        && main != calls && devices.IsVirtual(calls) && devices.Set(main, Use.Communications);
}
