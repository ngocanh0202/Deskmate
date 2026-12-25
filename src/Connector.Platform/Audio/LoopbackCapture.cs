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

/// <summary>Copies everything a speaker is playing. Windows converts it to our format.</summary>
public sealed class LoopbackCapture : ILoopbackCapture
{
    WasapiRecorder? _recorder;

    public bool Running { get; private set; }

    public void Start(string device, AudioFrameSender to)
    {
        Stop();
        try
        {
            using var e = new MMDeviceEnumerator();
            var r = new WasapiRecorderBuilder().WithDevice(e.GetDevice(device)).WithLoopbackCapture()
                .WithFormat(new WaveFormat(48000, 16, 2)).WithBufferLength(40).WithMmcssThreadPriority("Pro Audio").Build();
            _recorder = r;
            r.DataAvailable += (buffer, flags, _, _) =>
            {
                if ((flags & AudioClientBufferFlags.Silent) != 0) to.Feed(new byte[buffer.Length]);
                else to.Feed(buffer);
            };
            r.RecordingStopped += (_, _) => { if (_recorder == r) Running = false; };
            r.StartRecording();
            Running = true;
        }
        catch (Exception x) when (x is COMException or InvalidOperationException or ArgumentException) { Stop(); } // the caller tries again
    }

    public void Stop()
    {
        var r = _recorder;
        _recorder = null;
        Running = false;
        r?.Dispose();
    }
}
