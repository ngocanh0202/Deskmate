using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Connector.Core;
using static Connector.Platform.Native;

namespace Connector.Platform.Clipboard;

/// <summary>The Windows clipboard, used from one thread that owns a hidden window for it.</summary>
public sealed unsafe class WindowsClipboard : IClipboard
{
    const uint CfDib = 8, CfUnicodeText = 13, CfHdrop = 15, WmClipboardUpdate = 0x31D;
    /// <summary>Whoever copies may still be adding formats. Looking at once makes some programs fail to copy.</summary>
    const uint SettleMs = 150;
    const int Attempts = 20, WaitMs = 25;
    const nint MessageOnly = -3;

    /// <summary>Marks what we put there, so it is not sent back.</summary>
    static readonly uint Ours = FileDataObject.Ours;
    // Password managers and the like use these to keep things out of clipboard tools.
    static readonly uint Excluded = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"),
        MayUpload = RegisterClipboardFormat("CanUploadToCloudClipboard"), MayKeep = RegisterClipboardFormat("CanIncludeInClipboardHistory");

    readonly Thread _thread;
    readonly ConcurrentQueue<Action> _work = new();
    uint _threadId;
    nint _window;
    /// <summary>Files of another machine that we put there, while they are there.</summary>
    FileDataObject? _files;

    public event Action? Changed;

    public WindowsClipboard()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new(() => Loop(ready)) { IsBackground = true, Name = "Clipboard" };
        _thread.SetApartmentState(ApartmentState.STA); // files are put there through OLE
        _thread.Start();
        ready.Wait();
    }

    void Loop(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        bool ole = OleInitialize(0) >= 0;
        if (!ole) Trace.TraceError("Clipboard: no OLE");
        // A ready-made window class will do: the notice about a change is posted, so the loop below sees it.
        _window = CreateWindowEx(0, "STATIC", null, 0, 0, 0, 0, 0, MessageOnly, 0, 0, 0);
        if (_window != 0) AddClipboardFormatListener(_window);
        else Trace.TraceError("Clipboard: no window, error " + Marshal.GetLastPInvokeError());
        ready.Set();
        nuint settle = 0;
        while (GetMessage(out var m, 0, 0, 0) > 0)
        {
            while (_work.TryDequeue(out var a)) Try(a);
            if (m.Message == WmClipboardUpdate)
            {
                Try(LetGoOfFiles);
                if (settle != 0) KillTimer(0, settle);
                settle = SetTimer(0, 0, SettleMs, 0);
            }
            else if (m.Message == WM_TIMER && m.W == settle)
            {
                KillTimer(0, settle);
                settle = 0;
                Try(() => Changed?.Invoke());
            }
            DispatchMessage(in m);
        }
        // Nobody will answer for them any more.
        Try(() => { if (_files is not null && OleIsCurrentClipboard(_files) == 0) OleSetClipboard(null); });
        if (_window != 0) { RemoveClipboardFormatListener(_window); DestroyWindow(_window); }
        if (ole) OleUninitialize();
    }

    static void Try(Action a) { try { a(); } catch (Exception e) { Trace.TraceError("Clipboard: " + e); } }

    /// <summary>Only one program can use the clipboard at a time, and others may be reading what was just copied.</summary>
    bool Open()
    {
        for (int i = 0; i < Attempts; i++)
        {
            if (OpenClipboard(_window)) return true;
            Thread.Sleep(WaitMs);
        }
        return false;
    }

    /// <summary>Call it from <see cref="Changed"/>.</summary>
    public ClipboardContent? Read()
    {
        if (_window == 0 || !Open()) return null;
        try
        {
            if (IsPrivate()) return null;
            if (Bytes(CfUnicodeText) is { } text)
            {
                var s = new string(MemoryMarshal.Cast<byte, char>(text));
                int end = s.IndexOf('\0');
                if (end >= 0) s = s[..end];
                if (s.Length > 0) return ClipboardContent.OfText(s);
            }
            return Bytes(CfDib) is { } dib && ClipboardPacking.IsDib(dib) ? new(ClipboardKind.Image, dib) : null;
        }
        finally { CloseClipboard(); }
    }

    /// <summary>Ours, or its owner asked for it to be left alone.</summary>
    static bool IsPrivate() => IsClipboardFormatAvailable(Ours) || IsClipboardFormatAvailable(Excluded) || Forbids(MayUpload) || Forbids(MayKeep);
    static bool Forbids(uint format) => Bytes(format) is { Length: >= 4 } b && BitConverter.ToInt32(b) == 0;

    /// <summary>Call it from <see cref="Changed"/>.</summary>
    public string[]? ReadFiles()
    {
        if (_window == 0 || !IsClipboardFormatAvailable(CfHdrop) || !Open()) return null;
        try
        {
            if (IsPrivate() || GetClipboardData(CfHdrop) is not (not 0 and var drop)) return null;
            var paths = new string[DragQueryFile(drop, uint.MaxValue, null, 0)];
            for (uint i = 0; i < paths.Length; i++)
            {
                var name = new char[DragQueryFile(drop, i, null, 0) + 1];
                fixed (char* p = name) paths[i] = new(name, 0, (int)DragQueryFile(drop, i, p, (uint)name.Length));
            }
            return paths.Length > 0 && paths.All(p => p.Length > 0) ? paths : null;
        }
        finally { CloseClipboard(); }
    }

    public void WriteFiles(Func<RemoteFiles> open, Action<Exception> failed)
    {
        _work.Enqueue(() =>
        {
            var files = new FileDataObject(open, failed);
            int result = 0;
            for (int i = 0; i < Attempts; i++)
            {
                if ((result = OleSetClipboard(files)) >= 0) { _files?.Retire(); _files = files; return; }
                Thread.Sleep(WaitMs);
            }
            Trace.TraceError($"Clipboard: files refused, 0x{result:X8}");
        });
        PostThreadMessage(_threadId, WM_APP, 0, 0);
    }

    void LetGoOfFiles()
    {
        if (_files is null || OleIsCurrentClipboard(_files) == 0) return;
        _files.Retire();
        _files = null;
    }

    [DllImport("ole32.dll")] static extern int OleSetClipboard(System.Runtime.InteropServices.ComTypes.IDataObject? data);
    [DllImport("ole32.dll")] static extern int OleIsCurrentClipboard(System.Runtime.InteropServices.ComTypes.IDataObject data);

    static byte[]? Bytes(uint format)
    {
        if (!IsClipboardFormatAvailable(format)) return null;
        nint handle = GetClipboardData(format);
        if (handle == 0) return null;
        nuint size = GlobalSize(handle);
        if (size is 0 or > ClipboardPacking.MaxData) return null;
        void* p = GlobalLock(handle);
        if (p == null) return null;
        try { return new ReadOnlySpan<byte>(p, (int)size).ToArray(); }
        finally { GlobalUnlock(handle); }
    }

    public void Write(ClipboardContent c)
    {
        _work.Enqueue(() =>
        {
            if (_window == 0 || !Open()) return;
            try
            {
                if (!EmptyClipboard()) return;
                if (c.Kind == ClipboardKind.Text) Put(CfUnicodeText, Encoding.Unicode.GetBytes(c.Text + "\0"));
                else Put(CfDib, c.Data);
                Put(Ours, [1]);
            }
            finally { CloseClipboard(); }
        });
        PostThreadMessage(_threadId, WM_APP, 0, 0);
    }

    static void Put(uint format, byte[] data)
    {
        const uint movable = 2;
        nint handle = GlobalAlloc(movable, (nuint)data.Length);
        if (handle == 0) return;
        void* p = GlobalLock(handle);
        if (p == null) { GlobalFree(handle); return; }
        data.CopyTo(new Span<byte>(p, data.Length));
        GlobalUnlock(handle);
        if (SetClipboardData(format, handle) == 0) GlobalFree(handle); // otherwise it belongs to Windows now
    }

    public void Dispose()
    {
        PostThreadMessage(_threadId, WM_QUIT, 0, 0);
        _thread.Join(2000);
    }
}
