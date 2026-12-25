using System.Net;
using System.Security.Cryptography;
using Connector.Core;

namespace Connector.Platform.Net;

/// <summary>One pairing attempt. Both users compare <see cref="Code"/>, then answer once.</summary>
public sealed class PairingSession : IDisposable
{
    readonly Link _link;
    readonly CancellationTokenSource _stop = new();
    readonly Task<bool> _peerAnswer;
    readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    PairingSession(Link link, string code)
    {
        _link = link;
        Code = code;
        _peerAnswer = ReadAnswer();
        PeerRejected = WatchRejection();
    }

    public string Code { get; }
    public string PeerName => _link.PeerName;
    public string PeerCertSha256Hex => _link.PeerCertSha256Hex;
    public IPAddress PeerAddress => _link.PeerAddress;
    /// <summary>Completes if the other side says no or goes away before accepting.</summary>
    public Task PeerRejected { get; }
    internal Task Ended => _ended.Task;

    /// <returns>True only if both sides accepted.</returns>
    public async Task<bool> ConfirmAsync(bool accept, CancellationToken ct)
    {
        try
        {
            await _link.Stream.WriteAsync(MessageCodec.Encode(new PairConfirm(accept)), ct).ConfigureAwait(false);
            return accept && await _peerAnswer.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { return false; }
        finally { Dispose(); }
    }

    async Task<bool> ReadAnswer()
    {
        try { return (await Handshake.ExpectAsync<PairConfirm>(_link.Stream, _stop.Token).ConfigureAwait(false)).Accepted; }
        catch (Exception) { return false; } // a broken connection counts as a no
    }

    async Task WatchRejection()
    {
        if (await _peerAnswer.ConfigureAwait(false)) await Task.Delay(Timeout.Infinite, _stop.Token).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _link.Stream.Dispose();
        _ended.TrySetResult();
    }

    // The order matters: the PC commits to its nonce before it sees the laptop's.
    internal static async Task<PairingSession> AsPcAsync(Link link, string ownCertHash, CancellationToken ct)
    {
        var nonce = RandomNumberGenerator.GetBytes(32);
        await link.Stream.WriteAsync(MessageCodec.Encode(new PairCommit(PairingCode.Commit(nonce))), ct).ConfigureAwait(false);
        var theirs = (await Handshake.ExpectAsync<PairNonce>(link.Stream, ct).ConfigureAwait(false)).Nonce;
        await link.Stream.WriteAsync(MessageCodec.Encode(new PairNonce(nonce)), ct).ConfigureAwait(false);
        return new(link, PairingCode.Compute(Hex(ownCertHash), Hex(link.PeerCertSha256Hex), nonce, theirs));
    }

    internal static async Task<PairingSession> AsLaptopAsync(Link link, string ownCertHash, CancellationToken ct)
    {
        var commit = (await Handshake.ExpectAsync<PairCommit>(link.Stream, ct).ConfigureAwait(false)).Hash;
        var nonce = RandomNumberGenerator.GetBytes(32);
        await link.Stream.WriteAsync(MessageCodec.Encode(new PairNonce(nonce)), ct).ConfigureAwait(false);
        var theirs = (await Handshake.ExpectAsync<PairNonce>(link.Stream, ct).ConfigureAwait(false)).Nonce;
        if (!PairingCode.Verify(commit, theirs)) throw new InvalidDataException("Pairing commitment does not match.");
        return new(link, PairingCode.Compute(Hex(link.PeerCertSha256Hex), Hex(ownCertHash), theirs, nonce));
    }

    static byte[] Hex(string s) => Convert.FromHexString(s);
}
