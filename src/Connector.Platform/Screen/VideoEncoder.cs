using System.Collections.Concurrent;
using System.Diagnostics;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;
using ResultCode = Vortice.MediaFoundation.ResultCode;

namespace Connector.Platform.Screen;

/// <summary>Turns pictures into H.264, one for one, so that none waits for the next. Use it from one thread at a time.</summary>
public sealed unsafe class VideoEncoder : IDisposable
{
    static readonly Guid RateControl = new("1c0608e9-370c-4710-8a58-cb6181c42423"), MeanBits = new("f7222374-2144-4815-b550-a37f8e12ee52"),
        KeyEvery = new("95f31b26-95a4-41aa-9303-246a7fc6eef1"), BetweenFrames = new("8d390aac-dc5c-4200-b57f-814d04babab2"),
        KeyNow = new("398c1b98-8353-475a-9ef2-8f265d260345"), Headers = new("3c036de7-3ad0-4c9e-9216-ee6d6ac21cb3");
    const int NeedInput = 601, HaveOutput = 602; // METransformNeedInput, METransformHaveOutput
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);

    readonly Gpu _gpu;
    readonly int _width, _height;
    readonly IMFTransform _transform;
    readonly IMFDXGIDeviceManager? _manager;
    /// <summary>What a hardware encoder says, in order. Null for the Windows one, which just answers.</summary>
    readonly BlockingCollection<int>? _events;
    readonly ID3D11Texture2D[] _inputs = [];
    readonly bool _ownsOutput;
    readonly int _outputBytes;
    int _next, _wanted, _bits;
    bool _started;
    long _time;

    /// <exception cref="SharpGenException">This one cannot do it.</exception>
    VideoEncoder(Gpu gpu, IMFActivate activate, int width, int height, int bits, bool hardware)
    {
        (_gpu, _width, _height, _bits, IsHardware) = (gpu, width, height, bits, hardware);
        Name = activate.GetString(new Guid("314ffbae-5b41-4c95-9c19-4e7d586face3")) ?? "?";
        _transform = activate.ActivateObject<IMFTransform>();
        try
        {
            if (hardware)
            {
                _transform.Attributes.Set(TransformAttributeKeys.TransformAsyncUnlock, 1u);
                _manager = MediaFactory.MFCreateDXGIDeviceManager();
                _manager.ResetDevice(gpu.Device).CheckError();
                _transform.ProcessMessage(TMessageType.MessageSetD3DManager, (nuint)_manager.NativePointer);
            }
            MediaFoundation.Set(_transform, MediaFoundation.LowLatency, 1, yesNo: true);
            MediaFoundation.Set(_transform, RateControl, 0); // constant
            MediaFoundation.Set(_transform, MeanBits, (uint)bits);
            MediaFoundation.Set(_transform, BetweenFrames, 0);
            MediaFoundation.Set(_transform, KeyEvery, 36000);

            using (var output = MediaFoundation.Type(VideoFormatGuids.H264, width, height))
            {
                output.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)bits);
                output.Set(MediaTypeAttributeKeys.Mpeg2Profile, 77u); // main
                _transform.SetOutputType(0, output, 0);
            }
            using (var input = MediaFoundation.Type(VideoFormatGuids.NV12, width, height)) _transform.SetInputType(0, input, 0);
            var info = _transform.GetOutputStreamInfo(0);
            _ownsOutput = (info.Flags & 0x300) != 0; // it provides, or can provide, the buffers
            _outputBytes = Math.Max(info.Size, width * height);
            if (hardware) _inputs = [.. Enumerable.Range(0, 4).Select(_ => gpu.NewTexture(width, height, Format.NV12))];

            _transform.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0);
            _transform.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0);
            if (hardware)
            {
                _events = [];
                new Thread(Listen) { IsBackground = true, Name = "Video encoder" }.Start();
            }
        }
        catch { Dispose(); throw; }
    }

    public string Name { get; }
    public bool IsHardware { get; }

    /// <summary>Bits a second. An encoder that cannot change it keeps what it had.</summary>
    public int Bits
    {
        get => _bits;
        set { if (value != _bits && MediaFoundation.Set(_transform, MeanBits, (uint)value)) _bits = value; }
    }

    /// <summary>The graphics card's encoder if wanted and there is one that works; otherwise the one in Windows.</summary>
    public static VideoEncoder Create(Gpu gpu, int width, int height, int bits, bool hardware)
    {
        MediaFoundation.Start();
        RegisterTypeInfo input = new() { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.NV12 }, output = new() { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.H264 };
        Exception? last = null;
        foreach (bool card in hardware && gpu.CanVideo ? (bool[])[true, false] : [false])
        {
            using var found = MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoEncoder, card ? 0x46u : 0x41u, input, output); // hardware and asynchronous, or synchronous; best first
            foreach (var activate in found)
            {
                VideoEncoder? e = null;
                try
                {
                    e = new(gpu, activate, width, height, bits, card);
                    if (card) e.Try();
                    return e;
                }
                catch (Exception x) when (x is SharpGenException or TimeoutException) { Trace.TraceWarning($"Encoder: {x}"); last = x; e?.Dispose(); }
            }
        }
        throw new InvalidOperationException("Windows has no H.264 encoder that works.", last);
    }

    /// <summary>Some say yes to everything and then fail, or keep frames back.</summary>
    void Try()
    {
        using var empty = _gpu.NewTexture(_width, _height);
        for (int i = 0; i < 2; i++) Encode(empty, true);
        _started = false;
    }

    /// <param name="key">Make it one that a decoder can start at. The first always is.</param>
    /// <exception cref="SharpGenException">It broke.</exception>
    /// <exception cref="TimeoutException">It keeps the frame to itself.</exception>
    public byte[] Encode(ID3D11Texture2D bgra, bool key)
    {
        if (key || !_started) MediaFoundation.Set(_transform, KeyNow, 1);
        _started = true;
        IMFSample? sample = null;
        try
        {
            if (IsHardware)
            {
                var nv12 = _inputs[_next++ % _inputs.Length];
                _gpu.Convert(bgra, 0, nv12, _width, _height, toVideo: true);
                using var buffer = MediaFactory.MFCreateDXGISurfaceBuffer(typeof(ID3D11Texture2D).GUID, nv12, 0, false);
                using (var plane = buffer.QueryInterface<IMF2DBuffer>()) buffer.CurrentLength = plane.ContiguousLength;
                sample = MediaFactory.MFCreateSample();
                sample.AddBuffer(buffer);
            }
            else _gpu.Map(bgra, (p, stride) => sample = MediaFoundation.Sample(_width * _height * 3 / 2, to => Nv12.FromBgra(p, stride, _width, _height, to)));
            sample!.SampleTime = _time;
            sample.SampleDuration = 166_667;
            _time += 166_667;

            if (_events is not null)
            {
                WaitUntilReady();
                _wanted--;
                _transform.ProcessInput(0, sample, 0);
                WaitForOutput();
            }
            else _transform.ProcessInput(0, sample, 0);
        }
        finally { sample?.Dispose(); }
        return WithHeaders(Take());
    }

    /// <summary>A hardware encoder rests a little after each frame. Waiting before the next picture is taken keeps that picture from getting old.</summary>
    /// <exception cref="TimeoutException"/>
    public void WaitUntilReady()
    {
        while (_events is not null && _wanted == 0) if (Next() == NeedInput) _wanted++;
    }

    void WaitForOutput()
    {
        if (_events is null) return;
        for (int e; (e = Next()) != HaveOutput;) if (e == NeedInput) _wanted++;
    }

    int Next() => _events!.TryTake(out int e, Limit) ? e : throw new TimeoutException("The encoder does not answer.");

    void Listen()
    {
        try
        {
            using var source = _transform.QueryInterface<IMFMediaEventGenerator>();
            while (true)
            {
                using var e = source.GetEvent(0);
                e.Status.CheckError();
                _events!.Add((int)e.EventType);
            }
        }
        catch (Exception e) when (e is SharpGenException or ObjectDisposedException or InvalidOperationException) { } // closing, or broken: then Next runs into its limit
    }

    byte[] Take()
    {
        var output = new OutputDataBuffer();
        if (!_ownsOutput) output.Sample = MediaFoundation.Sample(_outputBytes);
        try
        {
            var r = _transform.ProcessOutput(ProcessOutputFlags.None, 1, ref output, out _);
            if (r == ResultCode.TransformNeedMoreInput) throw new TimeoutException("The encoder keeps frames back.");
            if (r == ResultCode.TransformStreamChange)
            {
                using (var type = _transform.GetOutputAvailableType(0, 0)) _transform.SetOutputType(0, type, 0);
                WaitForOutput(); // it announces the same frame once more
                r = _transform.ProcessOutput(ProcessOutputFlags.None, 1, ref output, out _);
            }
            r.CheckError();
            using var all = output.Sample!.ConvertToContiguousBuffer();
            all.Lock(out var p, out _, out int n);
            try { return new ReadOnlySpan<byte>((void*)p, n).ToArray(); } finally { all.Unlock(); }
        }
        finally { output.Sample?.Dispose(); output.Events?.Dispose(); }
    }

    /// <summary>Not every encoder repeats the description of the stream, without which a decoder cannot start at a key frame.</summary>
    byte[] WithHeaders(byte[] frame)
    {
        if (!Kinds(frame).Contains(5) || Kinds(frame).Contains(7)) return frame;
        using var type = _transform.GetOutputCurrentType(0);
        return type.GetBlobSize(Headers, out uint size).Success && size > 0 ? [.. type.GetBlob(Headers)!, .. frame] : frame;
    }

    /// <summary>A decoder can start here.</summary>
    public static bool IsKeyFrame(byte[] frame) => Kinds(frame).Contains(5);

    /// <summary>The kinds of the parts of a frame: 5 is a key picture, 1 another, 7 and 8 describe the stream.</summary>
    static IEnumerable<int> Kinds(byte[] f)
    {
        for (int i = 0; i + 3 < f.Length; i++)
            if (f[i] == 0 && f[i + 1] == 0 && f[i + 2] == 1)
            {
                int kind = f[i + 3] & 0x1F;
                yield return kind;
                if (kind is 1 or 5) yield break; // the picture itself, to the end
                i += 3;
            }
    }

    public void Dispose()
    {
        try { _transform.ProcessMessage(TMessageType.MessageNotifyEndOfStream, 0); _transform.ProcessMessage(TMessageType.MessageCommandFlush, 0); } catch (SharpGenException) { }
        if (IsHardware) try { using var s = _transform.QueryInterface<IMFShutdown>(); s.Shutdown(); } catch (SharpGenException) { } // ends Listen
        _transform.Dispose();
        _manager?.Dispose();
        foreach (var t in _inputs) t.Dispose();
    }
}
