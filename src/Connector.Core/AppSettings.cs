using System.Text.Json.Serialization;

namespace Connector.Core;

public enum Role { Unset, Pc, Laptop }
public enum AppTheme { Windows, Light, Dark }
/// <summary>Where a machine's own sound comes out. The names in the file are from when only the PC could send.</summary>
public enum SoundTarget { [JsonStringEnumMemberName("Pc")] Here, [JsonStringEnumMemberName("Laptop")] Other, Both }
/// <param name="RemoteLink">On the PC: how to reach it from another network, as it last said or as the user pasted.</param>
/// <param name="IsSpeakerOnly">On the PC: it is a phone.</param>
public sealed record PairedMachine(string Name, string CertSha256Hex, string? LastAddress, string? RemoteLink = null, bool IsSpeakerOnly = false);
/// <summary>What carries remote control between two networks.</summary>
public enum TunnelKind { Cloudflare, Ngrok }
/// <summary>The mute state to put back if the app stopped while it was holding the speakers silent.</summary>
public sealed record MuteState(string DeviceId, bool WasMuted);

/// <summary>The default microphone to put back, for one of the uses Windows tells apart, if it is still ours.</summary>
public sealed record PreviousMicrophone(int Use, string Was, string Ours);

/// <summary>The volume of a microphone, 0 to 1, to put back if it is still ours.</summary>
public sealed record PreviousVolume(string Device, double Was, double Ours);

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
    /// <summary>What is copied on this machine can be pasted on the others, and the other way round.</summary>
    public bool ShareClipboard { get; init; } = true;
    /// <summary>A browser tab dragged past the edge opens on the machine there.</summary>
    public bool ShareTabs { get; init; } = true;
    /// <summary>The other machine may use this one's microphone. Off until the user asks for it, and again after any machine is forgotten. The PC sends it to the first machine only.</summary>
    public bool ShareMicrophone { get; init; }
    /// <summary>The device id of the microphone the user picked. Null to let Deskmate choose.</summary>
    public string? Microphone { get; init; }
    /// <summary>A microphone whose volume the user changed after Deskmate had raised it, so it is left alone.</summary>
    public string? OwnVolume { get; init; }
    /// <summary>On the PC: the first machine shows an extra monitor of this one instead of its own desktop.</summary>
    public bool SecondScreen { get; init; }
    /// <summary>The PC may see this machine's screen and control it from a window. Off until the user asks for it, and again after the PC is forgotten.</summary>
    public bool AllowRemote { get; init; }
    /// <summary>Also from another network, through a tunnel.</summary>
    public bool RemoteInternet { get; init; }
    public TunnelKind RemoteTunnel { get; init; }
    /// <summary>The secret part of the link. See <see cref="RemoteAddress"/>.</summary>
    public string? RemoteToken { get; init; }
    public bool StartWithWindows { get; init; }
    public bool RunElevated { get; init; }
    /// <summary>The logon task exists. Only an admin copy can change it.</summary>
    public bool LogonTaskMade { get; init; }
    public bool AskElevation { get; init; } = true;
    public AppTheme Theme { get; init; } = AppTheme.Windows;
    public bool AutoCheckUpdates { get; init; } = true;
    public PairedMachine? Peer { get; init; }
    /// <summary>A second machine beside the PC, at <see cref="SecondSide"/>. Only on the PC, and only with a <see cref="Peer"/>.</summary>
    public PairedMachine? Peer2 { get; init; }
    /// <summary>The side the user chose for the second machine. Null in settings from before there was a choice. Read <see cref="SecondSide"/>.</summary>
    public Side? SecondPlace { get; init; }
    [JsonIgnore] public Side SecondSide => SecondPlace is { } s && s != LaptopSide ? s : LaptopSide.Opposite();

    /// <summary>The settings with one machine at this side. A machine that was there takes the place it leaves.</summary>
    public AppSettings Placed(bool second, Side side)
    {
        var (first, other) = (LaptopSide, SecondSide);
        if (second) (first, other) = (side == first ? other : first, side);
        else (first, other) = (side, side == other ? first : other);
        return this with { LaptopSide = first, SecondPlace = other };
    }
    /// <summary>The PC's sound goes to the second machine rather than the first.</summary>
    public bool SoundToSecond { get; init; }

    /// <summary>The settings after forgetting one machine. A second machine then becomes the first, but stays on its side.</summary>
    public AppSettings Without(bool second)
    {
        var s = SoundToSecond == second ? this with { SoundTarget = SoundTarget.Here } : this;
        s = s with { SoundToSecond = false, ShareMicrophone = false, SecondScreen = false, Peer2 = null, SecondPlace = null };
        if (second) return s;
        return Peer2 is null ? s with { Peer = null } : s with { Peer = Peer2, LaptopSide = SecondSide };
    }
    /// <summary>The settings with the two machines in each other's place. Each stays on its side, and the sound goes where it went.
    /// Only the first machine can be a second screen or get the microphone.</summary>
    public AppSettings Swapped() => Peer is null || Peer2 is null ? this
        : this with { Peer = Peer2, Peer2 = Peer, LaptopSide = SecondSide, SecondPlace = LaptopSide, SoundToSecond = !SoundToSecond };

    /// <summary>Usually none or one. A device unplugged while muted stays here until it is back.</summary>
    public IReadOnlyList<MuteState> PendingMutes { get; init; } = [];
    /// <summary>The default microphones to put back when the other machine's microphone stops.</summary>
    public IReadOnlyList<PreviousMicrophone> PendingMicrophones { get; init; } = [];
    public PreviousVolume? PendingVolume { get; init; }
    /// <summary>The user said no to a virtual cable, so it is not offered by itself again.</summary>
    public bool CableDeclined { get; init; }
}
