using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace Connector.Platform.Os;

public sealed record UpdateInfo(Version Version, string Url, string Sha256);

/// <summary>Finds and downloads newer releases from the project's GitHub page. It sends nothing about the user.</summary>
public sealed class Updater(HttpMessageHandler http, Version current, string directory)
{
    const string Latest = "https://api.github.com/repos/ngocanh0202/Deskmate/releases/latest";
    const string Downloads = "https://github.com/ngocanh0202/Deskmate/releases/download/";
    const string SetupName = "Deskmate-Setup.exe";

    readonly HttpClient _client = new(http) { Timeout = TimeSpan.FromMinutes(10), DefaultRequestHeaders = { { "User-Agent", "Deskmate" } } };

    /// <summary>How long a download may go without receiving anything.</summary>
    internal TimeSpan StallLimit { get; init; } = TimeSpan.FromSeconds(30);
    public Version Current => current;

    /// <returns>Null when there is nothing newer that can be trusted.</returns>
    /// <exception cref="DownloadException"/>
    public async Task<UpdateInfo?> CheckAsync(CancellationToken ct)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            using var r = await _client.GetAsync(Latest, limit.Token).ConfigureAwait(false);
            if (r.StatusCode == HttpStatusCode.NotFound) return null; // no release yet
            r.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false));
            var root = json.RootElement;
            if (!Version.TryParse(root.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version) || version <= current) return null;
            foreach (var asset in root.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != SetupName) continue;
                var url = asset.GetProperty("browser_download_url").GetString() ?? "";
                var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
                if (url.StartsWith(Downloads, StringComparison.Ordinal) && digest.StartsWith("sha256:") && digest.Length == 71)
                    return new(version, url, digest[7..]);
            }
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException
            || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new DownloadException("Could not check for updates.", e);
        }
    }

    /// <param name="progress">Given 0 to 1, on a background thread.</param>
    /// <returns>The path of the verified installer.</returns>
    /// <exception cref="DownloadException"/>
    public async Task<string> DownloadAsync(UpdateInfo info, Action<double> progress, CancellationToken ct)
    {
        var path = Path.Combine(directory, SetupName);
        await VerifiedDownload.GetAsync(_client, info.Url, info.Sha256, path, StallLimit, progress, ct).ConfigureAwait(false);
        return path;
    }

    /// <summary>Not started as admin: the installer asks for that itself, and only then can it open the app again without it.</summary>
    internal static ProcessStartInfo InstallerStart(string path) => new(path, "/SILENT /SUPPRESSMSGBOXES /NORESTART /relaunch=1") { UseShellExecute = false };

    /// <summary>Starts the installer, which closes this app, replaces it and opens it again.</summary>
    /// <remarks>Returns only when nothing was installed, usually because the user said no in the Windows prompt.</remarks>
    /// <exception cref="DownloadException"/>
    public static void Install(string path, UpdateInfo info)
    {
        try
        {
            // Held open and checked again, so nothing can swap the file while Windows asks the user.
            using var hold = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!VerifiedDownload.Matches(hold, info.Sha256)) throw new DownloadException("The installer was changed after the download.");
            using var p = Process.Start(InstallerStart(path))!;
            p.WaitForExit();
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException) { throw new DownloadException("The installer cannot be opened.", e); }
    }
}
