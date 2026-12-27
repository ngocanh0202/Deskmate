using Connector.Core;
using Connector.Platform.Audio;
using Connector.Platform.Sessions;
namespace Connector.Tests;

/// <summary>Microphones by id. One that is not there is unplugged.</summary>
sealed class FakeVolumes : System.Collections.Concurrent.ConcurrentDictionary<string, double>, IMicrophoneVolumes
{
    public bool Fixed;
    public Action? BeforeSet;
    public double? Get(string id) => TryGetValue(id, out var v) ? v : null;
    public void Set(string id, double volume) { BeforeSet?.Invoke(); if (!Fixed) this[id] = volume; }
}

public sealed class MicrophoneVolumeTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "connector-tests", Guid.NewGuid().ToString("N"));
    readonly SettingsService _settings;
    readonly FakeVolumes _mics = new() { ["mic"] = 0.28 };
    readonly MicrophoneVolume _volume;
    public MicrophoneVolumeTests() => _volume = new(_mics, _settings = new(new SettingsStore(_dir)));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public void A_low_one_is_raised_and_put_back()
    {
        _volume.Raise("mic"); Assert.Equal(0.8, _mics["mic"]);
        _volume.Raise("mic"); _volume.PutBack(); Assert.Equal(0.28, _mics["mic"]);
        _volume.Raise("mic"); Assert.Equal(0.8, _mics["mic"]); // and again the next time
    }

    [Fact]
    public void One_that_is_loud_enough_is_left_alone()
    {
        _mics["mic"] = 0.5; _volume.Raise("mic"); _volume.PutBack();
        Assert.Equal((0.5, null, null), (_mics["mic"], _settings.Current.PendingVolume, _settings.Current.OwnVolume));
    }

    [Fact]
    public void A_level_the_user_sets_meanwhile_stays_for_good()
    {
        _volume.Raise("mic"); _mics["mic"] = 0.3; _volume.PutBack();
        Assert.Equal(0.3, _mics["mic"]);
        _volume.Raise("mic"); Assert.Equal(0.3, _mics["mic"]);
    }

    [Fact]
    public void After_a_crash_the_next_start_puts_it_back()
    {
        _mics.BeforeSet = () => Assert.Equal(new("mic", 0.28, 0.8), new SettingsStore(_dir).Load().PendingVolume);
        _volume.Raise("mic");
        _mics.BeforeSet = null;
        new MicrophoneVolume(_mics, new(new SettingsStore(_dir))).PutBack();
        Assert.Equal((0.28, null), (_mics["mic"], new SettingsStore(_dir).Load().PendingVolume));
    }

    [Fact]
    public void Unplugged_and_plugged_in_again_it_gets_its_volume_back()
    {
        _volume.Raise("mic"); _mics.Clear(); _volume.PutBack();
        Assert.NotNull(_settings.Current.PendingVolume);
        _mics["mic"] = 0.8; _volume.PutBack();
        Assert.Equal((0.28, null), (_mics["mic"], _settings.Current.PendingVolume));
    }

    [Fact]
    public void One_that_cannot_be_changed_leaves_nothing_to_put_back()
    {
        _mics.Fixed = true; _volume.Raise("mic");
        Assert.Equal((0.28, null), (_mics["mic"], _settings.Current.PendingVolume));
    }

    [Fact]
    public void Another_one_takes_its_place()
    {
        _mics["mic usb"] = 0.1; _volume.Raise("mic"); _volume.Raise("mic usb");
        Assert.Equal((0.28, 0.8), (_mics["mic"], _mics["mic usb"]));
    }
}

public class MicrophoneTroubleTests
{
    static MicrophoneTrouble Find(MicrophoneState s, bool any = true, bool blocked = false, bool cable = false, bool here = false, bool there = false) => MicrophoneTroubles.Find(s, any, blocked, cable, here, there);

    [Fact] public void Nothing_wrong() => Assert.Equal([MicrophoneTrouble.None, MicrophoneTrouble.None, MicrophoneTrouble.None], [Find(MicrophoneState.On), Find(MicrophoneState.Off, any: false, blocked: true), Find(MicrophoneState.NotConnected)]);
    [Fact] public void Three_reasons_why_none_opens() => Assert.Equal([MicrophoneTrouble.NoMicrophone, MicrophoneTrouble.Blocked, MicrophoneTrouble.WontOpen], [Find(MicrophoneState.NoMicrophone, any: false, blocked: true), Find(MicrophoneState.NoMicrophone, blocked: true), Find(MicrophoneState.NoMicrophone)]);
    [Fact] public void Silence_can_be_windows_doing() => Assert.Equal([MicrophoneTrouble.Blocked, MicrophoneTrouble.SilentHere], [Find(MicrophoneState.On, blocked: true, here: true), Find(MicrophoneState.On, here: true, there: true)]);
    [Fact] public void The_other_machine() => Assert.Equal([MicrophoneTrouble.NeedsCable, MicrophoneTrouble.Refused, MicrophoneTrouble.SilentThere], [Find(MicrophoneState.Off, cable: true), Find(MicrophoneState.Refused), Find(MicrophoneState.Off, there: true)]);
}
