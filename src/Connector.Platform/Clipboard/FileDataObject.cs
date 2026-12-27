using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Connector.Core;
using static Connector.Platform.Native;
using IDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Connector.Platform.Clipboard;

/// <summary>Lets Explorer paste in the background, so that its window does not freeze.</summary>
[ComImport, Guid("3D8B0590-F691-11D2-8EA9-006097DF5BD4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IDataObjectAsyncCapability
{
    [PreserveSig] int SetAsyncMode(int async);
    [PreserveSig] int GetAsyncMode(out int async);
    [PreserveSig] int StartOperation(nint reserved);
    [PreserveSig] int InOperation(out int inside);
    [PreserveSig] int EndOperation(int result, nint reserved, uint effects);
}

/// <summary>
/// Files on another machine as Windows programs expect them on the clipboard: a list with names and sizes, and a stream for each.
/// Nothing is asked of the other machine until a program asks for the list, which is when the user pastes.
/// </summary>
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed unsafe class FileDataObject : IDataObject, IDataObjectAsyncCapability
{
    const int E_FAIL = unchecked((int)0x80004005), E_NOTIMPL = unchecked((int)0x80004001), DV_E_FORMATETC = unchecked((int)0x80040064), DV_E_LINDEX = unchecked((int)0x80040068),
        OLE_E_ADVISENOTSUPPORTED = unchecked((int)0x80040003), STG_E_READFAULT = unchecked((int)0x8003001E), DATA_S_SAMEFORMATETC = 0x40130;
    const uint FdAttributes = 4, FdWriteTime = 0x20, FdFileSize = 0x40, FdProgress = 0x4000, FdUnicode = 0x80000000;
    const int DescriptorBytes = 592, CopyEffect = 1;

    /// <summary>Marks what we put on the clipboard, so it is not sent back.</summary>
    internal static readonly uint Ours = RegisterClipboardFormat("Deskmate shared");
    static readonly uint Descriptor = RegisterClipboardFormat("FileGroupDescriptorW"), Contents = RegisterClipboardFormat("FileContents"), Effect = RegisterClipboardFormat("Preferred DropEffect");
    static readonly FORMATETC[] Formats = [Format(Descriptor, TYMED.TYMED_HGLOBAL), Format(Contents, TYMED.TYMED_ISTREAM), Format(Effect, TYMED.TYMED_HGLOBAL), Format(Ours, TYMED.TYMED_HGLOBAL)];

    readonly Func<RemoteFiles> _open;
    readonly Action<Exception> _failed;
    readonly Lock _gate = new();
    RemoteFiles? _files;
    int _operations;
    bool _listedInOperation;
    Timer? _retire;

    /// <param name="open">Asks the other machine what there is. May block.</param>
    /// <param name="failed">It could not be had, and the program that asked says little about it.</param>
    public FileDataObject(Func<RemoteFiles> open, Action<Exception> failed) => (_open, _failed) = (open, failed);

    /// <summary>For so long after the last use a list counts as part of the same paste.</summary>
    internal TimeSpan Fresh { get; set; } = TimeSpan.FromSeconds(5);

    static FORMATETC Format(uint id, TYMED tymed) => new() { cfFormat = unchecked((short)id), dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = tymed };
    static COMException Error(int result) => new(null, result);

    /// <summary>A wait on this thread lets other calls from outside in, which must not meet a question that is not answered yet.</summary>
    static T Elsewhere<T>(Func<T> f) => Task.Factory.StartNew(f, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).GetAwaiter().GetResult();

    /// <param name="listing">A program begins to paste, rather than going on. The files may be others by now.</param>
    RemoteFiles Files(bool listing)
    {
        lock (_gate)
            if (_files is { } f && (!listing || (!f.IsLost && ((_operations > 0 && _listedInOperation) || Environment.TickCount64 - f.LastUsed < Fresh.TotalMilliseconds)))) return f;
        RemoteFiles made;
        try { made = Elsewhere(_open); }
        catch (Exception e)
        {
            Trace.TraceWarning("Files to paste: " + e.Message);
            _failed(e);
            throw Error(E_FAIL);
        }
        RemoteFiles? old;
        lock (_gate) { old = _files; _files = made; _listedInOperation = _operations > 0; }
        old?.Dispose(); // what is still being read from it goes on
        return made;
    }

    public void GetData(ref FORMATETC format, out STGMEDIUM medium)
    {
        medium = default;
        if (QueryGetData(ref format) != 0) throw Error(DV_E_FORMATETC);
        uint id = (ushort)format.cfFormat;
        if (id == Contents)
        {
            var files = Files(listing: false);
            if (format.lindex < 0 || format.lindex >= files.Files.Count || files.Files[format.lindex].IsFolder) throw Error(DV_E_LINDEX);
            Stream s;
            try { s = files.Open(format.lindex); }
            catch (ObjectDisposedException) { throw Error(STG_E_READFAULT); }
            medium.tymed = TYMED.TYMED_ISTREAM;
            medium.unionmember = Marshal.GetComInterfaceForObject<FileStreamForCom, IStream>(new(s, files.Files[format.lindex].ModifiedUtc));
            return;
        }
        medium.unionmember = Global(id == Descriptor ? Describe(Files(listing: true).Files) : id == Effect ? BitConverter.GetBytes(CopyEffect) : [1]);
        medium.tymed = TYMED.TYMED_HGLOBAL;
    }

    static nint Global(byte[] data)
    {
        const uint movable = 2;
        nint handle = GlobalAlloc(movable, (nuint)data.Length);
        void* p = handle == 0 ? null : GlobalLock(handle);
        if (p == null) { if (handle != 0) GlobalFree(handle); throw new OutOfMemoryException(); }
        data.CopyTo(new Span<byte>(p, data.Length));
        GlobalUnlock(handle);
        return handle;
    }

    /// <summary>A FILEGROUPDESCRIPTORW.</summary>
    static byte[] Describe(IReadOnlyList<FileEntry> files)
    {
        var all = new byte[4 + files.Count * DescriptorBytes];
        BitConverter.TryWriteBytes(all, files.Count);
        for (int i = 0; i < files.Count; i++)
        {
            var f = files[i];
            var d = all.AsSpan(4 + i * DescriptorBytes, DescriptorBytes);
            uint flags = FdUnicode | FdProgress | FdFileSize | FdAttributes;
            if (f.ModifiedUtc.Year > 1601) { flags |= FdWriteTime; BitConverter.TryWriteBytes(d[56..], f.ModifiedUtc.ToFileTimeUtc()); }
            BitConverter.TryWriteBytes(d, flags);
            BitConverter.TryWriteBytes(d[36..], (uint)(f.IsFolder ? FileAttributes.Directory : FileAttributes.Normal));
            BitConverter.TryWriteBytes(d[64..], (uint)(f.Length >> 32));
            BitConverter.TryWriteBytes(d[68..], (uint)f.Length);
            Encoding.Unicode.GetBytes(f.Path, d[72..]); // its longest leaves room for the zero at the end
        }
        return all;
    }

    public int QueryGetData(ref FORMATETC format)
    {
        foreach (var f in Formats) if (f.cfFormat == format.cfFormat) return (f.tymed & format.tymed) != 0 && format.dwAspect == DVASPECT.DVASPECT_CONTENT ? 0 : DV_E_FORMATETC;
        return DV_E_FORMATETC;
    }

    public IEnumFORMATETC EnumFormatEtc(DATADIR direction)
    {
        if (direction != DATADIR.DATADIR_GET) throw Error(E_NOTIMPL);
        Marshal.ThrowExceptionForHR(SHCreateStdEnumFmtEtc((uint)Formats.Length, Formats, out var e));
        return e;
    }
    [DllImport("shell32.dll")] static extern int SHCreateStdEnumFmtEtc(uint count, [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] FORMATETC[] formats, out IEnumFORMATETC all);

    public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => throw Error(E_NOTIMPL);
    public int GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut) { formatOut = formatIn; formatOut.ptd = 0; return DATA_S_SAMEFORMATETC; }
    public void SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, bool release) => throw Error(E_NOTIMPL);
    public int DAdvise(ref FORMATETC format, ADVF advf, IAdviseSink sink, out int connection) { connection = 0; return OLE_E_ADVISENOTSUPPORTED; }
    public void DUnadvise(int connection) => throw Error(OLE_E_ADVISENOTSUPPORTED);
    public int EnumDAdvise(out IEnumSTATDATA? all) { all = null; return OLE_E_ADVISENOTSUPPORTED; }

    public int SetAsyncMode(int async) => 0;
    public int GetAsyncMode(out int async) { async = -1; return 0; }
    public int StartOperation(nint reserved) { lock (_gate) if (_operations++ == 0) _listedInOperation = false; return 0; }
    public int InOperation(out int inside) { lock (_gate) inside = _operations > 0 ? -1 : 0; return 0; }
    public int EndOperation(int result, nint reserved, uint effects) { lock (_gate) if (_operations > 0) _operations--; return 0; }

    /// <summary>It is not on the clipboard any more. A paste that is under way goes on, even while it waits for the user; then the connection is closed.</summary>
    internal void Retire() => Retire(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));
    internal void Retire(TimeSpan every, TimeSpan idle)
    {
        lock (_gate)
            _retire ??= new(_ =>
            {
                RemoteFiles? files;
                lock (_gate)
                {
                    files = _files;
                    // A program that crashed never says that it is done.
                    if (files is not null && Environment.TickCount64 - files.LastUsed < (_operations > 0 ? Math.Max(3_600_000, idle.TotalMilliseconds) : idle.TotalMilliseconds)) return;
                    _files = null;
                    _retire!.Dispose();
                }
                files?.Dispose();
            }, null, every, every);
    }

    /// <summary>One file.</summary>
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    sealed class FileStreamForCom(Stream s, DateTime modified) : IStream
    {
        const int Piece = 1 << 20;

        /// <summary>Always as much as there is: some programs take less for the end.</summary>
        public void Read(byte[] to, int count, nint read)
        {
            int got;
            try { got = Elsewhere(() => s.ReadAtLeast(to.AsSpan(0, count), count, throwOnEndOfStream: false)); }
            catch (IOException e)
            {
                Trace.TraceWarning("Pasting a file: " + e.Message);
                throw Error(STG_E_READFAULT);
            }
            if (read != 0) Marshal.WriteInt32(read, got);
        }

        public void Seek(long move, int origin, nint position)
        {
            long at;
            try { at = s.Seek(move, (SeekOrigin)origin); }
            catch (ArgumentOutOfRangeException) { throw Error(unchecked((int)0x80030001)); } // STG_E_INVALIDFUNCTION
            if (position != 0) Marshal.WriteInt64(position, at);
        }

        public void CopyTo(IStream to, long count, nint read, nint written)
        {
            var piece = new byte[Piece];
            long done = 0;
            int got = 0;
            for (; done < count; done += got)
            {
                Read(piece, (int)Math.Min(piece.Length, count - done), (nint)(&got));
                if (got == 0) break;
                to.Write(piece, got, 0);
            }
            if (read != 0) Marshal.WriteInt64(read, done);
            if (written != 0) Marshal.WriteInt64(written, done);
        }

        public void Stat(out STATSTG stat, int flags)
        {
            stat = new() { type = 2, cbSize = s.Length };
            if (modified.Year > 1601) { long t = modified.ToFileTimeUtc(); stat.mtime = new() { dwLowDateTime = (int)t, dwHighDateTime = (int)(t >> 32) }; }
        }

        public void Write(byte[] from, int count, nint written) => throw Error(unchecked((int)0x80030005)); // STG_E_ACCESSDENIED
        public void SetSize(long size) => throw Error(unchecked((int)0x80030005));
        public void Clone(out IStream copy) => throw Error(E_NOTIMPL);
        public void Commit(int flags) { }
        public void Revert() { }
        public void LockRegion(long offset, long count, int type) => throw Error(E_NOTIMPL);
        public void UnlockRegion(long offset, long count, int type) => throw Error(E_NOTIMPL);
    }
}
