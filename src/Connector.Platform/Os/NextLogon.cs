using System.Diagnostics;
using Microsoft.Win32;

namespace Connector.Platform.Os;

/// <summary>Something Windows runs once, the next time this user signs in. For what a power cut would otherwise leave behind.</summary>
public sealed class NextLogon(string name, string key = @"Software\Microsoft\Windows\CurrentVersion\RunOnce")
{
    public void Run(string program, params string[] arguments) => Change(k => k.SetValue(name, string.Join(' ', ((string[])[program, .. arguments]).Select(a => $"\"{a}\""))));
    public void Cancel() => Change(k => k.DeleteValue(name, throwOnMissingValue: false));

    void Change(Action<RegistryKey> what)
    {
        try { using var k = Registry.CurrentUser.CreateSubKey(key); what(k); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { Trace.TraceWarning("Next logon: " + e.Message); }
    }
}
