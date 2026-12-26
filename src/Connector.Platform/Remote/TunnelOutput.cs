using System.Text.Json;
using System.Text.RegularExpressions;
using Connector.Core;

namespace Connector.Platform.Remote;

/// <summary>Understands what a tunnel program says about itself, line by line. The lines are not kept: an error may repeat the user's token.</summary>
public sealed partial class TunnelOutput(TunnelKind kind)
{
    /// <summary>No token, one that is not one, a withdrawn one, a wrong one.</summary>
    static readonly string[] TokenErrors = ["ERR_NGROK_4018", "ERR_NGROK_105", "ERR_NGROK_106", "ERR_NGROK_107"];

    string? _named;
    bool _registered;

    /// <summary>Where the tunnel can be reached. Null until it works.</summary>
    public string? Address => kind == TunnelKind.Ngrok || _registered ? _named : null;
    public bool NeedsToken { get; private set; }
    /// <summary>ngrok's own code for what went wrong, such as ERR_NGROK_108.</summary>
    public string? Error { get; private set; }
    /// <summary>It goes on, but will never work again.</summary>
    public bool IsOver { get; private set; }

    public void Read(string line)
    {
        if (kind == TunnelKind.Cloudflare)
        {
            if (QuickTunnel().Match(line) is { Success: true } m && m.Value != "https://api.trycloudflare.com") _named = m.Value;
            _registered |= line.Contains("Registered tunnel connection", StringComparison.Ordinal);
            IsOver |= line.Contains("Tunnel not found", StringComparison.Ordinal);
            return;
        }
        if (NgrokError().Match(line) is { Success: true } e) { Error = e.Value; NeedsToken = TokenErrors.Contains(e.Value); }
        try
        {
            using var json = JsonDocument.Parse(line);
            if (json.RootElement is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty("msg", out var msg) && msg.ValueEquals("started tunnel")
                && o.TryGetProperty("url", out var url) && url.GetString() is { } u && u.StartsWith("https://", StringComparison.Ordinal)) _named = u;
        }
        catch (Exception x) when (x is JsonException or InvalidOperationException) { }
    }

    [GeneratedRegex(@"https://[a-z0-9-]+\.trycloudflare\.com")] private static partial Regex QuickTunnel();
    [GeneratedRegex(@"ERR_NGROK_\d+")] private static partial Regex NgrokError();
}
