using System.Text.Json.Serialization;

namespace Connector.Core;

public enum Role { Unset, Pc, Laptop }
public enum AppTheme { Windows, Light, Dark }
/// <summary>Where a machine's own sound comes out. The names in the file are from when only the PC could send.</summary>
public enum SoundTarget { [JsonStringEnumMemberName("Pc")] Here, [JsonStringEnumMemberName("Laptop")] Other, Both }
public sealed record PairedMachine(string Name, string CertSha256Hex, string? LastAddress);
/// <summary>The mute state to put back if the app stopped while it was holding the speakers silent.</summary>
public sealed record MuteState(string DeviceId, bool WasMuted);

public sealed record AppSettings
{
    public Role Role { get; init; } = Role.Unset;
    public Side LaptopSide { get; init; } = Side.Left;
    public bool InputEnabled { get; init; } = true;
    public bool AllowControl { get; init; } = true;
    [JsonPropertyName("AudioTarget")] public SoundTarget SoundTarget { get; init; } = SoundTarget.Here;
    [JsonPropertyName("LaptopVolume")] public int OtherVolume { get; init; } = 100;
    /// <summary>While playing the other machine's sound here: less delay rather than fewer dropouts.</summary>
    public bool LowDelay { get; init; }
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
