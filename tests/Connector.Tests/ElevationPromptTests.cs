using Connector.Core;
using Connector.Platform.Os;
using Connector.Platform.Sessions;
namespace Connector.Tests;

public sealed class ElevationPromptTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "connector-tests", Guid.NewGuid().ToString("N"));
    readonly SettingsService _settings;
    public ElevationPromptTests() => _settings = new(new(_dir));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(false, false, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, false)]
    public void Asks_only_when_it_would_help(bool admin, bool elevated, bool can, bool expected) =>
        Assert.Equal(expected, new ElevationPrompt(_settings).ShouldAsk(admin, elevated, can));

    [Fact]
    public void Later_is_quiet_until_the_next_start()
    {
        var p = new ElevationPrompt(_settings);
        p.Later();
        Assert.False(p.ShouldAsk(true, false, true));
        Assert.True(new ElevationPrompt(_settings).ShouldAsk(true, false, true));
    }

    [Fact]
    public void Never_is_remembered()
    {
        new ElevationPrompt(_settings).Never();
        Assert.False(_settings.Current.AskElevation);
        Assert.False(new ElevationPrompt(_settings).ShouldAsk(true, false, true));
    }

    [Fact]
    public void This_test_process_is_not_an_admin_window() => Assert.Equal(Environment.IsPrivilegedProcess, Elevation.IsAdminProcess((uint)Environment.ProcessId));

    [Fact]
    public void A_system_process_counts_as_admin()
    {
        using var p = System.Diagnostics.Process.GetProcessesByName("winlogon").First();
        Assert.True(Elevation.IsAdminProcess((uint)p.Id));
    }
}
