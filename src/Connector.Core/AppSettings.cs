namespace Connector.Core;

public enum Role { Unset, Pc, Laptop }
public enum AppTheme { Windows, Light, Dark }
public enum AudioTarget { Pc, Laptop, Both }
public sealed record PairedMachine(string Name, string CertSha256Hex, string? LastAddress);
/// <summary>The mute state to put back if the app stopped while it was holding the PC silent.</summary>
public sealed record MuteState(string DeviceId, bool WasMuted);

public sealed record AppSettings
{
    public Role Role { get; init; } = Role.Unset;
    public Side LaptopSide { get; init; } = Side.Left;
    public bool InputEnabled { get; init; } = true;
    public bool AllowControl { get; init; } = true;
    public AudioTarget AudioTarget { get; init; } = AudioTarget.Pc;
    public int LaptopVolume { get; init; } = 100;
    public bool StartWithWindows { get; init; }
    public bool RunElevated { get; init; }
    /// <summary>The logon task exists. Only an admin copy can change it.</summary>
    public bool LogonTaskMade { get; init; }
    public bool AskElevation { get; init; } = true;
    public AppTheme Theme { get; init; } = AppTheme.Windows;
    public bool AutoCheckUpdates { get; init; } = true;
    public PairedMachine? Peer { get; init; }
    /// <summary>Usually none or one. A device unplugged while muted stays here until it is back.</summary>
    public IReadOnlyList<MuteState> PendingMutes { get; init; } = [];
}
