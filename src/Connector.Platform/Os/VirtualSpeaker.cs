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

    /// <summary>What the admin copy of the app is told, so that it looks up the checksum itself.</summary>
    public string Name => this == VbCable ? nameof(VbCable) : nameof(VacLite);
    public static CableDriver? Named(string name) => name switch { nameof(VbCable) => VbCable, nameof(VacLite) => VacLite, _ => null };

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
public sealed class VirtualSpeaker(HttpMessageHandler http, string directory, CableDriver driver, string? app = null)
{
    /// <summary>Starts this app as admin for <see cref="RunSetup"/>, followed by the driver's name and the package.</summary>
    public const string Argument = "--cable-setup";
    internal const string AdminFolder = "Deskmate setup ";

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
        var work = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        try
        {
            var zip = Path.Combine(work, "package.zip");
            await VerifiedDownload.GetAsync(_client, driver.Package, driver.Sha256, zip, TimeSpan.FromSeconds(30), progress, ct).ConfigureAwait(false);
            var start = new ProcessStartInfo(app ?? Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
            foreach (var a in (string[])[Argument, driver.Name, zip]) start.ArgumentList.Add(a);
            using var p = Process.Start(start) ?? throw new DownloadException("The setup did not start.");
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
            return p.ExitCode == 0 ? true : throw new DownloadException("The package cannot be opened.");
        }
        catch (Win32Exception) { return false; }
        finally { Delete(work); }
    }

    /// <summary>
    /// The admin copy's part: unpacks where only an admin can write, so that no other program can change what then runs as admin,
    /// and shows the setup until it closes. Keeping the files open instead would stop a setup that wants them for itself.
    /// </summary>
    /// <returns>The exit code: 0 once the setup was shown.</returns>
    public static int RunSetup(string name, string zip)
    {
        if (!Elevation.IsElevated || CableDriver.Named(name) is not { } driver) return 1;
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var work = Path.Combine(programs, AdminFolder + Guid.NewGuid().ToString("N"));
        // Not started in its own folder: what it opens and leaves open would start there too, and keep the folder from being deleted.
        try { return RunAsync(Unpack(zip, work, driver), null, CancellationToken.None, programs).GetAwaiter().GetResult() ? 0 : 1; }
        catch (Exception e) when (e is DownloadException or IOException or UnauthorizedAccessException or InvalidDataException) { return 1; }
        finally { Delete(work); }
    }

    /// <summary>Checks and unpacks the same bytes, so a change to the file in between does nothing.</summary>
    internal static string Unpack(string zip, string to, CableDriver driver)
    {
        using var package = new MemoryStream(File.ReadAllBytes(zip));
        if (!VerifiedDownload.Matches(package, driver.Sha256)) throw new DownloadException("The package was changed after the download.");
        package.Position = 0;
        using var archive = new ZipArchive(package, ZipArchiveMode.Read);
        archive.ExtractToDirectory(to);
        return Path.Combine(to, driver.SetupName);
    }

    static void Delete(string folder)
    {
        try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static async Task<bool> RunAsync(string setup, string? arguments, CancellationToken ct, string? startIn = null)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(setup, arguments ?? "") { UseShellExecute = true, WorkingDirectory = startIn ?? Path.GetDirectoryName(setup)! });
            if (p is not null) await p.WaitForExitAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Win32Exception) { return false; }
    }
}
