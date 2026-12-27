using System.Security;
using Microsoft.Win32;

namespace Connector.Platform.Audio;

/// <summary>The one thing the user should look at first.</summary>
public enum MicrophoneTrouble
{
    None,
    /// <summary>The other machine's microphone has nowhere to go here.</summary>
    NeedsCable,
    /// <summary>Windows does not let programs use the microphone.</summary>
    Blocked,
    NoMicrophone,
    /// <summary>There are some, but none opens.</summary>
    WontOpen,
    Refused, SilentHere, SilentThere,
}

public static class MicrophoneTroubles
{
    public static MicrophoneTrouble Find(MicrophoneState sending, bool any, bool blocked, bool needsCable, bool silentHere, bool silentThere) =>
        needsCable ? MicrophoneTrouble.NeedsCable
        : sending == MicrophoneState.NoMicrophone ? !any ? MicrophoneTrouble.NoMicrophone : blocked ? MicrophoneTrouble.Blocked : MicrophoneTrouble.WontOpen
        : sending == MicrophoneState.Refused ? MicrophoneTrouble.Refused
        : silentHere ? blocked ? MicrophoneTrouble.Blocked : MicrophoneTrouble.SilentHere
        : silentThere ? MicrophoneTrouble.SilentThere
        : MicrophoneTrouble.None;

    /// <summary>Whether one of the switches in Windows' privacy settings that count for desktop programs is off.</summary>
    public static bool IsBlocked()
    {
        const string Store = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
        static bool Denied(RegistryKey root, string path)
        {
            try { using var k = root.OpenSubKey(path); return k?.GetValue("Value") is string s && s.Equals("Deny", StringComparison.OrdinalIgnoreCase); }
            catch (Exception e) when (e is SecurityException or IOException or UnauthorizedAccessException) { return false; }
        }
        return Denied(Registry.LocalMachine, Store) || Denied(Registry.CurrentUser, Store) || Denied(Registry.CurrentUser, Store + @"\NonPackaged");
    }
}
