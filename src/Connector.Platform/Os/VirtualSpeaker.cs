using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace Connector.Platform.Os;

/// <summary>
/// VB-CABLE by VB-Audio: a speaker that exists only in software. A machine without speakers needs one,
/// because Windows plays nothing, so there is nothing to send, when it has nowhere to play.
/// Its licence does not let other installers contain it, so it comes from its maker and its own setup window is shown.
/// </summary>
public sealed class VirtualSpeaker(HttpMessageHandler http, string directory)
{
    const string Package = "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip";
    const string SetupName = "VBCABLE_Setup_x64.exe";
    const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\VB:VBCABLE {87459874-1236-4469}";
    public const string Website = "https://vb-audio.com/Cable/";

    readonly HttpClient _client = new(http) { Timeout = TimeSpan.FromMinutes(10), DefaultRequestHeaders = { { "User-Agent", "Deskmate" } } };

    /// <summary>The package that was checked by hand. A changed one is refused.</summary>
    internal string Sha256 { get; init; } = "BC44E8974191A5A2427D6C979E2DAB08DBB09925F3F435DFA2F0BA3E45B6EB90";

    /// <summary>Whether a speaker with this name is a virtual one, which nobody can hear.</summary>
    public static bool IsVirtual(string speakerName) => speakerName.Contains("VB-Audio Virtual Cable", StringComparison.OrdinalIgnoreCase);

    public static bool IsInstalled => Setup() is not null;

    /// <summary>Whether Windows has anything to play sound on, real or virtual.</summary>
    public static bool AnyOutput()
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            return e.HasDefaultAudioEndpoint(DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia);
        }
        catch (System.Runtime.InteropServices.COMException) { return false; }
    }

    /// <summary>The setup program an earlier installation left, or null. Only an admin can write that entry.</summary>
    static string? Setup()
    {
        foreach (var view in (RegistryView[])[RegistryView.Registry64, RegistryView.Registry32])
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = root.OpenSubKey(UninstallKey);
            if (key?.GetValue("UninstallString") is string s) return s.Trim().Trim('"');
        }
        return null;
    }

    /// <summary>Downloads the package and shows its setup window, where the user installs or removes the driver. Returns when that closes.</summary>
    /// <returns>False if the user said no in the Windows prompt.</returns>
    /// <exception cref="DownloadException"/>
    public async Task<bool> OpenSetupAsync(Action<double> progress, CancellationToken ct)
    {
        // A new folder each time, so nothing can be waiting in it.
        var work = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        var held = new List<FileStream>();
        try
        {
            var zip = Path.Combine(work, "package.zip");
            await VerifiedDownload.GetAsync(_client, Package, Sha256, zip, TimeSpan.FromSeconds(30), progress, ct).ConfigureAwait(false);
            var setup = Unpack(zip, Path.Combine(work, "files"), held);
            return await RunAsync(setup, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { throw new DownloadException("The package cannot be opened.", e); }
        finally
        {
            held.ForEach(f => f.Dispose());
            try { Directory.Delete(work, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Unpacks and leaves every file open, checked and locked against changes, until the admin setup has read them.</summary>
    internal string Unpack(string zip, string to, List<FileStream> held)
    {
        var package = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read);
        held.Add(package);
        if (!VerifiedDownload.Matches(package, Sha256)) throw new DownloadException("The package was changed after the download.");
        package.Position = 0;
        using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        archive.ExtractToDirectory(to);
        foreach (var entry in archive.Entries.Where(e => e.Name.Length > 0))
        {
            var file = new FileStream(Path.Combine(to, entry.FullName), FileMode.Open, FileAccess.Read, FileShare.Read);
            held.Add(file);
            using var original = entry.Open();
            using var expected = new MemoryStream();
            original.CopyTo(expected);
            if (!VerifiedDownload.Matches(file, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(expected.ToArray()))))
                throw new DownloadException("The package was changed while unpacking.");
        }
        return Path.Combine(to, SetupName);
    }

    static async Task<bool> RunAsync(string setup, CancellationToken ct)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(setup) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(setup)! });
            if (p is not null) await p.WaitForExitAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Win32Exception) { return false; }
    }
}
