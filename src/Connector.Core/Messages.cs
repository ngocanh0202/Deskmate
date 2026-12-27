namespace Connector.Core;

public enum ClipboardKind : byte { Text, Image }
public enum MouseButton : byte { Left, Right, Middle, X1, X2 }

public abstract record ControlMessage;
public sealed record Hello(int ProtocolVersion, string MachineName) : ControlMessage;
public sealed record LayoutMsg(IReadOnlyList<RectI> Monitors) : ControlMessage;
public sealed record DevicesMsg(DeviceSnapshot Devices) : ControlMessage;
public sealed record DeviceSnapshot(IReadOnlyList<string> Mice, IReadOnlyList<string> Keyboards, IReadOnlyList<string> Speakers)
{
    /// <summary>A phone: it can play sound and nothing else.</summary>
    public bool IsSpeakerOnly => Mice.Count == 0 && Keyboards.Count == 0 && Speakers.Count > 0;
}
/// <summary>Laptop to PC: whether the laptop's user lets the PC control it.</summary>
public sealed record ControlAllowed(bool Allowed) : ControlMessage;
/// <summary>Laptop to PC: an admin window is blocking injected input.</summary>
public sealed record AdminWindowActive(bool Active) : ControlMessage;
public sealed record AudioStart(byte[] Key) : ControlMessage;
public sealed record AudioStop : ControlMessage;
public sealed record Ping : ControlMessage;
/// <summary>Something was copied: this many packed bytes follow in <see cref="ClipboardPart"/>s. It replaces one that is not complete yet.</summary>
public sealed record ClipboardStart(ClipboardKind Kind, int Length) : ControlMessage;
public sealed record ClipboardPart(byte[] Data) : ControlMessage;
/// <summary>Files were copied here. The other machine can ask for them by this number, over a connection of its own.</summary>
public sealed record FilesOffer(long Id) : ControlMessage;
/// <summary>Laptop to PC: open a connection for files, so that I can read what you offered.</summary>
/// <param name="Token">Comes back in <see cref="FilesHello"/>.</param>
public sealed record FilesWanted(long Offer, long Token) : ControlMessage;
/// <summary>From the PC, first on a connection for files.</summary>
/// <param name="Token">Zero when the PC wants to read, otherwise from the <see cref="FilesWanted"/> it answers.</param>
public sealed record FilesHello(long Offer, long Token) : ControlMessage;
/// <summary>The sender's microphone is on offer. The answer is <see cref="MicrophoneReady"/>.</summary>
public sealed record MicrophoneStart(byte[] Key) : ControlMessage;
public sealed record MicrophoneStop : ControlMessage;
/// <summary>False when no program here could hear it, or when another machine's microphone took its place.</summary>
public sealed record MicrophoneReady(bool Ok) : ControlMessage;
/// <summary>To the machine that becomes a screen: a picture of this size comes on its own connection. The answer is <see cref="ScreenReady"/>.</summary>
public sealed record ScreenStart(byte[] Key, int Width, int Height) : ControlMessage;
/// <summary>False when the user there does not want it, or it cannot be shown.</summary>
public sealed record ScreenReady(bool Ok) : ControlMessage;
/// <summary>From the PC: no more pictures. To the PC: the user closed them.</summary>
public sealed record ScreenStop : ControlMessage;
/// <summary>To the PC: the left button went down on a browser tab, so a drag may carry it to another machine.</summary>
public sealed record TabGrabbed : ControlMessage;
/// <summary>Open the page of a carried tab. The answer is <see cref="TabOpened"/>.</summary>
/// <param name="Browser">Program name without extension, such as "msedge".</param>
public sealed record TabOpen(string Browser, string Url) : ControlMessage;
public sealed record TabOpened(bool Ok) : ControlMessage;
public sealed record PairCommit(byte[] Hash) : ControlMessage;
public sealed record PairNonce(byte[] Nonce) : ControlMessage;
public sealed record PairConfirm(bool Accepted) : ControlMessage;

/// <summary>Whether the PC may see and control this machine from afar, and the link for that from another network. Empty when there is none.</summary>
public sealed record RemoteInfo(bool Allowed, string Link) : ControlMessage;
/// <summary>The size of the pictures that follow, on a connection for remote control.</summary>
public sealed record RemoteScreen(int Width, int Height) : ControlMessage;

/// <summary>Messages that act on the laptop's mouse and keyboard.</summary>
public abstract record InputMessage : ControlMessage;
public sealed record MouseMoveTo(int X, int Y) : InputMessage;
public sealed record MouseButtonMsg(MouseButton Button, bool Down) : InputMessage;
public sealed record MouseWheel(int Delta, bool Horizontal) : InputMessage;
public sealed record KeyMsg(ushort Scan, bool Extended, bool Down) : InputMessage;
public sealed record ReleaseAll : InputMessage;
/// <summary>The tab being dragged leaves for the PC.</summary>
public sealed record TabCarry : InputMessage;
