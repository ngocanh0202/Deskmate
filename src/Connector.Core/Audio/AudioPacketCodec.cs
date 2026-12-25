using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Connector.Core.Audio;

/// <summary>
/// One encrypted packet: u32 LE sequence number, 960 bytes of sound, 16-byte tag. The nonce is the sequence
/// number, so a key must be used for one stream only. Not thread safe.
/// </summary>
public sealed class AudioPacketCodec(byte[] key) : IDisposable
{
    /// <summary>5 ms at 48 kHz, stereo, 16 bit.</summary>
    public const int FrameBytes = 960;
    public const int PacketBytes = 4 + FrameBytes + TagBytes;
    const int TagBytes = 16;

    readonly AesGcm _aes = new(key, TagBytes);

    public byte[] Seal(uint seq, ReadOnlySpan<byte> pcm)
    {
        var p = new byte[PacketBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(p, seq);
        Span<byte> nonce = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(nonce[8..], seq);
        _aes.Encrypt(nonce, pcm, p.AsSpan(4, FrameBytes), p.AsSpan(4 + FrameBytes));
        return p;
    }

    /// <returns>False for anything not sealed with this key.</returns>
    public bool TryOpen(ReadOnlySpan<byte> packet, Span<byte> pcm, out uint seq)
    {
        seq = 0;
        if (packet.Length != PacketBytes) return false;
        Span<byte> nonce = stackalloc byte[12];
        packet[..4].CopyTo(nonce[8..]);
        try { _aes.Decrypt(nonce, packet.Slice(4, FrameBytes), packet[(4 + FrameBytes)..], pcm[..FrameBytes]); }
        catch (AuthenticationTagMismatchException) { return false; }
        seq = BinaryPrimitives.ReadUInt32LittleEndian(packet);
        return true;
    }

    public void Dispose() => _aes.Dispose();
}
