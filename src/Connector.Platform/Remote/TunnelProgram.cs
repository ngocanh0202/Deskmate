using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Connector.Core;

namespace Connector.Platform.Remote;

public sealed record TunnelCommand(string Program, string[] Arguments);

/// <summary>Finds, installs and calls the programs that carry remote control between networks. Neither is part of Deskmate.</summary>
public static partial class TunnelProgram
{
    static readonly TimeSpan InstallLimit = TimeSpan.FromMinutes(10);

    static string FileName(TunnelKind kind) => kind == TunnelKind.Cloudflare ? "cloudflared.exe" : "ngrok.exe";

    /// <returns>Null if it is not on this machine.</returns>
    public static string? Find(TunnelKind kind) => Find(FileName(kind), Places());

    static IEnumerable<string> Places()
    {
        string Folder(Environment.SpecialFolder f, string sub) => Path.Combine(Environment.GetFolderPath(f), sub);
        return
        [
            Folder(Environment.SpecialFolder.ProgramFilesX86, "cloudflared"), Folder(Environment.SpecialFolder.ProgramFiles, "cloudflared"),
            Folder(Environment.SpecialFolder.LocalApplicationData, @"Microsoft\WindowsApps"), Folder(Environment.SpecialFolder.LocalApplicationData, @"Microsoft\WinGet\Links"),
            // Also as it is now: this program still has the one from when it started.
            .. new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine }
                .SelectMany(t => (Environment.GetEnvironmentVariable("PATH", t) ?? "").Split(';')),
        ];
    }

    internal static string? Find(string name, IEnumerable<string> places) =>
        places.Select(p => p.Trim().Trim('"')).Where(Path.IsPathFullyQualified).Select(p => Path.Combine(p, name)).FirstOrDefault(File.Exists);

    /// <param name="directory">Deskmate's own, for a file of settings that says nothing.</param>
    /// <returns>Null if the program is not on this machine.</returns>
    public static TunnelCommand? Command(TunnelKind kind, int port, string directory)
    {
        if (Find(kind) is not { } program) return null;
        string here = $"http://127.0.0.1:{port}";
        if (kind == TunnelKind.Ngrok) return new(program, ["http", here, "--log", "stdout", "--log-format", "json", "--log-level", "info"]);
        // Somebody who uses cloudflared for something else has settings that a quick tunnel refuses to start with.
        var empty = Path.Combine(directory, "cloudflared.yml");
        File.WriteAllText(empty, "# Deskmate\n");
        return new(program, ["tunnel", "--config", empty, "--no-autoupdate", "--url", here]);
    }

    /// <summary>Whether Windows' own package manager is there to install with.</summary>
    public static bool CanInstall => Winget is not null;
    static string? Winget => Find("winget.exe", Places());

    /// <summary>Installs it from its maker by winget, which checks what it downloads. Windows may ask for an admin.</summary>
    /// <returns>True if it is there afterwards.</returns>
    public static async Task<bool> InstallAsync(TunnelKind kind, CancellationToken ct)
    {
        if (Winget is not { } winget) return false;
        // ngrok itself says to take the one in the Store; the one in winget's own list is old.
        string[] what = kind == TunnelKind.Cloudflare ? ["Cloudflare.cloudflared", "--source", "winget"] : ["9MVS1J51GMK6", "--source", "msstore"];
        await RunAsync(winget, ["install", "--id", what[0], "--exact", what[1], what[2], "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity"], InstallLimit, ct).ConfigureAwait(false);
        return Find(kind) is not null;
    }

    /// <summary>What the user pasted, which may be the whole command from ngrok's page.</summary>
    /// <returns>Null if there is no token in it.</returns>
    public static string? CleanToken(string text) =>
        text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: 1 or 4 } w && (w.Length == 1 || w[2] == "add-authtoken") && Token().IsMatch(w[^1]) ? w[^1] : null;

    /// <summary>Gives ngrok the user's token, which it keeps in its own settings. Deskmate does not.</summary>
    public static async Task<bool> SetTokenAsync(string token, CancellationToken ct) =>
        CleanToken(token) is { } t && Find(TunnelKind.Ngrok) is { } ngrok && await RunAsync(ngrok, ["config", "add-authtoken", t], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false) == 0;

    /// <returns>Null if it did not run or took too long.</returns>
    static async Task<int?> RunAsync(string program, string[] arguments, TimeSpan limit, CancellationToken ct)
    {
        using var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
        t.CancelAfter(limit);
        try
        {
            using var p = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true })!;
            try { await p.WaitForExitAsync(t.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { } return null; }
            return p.ExitCode;
        }
        catch (Win32Exception) { return null; }
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]{19,119}$")] private static partial Regex Token();
}
