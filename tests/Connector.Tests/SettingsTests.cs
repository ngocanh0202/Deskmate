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
        Assert.Equal(SoundTarget.Here, s.SoundTarget);
        Assert.Equal(AppTheme.Windows, s.Theme);
        Assert.Equal(100, s.OtherVolume);
        Assert.True(s.InputEnabled && s.AllowControl && s.AskElevation);
        Assert.False(s.StartWithWindows || s.RunElevated);
        Assert.Null(s.Peer);
    }

    [Fact]
    public void Saved_settings_come_back_and_no_temp_file_is_left()
    {
        var s = new AppSettings { Role = Role.Laptop, LaptopSide = Side.Right, Theme = AppTheme.Dark, Peer = new("Máy Ánh", "AB12", "192.168.1.5"), Peer2 = new("Máy ba", "CD34", null), SoundToSecond = true, PendingMutes = [new("dev", true)] };
        Store.Save(new AppSettings());
        Store.Save(s);
        var back = Store.Load();
        Assert.Equal(s.PendingMutes, back.PendingMutes);
        Assert.Equal(s, back with { PendingMutes = s.PendingMutes, PendingMicrophones = s.PendingMicrophones });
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
    public void A_file_that_is_busy_for_a_moment_is_waited_for()
    {
        Store.Save(new AppSettings { OtherVolume = 10 });
        void Busy(Action a)
        {
            var hold = new FileStream(Store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var free = new Thread(() => { Thread.Sleep(60); hold.Dispose(); }); // a pool thread can start late on a busy machine
            free.Start();
            a();
            free.Join();
        }
        Busy(() => Assert.Equal(10, Store.Load().OtherVolume));
        Busy(() => Store.Save(new AppSettings { OtherVolume = 20 }));
        Assert.Equal(20, Store.Load().OtherVolume);
    }

    [Theory, InlineData("Pc", SoundTarget.Here), InlineData("Laptop", SoundTarget.Other), InlineData("Both", SoundTarget.Both)]
    public void Sound_settings_from_older_versions_are_kept(string saved, SoundTarget target)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Store.FilePath, $$"""{"AudioTarget": "{{saved}}", "LaptopVolume": 40}""");
        Assert.Equal((target, 40), (Store.Load().SoundTarget, Store.Load().OtherVolume));
    }

    [Fact]
    public void Volume_out_of_range_is_clamped()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Store.FilePath, "{\"LaptopVolume\": 900}");
        Assert.Equal(100, Store.Load().OtherVolume);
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

public class PlaceTests
{
    static readonly PairedMachine A = new("A", "AA", null), B = new("B", "BB", null);
    static readonly AppSettings Both = new() { Peer = A, Peer2 = B, LaptopSide = Side.Left };

    [Fact] public void Settings_from_before_there_was_a_choice_keep_the_second_machine_opposite() => Assert.Equal(Side.Right, Both.SecondSide);
    [Fact] public void Two_machines_are_never_on_one_side() => Assert.Equal(Side.Bottom, (Both with { LaptopSide = Side.Top, SecondPlace = Side.Top }).SecondSide);

    [Fact]
    public void Moving_one_machine_leaves_the_other_where_it_is()
    {
        var s = Both.Placed(second: false, Side.Top);
        Assert.Equal((Side.Top, Side.Right), (s.LaptopSide, s.SecondSide));
        s = s.Placed(second: true, Side.Bottom);
        Assert.Equal((Side.Top, Side.Bottom), (s.LaptopSide, s.SecondSide));
    }

    [Theory, InlineData(false, Side.Right), InlineData(true, Side.Left)]
    public void Moving_onto_the_other_machine_swaps_them(bool second, Side to)
    {
        var s = Both.Placed(second, to);
        Assert.Equal((Side.Right, Side.Left), (s.LaptopSide, s.SecondSide));
    }

    [Fact]
    public void Each_machine_keeps_its_place_when_one_is_forgotten_or_they_change_roles()
    {
        var s = Both.Placed(false, Side.Top).Placed(true, Side.Left);
        Assert.Equal((Side.Left, Side.Top), (s.Swapped().LaptopSide, s.Swapped().SecondSide));
        Assert.Equal(Side.Left, s.Without(second: false).LaptopSide);
        Assert.Equal(Side.Top, s.Without(second: true).LaptopSide);
    }

    [Fact]
    public void A_place_is_kept_in_the_file()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            new SettingsStore(dir).Save(Both.Placed(false, Side.Top).Placed(true, Side.Left));
            var s = new SettingsStore(dir).Load();
            Assert.Equal((Side.Top, Side.Left), (s.LaptopSide, s.SecondSide));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class ForgettingTests
{
    static readonly PairedMachine A = new("A", "AA", null), B = new("B", "BB", null);

    [Theory, InlineData(false, SoundTarget.Here), InlineData(true, SoundTarget.Other)]
    public void Forgetting_the_first_machine_moves_the_second_into_its_place(bool soundToSecond, SoundTarget expected)
    {
        var s = new AppSettings { Peer = A, Peer2 = B, LaptopSide = Side.Left, SoundTarget = SoundTarget.Other, SoundToSecond = soundToSecond }.Without(second: false);
        Assert.Equal(B, s.Peer); Assert.Null(s.Peer2);
        Assert.Equal(Side.Right, s.LaptopSide); // it stays where it stands on the desk
        Assert.Equal(expected, s.SoundTarget); Assert.False(s.SoundToSecond);
    }

    [Theory, InlineData(false, SoundTarget.Other), InlineData(true, SoundTarget.Here)]
    public void Forgetting_the_second_machine_changes_nothing_for_the_first(bool soundToSecond, SoundTarget expected)
    {
        var s = new AppSettings { Peer = A, Peer2 = B, SoundTarget = SoundTarget.Other, SoundToSecond = soundToSecond }.Without(second: true);
        Assert.Equal(A, s.Peer); Assert.Null(s.Peer2); Assert.Equal(Side.Left, s.LaptopSide);
        Assert.Equal(expected, s.SoundTarget); Assert.False(s.SoundToSecond);
    }

    [Fact]
    public void Forgetting_the_only_machine_leaves_none() => Assert.Null(new AppSettings { Peer = A }.Without(second: false).Peer);
}
