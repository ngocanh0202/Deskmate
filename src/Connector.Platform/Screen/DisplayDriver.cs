using System.ComponentModel;
using System.Diagnostics;

using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using Connector.Core.Screen;
using Connector.Platform.Os;
using Microsoft.Win32;

namespace Connector.Platform.Screen;

public enum DisplaySetupResult
{
    Done, Failed,
    /// <summary>The user said no in the Windows prompt.</summary>
    NotAllowed,
    /// <summary>Another program installed the same driver. Its settings are not ours to change.</summary>
    BelongsToAnother,
}

/// <summary>
/// Virtual Display Driver by MikeTheTech and others (MIT licence, signed by SignPath Foundation): a monitor that exists only in software.
/// Its command pipe is open to every program on the machine, so it is not used here. What the monitor can do is in a file
/// only an admin can write, and Windows itself switches it on and off.
/// </summary>
public sealed class DisplayDriver(HttpMessageHandler http, string directory, string? app = null)
{
    /// <summary>Starts this app as admin for <see cref="RunSetup"/>, followed by "install" and the package, or by "remove".</summary>
    public const string Argument = "--display-setup";
    public const string Package = "https://github.com/VirtualDrivers/Virtual-Display-Driver/releases/download/26.12.3/VirtualDisplayDriver-x64.Driver.Only.zip";
    /// <summary>The package that was checked by hand. A changed one is refused.</summary>
    public const string Sha256 = "9238068C6288E05445381E7BFB111D71E1A554D44F5F9293D5156D181C83C066";
    const string HardwareId = @"Root\MttVDD", SettingsKey = @"SOFTWARE\MikeTheTech\VirtualDisplayDriver", SettingsName = "VDDPATH";
    const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";

    readonly HttpClient _client = new(http) { Timeout = TimeSpan.FromMinutes(10), DefaultRequestHeaders = { { "User-Agent", "Deskmate" } } };

    static string Programs => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    internal static string Folder => Path.Combine(Programs, "Deskmate display");

    /// <summary>The driver is on this machine and Deskmate put it there.</summary>
    public static bool IsInstalled => IsOurs && Devices().Any();
    internal static bool IsOurs
    {
        get { using var key = Registry.LocalMachine.OpenSubKey(SettingsKey); return Folder.Equals(key?.GetValue(SettingsName) as string, StringComparison.OrdinalIgnoreCase); }
    }

    /// <summary>The driver's device, as Windows names it, and then the monitor it made.</summary>
    static IEnumerable<string> Devices(bool monitors = false)
    {
        var place = monitors ? @"DISPLAY\MTT1337" : @"ROOT\DISPLAY";
        using var all = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + place);
        foreach (var name in all?.GetSubKeyNames() ?? [])
        {
            using var device = all!.OpenSubKey(name);
            if (monitors || (device?.GetValue("HardwareID") as string[])?.Contains(HardwareId, StringComparer.OrdinalIgnoreCase) == true) yield return $@"{place}\{name}";
        }
    }

    /// <exception cref="DownloadException"/>
    public async Task<DisplaySetupResult> InstallAsync(CancellationToken ct)
    {
        var work = Path.Combine(directory, Guid.NewGuid().ToString("N"));
        try
        {
            var zip = Path.Combine(work, "package.zip");
            await VerifiedDownload.GetAsync(_client, Package, Sha256, zip, TimeSpan.FromSeconds(30), _ => { }, ct).ConfigureAwait(false);
            return await AsAdmin(ct, "install", zip).ConfigureAwait(false);
        }
        finally { Delete(work); }
    }

    public Task<DisplaySetupResult> RemoveAsync(CancellationToken ct) => AsAdmin(ct, "remove");

    async Task<DisplaySetupResult> AsAdmin(CancellationToken ct, params string[] what)
    {
        var start = new ProcessStartInfo(app ?? Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
        foreach (var a in (string[])[Argument, .. what]) start.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(start);
            if (p is null) return DisplaySetupResult.Failed;
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
            return Enum.IsDefined((DisplaySetupResult)p.ExitCode) ? (DisplaySetupResult)p.ExitCode : DisplaySetupResult.Failed;
        }
        catch (Win32Exception) { return DisplaySetupResult.NotAllowed; }
    }

    /// <summary>The admin copy's part.</summary>
    /// <returns>The exit code, a <see cref="DisplaySetupResult"/>.</returns>
    public static int RunSetup(string[] what)
    {
        try
        {
            return (int)(!Elevation.IsElevated ? DisplaySetupResult.Failed
                : !IsOurs && Devices().Any() ? DisplaySetupResult.BelongsToAnother
                : what is ["install", var zip] ? Install(zip)
                : what is ["remove"] ? Remove() : DisplaySetupResult.Failed);
        }
        catch (Exception e) when (e is DownloadException or IOException or UnauthorizedAccessException or InvalidDataException or Win32Exception or System.Security.Cryptography.CryptographicException)
        {
            Trace.TraceError("Display setup: " + e);
            return (int)DisplaySetupResult.Failed;
        }
    }

    static DisplaySetupResult Install(string zip)
    {
        // Only an admin can write here, so no other program can change what is then installed.
        var work = Path.Combine(Programs, VirtualSpeaker.AdminFolder + Guid.NewGuid().ToString("N"));
        try
        {
            VerifiedDownload.Unpack(zip, work, Sha256);
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Path.Combine(Folder, "vdd_settings.xml"), Settings(File.ReadAllText(Path.Combine(work, "vdd_settings.xml"))), new UTF8Encoding(false));
            using (var key = Registry.LocalMachine.CreateSubKey(SettingsKey)) key.SetValue(SettingsName, Folder);
            using (Trust(Path.Combine(work, "MttVDD.cat"))) Add(Path.Combine(work, "MttVDD.inf"));
            // Windows makes a new monitor part of the desktop at once. Nobody would see it yet.
            var monitor = new VirtualDisplay();
            for (int i = 0; i < 50 && !monitor.IsAttached; i++) Thread.Sleep(100);
            monitor.Detach();
            return DisplaySetupResult.Done;
        }
        catch { Remove(); throw; }
        finally { Delete(work); }
    }

    /// <summary>The driver's own settings with our sizes. The cursor is drawn into the picture, so that it needs no way of its own.</summary>
    internal static string Settings(string original)
    {
        var x = XDocument.Parse(original);
        var root = x.Root!;
        root.Element("resolutions")!.ReplaceNodes(ScreenModes.All.Select(m => new XElement("resolution", new XElement("width", m.Width), new XElement("height", m.Height), new XElement("refresh_rate", 60))));
        root.Element("global")!.Elements("g_refresh_rate").Where(e => e.Value != "60").Remove();
        root.Element("cursor")!.Element("HardwareCursor")!.Value = "false";
        root.Element("logging")!.Element("SendLogsThroughPipe")!.Value = "false";
        return x.ToString();
    }

    /// <summary>
    /// The user already agreed in the app, which says whose driver it is, so Windows need not ask once more. It would, unless the publisher is trusted.
    /// SignPath signs for many projects, so that trust must not outlast the installation, unless it was there before.
    /// </summary>
    static IDisposable Trust(string signed)
    {
#pragma warning disable SYSLIB0057 // the replacement cannot read the signer of a file
        var signer = new X509Certificate2(X509Certificate.CreateFromSignedFile(signed));
#pragma warning restore SYSLIB0057
        var store = new X509Store(StoreName.TrustedPublisher, StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadWrite);
        bool had = store.Certificates.Find(X509FindType.FindByThumbprint, signer.Thumbprint, false).Count > 0;
        if (!had) store.Add(signer);
        return new Undo(() => { if (!had) store.Remove(signer); store.Dispose(); signer.Dispose(); });
    }
    sealed class Undo(Action a) : IDisposable { public void Dispose() => a(); }

    static void Add(string inf)
    {
        if (!Devices().Any()) AddDevice();
        if (!UpdateDriverForPlugAndPlayDevicesW(0, HardwareId, inf, 1, out _)) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    static unsafe void AddDevice()
    {
        var display = new Guid(DisplayClass);
        var set = SetupDiCreateDeviceInfoList(in display, 0);
        if (set == -1) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var device = new DeviceInfo { Size = (uint)sizeof(DeviceInfo) };
            var id = Encoding.Unicode.GetBytes(HardwareId + "\0\0");
            if (!SetupDiCreateDeviceInfoW(set, "Display", in display, null, 0, 1, ref device)
                || !SetupDiSetDeviceRegistryPropertyW(set, ref device, 1, id, (uint)id.Length) // SPDRP_HARDWAREID
                || !SetupDiCallClassInstaller(0x19, set, ref device)) throw new Win32Exception(Marshal.GetLastWin32Error()); // DIF_REGISTERDEVICE
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    static DisplaySetupResult Remove()
    {
        new VirtualDisplay().Detach();
        foreach (var d in (string[])[.. Devices(), .. Devices(monitors: true)]) PnpUtil("/remove-device", d);
        foreach (var inf in Packages()) PnpUtil("/delete-driver", inf, "/uninstall");
        // Without the key it would look like another program's, and nobody could remove it here any more.
        if (Devices().Any()) return DisplaySetupResult.Failed;
        Registry.LocalMachine.DeleteSubKeyTree(SettingsKey, throwOnMissingSubKey: false);
        Delete(Folder);
        return DisplaySetupResult.Done;
    }

    /// <summary>Windows' names for the driver's package, such as oem12.inf. It copies the file under that name.</summary>
    static string[] Packages()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF");
        return [.. Directory.EnumerateFiles(folder, "oem*.inf").Where(f => File.ReadAllText(f).Contains("CatalogFile=MttVDD.cat", StringComparison.OrdinalIgnoreCase)).Select(f => Path.GetFileName(f))];
    }

    static void PnpUtil(params string[] arguments)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"), arguments) { CreateNoWindow = true, UseShellExecute = false })!;
        p.WaitForExit(60_000);
    }

    static void Delete(string folder)
    {
        try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    struct DeviceInfo { public uint Size; public Guid Class; public uint Instance; public nint Reserved; }
    [DllImport("setupapi", SetLastError = true)] static extern nint SetupDiCreateDeviceInfoList(in Guid type, nint window);
    [DllImport("setupapi", SetLastError = true)] static extern bool SetupDiDestroyDeviceInfoList(nint set);
    [DllImport("setupapi", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool SetupDiCreateDeviceInfoW(nint set, string name, in Guid type, string? description, nint window, uint flags, ref DeviceInfo device);
    [DllImport("setupapi", SetLastError = true)] static extern bool SetupDiSetDeviceRegistryPropertyW(nint set, ref DeviceInfo device, uint property, byte[] value, uint size);
    [DllImport("setupapi", SetLastError = true)] static extern bool SetupDiCallClassInstaller(uint function, nint set, ref DeviceInfo device);
    [DllImport("newdev", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool UpdateDriverForPlugAndPlayDevicesW(nint window, string hardwareId, string inf, uint flags, out bool reboot);
}
