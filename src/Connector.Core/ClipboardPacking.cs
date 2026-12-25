using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Connector.Core;

/// <summary>What was copied. Text is UTF-8; an image is a Windows DIB, header first.</summary>
public sealed record ClipboardContent(ClipboardKind Kind, byte[] Data)
{
    public static ClipboardContent OfText(string s) => new(ClipboardKind.Text, Encoding.UTF8.GetBytes(s));
    public string Text => Encoding.UTF8.GetString(Data);
    public bool Same(ClipboardContent? other) => other is not null && Kind == other.Kind && Data.AsSpan().SequenceEqual(other.Data);
}

/// <summary>Packs copied content into small messages, so mouse moves can pass between them, and puts it together again.</summary>
public static class ClipboardPacking
{
    /// <summary>A 4K screen is 33 MB before packing.</summary>
    public const int MaxData = 128 << 20, MaxPacked = 32 << 20;
    const int PartBytes = 8 * 1024;

    /// <returns>Null when it is empty or too large to send.</returns>
    public static ControlMessage[]? Pack(ClipboardContent c)
    {
        if (c.Data.Length is 0 or > MaxData) return null;
        var packed = new MemoryStream();
        using (var z = new DeflateStream(packed, CompressionLevel.Fastest, leaveOpen: true)) z.Write(c.Data);
        if (packed.Length > MaxPacked) return null;
        return [new ClipboardStart(c.Kind, (int)packed.Length), .. packed.ToArray().Chunk(PartBytes).Select(p => new ClipboardPart(p))];
    }

    /// <summary>One per connection. Feed it every clipboard message in order.</summary>
    public sealed class Receiver
    {
        ClipboardKind _kind;
        byte[]? _packed;
        int _got;

        /// <returns>The content once its last part is in. Null otherwise, and for content that makes no sense.</returns>
        public ClipboardContent? Add(ControlMessage m)
        {
            if (m is ClipboardStart s) { (_kind, _packed, _got) = (s.Kind, new byte[s.Length], 0); return null; }
            if (m is not ClipboardPart p || _packed is null) return null;
            if (p.Data.Length > _packed.Length - _got) { _packed = null; return null; }
            p.Data.CopyTo(_packed, _got);
            _got += p.Data.Length;
            if (_got < _packed.Length) return null;
            var packed = _packed;
            _packed = null;
            return Unpack(packed) is { } data && (_kind == ClipboardKind.Text || IsDib(data)) ? new(_kind, data) : null;
        }

        static byte[]? Unpack(byte[] packed)
        {
            try
            {
                using var z = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
                var all = new MemoryStream();
                var piece = new byte[81920];
                for (int n; (n = z.Read(piece)) > 0;)
                {
                    if (all.Length + n > MaxData) return null;
                    all.Write(piece, 0, n);
                }
                return all.Length == 0 ? null : all.ToArray();
            }
            catch (InvalidDataException) { return null; }
        }
    }

    /// <summary>Other programs trust the size in the header, so it must fit the data.</summary>
    public static bool IsDib(ReadOnlySpan<byte> d)
    {
        if (d.Length < 40) return false;
        static int I32(ReadOnlySpan<byte> s, int at) => BinaryPrimitives.ReadInt32LittleEndian(s[at..]);
        int header = I32(d, 0), bits = BinaryPrimitives.ReadUInt16LittleEndian(d[14..]), compression = I32(d, 16);
        long width = I32(d, 4), height = Math.Abs((long)I32(d, 8));
        uint colours = (uint)I32(d, 32);
        if (header is not (40 or 108 or 124) || width is < 1 or > 65535 || height is < 1 or > 65535) return false;
        if (compression is not (0 or 3) || bits is not (1 or 4 or 8 or 16 or 24 or 32) || colours > 256) return false;
        long table = 4 * (colours > 0 ? colours : bits <= 8 ? 1u << bits : 0) + (compression == 3 && header == 40 ? 12 : 0);
        return d.Length >= header + table + (width * bits + 31) / 32 * 4 * height;
    }
}
