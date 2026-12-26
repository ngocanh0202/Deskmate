using System.Security.Cryptography;

namespace Connector.Core;

/// <summary>
/// The link to a machine on another network: the tunnel's address and a secret path. The path only keeps strangers from
/// taking up its time; who gets in is decided by the certificates from pairing.
/// </summary>
public static class RemoteAddress
{
    public static string NewToken() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    public static string Make(string tunnel, string token) => tunnel.TrimEnd('/') + "/" + token;

    /// <returns>Null if it is not such a link.</returns>
    public static Uri? Parse(string text) =>
        Uri.TryCreate(text.Trim().TrimEnd('/'), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.UserInfo.Length == 0
        && u.Query.Length == 0 && u.Fragment.Length == 0 && u.AbsolutePath is { Length: 33 } p && p.AsSpan(1).ContainsAnyExcept("0123456789abcdef") == false ? u : null;
}
