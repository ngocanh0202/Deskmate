using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Connector.Core.Screen;

public enum ScreenDirection : byte { Picture, Answer }

/// <summary>
/// Encrypted records on the picture's own TCP connection: u32 LE length of what follows, the data, 16-byte tag.
/// The nonce is the direction and the record's number, which both sides count, so a key must be used for one connection only.
/// </summary>
public sealed class ScreenRecords(byte[] key) : IDisposable
{
    /// <summary>One frame of the largest screen stays far below this.</summary>
    public const int MaxData = 8 << 20;
    const int TagBytes = 16;

    readonly AesGcm _aes = new(key, TagBytes);

    static void Nonce(Span<byte> nonce, ScreenDirection direction, ulong number)
    {
        nonce.Clear();
        nonce[0] = (byte)direction;
        BinaryPrimitives.WriteUInt64LittleEndian(nonce[4..], number);
    }

    public byte[] Seal(ScreenDirection direction, ulong number, ReadOnlySpan<byte> data)
    {
        if (data.Length > MaxData) throw new ArgumentException("The record is too large.", nameof(data));
        var r = new byte[4 + data.Length + TagBytes];
        BinaryPrimitives.WriteInt32LittleEndian(r, data.Length + TagBytes);
        Span<byte> nonce = stackalloc byte[12];
        Nonce(nonce, direction, number);
        lock (_aes) _aes.Encrypt(nonce, data, r.AsSpan(4, data.Length), r.AsSpan(4 + data.Length));
        return r;
    }

    /// <summary>How many bytes follow these four.</summary>
    /// <exception cref="InvalidDataException">No record has that length.</exception>
    public static int Length(ReadOnlySpan<byte> head) =>
        BinaryPrimitives.ReadUInt32LittleEndian(head) is >= TagBytes and <= MaxData + TagBytes and var n ? (int)n : throw new InvalidDataException("Bad record length.");

    /// <returns>Null for anything but the record with this number, sealed with this key for this direction.</returns>
    public byte[]? Open(ScreenDirection direction, ulong number, ReadOnlySpan<byte> body)
    {
        if (body.Length < TagBytes) return null;
        var data = new byte[body.Length - TagBytes];
        Span<byte> nonce = stackalloc byte[12];
        Nonce(nonce, direction, number);
        try { lock (_aes) _aes.Decrypt(nonce, body[..data.Length], body[data.Length..], data); }
        catch (AuthenticationTagMismatchException) { return null; }
        return data;
    }

    public void Dispose() => _aes.Dispose();
}
