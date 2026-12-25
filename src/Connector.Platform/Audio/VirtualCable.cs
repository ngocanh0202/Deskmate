using System.Runtime.InteropServices;
using Connector.Platform.Os;
using NAudio.CoreAudioApi;

namespace Connector.Platform.Audio;

/// <summary>
/// A virtual cable that can carry a microphone: what is played on its speaker end comes out of its microphone end, where other programs record it.
/// </summary>
/// <param name="Speaker">Device id of the end to play on.</param>
/// <param name="Microphone">The name other programs show for the other end.</param>
/// <param name="MicrophoneId">The device id of that end.</param>
public sealed record VirtualCable(string Speaker, string Microphone, string MicrophoneId)
{
    /// <summary>A cable that is free, or null.</summary>
    public static VirtualCable? Find()
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            string? Default(Role role)
            {
                if (!e.HasDefaultAudioEndpoint(DataFlow.Render, role)) return null;
                using var d = e.GetDefaultAudioEndpoint(DataFlow.Render, role);
                return d.FriendlyName;
            }
            (string, string)[] All(DataFlow flow) => [.. e.EnumerateAudioEndPoints(flow, DeviceState.Active).Select(d => { using (d) return (d.ID, d.FriendlyName); })];
            return Choose(All(DataFlow.Render), All(DataFlow.Capture), [Default(Role.Multimedia), Default(Role.Communications)]);
        }
        catch (COMException) { return null; }
    }

    /// <param name="inUse">The speakers Windows plays on. Their cable would mix this machine's sound into the microphone.</param>
    internal static VirtualCable? Choose((string Id, string Name)[] speakers, (string Id, string Name)[] microphones, string?[] inUse)
    {
        foreach (var maker in VirtualSpeaker.Makers)
        {
            if (inUse.Any(n => n?.Contains(maker, StringComparison.OrdinalIgnoreCase) == true)) continue;
            // VB-CABLE's second speaker, for 16 channels, leads to the same microphone and cannot be used together with the first.
            var speaker = speakers.FirstOrDefault(s => s.Name.Contains(maker, StringComparison.OrdinalIgnoreCase) && !s.Name.Contains("16", StringComparison.Ordinal));
            var microphone = microphones.FirstOrDefault(m => m.Name.Contains(maker, StringComparison.OrdinalIgnoreCase));
            if (speaker.Id is not null && microphone.Id is not null) return new(speaker.Id, microphone.Name, microphone.Id);
        }
        return null;
    }
}
