using Connector.Platform.Os;
namespace Connector.Tests;

public class AutoStartTests
{
    sealed class FakeEntry : IStartupEntry
    {
        public string? Exe = "old";
        public bool Works = true;
        public bool Set(string exe) { if (Works) Exe = exe; return Works; }
        public void Remove() => Exe = null;
    }
    const string Installed = @"C:\Program Files\Deskmate\Deskmate.exe", Loose = @"D:\Tools\Deskmate.exe";
    readonly FakeEntry _run = new(), _task = new();

    [Theory]
    [InlineData(false, false, Installed, null, null)]
    [InlineData(false, true, Installed, null, null)]
    [InlineData(true, false, Installed, Installed, null)]
    [InlineData(true, true, Installed, null, Installed)]
    [InlineData(true, true, Loose, Loose, null)]
    [InlineData(true, true, @"C:\Program Files Fake\Deskmate.exe", @"C:\Program Files Fake\Deskmate.exe", null)]
    public void Leaves_exactly_one_right_entry(bool enabled, bool elevated, string exe, string? run, string? task)
    {
        new AutoStart(_run, _task, exe, @"C:\Program Files").Apply(enabled, elevated);
        Assert.Equal(run, _run.Exe);
        Assert.Equal(task, _task.Exe);
    }

    [Fact]
    public void A_task_only_an_admin_may_change_stays_the_only_entry()
    {
        new AutoStart(_run, _task, Installed, @"C:\Program Files").Apply(enabled: true, elevated: false, taskOutOfReach: true);
        Assert.Null(_run.Exe);
        Assert.Equal("old", _task.Exe);
    }

    [Fact]
    public void Without_a_task_the_registry_is_used()
    {
        _task.Exe = null; _task.Works = false;
        new AutoStart(_run, _task, Installed, @"C:\Program Files").Apply(enabled: true, elevated: true);
        Assert.Equal(Installed, _run.Exe);
    }

    [Fact]
    public void Task_xml_runs_on_battery_without_a_time_limit()
    {
        var xml = LogonTask.Xml(@"C:\Program Files\A&B\Deskmate.exe", "S-1-5-21-1");
        Assert.Contains("<DisallowStartIfOnBatteries>false<", xml);
        Assert.Contains("<ExecutionTimeLimit>PT0S<", xml);
        Assert.Contains("<RunLevel>HighestAvailable<", xml);
        Assert.Contains(@"C:\Program Files\A&amp;B\Deskmate.exe", xml);
    }
}
