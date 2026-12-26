using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace Connector.Platform.Os;

public sealed record UpdateInfo(Version Version, string Url, string Sha256);

/// <param name="Name">In each release.</param>
/// <param name="Checksum">Its name in latest.json, which build.yml writes.</param>
public sealed record UpdateFile(string Name, string Checksum)
{
    public static readonly UpdateFile Windows = new("Deskmate-Setup.exe", "sha256"), Phone = new("Deskmate.apk", "apkSha256");
}

/// <summary>Finds and downloads newer releases from the project's GitHub page. It sends nothing about the user.</summary>
public sealed class Updater(HttpMessageHandler http, Version current, string directory, UpdateFile? file = null)
{
    const string LatestFile = "https://github.com/ngocanh0202/Deskmate/releases/latest/download/latest.json"; // written by build.yml
    const string LatestApi = "https://api.github.com/repos/ngocanh0202/Deskmate/releases/latest";
    const string Downloads = "https://github.com/ngocanh0202/Deskmate/releases/download/";
    readonly UpdateFile _file = file ?? UpdateFile.Windows;

    readonly HttpClient _client = new(http) { Timeout = TimeSpan.FromMinutes(10), DefaultRequestHeaders = { { "User-Agent", "Deskmate" } } };

    /// <summary>How long a download may go without receiving anything.</summary>
    internal TimeSpan StallLimit { get; init; } = TimeSpan.FromSeconds(30);
    public Version Current => current;

    /// <returns>Null when there is nothing newer that can be trusted.</returns>
    /// <exception cref="DownloadException"/>
    public async Task<UpdateInfo?> CheckAsync(CancellationToken ct)
    {
        // The plain file has no limit. The API answers only 60 questions an hour from one network.
        try { return await FromFile(ct).ConfigureAwait(false); }
        catch (Exception e) when (IsTrouble(e, ct)) { }
        try { return await FromApi(ct).ConfigureAwait(false); }
        catch (Exception e) when (IsTrouble(e, ct)) { throw new DownloadException("Could not check for updates.", e); }
    }

    static bool IsTrouble(Exception e, CancellationToken ct) =>
        e is HttpRequestException or IOException or JsonException or InvalidOperationException or KeyNotFoundException
        || (e is OperationCanceledException && !ct.IsCancellationRequested);

    async Task<UpdateInfo?> FromFile(CancellationToken ct)
    {
        using var json = await Read(LatestFile, ct).ConfigureAwait(false);
        var sha = json.RootElement.GetProperty(_file.Checksum).GetString();
        if (!Version.TryParse(json.RootElement.GetProperty("version").GetString(), out var version) || sha?.Length != 64) throw new JsonException("Not a release file.");
        return version <= current ? null : new(version, $"{Downloads}v{version}/{_file.Name}", sha);
    }

    async Task<UpdateInfo?> FromApi(CancellationToken ct)
    {
        try
        {
            using var json = await Read(LatestApi, ct).ConfigureAwait(false);
            var root = json.RootElement;
            if (!Version.TryParse(root.GetProperty("tag_name").GetString()?.TrimStart('v'), out var version) || version <= current) return null;
            foreach (var asset in root.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != _file.Name) continue;
                var url = asset.GetProperty("browser_download_url").GetString() ?? "";
                var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
                if (url.StartsWith(Downloads, StringComparison.Ordinal) && digest.StartsWith("sha256:") && digest.Length == 71)
                    return new(version, url, digest[7..]);
            }
            return null;
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { return null; } // no release yet
    }

    async Task<JsonDocument> Read(string url, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        using var r = await _client.GetAsync(url, limit.Token).ConfigureAwait(false);
        if (r.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
            && r.Headers.TryGetValues("X-RateLimit-Remaining", out var left) && left.First() == "0"
            && r.Headers.TryGetValues("X-RateLimit-Reset", out var reset) && long.TryParse(reset.First(), out var at))
            throw new DownloadException("GitHub's limit is used up.") { RetryAt = DateTimeOffset.FromUnixTimeSeconds(at) };
        r.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false));
    }

    /// <param name="progress">Given 0 to 1, on a background thread.</param>
    /// <returns>The path of the verified installer.</returns>
    /// <exception cref="DownloadException"/>
    public async Task<string> DownloadAsync(UpdateInfo info, Action<double> progress, CancellationToken ct)
    {
        var path = Path.Combine(directory, _file.Name);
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
