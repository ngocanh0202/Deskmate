using System.Runtime.InteropServices;
using Vortice.MediaFoundation;

namespace Connector.Platform.Screen;

/// <summary>What encoder and decoder share.</summary>
static unsafe class MediaFoundation
{
    static readonly Lazy<bool> Started = new(() => { MediaFactory.MFStartup(true).CheckError(); return true; });
    public static void Start() => _ = Started.Value;

    public static readonly Guid LowLatency = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");

    public static ulong Pair(int high, int low) => ((ulong)(uint)high << 32) | (uint)low;

    public static IMFMediaType Type(Guid format, int width, int height)
    {
        var t = MediaFactory.MFCreateMediaType();
        t.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        t.Set(MediaTypeAttributeKeys.Subtype, format);
        t.Set(MediaTypeAttributeKeys.FrameSize, Pair(width, height));
        t.Set(MediaTypeAttributeKeys.FrameRate, Pair(60, 1));
        t.Set(MediaTypeAttributeKeys.PixelAspectRatio, Pair(1, 1));
        t.Set(MediaTypeAttributeKeys.InterlaceMode, 2u); // progressive
        return t;
    }

    /// <param name="fill">Null for one that is still empty, for output.</param>
    public static IMFSample Sample(int bytes, Action<nint>? fill = null)
    {
        using var buffer = MediaFactory.MFCreateMemoryBuffer(bytes);
        if (fill is not null)
        {
            buffer.Lock(out var p, out _, out _);
            try { fill(p); } finally { buffer.Unlock(); }
            buffer.CurrentLength = bytes;
        }
        var s = MediaFactory.MFCreateSample();
        s.AddBuffer(buffer);
        return s;
    }

    /// <summary>ICodecAPI::SetValue, which the wrapper lacks. Encoders differ in what they know, so a refusal is only reported.</summary>
    public static bool Set(IMFTransform encoder, Guid what, uint value, bool yesNo = false)
    {
        var id = new Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da");
        if (Marshal.QueryInterface(encoder.NativePointer, in id, out var api) < 0) return false;
        try
        {
            var variant = stackalloc long[3];
            *(ushort*)variant = (ushort)(yesNo ? 11 : 19);
            variant[1] = yesNo && value != 0 ? 0xFFFF : value;
            return ((delegate* unmanaged[Stdcall]<nint, Guid*, void*, int>)(*(nint**)api)[9])(api, &what, variant) >= 0;
        }
        finally { Marshal.Release(api); }
    }
}
