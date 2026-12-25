using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace Connector.Platform.Os;

/// <summary>A driver by another maker that makes a virtual cable. It comes from its maker, checked, and its own setup window is shown.</summary>
/// <param name="Sha256">The package that was checked by hand. A changed one is refused.</param>
public sealed record CableDriver(string Package, string Sha256, string SetupName, string UninstallKey, string? UninstallArguments)
{
    /// <summary>VB-CABLE by VB-Audio. Its licence does not let other installers contain it. The same setup removes it.</summary>
    public static readonly CableDriver VbCable = new("https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip",
        "BC44E8974191A5A2427D6C979E2DAB08DBB09925F3F435DFA2F0BA3E45B6EB90", "VBCABLE_Setup_x64.exe", "VB:VBCABLE {87459874-1236-4469}", null);
    /// <summary>Virtual Audio Cable Lite by Eugene Muzychenko, free for use at home. The second cable, for a microphone on a machine whose sound already needs the first.</summary>
    public static readonly CableDriver VacLite = new("https://software.muzychenko.net/freeware/vac471lite.zip",
        "1ED42A7E763BF6237438FB62191AE88B2922F014B37658B29D7801D72C9D5357", "setup64.exe", "{83ed7f0e-2028-4956-b0b4-39c76fdaef1d}", "-u");

    /// <summary>The program an earlier installation left for removing it, or null. Only an admin can write that entry.</summary>
    internal string? Uninstaller()
    {
        foreach (var view in (RegistryView[])[RegistryView.Registry64, RegistryView.Registry32])
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + UninstallKey);
            if (key?.GetValue("UninstallString") is string s) return s.Trim().Split('"', StringSplitOptions.RemoveEmptyEntries)[0];
        }
        return null;
    }

    public bool IsInstalled => Uninstaller() is not null;
}

/// <summary>
/// Speakers that exist only in software. A machine without speakers needs one,
/// because Windows plays nothing, so there is nothing to send, when it has nowhere to play.
/// </summary>
public sealed class VirtualSpeaker(HttpMessageHandler http, string directory, CableDriver driver)
{
    readonly HttpClient _client = new(http) { Timeout = TimeSpan.FromMinutes(10), DefaultRequestHeaders = { { "User-Agent", "Deskmate" } } };

    /// <summary>Whether a speaker with this name is a virtual one, which nobody can hear.</summary>
    public static bool IsVirtual(string speakerName) => Makers.Any(m => speakerName.Contains(m, StringComparison.OrdinalIgnoreCase));
    /// <summary>What the device names of VB-CABLE and of Virtual Audio Cable have in common.</summary>
    internal static readonly string[] Makers = ["VB-Audio Virtual Cable", "Virtual Audio Cable"];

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

    /// <summary>Opens the installed driver's own window for removing it. For a driver whose setup does not do that.</summary>
    /// <returns>False if the user said no in the Windows prompt.</returns>
    public async Task<bool> RemoveAsync(CancellationToken ct) => driver.Uninstaller() is not { } program || await RunAsync(program, driver.UninstallArguments, ct).ConfigureAwait(false);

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
            await VerifiedDownload.GetAsync(_client, driver.Package, driver.Sha256, zip, TimeSpan.FromSeconds(30), progress, ct).ConfigureAwait(false);
            var setup = Unpack(zip, Path.Combine(work, "files"), held);
            return await RunAsync(setup, null, ct).ConfigureAwait(false);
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
        if (!VerifiedDownload.Matches(package, driver.Sha256)) throw new DownloadException("The package was changed after the download.");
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
        return Path.Combine(to, driver.SetupName);
    }

    static async Task<bool> RunAsync(string setup, string? arguments, CancellationToken ct)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(setup, arguments ?? "") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(setup)! });
            if (p is not null) await p.WaitForExitAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Win32Exception) { return false; }
    }
}
