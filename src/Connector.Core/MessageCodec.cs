using System.Buffers.Binary;
using System.Text;

namespace Connector.Core;

/// <summary>Frame: u16 LE body length, u8 type, body. The type byte is not counted in the length.</summary>
public static class MessageCodec
{
    public const int ProtocolVersion = 6;
    public const int MaxFrame = 16 * 1024;
    const int MaxMonitors = 64, MaxCoordinate = 1_000_000;

    static readonly UTF8Encoding Utf8 = new(false, throwOnInvalidBytes: true);

    enum T : byte
    {
        Hello = 1, Layout, Devices, ControlAllowed, AdminWindowActive, AudioStart, AudioStop, Ping,
        PairCommit, PairNonce, PairConfirm, MouseMoveTo, MouseButton, MouseWheel, Key, ReleaseAll,
        ClipboardStart, ClipboardPart, TabGrabbed, TabCarry, TabOpen, TabOpened,
        MicrophoneStart, MicrophoneStop, MicrophoneReady,
        ScreenStart, ScreenReady, ScreenStop,
        RemoteInfo, RemoteScreen,
        FilesOffer, FilesWanted, FilesHello,
    }

    public static byte[] Encode(ControlMessage m)
    {
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        var type = Write(w, m);
        w.Flush();
        if (body.Length > MaxFrame) throw new ArgumentException("Message is too large.", nameof(m));
        var frame = new byte[3 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(frame, (ushort)body.Length);
        frame[2] = (byte)type;
        body.ToArray().CopyTo(frame, 3);
        return frame;
    }

    static T Write(BinaryWriter w, ControlMessage m)
    {
        switch (m)
        {
            case Hello h: w.Write(h.ProtocolVersion); Str(w, h.MachineName); return T.Hello;
            case LayoutMsg l:
                w.Write((ushort)l.Monitors.Count);
                foreach (var r in l.Monitors) { w.Write(r.Left); w.Write(r.Top); w.Write(r.Right); w.Write(r.Bottom); }
                return T.Layout;
            case DevicesMsg d: List(w, d.Devices.Mice); List(w, d.Devices.Keyboards); List(w, d.Devices.Speakers); return T.Devices;
            case ControlAllowed c: w.Write(c.Allowed); return T.ControlAllowed;
            case AdminWindowActive a: w.Write(a.Active); return T.AdminWindowActive;
            case AudioStart a: B32(w, a.Key); return T.AudioStart;
            case AudioStop: return T.AudioStop;
            case Ping: return T.Ping;
            case PairCommit p: B32(w, p.Hash); return T.PairCommit;
            case PairNonce p: B32(w, p.Nonce); return T.PairNonce;
            case PairConfirm p: w.Write(p.Accepted); return T.PairConfirm;
            case MouseMoveTo p: w.Write(p.X); w.Write(p.Y); return T.MouseMoveTo;
            case MouseButtonMsg b: w.Write((byte)b.Button); w.Write(b.Down); return T.MouseButton;
            case MouseWheel v: w.Write(v.Delta); w.Write(v.Horizontal); return T.MouseWheel;
            case KeyMsg k: w.Write(k.Scan); w.Write(k.Extended); w.Write(k.Down); return T.Key;
            case ReleaseAll: return T.ReleaseAll;
            case ClipboardStart c: w.Write((byte)c.Kind); w.Write(c.Length); return T.ClipboardStart;
            case ClipboardPart c: w.Write((ushort)c.Data.Length); w.Write(c.Data); return T.ClipboardPart;
            case TabGrabbed: return T.TabGrabbed;
            case TabCarry: return T.TabCarry;
            case TabOpen o: Str(w, o.Browser); Str(w, o.Url); return T.TabOpen;
            case TabOpened o: w.Write(o.Ok); return T.TabOpened;
            case MicrophoneStart a: B32(w, a.Key); return T.MicrophoneStart;
            case MicrophoneStop: return T.MicrophoneStop;
            case MicrophoneReady a: w.Write(a.Ok); return T.MicrophoneReady;
            case ScreenStart a: B32(w, a.Key); w.Write(a.Width); w.Write(a.Height); return T.ScreenStart;
            case ScreenReady a: w.Write(a.Ok); return T.ScreenReady;
            case ScreenStop: return T.ScreenStop;
            case RemoteInfo a: w.Write(a.Allowed); Str(w, a.Link); return T.RemoteInfo;
            case RemoteScreen a: w.Write(a.Width); w.Write(a.Height); return T.RemoteScreen;
            case FilesOffer a: w.Write(a.Id); return T.FilesOffer;
            case FilesWanted a: w.Write(a.Offer); w.Write(a.Token); return T.FilesWanted;
            case FilesHello a: w.Write(a.Offer); w.Write(a.Token); return T.FilesHello;
            default: throw new ArgumentException($"Unknown message {m.GetType().Name}", nameof(m));
        }
    }

    static void Str(BinaryWriter w, string s) { var b = Utf8.GetBytes(s); w.Write((ushort)b.Length); w.Write(b); }
    static void List(BinaryWriter w, IReadOnlyList<string> l) { w.Write((ushort)l.Count); foreach (var s in l) Str(w, s); }
    static void B32(BinaryWriter w, byte[] b)
    {
        if (b.Length != 32) throw new ArgumentException("Expected 32 bytes.");
        w.Write(b);
    }

    /// <exception cref="InvalidDataException">Anything malformed. No other exception escapes.</exception>
    public static ControlMessage Decode(ReadOnlySpan<byte> typeAndBody)
    {
        var r = new Reader(typeAndBody);
        ControlMessage m = (T)r.U8() switch
        {
            T.Hello => new Hello(r.I32(), r.Str()),
            T.Layout => ReadLayout(ref r),
            T.Devices => new DevicesMsg(new(r.List(), r.List(), r.List())),
            T.ControlAllowed => new ControlAllowed(r.Bool()),
            T.AdminWindowActive => new AdminWindowActive(r.Bool()),
            T.AudioStart => new AudioStart(r.Bytes(32).ToArray()),
            T.AudioStop => new AudioStop(),
            T.Ping => new Ping(),
            T.PairCommit => new PairCommit(r.Bytes(32).ToArray()),
            T.PairNonce => new PairNonce(r.Bytes(32).ToArray()),
            T.PairConfirm => new PairConfirm(r.Bool()),
            T.MouseMoveTo => new MouseMoveTo(r.I32(), r.I32()),
            T.MouseButton => new MouseButtonMsg(ReadButton(ref r), r.Bool()),
            T.MouseWheel => new MouseWheel(r.I32(), r.Bool()),
            T.Key => new KeyMsg(r.U16(), r.Bool(), r.Bool()),
            T.ReleaseAll => new ReleaseAll(),
            T.ClipboardStart => ReadClipboardStart(ref r),
            T.ClipboardPart => new ClipboardPart(r.Bytes(r.U16()).ToArray()),
            T.TabGrabbed => new TabGrabbed(),
            T.TabCarry => new TabCarry(),
            T.TabOpen => new TabOpen(r.Str(), r.Str()),
            T.TabOpened => new TabOpened(r.Bool()),
            T.MicrophoneStart => new MicrophoneStart(r.Bytes(32).ToArray()),
            T.MicrophoneStop => new MicrophoneStop(),
            T.MicrophoneReady => new MicrophoneReady(r.Bool()),
            T.ScreenStart => ReadScreenStart(ref r),
            T.ScreenReady => new ScreenReady(r.Bool()),
            T.ScreenStop => new ScreenStop(),
            T.RemoteInfo => new RemoteInfo(r.Bool(), r.Str()),
            T.RemoteScreen => new RemoteScreen(r.I32(), r.I32()) is var s && IsScreen(s.Width, s.Height) ? s : throw new InvalidDataException("Bad screen size."),
            T.FilesOffer => new FilesOffer(r.I64()),
            T.FilesWanted => new FilesWanted(r.I64(), r.I64()),
            T.FilesHello => new FilesHello(r.I64(), r.I64()),
            _ => throw new InvalidDataException("Unknown message type."),
        };
        r.End();
        return m;
    }

    static MouseButton ReadButton(ref Reader r)
    {
        var b = (MouseButton)r.U8();
        return b <= MouseButton.X2 ? b : throw new InvalidDataException("Unknown mouse button.");
    }

    static ClipboardStart ReadClipboardStart(ref Reader r)
    {
        var m = new ClipboardStart((ClipboardKind)r.U8(), r.I32());
        return m.Kind <= ClipboardKind.Image && m.Length is > 0 and <= ClipboardPacking.MaxPacked ? m : throw new InvalidDataException("Bad clipboard.");
    }

    static ScreenStart ReadScreenStart(ref Reader r)
    {
        var m = new ScreenStart(r.Bytes(32).ToArray(), r.I32(), r.I32());
        return IsScreen(m.Width, m.Height) ? m : throw new InvalidDataException("Bad screen size.");
    }

    static bool IsScreen(int width, int height) => width is > 0 and <= Screen.ScreenModes.MaxWidth && height is > 0 and <= Screen.ScreenModes.MaxHeight && (width | height) % 2 == 0;

    static LayoutMsg ReadLayout(ref Reader r)
    {
        int n = r.U16();
        if (n is 0 or > MaxMonitors) throw new InvalidDataException("Bad monitor count.");
        var list = new RectI[n];
        for (int i = 0; i < n; i++)
        {
            var m = new RectI(r.I32(), r.I32(), r.I32(), r.I32());
            if (m.Left < -MaxCoordinate || m.Top < -MaxCoordinate || m.Right > MaxCoordinate || m.Bottom > MaxCoordinate
                || m.Left >= m.Right || m.Top >= m.Bottom) throw new InvalidDataException("Bad monitor rectangle.");
            list[i] = m;
        }
        return new(list);
    }

    /// <returns>Null when the stream ends cleanly between frames.</returns>
    public static async Task<ControlMessage?> ReadAsync(Stream s, CancellationToken ct)
    {
        var head = new byte[2];
        int got = await s.ReadAtLeastAsync(head, 2, throwOnEndOfStream: false, ct).ConfigureAwait(false);
        if (got == 0) return null;
        if (got < 2) throw new InvalidDataException("Stream ended inside a frame.");
        int length = BinaryPrimitives.ReadUInt16LittleEndian(head);
        if (length > MaxFrame) throw new InvalidDataException("Frame is too large.");
        var rest = new byte[length + 1];
        if (await s.ReadAtLeastAsync(rest, rest.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false) < rest.Length)
            throw new InvalidDataException("Stream ended inside a frame.");
        return Decode(rest);
    }

    ref struct Reader(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> _d = data;

        public ReadOnlySpan<byte> Bytes(int n)
        {
            if (_d.Length < n) throw new InvalidDataException("Message is too short.");
            var b = _d[..n];
            _d = _d[n..];
            return b;
        }
        public byte U8() => Bytes(1)[0];
        public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));
        public int I32() => BinaryPrimitives.ReadInt32LittleEndian(Bytes(4));
        public long I64() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));
        public bool Bool() => U8() switch { 0 => false, 1 => true, _ => throw new InvalidDataException("Bad boolean.") };
        public string Str()
        {
            try { return Utf8.GetString(Bytes(U16())); }
            catch (DecoderFallbackException) { throw new InvalidDataException("Bad text."); }
        }
        public string[] List()
        {
            int n = U16();
            if (n * 2 > _d.Length) throw new InvalidDataException("Bad list length.");
            var l = new string[n];
            for (int i = 0; i < n; i++) l[i] = Str();
            return l;
        }
        public readonly void End() { if (_d.Length != 0) throw new InvalidDataException("Message is too long."); }
    }
}
