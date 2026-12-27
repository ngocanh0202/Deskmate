using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Connector.Core;
using Connector.Platform.Clipboard;
using Connector.Platform.Net;
namespace Connector.Tests;

/// <summary>What another program gets to see, without the clipboard.</summary>
public sealed class FileDataObjectTests : SessionTestBase
{
    static readonly DateTime Then = new(2026, 12, 27, 8, 30, 15, DateTimeKind.Utc);
    static readonly FileEntry[] Some = [new("Ảnh", 0, Then, true), new(@"Ảnh\to.mp4", 5_000_000_000, Then, false), new("trống", 0, Then, false), new("a.bin", 600_000, Then, false), new("hỏng", 10, Then, false)];
    static readonly byte[] Data = [.. Enumerable.Range(0, 600_000).Select(i => (byte)(i * 7 ^ i >> 9))];

    int _lists;
    Exception? _failed;
    readonly List<FileLink> _served = [];

    FileDataObject New(Func<byte[]>? list = null)
    {
        PairDirectly(); _laptop.Start(); _pc.Start();
        _laptop.FilesRequested += (id, link) =>
        {
            lock (_served) _served.Add(link);
            Task.Factory.StartNew(() => link.Serve(() => { Interlocked.Increment(ref _lists); return list?.Invoke() ?? FileList.Pack(Some); },
                (i, at, n) => i == 3 ? Data.AsSpan((int)at, n).ToArray() : throw new IOException()), TaskCreationOptions.LongRunning);
        };
        Until(() => BothConnected).Wait(Ct);
        return new(() => new RemoteFiles(_pc.OpenFilesAsync(1, Ct).Result), e => _failed = e);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    static FORMATETC Format(string name, TYMED tymed = TYMED.TYMED_HGLOBAL, int index = -1) =>
        new() { cfFormat = unchecked((short)RegisterClipboardFormat(name)), dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = index, tymed = tymed };
    static unsafe byte[] Bytes(System.Runtime.InteropServices.ComTypes.IDataObject o, string name)
    {
        var f = Format(name); o.GetData(ref f, out var m);
        Assert.Equal(TYMED.TYMED_HGLOBAL, m.tymed);
        var b = new byte[(int)Platform.Native.GlobalSize(m.unionmember)];
        Marshal.Copy((nint)Platform.Native.GlobalLock(m.unionmember), b, 0, b.Length);
        Platform.Native.GlobalUnlock(m.unionmember); Platform.Native.GlobalFree(m.unionmember);
        return b;
    }
    /// <summary>Straight through the table of functions, as a program in C++ calls it.</summary>
    static unsafe (int Result, int Got) Read(nint stream, byte[] to)
    {
        int got = -1;
        fixed (byte* p = to) return (((delegate* unmanaged<nint, byte*, int, int*, int>)(*(void***)stream)[3])(stream, p, to.Length, &got), got);
    }
    static nint Contents(FileDataObject o, int index) { var f = Format("FileContents", TYMED.TYMED_ISTREAM, index); o.GetData(ref f, out var m); Assert.Equal(TYMED.TYMED_ISTREAM, m.tymed); return m.unionmember; }

    [Fact]
    public void Each_file_is_described()
    {
        var b = Bytes(New(), "FileGroupDescriptorW");
        Assert.Equal(5, BitConverter.ToInt32(b));
        (string, long, bool) At(int i)
        {
            var d = b.AsSpan(4 + i * 592, 592);
            uint flags = BitConverter.ToUInt32(d);
            Assert.Equal(0x80004064u, flags); // Unicode, progress, size, time, attributes
            Assert.Equal(Then, DateTime.FromFileTimeUtc(BitConverter.ToInt64(d[56..])));
            return (Encoding.Unicode.GetString(d[72..]).TrimEnd('\0'), (long)BitConverter.ToUInt32(d[64..]) << 32 | BitConverter.ToUInt32(d[68..]), (BitConverter.ToUInt32(d[36..]) & 0x10) != 0);
        }
        Assert.Equal(Some.Select(f => (f.Path, f.Length, f.IsFolder)), Enumerable.Range(0, 5).Select(At));
    }

    [Fact]
    public void It_is_a_copy_and_marked_as_ours()
    {
        var o = New();
        Assert.Equal(1, BitConverter.ToInt32(Bytes(o, "Preferred DropEffect")));
        Assert.NotEmpty(Bytes(o, "Deskmate shared"));
        var e = o.EnumFormatEtc(DATADIR.DATADIR_GET);
        var all = new FORMATETC[10]; var n = new int[1]; e.Next(10, all, n);
        Assert.Equal(new[] { "FileGroupDescriptorW", "FileContents", "Preferred DropEffect", "Deskmate shared" }.Select(x => Format(x).cfFormat), all.Take(n[0]).Select(f => f.cfFormat));
        foreach (var f in all.Take(n[0])) { var g = f; Assert.Equal(0, o.QueryGetData(ref g)); }
        var text = new FORMATETC { cfFormat = 13, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL };
        Assert.NotEqual(0, o.QueryGetData(ref text));
        Assert.Equal(unchecked((int)0x80040064), Assert.Throws<COMException>(() => o.GetData(ref text, out _)).HResult);
        Assert.Equal(0, _lists); // nothing goes over the network for this
    }

    [Fact]
    public void A_file_is_read_through_its_stream()
    {
        nint s = Contents(New(), 3);
        var b = new byte[400_000];
        Assert.Equal((0, 400_000), Read(s, b)); Assert.Equal(Data[..400_000], b); // more than one block, and still not short
        Assert.Equal((0, 200_000), Read(s, b)); Assert.Equal(Data[400_000..], b[..200_000]);
        Assert.Equal((0, 0), Read(s, b));
        var stream = (IStream)Marshal.GetObjectForIUnknown(s);
        stream.Stat(out var stat, 1); Assert.Equal(600_000, stat.cbSize);
        stream.Seek(-10, 2, 0); Assert.Equal((0, 10), Read(s, b)); Assert.Equal(Data[^10..], b[..10]);
        Marshal.Release(s);
    }

    [Fact]
    public void What_cannot_be_read_is_an_error_and_not_an_end()
    {
        var o = New();
        nint bad = Contents(o, 4), good = Contents(o, 3), empty = Contents(o, 2);
        Assert.Equal(unchecked((int)0x8003001E), Read(bad, new byte[10]).Result);
        Assert.Equal((0, 0), Read(empty, new byte[10]));
        Assert.Equal((0, 10), Read(good, new byte[10]));
        lock (_served) foreach (var l in _served) l.Dispose();
        Assert.Equal(unchecked((int)0x8003001E), Read(good, new byte[500_000]).Result);
        foreach (int i in new[] { -1, 0, 5 }) Assert.Throws<COMException>(() => Contents(o, i)); // 0 is a folder
    }

    [Fact]
    public void A_list_that_cannot_be_had_is_told()
    {
        var o = New(() => throw new InvalidDataException());
        Assert.Equal(unchecked((int)0x80004005), Assert.Throws<COMException>(() => Bytes(o, "FileGroupDescriptorW")).HResult);
        Assert.IsType<InvalidDataException>(_failed);
    }

    [Fact]
    public void It_is_listed_again_for_another_paste_but_not_during_one()
    {
        var o = New(); o.Fresh = TimeSpan.Zero;
        void List() { Thread.Sleep(20); Bytes(o, "FileGroupDescriptorW"); }
        List(); List(); Assert.Equal(2, _lists);
        o.StartOperation(0); List(); List(); Assert.Equal(3, _lists);
        o.InOperation(out int inside); Assert.NotEqual(0, inside);
        nint s = Contents(o, 3);
        o.EndOperation(0, 0, 1); o.InOperation(out inside); Assert.Equal(0, inside);
        List(); Assert.Equal(4, _lists);
        Assert.Equal((0, 600_000), Read(s, new byte[600_000])); // from the list before
        o.Fresh = TimeSpan.FromMinutes(1); List(); Assert.Equal(4, _lists);
    }

    [Fact]
    public void After_a_lost_connection_the_next_paste_works_at_once()
    {
        var o = New(); o.StartOperation(0); // of a paste whose error is still on the screen
        nint s = Contents(o, 3); Assert.Equal((0, 10), Read(s, new byte[10]));
        lock (_served) foreach (var l in _served) l.Dispose();
        Assert.NotEqual(0, Read(s, new byte[500_000]).Result);
        o.StartOperation(0); Bytes(o, "FileGroupDescriptorW");
        Assert.Equal(2, _lists);
        Assert.Equal((0, 600_000), Read(Contents(o, 3), new byte[600_000]));
    }

    [Fact]
    public async Task When_something_else_is_copied_the_connection_goes_once_nobody_uses_it()
    {
        var o = New(); Bytes(o, "FileGroupDescriptorW");
        bool Closed() { lock (_served) return _served.All(l => l.IsClosed); }
        o.StartOperation(0);
        o.Retire(every: TimeSpan.FromMilliseconds(20), idle: TimeSpan.FromMilliseconds(100));
        await Task.Delay(400, Ct); Assert.False(Closed());
        Marshal.Release(Contents(o, 3));
        o.EndOperation(0, 0, 1);
        GC.Collect(); GC.WaitForPendingFinalizers();
        await Until(() => { GC.Collect(); return Closed(); });
    }
}
