using System.IO.Compression;
using System.Security.Cryptography;

namespace Connector.Platform.Os;

/// <summary>Something could not be checked, downloaded or trusted.</summary>
public sealed class DownloadException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Set when GitHub answers no more questions from this network until then.</summary>
    public DateTimeOffset? RetryAt { get; init; }

    /// <summary>A few words that tell causes apart, such as "403" or "NameResolutionError".</summary>
    public string Reason => InnerException switch
    {
        HttpRequestException { StatusCode: { } s } => ((int)s).ToString(),
        HttpRequestException h => h.HttpRequestError.ToString(),
        OperationCanceledException => "Timeout",
        { } e => e.GetType().Name,
        null => "Checksum",
    };
}

/// <summary>Downloads a file whose SHA-256 is known beforehand, and keeps it only if it matches.</summary>
internal static class VerifiedDownload
{
    /// <param name="stallLimit">How long it may go without receiving anything.</param>
    /// <param name="progress">Given 0 to 1, on a background thread.</param>
    /// <exception cref="DownloadException"/>
    public static async Task GetAsync(HttpClient client, string url, string sha256, string path, TimeSpan stallLimit, Action<double> progress, CancellationToken ct)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(stallLimit);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var r = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false))
            {
                r.EnsureSuccessStatusCode();
                long total = r.Content.Headers.ContentLength ?? 0, done = 0;
                await using var from = await r.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
                await using var to = File.Create(path);
                var buffer = new byte[81920];
                for (int n; (n = await from.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0;)
                {
                    await to.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    done += n;
                    stall.CancelAfter(stallLimit);
                    if (total > 0) progress((double)done / total);
                }
            }
            using (var check = File.OpenRead(path)) if (Matches(check, sha256)) return;
            File.Delete(path);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
            || (e is OperationCanceledException && !ct.IsCancellationRequested)) { throw new DownloadException("The download failed.", e); }
        throw new DownloadException("The downloaded file does not match its checksum.");
    }

    /// <summary>Checks and unpacks the same bytes, so a change to the file in between does nothing.</summary>
    /// <exception cref="DownloadException">It is not the file that was downloaded.</exception>
    public static void Unpack(string zip, string to, string sha256)
    {
        using var package = new MemoryStream(File.ReadAllBytes(zip));
        if (!Matches(package, sha256)) throw new DownloadException("The package was changed after the download.");
        package.Position = 0;
        using var archive = new ZipArchive(package, ZipArchiveMode.Read);
        archive.ExtractToDirectory(to);
    }

    public static bool Matches(Stream file, string sha256) => Convert.ToHexString(SHA256.HashData(file)).Equals(sha256, StringComparison.OrdinalIgnoreCase);
}
