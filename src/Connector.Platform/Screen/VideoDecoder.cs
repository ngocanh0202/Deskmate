using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.MediaFoundation;
using ResultCode = Vortice.MediaFoundation.ResultCode;

namespace Connector.Platform.Screen;

/// <summary>Turns H.264 back into pictures, on the graphics card when that can. Use it from one thread at a time.</summary>
public sealed unsafe class VideoDecoder : IDisposable
{
    readonly Gpu _gpu;
    readonly int _width, _height;
    readonly IMFTransform _transform;
    readonly IMFDXGIDeviceManager? _manager;
    readonly byte[] _bgra;
    bool _ownsOutput;
    int _outputBytes, _stride, _rows;
    long _time;

    public VideoDecoder(Gpu gpu, int width, int height)
    {
        (_gpu, _width, _height) = (gpu, width, height);
        MediaFoundation.Start();
        using var found = MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoDecoder, 0x41,
            new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.H264 }, new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.NV12 });
        _transform = (found.FirstOrDefault() ?? throw new InvalidOperationException("Windows has no H.264 decoder.")).ActivateObject<IMFTransform>();
        _transform.Attributes.Set(MediaFoundation.LowLatency, 1u);
        if (gpu.CanVideo)
        {
            _manager = MediaFactory.MFCreateDXGIDeviceManager();
            _manager.ResetDevice(gpu.Device).CheckError();
            try { _transform.ProcessMessage(TMessageType.MessageSetD3DManager, (nuint)_manager.NativePointer); } catch (SharpGenException) { } // then it uses the processor
        }
        _bgra = new byte[gpu.CanVideo ? 0 : width * height * 4];
        using (var input = MediaFoundation.Type(VideoFormatGuids.H264, width, height)) _transform.SetInputType(0, input, 0);
        ChooseOutput();
        _transform.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0);
        _transform.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0);
    }

    void ChooseOutput()
    {
        for (int i = 0; ; i++)
        {
            using var type = _transform.GetOutputAvailableType(0, i);
            if (type.GetGUID(MediaTypeAttributeKeys.Subtype) != VideoFormatGuids.NV12) continue;
            _transform.SetOutputType(0, type, 0);
            ulong size = type.GetUInt64(MediaTypeAttributeKeys.FrameSize);
            (_stride, _rows) = ((int)(size >> 32), (int)(uint)size);
            var info = _transform.GetOutputStreamInfo(0);
            (_ownsOutput, _outputBytes) = ((info.Flags & 0x300) != 0, Math.Max(info.Size, _stride * _rows * 3 / 2));
            return;
        }
    }

    /// <param name="to">BGRA, of the picture's size.</param>
    /// <returns>False while there is nothing to show yet.</returns>
    /// <exception cref="SharpGenException">The data makes no sense, or the graphics card is gone.</exception>
    public bool Decode(byte[] frame, ID3D11Texture2D to)
    {
        using (var sample = MediaFoundation.Sample(frame.Length, p => frame.CopyTo(new Span<byte>((void*)p, frame.Length))))
        {
            sample.SampleTime = _time;
            _time += 166_667;
            _transform.ProcessInput(0, sample, 0);
        }
        bool shown = false;
        while (Take(to)) shown = true;
        return shown;
    }

    bool Take(ID3D11Texture2D to)
    {
        while (true)
        {
            var output = new OutputDataBuffer();
            if (!_ownsOutput) output.Sample = MediaFoundation.Sample(_outputBytes);
            try
            {
                var r = _transform.ProcessOutput(ProcessOutputFlags.None, 1, ref output, out _);
                if (r == ResultCode.TransformNeedMoreInput) return false;
                if (r == ResultCode.TransformStreamChange) { ChooseOutput(); continue; }
                r.CheckError();
                Show(output.Sample!, to);
                return true;
            }
            finally { output.Sample?.Dispose(); output.Events?.Dispose(); }
        }
    }

    void Show(IMFSample sample, ID3D11Texture2D to)
    {
        using var buffer = sample.GetBufferByIndex(0);
        using var onCard = buffer.QueryInterfaceOrNull<IMFDXGIBuffer>();
        if (onCard is not null)
        {
            using var texture = new ID3D11Texture2D(onCard.GetResource(typeof(ID3D11Texture2D).GUID));
            _gpu.Convert(texture, onCard.SubresourceIndex, to, _width, _height, toVideo: false);
            return;
        }
        var bgra = _bgra.Length > 0 ? _bgra : new byte[_width * _height * 4];
        buffer.Lock(out var p, out _, out _);
        try { fixed (byte* b = bgra) Nv12.ToBgra(p, _stride, _rows, (nint)b, _width * 4, _width, _height); }
        finally { buffer.Unlock(); }
        _gpu.Write(to, bgra, _width, _height);
    }

    public void Dispose()
    {
        _transform.Dispose();
        _manager?.Dispose();
    }
}
