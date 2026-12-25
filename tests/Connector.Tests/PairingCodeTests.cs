using Connector.Core;
namespace Connector.Tests;

public class PairingCodeTests
{
    static byte[] Fill(byte b) => [.. Enumerable.Repeat(b, 32)];

    [Fact]
    public void Code_matches_an_independent_calculation()
    {
        var h = System.Security.Cryptography.SHA256.HashData(
            [.. "connector-pair-v1"u8, .. Fill(1), .. Fill(2), .. Fill(3), .. Fill(4)]);
        uint n = (uint)(h[0] << 24 | h[1] << 16 | h[2] << 8 | h[3]);
        Assert.Equal((n % 1_000_000).ToString("D6"), PairingCode.Compute(Fill(1), Fill(2), Fill(3), Fill(4)));
    }

    [Fact]
    public void Any_changed_input_changes_the_code()
    {
        var code = PairingCode.Compute(Fill(1), Fill(2), Fill(3), Fill(4));
        Assert.Equal(6, code.Length);
        Assert.NotEqual(code, PairingCode.Compute(Fill(9), Fill(2), Fill(3), Fill(4)));
        Assert.NotEqual(code, PairingCode.Compute(Fill(1), Fill(9), Fill(3), Fill(4)));
        Assert.NotEqual(code, PairingCode.Compute(Fill(1), Fill(2), Fill(9), Fill(4)));
        Assert.NotEqual(code, PairingCode.Compute(Fill(1), Fill(2), Fill(3), Fill(9)));
    }

    [Fact]
    public void Commitment_rejects_a_one_bit_change()
    {
        var n = Fill(7);
        var c = PairingCode.Commit(n);
        Assert.True(PairingCode.Verify(c, n));
        n[31] ^= 1;
        Assert.False(PairingCode.Verify(c, n));
    }
}
