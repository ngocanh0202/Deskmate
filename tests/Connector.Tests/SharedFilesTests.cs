using Connector.Core;
using Connector.Platform.Clipboard;
using Connector.Platform.Net;
namespace Connector.Tests;

/// <summary>Real files, read over a real connection from the laptop.</summary>
public sealed class SharedFilesTests : SessionTestBase, IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("deskmate-files-").FullName;
    FileLink? _theirs;
    void IDisposable.Dispose() => Directory.Delete(_dir, true);

    string Make(string path, int bytes = 0)
    {
        var full = Path.Combine(_dir, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var b = new byte[bytes]; new Random(bytes).NextBytes(b); File.WriteAllBytes(full, b);
        return full;
    }
    async Task<FileLink> Share(params string[] paths)
    {
        PairDirectly(); _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        _laptop.FilesRequested += (id, link) =>
        {
            _theirs = link;
            Task.Factory.StartNew(() => { using var f = new SharedFiles(paths); link.Serve(() => FileList.Pack(f.List()), f.Read); }, TaskCreationOptions.LongRunning);
        };
        return await _pc.OpenFilesAsync(1, Ct);
    }
    static byte[] All(RemoteFiles f, string path)
    {
        using var s = f.Open(f.Files.ToList().FindIndex(x => x.Path == path));
        var m = new MemoryStream(); s.CopyTo(m); return m.ToArray();
    }

    [Fact]
    public async Task A_folder_arrives_as_it_is()
    {
        var big = Make(@"Ảnh\sâu\to.bin", 3_000_001); Make(@"Ảnh\nhỏ.txt", 5); Make(@"Ảnh\trống.txt"); Directory.CreateDirectory(Path.Combine(_dir, @"Ảnh\rỗng"));
        var single = Make("một mình.txt", 7);
        using var f = new RemoteFiles(await Share(Path.Combine(_dir, "Ảnh"), single));
        Assert.Equal(new[] { "Ảnh", @"Ảnh\nhỏ.txt", @"Ảnh\rỗng", @"Ảnh\sâu", @"Ảnh\sâu\to.bin", @"Ảnh\trống.txt", "một mình.txt" }.Order(StringComparer.Ordinal), f.Files.Select(x => x.Path).Order(StringComparer.Ordinal));
        var paths = f.Files.Select(x => x.Path).ToList();
        Assert.All(paths.Where(p => p.Contains('\\')), p => Assert.True(paths.IndexOf(Path.GetDirectoryName(p)!) < paths.IndexOf(p)));
        Assert.Equal([@"Ảnh", @"Ảnh\rỗng", @"Ảnh\sâu"], f.Files.Where(x => x.IsFolder).Select(x => x.Path).Order(StringComparer.Ordinal));
        Assert.Equal((3_000_001, File.GetLastWriteTimeUtc(big)), f.Files.Where(x => x.Path == @"Ảnh\sâu\to.bin").Select(x => (x.Length, x.ModifiedUtc)).Single());
        Assert.Equal(File.ReadAllBytes(big), All(f, @"Ảnh\sâu\to.bin"));
        Assert.Equal(File.ReadAllBytes(single), All(f, "một mình.txt"));
        Assert.Empty(All(f, @"Ảnh\trống.txt"));
        File.Delete(big); // nothing holds on to it any more
    }

    [Fact]
    public async Task Any_part_can_be_read()
    {
        var a = Make("a.bin", 700_000);
        using var f = new RemoteFiles(await Share(a));
        using var s = f.Open(0);
        var expected = File.ReadAllBytes(a);
        foreach (int at in new[] { 600_000, 0, 262_100, 699_990 })
        {
            s.Position = at;
            var part = new byte[Math.Min(100, 700_000 - at)]; s.ReadExactly(part);
            Assert.Equal(expected[at..(at + part.Length)], part);
        }
        s.Seek(0, SeekOrigin.End); Assert.Equal(0, s.Read(new byte[10]));
    }

    [Fact]
    public async Task A_file_that_changed_since_is_an_error_and_the_next_one_is_not()
    {
        string longer = Make("dài hơn", 10), touched = Make("sửa", 10), gone = Make("mất", 10), fine = Make("còn", 10);
        using var f = new RemoteFiles(await Share(longer, touched, gone, fine));
        File.AppendAllText(longer, "x"); File.SetLastWriteTimeUtc(touched, DateTime.UtcNow.AddHours(1)); File.Delete(gone);
        foreach (var x in new[] { "dài hơn", "sửa", "mất" }) Assert.ThrowsAny<IOException>(() => All(f, x));
        Assert.Equal(File.ReadAllBytes(fine), All(f, "còn"));
    }

    [Fact]
    public async Task A_file_that_changes_while_it_is_read_is_an_error()
    {
        var a = Make("a", 600_000);
        using var f = new RemoteFiles(await Share(a));
        using var s = f.Open(0);
        s.ReadExactly(new byte[10]);
        using (var w = new FileStream(a, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) w.SetLength(300_000);
        Assert.ThrowsAny<IOException>(() => s.ReadExactly(new byte[599_990]));
    }

    [Fact]
    public async Task A_file_another_program_is_writing_can_be_listed_and_read()
    {
        var a = Make("a", 10);
        using var open = new FileStream(a, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        using var f = new RemoteFiles(await Share(a));
        Assert.Equal(10, All(f, "a").Length);
    }

    [Fact]
    public async Task What_does_not_fit_is_refused_as_a_whole()
    {
        Make(@"a\ngắn.txt", 1);
        var deep = Path.Combine(@"\\?\" + _dir, "a", new string('b', 200)); Directory.CreateDirectory(deep);
        File.WriteAllText(Path.Combine(deep, new string('c', 100)), "x");
        var link = await Share(Path.Combine(_dir, "a"));
        Assert.Throws<InvalidDataException>(() => new RemoteFiles(link));
        Assert.True(link.IsClosed); // nobody else would close it
    }

    [Fact]
    public async Task Two_items_of_the_same_name_are_refused()
    {
        string a = Make(@"1\x.txt", 1), b = Make(@"2\X.TXT", 1);
        var link = await Share(a, b);
        Assert.Throws<InvalidDataException>(() => new RemoteFiles(link));
    }

    [Fact]
    public async Task A_copied_item_that_is_gone_is_an_error()
    {
        var link = await Share(Path.Combine(_dir, "không có"));
        Assert.ThrowsAny<IOException>(() => new RemoteFiles(link));
    }

    [Fact]
    public async Task There_is_nothing_outside_the_list()
    {
        var link = await Share(Make("a", 10), Directory.CreateDirectory(Path.Combine(_dir, "b")).FullName);
        Assert.Throws<IOException>(() => link.Read(0, 0, 1)); // not listed yet
        Assert.Equal(2, link.List().Length);
        Assert.Throws<IOException>(() => link.Read(1, 0, 1)); // a folder
        Assert.Throws<IOException>(() => link.Read(2, 0, 1));
        Assert.Empty(link.Read(0, 10, 5));
        Assert.Empty(link.Read(0, long.MaxValue, 5));
    }

    [Fact]
    public async Task A_lost_connection_never_looks_like_the_end_of_the_file()
    {
        using var f = new RemoteFiles(await Share(Make("a", 600_000)));
        using var s = f.Open(0);
        s.ReadExactly(new byte[100]);
        _theirs!.Dispose();
        Assert.Throws<IOException>(() => { var b = new byte[4096]; while (s.Read(b) > 0) { } });
    }

    [Fact]
    public async Task Letting_go_waits_for_what_is_still_being_read()
    {
        var a = Make("a", 600_000);
        var link = await Share(a);
        var f = new RemoteFiles(link);
        var s = f.Open(0); s.ReadExactly(new byte[100]);
        f.Dispose();
        s.ReadExactly(new byte[599_900]);
        Assert.False(link.IsClosed);
        s.Dispose();
        Assert.True(link.IsClosed);
        Assert.Throws<ObjectDisposedException>(() => f.Open(0));
    }

    [Fact]
    public async Task Reading_only_reads()
    {
        var a = Make("a", 10); File.SetAttributes(a, FileAttributes.ReadOnly);
        try { using var f = new RemoteFiles(await Share(a)); Assert.Equal(10, All(f, "a").Length); }
        finally { File.SetAttributes(a, FileAttributes.Normal); }
    }
}
