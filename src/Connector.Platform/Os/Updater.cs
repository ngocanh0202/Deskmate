using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace Connector.Platform.Os;

public sealed record UpdateInfo(Version Version, string Url, string Sha256);

/// <summary>The update could not be checked, downloaded or trusted.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Finds and downloads newer releases from the project's GitHub page. It sends nothing about the user.</summary>
public sealed class Updater(HttpMessageHandler http, Version current, string directory)
{
    const string Latest = "https://api.github.com/repos/ngocanh0202/Deskmate/releases/latest";
    const string Downloads = "https://github.com/ngocanh0202/Deskmate/releases/download/";
    const string SetupName = "Deskmate-Setup.exe";

    readonly HttpClient _client = new(http) { Timeout = TimeSpan.FromMinutes(10), DefaultRequestHeaders = { { "User-Agent", "Deskmate" } } };

    public Version Current => current;

    /// <returns>Null when there is nothing newer that can be trusted.</returns>
    /// <exception cref="UpdateException"/>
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
            throw new UpdateException("Could not check for updates.", e);
        }
    }

    /// <param name="progress">Given 0 to 1, on a background thread.</param>
    /// <returns>The path of the verified installer.</returns>
    /// <exception cref="UpdateException"/>
    public async Task<string> DownloadAsync(UpdateInfo info, Action<double> progress, CancellationToken ct)
    {
        var path = Path.Combine(directory, SetupName);
        try
        {
            Directory.CreateDirectory(directory);
            using (var r = await _client.GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                r.EnsureSuccessStatusCode();
                long total = r.Content.Headers.ContentLength ?? 0, done = 0;
                await using var from = await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var to = File.Create(path);
                var buffer = new byte[81920];
                for (int n; (n = await from.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0;)
                {
                    await to.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    done += n;
                    if (total > 0) progress((double)done / total);
                }
            }
            using (var check = File.OpenRead(path)) if (Matches(check, info)) return path;
            File.Delete(path);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException) { throw new UpdateException("The download failed.", e); }
        throw new UpdateException("The downloaded file does not match its checksum.");
    }

    static bool Matches(Stream file, UpdateInfo info) => Convert.ToHexString(SHA256.HashData(file)).Equals(info.Sha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>Starts the installer, which closes this app, replaces it and opens it again.</summary>
    /// <returns>False if the user said no in the Windows prompt.</returns>
    /// <exception cref="UpdateException"/>
    public static bool Install(string path, UpdateInfo info)
    {
        try
        {
            // Held open and checked again, so nothing can swap the file while Windows asks the user.
            using var hold = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!Matches(hold, info)) throw new UpdateException("The installer was changed after the download.");
            using var p = Process.Start(new ProcessStartInfo(path, "/SILENT /SUPPRESSMSGBOXES /NORESTART /relaunch=1") { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch (Win32Exception) { return false; }
        catch (IOException e) { throw new UpdateException("The installer cannot be opened.", e); }
    }
}
