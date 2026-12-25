using Connector.Core;
namespace Connector.Tests;

public sealed class SettingsTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "connector-tests", Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
    SettingsStore Store => new(_dir);

    [Fact]
    public void Missing_file_gives_the_defaults()
    {
        var s = Store.Load();
        Assert.Equal(Role.Unset, s.Role);
        Assert.Equal(Side.Left, s.LaptopSide);
        Assert.Equal(AudioTarget.Pc, s.AudioTarget);
        Assert.Equal(100, s.LaptopVolume);
        Assert.True(s.InputEnabled && s.AllowControl && s.AskElevation);
        Assert.False(s.StartWithWindows || s.RunElevated);
        Assert.Null(s.Peer);
    }

    [Fact]
    public void Saved_settings_come_back_and_no_temp_file_is_left()
    {
        var s = new AppSettings { Role = Role.Laptop, LaptopSide = Side.Right, Peer = new("Máy Ánh", "AB12", "192.168.1.5"), PendingMuteRestore = new("dev", true) };
        Store.Save(new AppSettings());
        Store.Save(s);
        Assert.Equal(s, Store.Load());
        Assert.Equal(["settings.json"], Directory.GetFiles(_dir).Select(Path.GetFileName));
    }

    [Theory, InlineData("{\"Role\":"), InlineData(""), InlineData("null"), InlineData("{\"Role\":\"Nope\"}"), InlineData("[1]")]
    public void Broken_file_gives_defaults_and_is_kept_aside(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Store.FilePath, content);
        Assert.Equal(new AppSettings(), Store.Load());
        Assert.Equal(content, File.ReadAllText(Store.FilePath + ".bad"));
        Assert.False(File.Exists(Store.FilePath));
    }

    [Fact]
    public void Volume_out_of_range_is_clamped()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Store.FilePath, "{\"LaptopVolume\": 900}");
        Assert.Equal(100, Store.Load().LaptopVolume);
    }
}

public class LivenessTimerTests
{
    sealed class FakeTime : TimeProvider
    {
        public long Ms;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Ms;
    }

    [Fact]
    public void Dead_only_after_two_silent_seconds()
    {
        var time = new FakeTime();
        var t = new LivenessTimer(time);
        time.Ms = 1900; Assert.False(t.IsDead);
        time.Ms = 2100; Assert.True(t.IsDead);
        t.Seen(); Assert.False(t.IsDead);
        time.Ms = 4000; Assert.False(t.IsDead);
        time.Ms = 4200; Assert.True(t.IsDead);
    }
}
