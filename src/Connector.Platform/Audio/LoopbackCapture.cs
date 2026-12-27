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
    /// <summary>The microphone Windows uses for calls. Null when there is none, apart from virtual ones.</summary>
    string? DefaultDevice();
    /// <summary>What Windows calls it.</summary>
    string? Name(string device) => null;
    bool Running { get; }
    void Start(string device, AudioFrameSender to);
    void Stop();
}

/// <summary>Records like a program for calls does, so that Windows takes out noise and what this machine's own speakers play.</summary>
public sealed class WindowsMicrophone : Recorder, IMicrophone
{
    protected override WasapiRecorderBuilder Source(WasapiRecorderBuilder b) => b.WithCommunicationsMode();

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

    public string? DefaultDevice()
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            if (e.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Communications))
            {
                using var usual = e.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                if (!Os.VirtualSpeaker.IsVirtual(usual.FriendlyName)) return usual.ID;
            }
            string? real = null;
            foreach (var d in e.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                using (d) if (real is null && !Os.VirtualSpeaker.IsVirtual(d.FriendlyName)) real = d.ID;
            return real;
        }
        catch (COMException) { return null; }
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
