using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Connector.Core;

/// <summary>
/// The 6-digit code both screens show. Each side commits to or sends its nonce before learning the
/// other's, so someone in the middle gets one guess in a million instead of searching for a match.
/// </summary>
public static class PairingCode
{
    public static byte[] Commit(byte[] nonce) => SHA256.HashData(nonce);

    public static bool Verify(byte[] commit, byte[] nonce) => CryptographicOperations.FixedTimeEquals(commit, Commit(nonce));

    public static string Compute(byte[] pcCertHash, byte[] laptopCertHash, byte[] pcNonce, byte[] laptopNonce)
    {
        var hash = SHA256.HashData([.. "connector-pair-v1"u8, .. pcCertHash, .. laptopCertHash, .. pcNonce, .. laptopNonce]);
        return (BinaryPrimitives.ReadUInt32BigEndian(hash) % 1_000_000).ToString("D6");
    }
}
