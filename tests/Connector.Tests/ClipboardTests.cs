using Connector.Core;
using Connector.Platform.Clipboard;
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

public sealed class ClipboardSharingTests : SessionTestBase
{
    sealed class FakeClipboard : IClipboard
    {
        public volatile ClipboardContent? Content;
        public int Writes;
        public event Action? Changed;
        public void Copy(ClipboardContent c) { Content = c; Changed?.Invoke(); }
        public void Copy(string s) => Copy(ClipboardContent.OfText(s));
        public ClipboardContent? Read() => Content;
        public void Write(ClipboardContent c) { Content = c; Interlocked.Increment(ref Writes); }
        public string? Text => Content is { Kind: ClipboardKind.Text } c ? c.Text : null;
        public void Dispose() { }
    }
    readonly FakeClipboard _a = new(), _b = new(), _c = new();

    [Fact]
    public async Task Copying_on_either_machine_reaches_the_other()
    {
        PairDirectly();
        using var pc = new ClipboardSharing(_pc, _a); using var laptop = new ClipboardSharing(_laptop, _b);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        _a.Copy("từ PC"); await Until(() => _b.Text == "từ PC");
        _b.Copy("từ laptop"); await Until(() => _a.Text == "từ laptop");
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
        _a.Copy("x"); await Until(() => _b.Text == "x");
        _b.Content = null; // a file, which is not shared
        await Task.Delay(1200, Ct);
        _a.Copy("x"); await Until(() => _b.Text == "x");
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Turning_it_off_on_one_machine_stops_both_ways(bool onPc)
    {
        PairDirectly();
        (onPc ? _pcSettings : _laptopSettings).Update(s => s with { ShareClipboard = false });
        using var pc = new ClipboardSharing(_pc, _a); using var laptop = new ClipboardSharing(_laptop, _b);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        _a.Copy("a"); _b.Copy("b"); await Task.Delay(400, Ct);
        Assert.Equal(("a", "b"), (_a.Text, _b.Text));
    }

    [Fact]
    public async Task The_pc_passes_it_on_to_the_third_machine()
    {
        PairDirectly(); AddThird();
        using var pc = new ClipboardSharing(_pc, _a, _pc2); using var laptop = new ClipboardSharing(_laptop, _b); using var third = new ClipboardSharing(_third, _c);
        _laptop.Start(); _third.Start(); _pc.Start(); _pc2.Start(); await Until(() => AllConnected);
        _b.Copy("x"); await Until(() => _a.Text == "x" && _c.Text == "x");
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

/// <summary>Replaces what is on this machine's clipboard: Connector.Tests.exe -explicit only</summary>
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
