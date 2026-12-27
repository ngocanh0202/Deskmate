using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Connector.Platform.Audio;

public interface ILoopbackCapture
{
    /// <summary>False before starting, after stopping, and after the device failed.</summary>
    bool Running { get; }
    void Start(string device, AudioFrameSender to);
    void Stop();
}

/// <summary>Copies everything a speaker is playing.</summary>
public sealed class LoopbackCapture : Recorder, ILoopbackCapture
{
    protected override WasapiRecorderBuilder Source(WasapiRecorderBuilder b) => b.WithLoopbackCapture();
}

public interface IMicrophone
{
    /// <summary>The microphones a person can speak into, first the one Windows uses for calls. Not every one needs to open.</summary>
    string[] Devices();
    /// <summary>What Windows calls it.</summary>
    string? Name(string device) => null;
    bool Running { get; }
    void Start(string device, AudioFrameSender to);
    void Stop();
}

/// <summary>Records like a program for calls does, so that Windows takes out noise and what this machine's own speakers play.</summary>
/// <param name="settings">Knows which microphone was the default before another machine's took its place.</param>
public sealed class WindowsMicrophone(Sessions.SettingsService? settings = null) : Recorder, IMicrophone
{
    protected override WasapiRecorderBuilder Source(WasapiRecorderBuilder b) => b.WithCommunicationsMode();

    /// <param name="wanted">Device ids, the best first.</param>
    /// <returns>Those that are there and that a person can speak into, and then all other such ones.</returns>
    internal static string[] Choose((string Id, string Name)[] active, IEnumerable<string?> wanted)
    {
        var real = active.Where(m => !Os.VirtualSpeaker.IsVirtual(m.Name)).Select(m => m.Id).ToArray();
        return [.. wanted.OfType<string>().Where(real.Contains).Concat(real).Distinct()];
    }

    public string? Name(string device)
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            using var d = e.GetDevice(device);
            return d.FriendlyName;
        }
        catch (Exception x) when (x is COMException or ArgumentException) { return null; } // unplugged
    }

    public string[] Devices() => [.. List().Select(m => m.Id)];

    /// <summary>The same with the names Windows gives them.</summary>
    public (string Id, string Name)[] List()
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            string? Default(Role role)
            {
                if (!e.HasDefaultAudioEndpoint(DataFlow.Capture, role)) return null;
                using var d = e.GetDefaultAudioEndpoint(DataFlow.Capture, role);
                return d.ID;
            }
            var before = settings?.Current.PendingMicrophones.OrderByDescending(p => p.Use == (int)Role.Communications).Select(p => p.Was) ?? [];
            (string Id, string Name)[] active = [.. e.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).Select(d => { using (d) return (d.ID, d.FriendlyName); })];
            return [.. Choose(active, [settings?.Current.Microphone, Default(Role.Communications), .. before, Default(Role.Console)]).Select(id => active.First(m => m.Id == id))];
        }
        catch (COMException) { return []; }
    }
}

/// <summary>Records from one device. Windows converts it to our format.</summary>
public abstract class Recorder
{
    protected abstract WasapiRecorderBuilder Source(WasapiRecorderBuilder b);

    WasapiRecorder? _recorder;

    public bool Running { get; private set; }

    public void Start(string device, AudioFrameSender to) => Start(device, to.Feed);

    internal delegate void Heard(ReadOnlySpan<byte> pcm);
    internal void Start(string device, Heard to)
    {
        Stop();
        try
        {
            using var e = new MMDeviceEnumerator();
            var r = Source(new WasapiRecorderBuilder().WithDevice(e.GetDevice(device)))
                .WithFormat(new WaveFormat(48000, 16, 2)).WithBufferLength(40).WithMmcssThreadPriority("Pro Audio").Build();
            _recorder = r;
            r.DataAvailable += (buffer, flags, _, _) =>
            {
                if ((flags & AudioClientBufferFlags.Silent) != 0) to(new byte[buffer.Length]);
                else to(buffer);
            };
            r.RecordingStopped += (_, _) => { if (_recorder == r) Running = false; };
            r.StartRecording();
            Running = true;
        }
        catch (Exception x) when (x is COMException or InvalidOperationException or ArgumentException or UnauthorizedAccessException) { Stop(); } // the caller tries again
    }

    public void Stop()
    {
        var r = _recorder;
        _recorder = null;
        Running = false;
        r?.Dispose();
    }
}
