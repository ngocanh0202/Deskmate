using Connector.Core;
using Connector.Platform.Clipboard;
using Connector.Platform.Net;
using Connector.Platform.Sessions;
namespace Connector.Tests;

public class ClipboardPackingTests
{
    /// <summary>A 32-bit picture.</summary>
    internal static byte[] Dib(int width, int height, Func<int, byte> pixel)
    {
        var d = new byte[40 + width * height * 4];
        BitConverter.GetBytes(40).CopyTo(d, 0); BitConverter.GetBytes(width).CopyTo(d, 4); BitConverter.GetBytes(height).CopyTo(d, 8);
        d[12] = 1; d[14] = 32;
        for (int i = 40; i < d.Length; i++) d[i] = pixel(i);
        return d;
    }
    static ClipboardContent? RoundTrip(ClipboardContent c)
    {
        var r = new ClipboardPacking.Receiver(); ClipboardContent? got = null;
        foreach (var m in ClipboardPacking.Pack(c)!) { Assert.Null(got); got = r.Add(MessageCodec.Decode(MessageCodec.Encode(m).AsSpan(2))); }
        return got;
    }

    [Fact] public void Text_survives() { var c = ClipboardContent.OfText("Xin chào 👋\r\nmáy kia"); Assert.True(c.Same(RoundTrip(c))); }
    [Fact]
    public void A_picture_survives_in_many_parts()
    {
        var rng = new Random(1);
        var c = new ClipboardContent(ClipboardKind.Image, Dib(400, 300, _ => (byte)rng.Next(256)));
        Assert.True(ClipboardPacking.Pack(c)!.Length > 50);
        Assert.True(c.Same(RoundTrip(c)));
    }
    [Fact] public void Nothing_to_send_when_empty() => Assert.Null(ClipboardPacking.Pack(new(ClipboardKind.Text, [])));

    [Fact]
    public void A_newer_copy_replaces_an_unfinished_one()
    {
        var rng = new Random(1);
        var old = ClipboardPacking.Pack(new(ClipboardKind.Image, Dib(200, 200, _ => (byte)rng.Next(256))))!;
        var r = new ClipboardPacking.Receiver();
        foreach (var m in old[..5]) Assert.Null(r.Add(m));
        var text = ClipboardContent.OfText("mới");
        ClipboardContent? got = null;
        foreach (var m in ClipboardPacking.Pack(text)!) got = r.Add(m);
        Assert.True(text.Same(got));
    }

    [Fact]
    public void Damaged_content_is_ignored()
    {
        var r = new ClipboardPacking.Receiver();
        Assert.Null(r.Add(new ClipboardPart([1])));
        r.Add(new ClipboardStart(ClipboardKind.Text, 3)); Assert.Null(r.Add(new ClipboardPart([255, 255, 255])));
        r.Add(new ClipboardStart(ClipboardKind.Text, 3)); Assert.Null(r.Add(new ClipboardPart([1, 2, 3, 4])));
        var liar = Dib(10, 10, _ => 0); BitConverter.GetBytes(5000).CopyTo(liar, 4); // claims to be wider than it is
        Assert.Null(RoundTrip(new(ClipboardKind.Image, liar)));
    }
}

public abstract class ClipboardSharingBase : SessionTestBase
{
    protected sealed class FakeClipboard : IClipboard
    {
        public volatile ClipboardContent? Content;
        public int Writes;
        public event Action? Changed;
        public void Copy(ClipboardContent c) { (Content, Files) = (c, null); Changed?.Invoke(); }
        public void CopyText(string s) => Copy(ClipboardContent.OfText(s));
        public ClipboardContent? Read() => Content;
        public void Write(ClipboardContent c) { (Content, Offered) = (c, null); Interlocked.Increment(ref Writes); }
        public volatile string[]? Files;
        public volatile Func<RemoteFiles>? Offered;
        public Action<Exception>? Failed;
        public int Offers;
        public void Copy(params string[] files) { (Content, Files) = (null, files); Changed?.Invoke(); }
        public string[]? ReadFiles() => Files;
        public void WriteFiles(Func<RemoteFiles> open, Action<Exception> failed) { (Content, Files, Offered, Failed) = (null, null, open, failed); Interlocked.Increment(ref Offers); }
        /// <summary>What a paste would get.</summary>
        public string Paste()
        {
            using var f = Offered!();
            using var s = new StreamReader(f.Open(0));
            return f.Files[0].Path + "=" + s.ReadToEnd();
        }
        public string? Text => Content is { Kind: ClipboardKind.Text } c ? c.Text : null;
        public void Dispose() { }
    }
    protected readonly FakeClipboard _a = new(), _b = new(), _c = new();
}

public sealed class ClipboardSharingTests : ClipboardSharingBase
{
    [Fact]
    public async Task Copying_on_either_machine_reaches_the_other()
    {
        PairDirectly();
        using var pc = new ClipboardSharing(_pc, _a); using var laptop = new ClipboardSharing(_laptop, _b);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        _a.CopyText("từ PC"); await Until(() => _b.Text == "từ PC");
        _b.CopyText("từ laptop"); await Until(() => _a.Text == "từ laptop");
        var picture = new ClipboardContent(ClipboardKind.Image, ClipboardPackingTests.Dib(1920, 1080, i => (byte)(i * 31 ^ i >> 7)));
        _a.Copy(picture); await Until(() => picture.Same(_b.Content));
        await Task.Delay(200, Ct);
        Assert.Equal((1, 2), (_a.Writes, _b.Writes)); // nothing came back as an echo
    }

    [Fact]
    public async Task Copying_the_same_thing_again_replaces_what_the_other_machine_copied_since()
    {
        PairDirectly();
        using var pc = new ClipboardSharing(_pc, _a); using var laptop = new ClipboardSharing(_laptop, _b);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        _a.CopyText("x"); await Until(() => _b.Text == "x");
        _b.Content = null; // a file, which is not shared
        await Task.Delay(1200, Ct);
        _a.CopyText("x"); await Until(() => _b.Text == "x");
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Turning_it_off_on_one_machine_stops_both_ways(bool onPc)
    {
        PairDirectly();
        (onPc ? _pcSettings : _laptopSettings).Update(s => s with { ShareClipboard = false });
        using var pc = new ClipboardSharing(_pc, _a); using var laptop = new ClipboardSharing(_laptop, _b);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        _a.CopyText("a"); _b.CopyText("b"); await Task.Delay(400, Ct);
        Assert.Equal(("a", "b"), (_a.Text, _b.Text));
    }

    [Fact]
    public async Task The_pc_passes_it_on_to_the_third_machine()
    {
        PairDirectly(); AddThird();
        using var pc = new ClipboardSharing(_pc, _a, _pc2); using var laptop = new ClipboardSharing(_laptop, _b); using var third = new ClipboardSharing(_third, _c);
        _laptop.Start(); _third.Start(); _pc.Start(); _pc2.Start(); await Until(() => AllConnected);
        _b.CopyText("x"); await Until(() => _a.Text == "x" && _c.Text == "x");
        await Task.Delay(200, Ct);
        Assert.Equal((1, 0, 1), (_a.Writes, _b.Writes, _c.Writes));
    }

    [Fact]
    public async Task Mouse_messages_pass_a_large_picture_on_its_way()
    {
        PairDirectly();
        var order = new List<ControlMessage>();
        _laptop.Message += m =>
        {
            int n; lock (order) { order.Add(m); n = order.Count; }
            if (n == 5) _pc.Send(new KeyMsg(0x1E, false, true)); // at once: a fast machine sends the whole picture in a moment
        };
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        var rng = new Random(1);
        _pc.SendBulk(ClipboardPacking.Pack(new(ClipboardKind.Image, ClipboardPackingTests.Dib(1500, 1000, _ => (byte)rng.Next(256))))!);
        await Until(() => { lock (order) return order.Any(m => m is ClipboardStart); });
        await Until(() => { lock (order) return order.OfType<ClipboardPart>().Sum(p => p.Data.Length) >= order.OfType<ClipboardStart>().Single().Length; });
        await Until(() => { lock (order) return order.Any(m => m is KeyMsg); });
        lock (order) TestContext.Current.SendDiagnosticMessage($"Key {order.FindIndex(m => m is KeyMsg)} of {order.Count}, first {string.Join(",", order.Take(6).Select(m => m.GetType().Name))}");
        lock (order) Assert.True(order.FindIndex(m => m is KeyMsg) < order.Count - 50, "The key waited for the picture.");
    }
}

public sealed class FileSharingTests : ClipboardSharingBase, IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("deskmate-share-").FullName;
    void IDisposable.Dispose() => Directory.Delete(_dir, true);
    string Make(string name, string text) { var p = Path.Combine(_dir, name); File.WriteAllText(p, text); return p; }
    Task<string> Paste(FakeClipboard c) => Task.Run(c.Paste, Ct).WaitAsync(Wait, Ct);

    [Fact]
    public async Task Files_copied_on_either_machine_can_be_read_on_the_other()
    {
        PairDirectly();
        using var pc = new ClipboardSharing(_pc, _a); using var laptop = new ClipboardSharing(_laptop, _b);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        _b.Copy(Make("từ laptop.txt", "một")); await Until(() => _a.Offers == 1);
        Assert.Equal("từ laptop.txt=một", await Paste(_a));
        _a.Copy(Make("từ PC.txt", "hai")); await Until(() => _b.Offers == 1);
        Assert.Equal("từ PC.txt=hai", await Paste(_b));
        Assert.Equal("từ PC.txt=hai", await Paste(_b)); // as often as one likes
        await Task.Delay(200, Ct);
        Assert.Equal((1, 1), (_a.Offers, _b.Offers)); // nothing came back as an echo
    }

    [Fact]
    public async Task Text_copied_later_takes_the_place_of_files()
    {
        PairDirectly();
        using var pc = new ClipboardSharing(_pc, _a); using var laptop = new ClipboardSharing(_laptop, _b);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        _b.Copy(Make("x", "một")); await Until(() => _a.Offers == 1);
        var old = _a.Offered!;
        _b.CopyText("chữ"); await Until(() => _a.Text == "chữ");
        await Assert.ThrowsAsync<IOException>(() => Task.Run(() => old(), Ct));
        _b.Copy(Make("y", "hai")); await Until(() => _a.Offers == 2);
        Assert.Equal("y=hai", await Paste(_a));
        await Assert.ThrowsAsync<IOException>(() => Task.Run(() => old(), Ct));
    }

    [Fact]
    public async Task Files_copied_while_a_picture_is_on_its_way_win()
    {
        PairDirectly();
        using var pc = new ClipboardSharing(_pc, _a); using var laptop = new ClipboardSharing(_laptop, _b);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        var rng = new Random(1);
        _b.Copy(new ClipboardContent(ClipboardKind.Image, ClipboardPackingTests.Dib(2500, 2500, _ => (byte)rng.Next(256))));
        _b.Copy(Make("x", "một")); await Until(() => _a.Offers == 1);
        await Task.Delay(1000, Ct);
        Assert.NotNull(_a.Offered);
    }

    [Fact]
    public async Task A_paste_goes_on_after_something_else_is_copied()
    {
        PairDirectly();
        using var pc = new ClipboardSharing(_pc, _a); using var laptop = new ClipboardSharing(_laptop, _b);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        _b.Copy(Make("x", new('a', 700_000))); await Until(() => _a.Offers == 1);
        using var f = await Task.Run(() => _a.Offered!(), Ct); using var s = f.Open(0);
        s.ReadExactly(new byte[10]);
        _b.CopyText("chữ"); await Until(() => _a.Text == "chữ");
        await Task.Run(() => s.ReadExactly(new byte[699_990]), Ct);
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Turning_it_off_on_one_machine_stops_both_ways(bool onPc)
    {
        PairDirectly();
        using var pc = new ClipboardSharing(_pc, _a); using var laptop = new ClipboardSharing(_laptop, _b);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        _a.Copy(Make("a", "một")); _b.Copy(Make("b", "hai")); await Until(() => _a.Offers == 1 && _b.Offers == 1);
        var reading = await Task.Run(() => _a.Offered!(), Ct);
        (onPc ? _pcSettings : _laptopSettings).Update(s => s with { ShareClipboard = false });
        await Assert.ThrowsAsync<IOException>(() => Paste(_a)); // what was offered before counts no more
        await Assert.ThrowsAsync<IOException>(() => Paste(_b));
        if (!onPc) Assert.Throws<IOException>(() => { using var s = reading.Open(0); s.ReadExactly(new byte[3]); });
        reading.Dispose();
        _a.Copy(Make("c", "ba")); _b.Copy(Make("d", "bốn")); await Task.Delay(400, Ct);
        Assert.Equal((1, 1), (_a.Offers, _b.Offers));
    }

    [Fact]
    public async Task The_third_machine_is_not_offered_what_it_could_not_get()
    {
        PairDirectly(); AddThird();
        using var pc = new ClipboardSharing(_pc, _a, _pc2); using var laptop = new ClipboardSharing(_laptop, _b); using var third = new ClipboardSharing(_third, _c);
        _laptop.Start(); _third.Start(); _pc.Start(); _pc2.Start(); await Until(() => AllConnected);
        _b.Copy(Make("x", "một")); await Until(() => _a.Offers == 1);
        await Task.Delay(300, Ct); Assert.Equal(0, _c.Offers);
        _a.Copy(Make("y", "hai")); await Until(() => _b.Offers == 1 && _c.Offers == 1); // the PC's own go to both
        Assert.Equal(("y=hai", "y=hai"), (await Paste(_b), await Paste(_c)));
    }

    [Fact]
    public async Task A_phone_is_not_offered_files()
    {
        PairDirectly(); _laptopDevices.Set(new([], [], ["Điện thoại"]));
        using var pc = new ClipboardSharing(_pc, _a); using var phone = new ClipboardSharing(_laptop, _b);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected && _pc.PeerDevices is not null);
        _a.Copy(Make("x", "một")); await Task.Delay(400, Ct);
        Assert.Equal(0, _b.Offers);
    }

    [Fact]
    public async Task After_the_connection_was_lost_and_is_back_they_can_still_be_pasted()
    {
        PairDirectly();
        using var pc = new ClipboardSharing(_pc, _a); using var laptop = new ClipboardSharing(_laptop, _b);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        _b.Copy(Make("x", "một")); await Until(() => _a.Offers == 1);
        _pc.Pause(); await Until(() => _laptop.State != LinkState.Connected);
        await Assert.ThrowsAsync<IOException>(() => Paste(_a));
        _pc.Start(); await Until(() => BothConnected);
        Assert.Equal("x=một", await Paste(_a));
    }

    [Fact]
    public async Task Copying_the_same_files_several_times_in_a_row_is_one_offer()
    {
        PairDirectly();
        using var pc = new ClipboardSharing(_pc, _a); using var laptop = new ClipboardSharing(_laptop, _b);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        var x = Make("x", "một"); _b.Copy(x); _b.Copy(x); await Task.Delay(400, Ct);
        Assert.Equal(1, _a.Offers);
        await Task.Delay(1000, Ct); _b.Copy(x); await Until(() => _a.Offers == 2);
        Assert.Equal("x=một", await Paste(_a));
    }

    [Fact]
    public async Task The_user_is_told_why_nothing_was_pasted()
    {
        PairDirectly();
        using var pc = new ClipboardSharing(_pc, _a); using var laptop = new ClipboardSharing(_laptop, _b);
        string? told = null; pc.FilesFailed += t => told = t;
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        _b.Copy(Make("x", "một")); await Until(() => _a.Offers == 1);
        _a.Failed!(new IOException());
        Assert.Equal("Không dán được file từ Laptop. Hãy kiểm tra hai máy còn kết nối và file còn ở đó, rồi sao chép lại.", told);
        _a.Failed!(new InvalidDataException());
        Assert.Equal("Không dán được file từ Laptop: có quá nhiều file, hoặc có tên hay đường dẫn mà Windows không nhận. Hãy nén chúng thành một file rồi sao chép file đó.", told);
    }
}

/// <summary>Replaces what is on this machine's clipboard: Connector.Tests.exe -explicit only</summary>
[Collection("The one clipboard")]
public class RealClipboardTests
{
    [Fact(Explicit = true)]
    public void Copies_pass_between_programs()
    {
        using var a = new WindowsClipboard(); // stands for Deskmate; b for another program
        var seen = new System.Collections.Concurrent.BlockingCollection<ClipboardContent?>();
        bool Take(out ClipboardContent? content, int ms) => seen.TryTake(out content, ms, TestContext.Current.CancellationToken);
        a.Changed += () => seen.Add(a.Read());
        PowerShell("Set-Clipboard -Value 'Xin chao 123'");
        Assert.True(Take(out var c, 10000));
        Assert.Equal("Xin chao 123", c?.Text);
        while (Take(out _, 500)) { }

        a.Write(ClipboardContent.OfText("Tiếng Việt"));
        Assert.True(Take(out c, 5000)); Assert.Null(c); // our own
        Assert.Equal("Ti\u1EBFng Vi\u1EC7t".Length + ":7871", PowerShell("$t = Get-Clipboard -Raw; \"$($t.Length):$([int]$t[2])\""));

        a.Write(new(ClipboardKind.Image, ClipboardPackingTests.Dib(64, 32, i => (byte)i)));
        Assert.Equal("64x32", PowerShell("Add-Type -AssemblyName System.Windows.Forms; $i = [Windows.Forms.Clipboard]::GetImage(); \"$($i.Width)x$($i.Height)\""));
        while (Take(out _, 500)) { }
        PowerShell("Add-Type -AssemblyName System.Windows.Forms, System.Drawing; [Windows.Forms.Clipboard]::SetImage((New-Object Drawing.Bitmap 50, 40))");
        Assert.True(Take(out c, 10000)); Assert.Equal(ClipboardKind.Image, c?.Kind);
        Assert.Equal((50, 40), (BitConverter.ToInt32(c!.Data, 4), BitConverter.ToInt32(c.Data, 8)));
        while (Take(out _, 500)) { }
        PowerShell("Add-Type -AssemblyName System.Windows.Forms; $d = New-Object Windows.Forms.DataObject; $d.SetText('secret'); $d.SetData('ExcludeClipboardContentFromMonitorProcessing', $true); [Windows.Forms.Clipboard]::SetDataObject($d, $true)");
        Assert.True(Take(out c, 10000)); Assert.Null(c);
    }

    static string PowerShell(string script)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-STA", "-Command", script }, RedirectStandardOutput = true, UseShellExecute = false })!;
        var o = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit();
        return o;
    }
}

/// <summary>Files from another machine, pasted by the Windows shell. Replaces what is on this machine's clipboard, like <see cref="RealClipboardTests"/>.</summary>
[Collection("The one clipboard")]
public sealed class RealFileClipboardTests : SessionTestBase, IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("deskmate-paste-").FullName;
    void IDisposable.Dispose() => Directory.Delete(_dir, true);

    /// <summary>Has the Explorer that runs on this machine paste into a folder, in a window that is closed again. Pasting in a program of our own would not do:
    /// the shell gives up there after the list, whoever offers the files.</summary>
    static async Task Paste(string into, Func<bool> done)
    {
        Directory.CreateDirectory(into);
        var script = $$"""
            $s = New-Object -ComObject Shell.Application; $s.Open('{{into}}'); $w = $null; $end = (Get-Date).AddSeconds(20)
            while (-not $w -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 200; $w = $s.Windows() | ? { try { $_.Document.Folder.Self.Path -eq '{{into}}' } catch { $false } } | select -First 1 }
            if (-not $w) { exit 1 }
            $w.Document.Folder.Self.InvokeVerb('paste'); 'pasting'; [Console]::In.ReadLine() | Out-Null; $w.Quit()
            """;
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-STA", "-Command", script }, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true })!;
        try
        {
            Assert.Equal("pasting", await p.StandardOutput.ReadLineAsync(Ct));
            await Until(done, TimeSpan.FromSeconds(30));
        }
        finally { p.StandardInput.WriteLine(); if (!p.WaitForExit(10000)) p.Kill(); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern nint FindWindowEx(nint parent, nint after, string? className, string? name);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern bool PostMessage(nint window, uint message, nint w, nint l);
    /// <summary>Explorer's windows about copying, one of which will ask what to do about an error.</summary>
    static HashSet<nint> Dialogs()
    {
        var all = new HashSet<nint>();
        foreach (var c in new[] { "OperationStatusWindow", "#32770" }) for (nint w = 0; (w = FindWindowEx(0, w, c, null)) != 0;)
        {
            _ = Connector.Platform.Native.GetWindowThreadProcessId(w, out uint pid);
            try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); if (p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase) && Connector.Platform.Native.IsWindowVisible(w)) all.Add(w); }
            catch (ArgumentException) { }
        }
        return all;
    }
    static string Hash(string file)
    {
        try { return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file))); }
        catch (IOException) { return "busy"; }
    }
    async Task Connect() { PairDirectly(); _laptop.Start(); _pc.Start(); await Until(() => BothConnected); }

    [Fact(Explicit = true)]
    public async Task Files_are_pasted_by_the_shell()
    {
        var from = Path.Combine(_dir, "laptop", "Ảnh cưới"); Directory.CreateDirectory(Path.Combine(from, "sâu", "hơn")); Directory.CreateDirectory(Path.Combine(from, "rỗng"));
        var big = new byte[20 << 20]; new Random(1).NextBytes(big);
        File.WriteAllBytes(Path.Combine(from, "sâu", "hơn", "to.bin"), big); File.WriteAllText(Path.Combine(from, "nhỏ.txt"), "xin chào"); File.WriteAllText(Path.Combine(from, "trống.txt"), "");
        File.SetLastWriteTimeUtc(Path.Combine(from, "nhỏ.txt"), new(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc));
        await Connect();
        _laptop.FilesRequested += (id, link) => Task.Factory.StartNew(() => { using var f = new SharedFiles([from]); link.Serve(() => FileList.Pack(f.List()), f.Read); }, TaskCreationOptions.LongRunning);
        using var clipboard = new WindowsClipboard();
        Exception? failed = null; int seen = 0; bool foreign = false;
        clipboard.Changed += () => { foreign |= clipboard.Read() is not null || clipboard.ReadFiles() is not null; seen++; };
        clipboard.WriteFiles(() => new RemoteFiles(_pc.OpenFilesAsync(1, Ct).Result), e => failed = e);
        await Until(() => seen > 0); Assert.False(foreign); // our own is not sent back

        var into = Path.Combine(_dir, "pc"); var there = Path.Combine(into, "Ảnh cưới");
        string[] Tree(string d) => Directory.Exists(d) ? [.. Directory.EnumerateFileSystemEntries(d, "*", SearchOption.AllDirectories).Select(x => Path.GetRelativePath(d, x) + (File.Exists(x) ? " " + Hash(x) : "")).Order(StringComparer.Ordinal)] : [];
        var expected = Tree(from);
        await Paste(into, () => Tree(there).SequenceEqual(expected));
        Assert.Null(failed);
        Assert.Equal(new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc), File.GetLastWriteTimeUtc(Path.Combine(there, "nhỏ.txt")));
        Assert.Equal(expected, Tree(from)); // a copy, not a move

        clipboard.Write(ClipboardContent.OfText("sau đó")); // other content still works afterwards
        await Until(() => clipboard.ReadFiles() is null);
    }

    [Fact(Explicit = true)]
    public async Task A_lost_connection_leaves_no_file_that_looks_finished()
    {
        await Connect();
        FileLink? theirs = null; using var half = new ManualResetEventSlim();
        _laptop.FilesRequested += (id, link) =>
        {
            theirs = link;
            Task.Factory.StartNew(() => link.Serve(() => FileList.Pack([new("to.bin", 20 << 20, DateTime.UtcNow, false)]),
                (_, at, n) => { if (at >= 10 << 20) { half.Set(); link.Dispose(); } return new byte[n]; }), TaskCreationOptions.LongRunning);
        };
        using var clipboard = new WindowsClipboard();
        int seen = 0; clipboard.Changed += () => seen++;
        clipboard.WriteFiles(() => new RemoteFiles(_pc.OpenFilesAsync(1, Ct).Result), _ => { });
        await Until(() => seen > 0);
        var into = Path.Combine(_dir, "pc"); var before = Dialogs();
        await Paste(into, () => half.IsSet && Dialogs().Except(before).Any());
        await Task.Delay(2000, Ct); // its window for progress comes first, then the question
        foreach (var w in Dialogs().Except(before)) PostMessage(w, 0x10, 0, 0); // close, which cancels
        await Until(() => !Dialogs().Except(before).Any());
        Assert.Empty(Directory.GetFiles(into));
    }

    [Fact(Explicit = true)]
    public async Task Copied_files_are_seen()
    {
        string a = Path.Combine(_dir, "ảnh 1.jpg"), b = Path.Combine(_dir, "thư mục"); File.WriteAllText(a, "x"); Directory.CreateDirectory(b);
        using var clipboard = new WindowsClipboard();
        string[]? got = null; bool other = false;
        clipboard.Changed += () => { other |= clipboard.Read() is not null; got = clipboard.ReadFiles() ?? got; };
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-Command", $"Set-Clipboard -LiteralPath '{a}', '{b}'" }, UseShellExecute = false, CreateNoWindow = true })!;
        await Until(() => got is not null, TimeSpan.FromSeconds(20));
        Assert.Equal([a, b], got!); Assert.False(other);
    }
}
