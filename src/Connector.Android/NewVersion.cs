using System.Text.Json;

namespace Connector.Android;

/// <summary>Asks GitHub whether there is a newer version. The user then gets it from the page.</summary>
static class NewVersion
{
    const string Releases = "https://github.com/ngocanh0202/Deskmate/releases/latest";
    public const string Page = Releases;

    /// <returns>Null if there is none, or if it cannot be said.</returns>
    public static async Task<string?> AfterAsync(string? own)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.Add("User-Agent", "Deskmate");
            using var json = JsonDocument.Parse(await http.GetStringAsync(Releases + "/download/latest.json").ConfigureAwait(false));
            return json.RootElement.GetProperty("version").GetString() is { } latest && Version.TryParse(latest, out var l) && Version.TryParse(own, out var o) && l > o ? latest : null;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }
}
