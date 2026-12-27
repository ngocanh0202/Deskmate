using System.Buffers.Binary;
using Connector.Core;
namespace Connector.Tests;

public class FileListTests
{
    static readonly DateTime Then = new(2026, 12, 27, 8, 30, 15, DateTimeKind.Utc);
    static readonly FileEntry[] Some =
    [
        new("Ảnh cưới", 0, Then, true), new(@"Ảnh cưới\Đám cưới.mp4", 5_000_000_000, Then.AddTicks(7), false), new("trống.txt", 0, Then, false),
    ];

    [Fact] public void A_list_survives() => Assert.Equal(Some, FileList.Unpack(FileList.Pack(Some)));

    [Theory]
    [InlineData(""), InlineData("."), InlineData(@"..\x"), InlineData(@"a\..\b"), InlineData(@"\a"), InlineData(@"C:\a"), InlineData("a:b"), InlineData("a/b")]
    [InlineData(@"a\\b"), InlineData(@"a\"), InlineData("a\0b"), InlineData("a\nb"), InlineData("a*"), InlineData("a. "), InlineData("a."), InlineData("CON"), InlineData(@"a\nul.txt"), InlineData("com1"), InlineData("LPT¹.x")]
    public void Paths_that_could_lead_elsewhere_are_refused(string path)
    {
        Assert.False(FileList.IsSafe(path));
        Assert.Throws<InvalidDataException>(() => FileList.Pack([new(path, 0, Then, false)]));
    }
    [Theory, InlineData("a"), InlineData(@"a\b.txt"), InlineData(".gitignore"), InlineData("console.txt"), InlineData("a..b"), InlineData("Đề cương (bản 2).docx")]
    public void Ordinary_paths_are_fine(string path) => Assert.True(FileList.IsSafe(path));
    [Fact] public void A_path_has_a_longest_length() => Assert.Equal((true, false), (FileList.IsSafe(new('a', 259)), FileList.IsSafe(new('a', 260))));

    [Fact]
    public void What_the_other_machine_sends_is_checked()
    {
        var good = FileList.Pack([new("abcd", 5, Then, false)]);
        Assert.Single(FileList.Unpack(good));
        Assert.Throws<InvalidDataException>(() => FileList.Unpack(good.AsSpan(0, good.Length - 1)));
        Assert.Throws<InvalidDataException>(() => FileList.Unpack([.. good, 0]));
        Assert.Throws<InvalidDataException>(() => FileList.Unpack([]));

        byte[] Changed(Action<byte[]> change) { var b = good.ToArray(); change(b); return b; }
        int name = good.AsSpan().IndexOf("abcd"u8);
        Assert.Throws<InvalidDataException>(() => FileList.Unpack(Changed(b => @"..\x"u8.CopyTo(b.AsSpan(name)))));
        Assert.Throws<InvalidDataException>(() => FileList.Unpack(Changed(b => b[name] = 0xFF)));
        Assert.Throws<InvalidDataException>(() => FileList.Unpack(Changed(b => BinaryPrimitives.WriteInt32LittleEndian(b, int.MaxValue))));
        Assert.Throws<InvalidDataException>(() => FileList.Unpack(Changed(b => BinaryPrimitives.WriteInt32LittleEndian(b, -1))));
        int length = good.AsSpan().IndexOf((ReadOnlySpan<byte>)[5, 0, 0, 0, 0, 0, 0, 0]);
        Assert.Throws<InvalidDataException>(() => FileList.Unpack(Changed(b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(length), -1))));
        int time = good.AsSpan().IndexOf(BitConverter.GetBytes(Then.Ticks));
        Assert.Throws<InvalidDataException>(() => FileList.Unpack(Changed(b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(time), long.MaxValue))));
    }

    [Fact]
    public void Two_items_cannot_have_one_path() => Assert.Throws<InvalidDataException>(() => FileList.Pack([new("a.txt", 1, Then, false), new("A.TXT", 2, Then, false)]));

    [Fact]
    public void There_is_a_most()
    {
        FileEntry[] Many(int n) => [.. Enumerable.Range(0, n).Select(i => new FileEntry(i.ToString(), 1, Then, false))];
        Assert.Equal(FileList.MaxEntries, FileList.Unpack(FileList.Pack(Many(FileList.MaxEntries))).Length);
        Assert.Throws<InvalidDataException>(() => FileList.Pack(Many(FileList.MaxEntries + 1)));
    }
}
