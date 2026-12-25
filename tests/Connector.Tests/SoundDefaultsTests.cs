using Connector.Core;
using Connector.Core.Audio;
using Connector.Platform.Audio;
using Connector.Platform.Sessions;
using NAudio.CoreAudioApi;
using Use = NAudio.CoreAudioApi.Role;
namespace Connector.Tests;

/// <summary>Windows' default devices, without Windows.</summary>
sealed class FakeDefaults : IDefaultDevices
{
    readonly Lock _gate = new();
    readonly Dictionary<(DataFlow, Use), string?> _now = [];
    public readonly HashSet<string> Gone = [];
    public bool Refuses;
    public Func<bool>? BeforeSet;
    public static readonly Use[] Uses = [Use.Console, Use.Multimedia, Use.Communications];

    public FakeDefaults(string? speaker, string? microphone) { foreach (var u in Uses) { _now[(DataFlow.Render, u)] = speaker; _now[(DataFlow.Capture, u)] = microphone; } }
    public string? Get(DataFlow flow, Use use) { lock (_gate) return _now[(flow, use)]; }
    public bool Set(string id, Use use)
    {
        if (Refuses || Gone.Contains(id) || BeforeSet?.Invoke() == false) return false;
        Choose(id, use);
        return true;
    }
    public bool IsVirtual(string id) => id.StartsWith("cable");
    /// <summary>What a user, a setup or Windows does.</summary>
    public void Choose(string id, params Use[] uses) { lock (_gate) foreach (var u in uses.Length == 0 ? Uses : uses) _now[(id.Contains("mic") ? DataFlow.Capture : DataFlow.Render, u)] = id; }
    public string?[] Microphones => [.. Uses.Select(u => Get(DataFlow.Capture, u))];
    public string?[] Speakers => [.. Uses.Select(u => Get(DataFlow.Render, u))];
}

public sealed class SoundDefaultsTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "connector-tests", Guid.NewGuid().ToString("N"));
    readonly SettingsService _settings;
    public SoundDefaultsTests() => _settings = new(new SettingsStore(_dir));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
    static string?[] All(string? id) => [id, id, id];

    [Fact]
    public void The_cable_is_the_default_microphone_only_while_it_is_needed()
    {
        var d = new FakeDefaults("speaker", "mic"); d.Choose("mic headset", Use.Communications);
        var guard = new MicrophoneDefaults(d, _settings);
        Assert.True(guard.Engage("cable mic"));
        Assert.Equal(All("cable mic"), d.Microphones);
        Assert.True(guard.Engage("cable mic"));
        guard.Release();
        Assert.Equal(["mic", "mic", "mic headset"], d.Microphones);
        Assert.Empty(_settings.Current.PendingMicrophones);
        Assert.Equal(All("speaker"), d.Speakers);
    }

    [Fact]
    public void Another_choice_made_meanwhile_is_the_users()
    {
        var d = new FakeDefaults("speaker", "mic");
        var guard = new MicrophoneDefaults(d, _settings);
        guard.Engage("cable mic");
        d.Choose("mic usb");
        Assert.False(guard.Engage("cable mic"));
        Assert.Equal(All("mic usb"), d.Microphones);
        guard.Release();
        Assert.Equal(All("mic usb"), d.Microphones);
    }

    [Fact]
    public void What_was_there_is_on_disk_first_so_a_new_start_can_put_it_back()
    {
        var d = new FakeDefaults("speaker", "mic");
        d.BeforeSet = () => { Assert.Equal(3, new SettingsStore(_dir).Load().PendingMicrophones.Count); return true; };
        new MicrophoneDefaults(d, _settings).Engage("cable mic");
        d.BeforeSet = null;
        new MicrophoneDefaults(d, new(new SettingsStore(_dir))).Release();
        Assert.Equal(All("mic"), d.Microphones);
        Assert.Empty(new SettingsStore(_dir).Load().PendingMicrophones);
    }

    [Fact]
    public void A_microphone_that_is_gone_and_a_windows_that_refuses_do_no_harm()
    {
        var d = new FakeDefaults("speaker", "mic");
        var guard = new MicrophoneDefaults(d, _settings);
        guard.Engage("cable mic"); d.Gone.Add("mic"); guard.Release();
        Assert.Empty(_settings.Current.PendingMicrophones);

        var no = new FakeDefaults("speaker", "mic") { Refuses = true };
        guard = new(no, _settings);
        Assert.False(guard.Engage("cable mic"));
        Assert.Empty(_settings.Current.PendingMicrophones);
        Assert.Equal(All("mic"), no.Microphones);
    }

    [Fact]
    public void A_machine_without_a_microphone_already_has_the_cable_as_its_default()
    {
        var d = new FakeDefaults("speaker", "cable mic");
        var guard = new MicrophoneDefaults(d, _settings);
        Assert.True(guard.Engage("cable mic"));
        Assert.Empty(_settings.Current.PendingMicrophones);
        guard.Release();
        Assert.Equal(All("cable mic"), d.Microphones);
    }

    [Fact]
    public void A_setup_that_takes_the_defaults_gives_them_back()
    {
        var d = new FakeDefaults("cable 1", null);
        var before = new DefaultsBefore(d);
        d.Choose("cable 2", Use.Console, Use.Multimedia); d.Choose("cable 2 mic");
        before.PutBack();
        Assert.Equal(All("cable 1"), d.Speakers);
        Assert.Equal(All("cable 2 mic"), d.Microphones); // there was none
        d.Choose("headphones");
        before.PutBack();
        Assert.Equal(All("headphones"), d.Speakers); // a real one was plugged in, not the setup's doing
    }

    [Fact]
    public void A_cable_that_is_only_used_for_calls_can_be_freed()
    {
        var d = new FakeDefaults("cable 2", null); d.Choose("cable 1", Use.Communications);
        Assert.True(DefaultsBefore.JoinSpeakers(d));
        Assert.Equal(All("cable 2"), d.Speakers);
        Assert.False(DefaultsBefore.JoinSpeakers(d)); // nothing left to do
        var real = new FakeDefaults("speaker", null); real.Choose("headset", Use.Communications);
        Assert.False(DefaultsBefore.JoinSpeakers(real)); // that is the user's own arrangement
    }

    [Fact]
    public void The_level_follows_the_loudest_sound_since_the_last_look()
    {
        var meter = new LevelMeter();
        Assert.Equal(0, meter.Take());
        meter.Feed([0, 0, 100, -32768, 5]);
        meter.Feed([1, 1]);
        Assert.Equal(100, meter.Take());
        Assert.Equal(0, meter.Take());
        meter.Feed([1036]); // -30 dB
        Assert.InRange(meter.Take(), 49, 51);
        meter.Feed([20]); // the hiss of a quiet room
        Assert.InRange(meter.Take(), 0, 1);
    }
}
