using System.Diagnostics;
using System.Security.Principal;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Connector.Platform.Os;

/// <remarks>Set returns false when Windows refused.</remarks>
public interface IStartupEntry { bool Set(string exe); void Remove(); }

/// <summary>Starting with Windows. Normal runs use the registry; admin runs need a scheduled task.</summary>
public sealed class AutoStart(IStartupEntry run, IStartupEntry task, string exe, string programFiles)
{
    public static AutoStart ForThisApp() => new(new RunKey(), new LogonTask(), Environment.ProcessPath!,
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));

    /// <summary>Leaves at most one entry. Setting up or removing the admin one needs an admin process.</summary>
    /// <param name="taskOutOfReach">The admin entry exists and this process may not change it. It then stays the only one.</param>
    /// <returns>True when the admin entry exists afterwards.</returns>
    public bool Apply(bool enabled, bool elevated, bool taskOutOfReach = false)
    {
        if (taskOutOfReach) { run.Remove(); return true; }
        // Any program could replace an exe outside Program Files and would then be started as admin.
        bool useTask = elevated && exe.StartsWith(programFiles.TrimEnd('\\') + '\\', StringComparison.OrdinalIgnoreCase);
        bool made = enabled && useTask && task.Set(exe);
        if (!made) task.Remove();
        if (enabled && !made) run.Set(exe); else run.Remove();
        return made;
    }
}

internal sealed class RunKey : IStartupEntry
{
    const string Path = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Deskmate";
    public bool Set(string exe) { using var k = Registry.CurrentUser.CreateSubKey(Path); k.SetValue(Name, $"\"{exe}\" --tray"); return true; }
    public void Remove() { using var k = Registry.CurrentUser.CreateSubKey(Path); k.DeleteValue(Name, throwOnMissingValue: false); }
}

internal sealed class LogonTask : IStartupEntry
{
    static string Sid => WindowsIdentity.GetCurrent().User!.Value;
    static string Name => "Deskmate-" + Sid;

    public bool Set(string exe)
    {
        var file = System.IO.Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, Xml(exe, Sid), System.Text.Encoding.Unicode);
            return Run("/Create", "/F", "/TN", Name, "/XML", file);
        }
        finally { File.Delete(file); }
    }

    // Fails harmlessly when there is no such task.
    public void Remove() => Run("/Delete", "/F", "/TN", Name);

    internal static string Xml(string exe, string sid)
    {
        XNamespace n = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        return new XElement(n + "Task", new XAttribute("version", "1.2"),
            new XElement(n + "Triggers", new XElement(n + "LogonTrigger", new XElement(n + "UserId", sid))),
            new XElement(n + "Principals", new XElement(n + "Principal", new XAttribute("id", "Author"),
                new XElement(n + "UserId", sid), new XElement(n + "LogonType", "InteractiveToken"), new XElement(n + "RunLevel", "HighestAvailable"))),
            new XElement(n + "Settings",
                new XElement(n + "DisallowStartIfOnBatteries", "false"), new XElement(n + "StopIfGoingOnBatteries", "false"),
                new XElement(n + "ExecutionTimeLimit", "PT0S")),
            new XElement(n + "Actions", new XAttribute("Context", "Author"),
                new XElement(n + "Exec", new XElement(n + "Command", exe), new XElement(n + "Arguments", "--tray")))).ToString();
    }

    static bool Run(params string[] args)
    {
        var start = new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args)
        { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(start)!;
        return p.WaitForExit(10_000) && p.ExitCode == 0;
    }
}
