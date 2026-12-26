using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Connector.Core;
using Connector.Core.Audio;
using Connector.Platform.Audio;
using Connector.Platform.Sessions;
namespace Connector.Tests;

public sealed class PcMuteGuardTests : IDisposable
{
    sealed class FakeMute(Func<IReadOnlyList<MuteState>> pending) : IEndpointMute
    {
        public readonly Dictionary<string, bool> Muted = new() { ["a"] = false, ["b"] = false };
        public string? Default = "a";
        public bool SavedFirst = true;
        public bool IsVirtual(string id) => false;
        public string? DefaultDeviceId() => Default;
        public bool? GetMute(string id) => Muted.TryGetValue(id, out var m) ? m : null;
        public bool SetMute(string id, bool m)
        {
            if (m && pending().All(p => p.DeviceId != id)) SavedFirst = false;
            if (!Muted.ContainsKey(id)) return false;
            Muted[id] = m;
            return true;
        }
    }

    readonly string _dir = Path.Combine(Path.GetTempPath(), "connector-tests", Guid.NewGuid().ToString("N"));
    readonly SettingsService _settings;
    readonly FakeMute _mute;
    readonly PcMuteGuard _guard;
    public PcMuteGuardTests()
    {
        _settings = new(new(_dir));
        _mute = new(() => new SettingsStore(_dir).Load().PendingMutes); // what is really on disk
        _guard = new(_mute, _settings);
    }
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Theory, InlineData(false), InlineData(true)]
    public void Puts_the_original_state_back(bool original)
    {
        _mute.Muted["a"] = original;
        _guard.Engage();
        Assert.True(_mute.Muted["a"]);
        Assert.True(_mute.SavedFirst);
        _guard.Engage(); // again changes nothing
        _guard.Release();
        Assert.Equal(original, _mute.Muted["a"]);
        Assert.Empty(_settings.Current.PendingMutes);
    }

    [Fact]
    public void Mutes_again_when_something_else_unmutes()
    {
        _guard.Engage();
        _mute.Muted["a"] = false;
        _guard.Engage();
        Assert.True(_mute.Muted["a"]);
        _guard.Release();
        Assert.False(_mute.Muted["a"]);
    }

    [Fact]
    public void Follows_a_new_default_device()
    {
        _guard.Engage();
        _mute.Default = "b";
        _guard.Engage();
        Assert.False(_mute.Muted["a"]);
        Assert.True(_mute.Muted["b"]);
        _guard.Release();
        Assert.False(_mute.Muted["b"]);
    }

    [Fact]
    public void A_new_process_restores_what_a_crashed_one_left()
    {
        _guard.Engage();
        new PcMuteGuard(_mute, new SettingsService(new(_dir))).RestorePending();
        Assert.False(_mute.Muted["a"]);
        Assert.Empty(new SettingsStore(_dir).Load().PendingMutes);
    }

    [Fact]
    public void A_device_that_was_unplugged_gets_its_sound_back_when_it_returns()
    {
        _guard.Engage();
        _mute.Muted.Remove("a"); _mute.Default = "b";
        _guard.Engage();
        _guard.Release();
        Assert.False(_mute.Muted["b"]);
        _mute.Muted["a"] = true; // Windows remembered the mute
        _guard.Release();
        Assert.False(_mute.Muted["a"]);
    }

    [Fact]
    public void A_returning_device_does_not_pass_our_mute_off_as_the_users()
    {
        _guard.Engage();
        _mute.Muted.Remove("a"); _mute.Default = null;
        _guard.Engage();
        _mute.Muted["a"] = true; _mute.Default = "a";
        _guard.Engage();
        Assert.True(_mute.Muted["a"]);
        _guard.Release();
        Assert.False(_mute.Muted["a"]);
    }
}

public sealed class AudioPipelineTests
{
    static readonly byte[] Key = [.. Enumerable.Range(0, 32).Select(i => (byte)i)];
    static byte[] Sine(int ms, double amplitude)
    {
        var s = new short[48 * ms * 2];
        for (int i = 0; i < s.Length; i++) s[i] = (short)(amplitude * Math.Sin(2 * Math.PI * 440 * (i / 2) / 48000));
        return MemoryMarshal.AsBytes<short>(s).ToArray();
    }
    static int FreePort() { using var u = new UdpClient(0); return ((IPEndPoint)u.Client.LocalEndPoint!).Port; }

    static async Task<double> Rms(byte[] sendKey, IPAddress allowed, int volume = 100, bool muted = false)
    {
        var ct = TestContext.Current.CancellationToken;
        int port = FreePort();
        using var receiver = new AudioReceiver(port, Key, allowed, play: false);
        using var sender = new AudioFrameSender(new(IPAddress.Loopback, port), sendKey) { VolumePercent = volume, Muted = muted };
        var pcm = Sine(100, 10000);
        for (int i = 0; i < pcm.Length; i += 700) sender.Feed(pcm.AsSpan(i, Math.Min(700, pcm.Length - i))); // uneven pieces, like Windows delivers
        await Task.Delay(200, ct);
        var o = new short[48 * 2 * 40];
        receiver.Buffer.Read(o);
        return Math.Sqrt(o.Skip(480).Average(s => (double)s * s));
    }

    [Theory, InlineData(0, false, false), InlineData(8000, false, true), InlineData(8000, true, true)]
    public void Knows_whether_this_machine_is_playing_anything(double amplitude, bool muted, bool expected)
    {
        using var s = new AudioFrameSender(new(IPAddress.Loopback, FreePort()), Key) { Muted = muted };
        s.Feed(Sine(50, amplitude));
        Assert.Equal(expected, s.HearsSound);
    }

    [Fact] public async Task Sound_arrives_unchanged() => Assert.InRange(await Rms(Key, IPAddress.Loopback), 6900, 7250); // 10000 / sqrt 2
    [Fact] public async Task Half_volume_is_quieter() => Assert.InRange(await Rms(Key, IPAddress.Loopback, volume: 50), 1650, 1900);
    [Fact] public async Task Muted_is_silent() => Assert.Equal(0, await Rms(Key, IPAddress.Loopback, muted: true));
    [Fact] public async Task Wrong_key_is_ignored() => Assert.Equal(0, await Rms(new byte[32], IPAddress.Loopback));
    [Fact] public async Task Another_address_is_ignored() => Assert.Equal(0, await Rms(Key, IPAddress.Parse("192.0.2.1")));
}

public sealed class SharedAudioTests : SessionTestBase
{
    sealed class NoMute : IEndpointMute
    {
        public bool Muted, Virtual;
        public bool IsVirtual(string id) => Virtual;
        public string? DefaultDeviceId() => "pc";
        public bool? GetMute(string id) => Muted;
        public bool SetMute(string id, bool m) { Muted = m; return true; }
    }
    sealed class FakeCapture : ILoopbackCapture { public string? Device; public volatile bool Fail; public void Start(string device, AudioFrameSender to) { if (Fail) { Fail = false; throw new InvalidOperationException("test"); } Device = device; } public bool Running => Device is not null; public void Stop() => Device = null; }

    readonly NoMute _mute = new();
    readonly FakeCapture _capture = new();

    [Fact]
    public async Task Follows_the_setting_and_gives_sound_back_when_the_laptop_goes()
    {
        PairDirectly();
        using var laptop = new SoundPlayer(_laptop, (_, _) => true, (p, k, a) => new(p, k, a));
        using var pc = new SoundSender(_pc, _mute, _capture);
        _laptop.Start(); _pc.Start();
        await Until(() => BothConnected && _pc.PeerDevices is not null);
        Assert.False(_mute.Muted);

        _pcSettings.Update(s => s with { SoundTarget = SoundTarget.Other });
        await Until(() => _mute.Muted && _capture.Running && laptop.IsReceiving);
        Assert.True(pc.OnVolumeKey(0xAE));
        await Until(() => _pcSettings.Current.OtherVolume == 98);
        Assert.True(pc.OnVolumeKey(0xAD)); Assert.True(pc.Muted);

        _pcSettings.Update(s => s with { SoundTarget = SoundTarget.Both });
        await Until(() => !_mute.Muted);
        Assert.True(_capture.Running);
        Assert.False(pc.OnVolumeKey(0xAE)); // the PC speaker is audible, so the key is Windows' again

        _pcSettings.Update(s => s with { SoundTarget = SoundTarget.Other });
        await Until(() => _mute.Muted);
        await _laptop.DisposeAsync();
        await Until(() => !_mute.Muted && !_capture.Running, TimeSpan.FromSeconds(4));
        Assert.Equal(SoundTarget.Other, _pcSettings.Current.SoundTarget); // remembered for next time
    }

    [Fact]
    public async Task Sound_comes_back_when_a_shutdown_is_cancelled()
    {
        PairDirectly();
        _pcSettings.Update(s => s with { SoundTarget = SoundTarget.Other });
        using var pc = new SoundSender(_pc, _mute, _capture);
        _laptop.Start(); _pc.Start();
        await Until(() => _mute.Muted);
        pc.PauseFor(TimeSpan.FromSeconds(1));
        Assert.False(_mute.Muted); // before Windows can go on shutting down
        await Task.Delay(300, Ct);
        Assert.False(_mute.Muted);
        await Until(() => _mute.Muted && _capture.Running);
    }

    [Fact]
    public async Task A_virtual_speaker_is_sent_but_never_muted()
    {
        PairDirectly();
        _mute.Virtual = true;
        _pcSettings.Update(s => s with { SoundTarget = SoundTarget.Other });
        using var pc = new SoundSender(_pc, _mute, _capture);
        _laptop.Start(); _pc.Start();
        await Until(() => _capture.Running);
        await Until(() => pc.OnVolumeKey(0xAE)); // the keys still control the other machine
        Assert.False(_mute.Muted);
        Assert.Empty(_pcSettings.Current.PendingMutes);
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Either_machine_can_send_and_the_later_choice_wins(bool pcFirst)
    {
        PairDirectly();
        var (mute2, capture2) = (new NoMute(), new FakeCapture());
        using var pcOut = new SoundSender(_pc, _mute, _capture);
        using var laptopOut = new SoundSender(_laptop, mute2, capture2);
        using var pcIn = new SoundPlayer(_pc, pcOut.OtherStarts, (p, k, a) => new(p, k, a));
        using var laptopIn = new SoundPlayer(_laptop, laptopOut.OtherStarts, (p, k, a) => new(p, k, a));
        _laptop.Start(); _pc.Start();
        await Until(() => BothConnected && _pc.PeerDevices is not null && _laptop.PeerDevices is not null);
        await Task.Delay(3100, Ct); // past the time in which a choice counts as made while apart

        var (firstSettings, secondSettings) = pcFirst ? (_pcSettings, _laptopSettings) : (_laptopSettings, _pcSettings);
        var (firstOut, secondOut) = pcFirst ? (pcOut, laptopOut) : (laptopOut, pcOut);
        var (firstIn, secondIn) = pcFirst ? (pcIn, laptopIn) : (laptopIn, pcIn);
        firstSettings.Update(s => s with { SoundTarget = SoundTarget.Other });
        await Until(() => firstOut.IsSending && secondIn.IsReceiving);
        secondSettings.Update(s => s with { SoundTarget = SoundTarget.Other });
        await Until(() => secondOut.IsSending && firstIn.IsReceiving && !firstOut.IsSending && !secondIn.IsReceiving);
        Assert.Equal(SoundTarget.Here, firstSettings.Current.SoundTarget);
        Assert.Equal(SoundTarget.Other, secondSettings.Current.SoundTarget);
    }

    [Fact]
    public async Task When_both_were_set_to_send_only_the_pc_does()
    {
        PairDirectly();
        var capture2 = new FakeCapture();
        _pcSettings.Update(s => s with { SoundTarget = SoundTarget.Other });
        _laptopSettings.Update(s => s with { SoundTarget = SoundTarget.Other });
        using var pcOut = new SoundSender(_pc, _mute, _capture);
        using var laptopOut = new SoundSender(_laptop, new NoMute(), capture2);
        using var pcIn = new SoundPlayer(_pc, pcOut.OtherStarts, (p, k, a) => new(p, k, a));
        using var laptopIn = new SoundPlayer(_laptop, laptopOut.OtherStarts, (p, k, a) => new(p, k, a));
        _laptop.Start(); _pc.Start();
        await Until(() => pcOut.IsSending && laptopIn.IsReceiving && !laptopOut.IsSending && _laptopSettings.Current.SoundTarget == SoundTarget.Here);
        await Task.Delay(700, Ct);
        Assert.True(pcOut.IsSending && laptopIn.IsReceiving);
        Assert.False(laptopOut.IsSending || pcIn.IsReceiving);
        Assert.Equal(SoundTarget.Other, _pcSettings.Current.SoundTarget);
    }

    [Fact]
    public async Task Sound_starts_after_an_unexpected_error()
    {
        PairDirectly();
        _capture.Fail = true;
        _pcSettings.Update(s => s with { SoundTarget = SoundTarget.Other });
        using var pc = new SoundSender(_pc, _mute, _capture);
        _laptop.Start(); _pc.Start();
        await Until(() => !_capture.Fail && _capture.Running && _mute.Muted);
    }

    [Fact]
    public async Task A_laptop_without_speakers_never_silences_the_pc()
    {
        PairDirectly();
        _laptopDevices.Set(new([], [], []));
        _pcSettings.Update(s => s with { SoundTarget = SoundTarget.Other });
        using var pc = new SoundSender(_pc, _mute, _capture);
        _laptop.Start(); _pc.Start();
        await Until(() => BothConnected && _pc.PeerDevices is not null);
        await Task.Delay(700, Ct);
        Assert.False(_mute.Muted);
        Assert.False(_capture.Running);
    }

    /// <summary>The PC with a machine on each side, all able to send and play.</summary>
    async Task Three(Func<SoundSender, SoundSender, SoundSender, SoundPlayer, SoundPlayer, SoundPlayer, Task> test, Action? before = null)
    {
        PairDirectly(); AddThird(); before?.Invoke();
        using var pcOut = new SoundSender(_pc, _mute, _capture, _pc2);
        using var aOut = new SoundSender(_laptop, new NoMute(), new FakeCapture());
        using var bOut = new SoundSender(_third, new NoMute(), new FakeCapture());
        using var pcIn = new SoundPlayer(_pc, pcOut.OtherStarts, (p, k, a) => new(p, k, a), _pc2);
        using var aIn = new SoundPlayer(_laptop, aOut.OtherStarts, (p, k, a) => new(p, k, a));
        using var bIn = new SoundPlayer(_third, bOut.OtherStarts, (p, k, a) => new(p, k, a));
        _laptop.Start(); _third.Start(); _pc.Start(); _pc2.Start();
        await Until(() => AllConnected);
        await test(pcOut, aOut, bOut, pcIn, aIn, bIn);
    }

    [Fact]
    public Task The_pc_sends_to_the_machine_that_was_picked() => Three(async (pcOut, aOut, bOut, pcIn, aIn, bIn) =>
    {
        _pcSettings.Update(s => s with { SoundTarget = SoundTarget.Other });
        await Until(() => pcOut.IsSending && aIn.IsReceiving && !bIn.IsReceiving);
        _pcSettings.Update(s => s with { SoundToSecond = true });
        await Until(() => pcOut.IsSending && bIn.IsReceiving && !aIn.IsReceiving);
        await _third.DisposeAsync();
        await Until(() => !pcOut.IsSending && !_mute.Muted, TimeSpan.FromSeconds(4)); // it does not move to the other machine by itself
        Assert.False(aIn.IsReceiving);
    });

    [Fact]
    public Task Only_one_of_three_machines_sends_and_the_later_choice_wins() => Three(async (pcOut, aOut, bOut, pcIn, aIn, bIn) =>
    {
        await Task.Delay(3100, Ct);
        _laptopSettings.Update(s => s with { SoundTarget = SoundTarget.Other });
        await Until(() => aOut.IsSending && pcIn.IsReceiving);
        _thirdSettings.Update(s => s with { SoundTarget = SoundTarget.Other });
        await Until(() => bOut.IsSending && !aOut.IsSending && pcIn.IsReceiving);
        await Task.Delay(700, Ct);
        Assert.True(bOut.IsSending && pcIn.IsReceiving && !aOut.IsSending && !aIn.IsReceiving);
        Assert.Equal(SoundTarget.Here, _laptopSettings.Current.SoundTarget);
        _pcSettings.Update(s => s with { SoundTarget = SoundTarget.Other }); // to the laptop, while the third one sends
        await Until(() => pcOut.IsSending && aIn.IsReceiving && !bOut.IsSending && !pcIn.IsReceiving);
        Assert.Equal(SoundTarget.Here, _thirdSettings.Current.SoundTarget);
    });

    [Fact]
    public Task When_all_were_set_to_send_only_the_pc_does() => Three(async (pcOut, aOut, bOut, pcIn, aIn, bIn) =>
    {
        await Until(() => pcOut.IsSending && aIn.IsReceiving && !aOut.IsSending && !bOut.IsSending && !pcIn.IsReceiving);
        await Task.Delay(700, Ct);
        Assert.True(pcOut.IsSending && aIn.IsReceiving && !aOut.IsSending && !bOut.IsSending && !pcIn.IsReceiving && !bIn.IsReceiving);
    }, () => { foreach (var s in new[] { _pcSettings, _laptopSettings, _thirdSettings }) s.Update(x => x with { SoundTarget = SoundTarget.Other }); });

    [Fact]
    public Task When_both_side_machines_were_set_to_send_one_of_them_does() => Three(async (pcOut, aOut, bOut, pcIn, aIn, bIn) =>
    {
        await Until(() => pcIn.IsReceiving && aOut.IsSending != bOut.IsSending);
        await Task.Delay(1000, Ct);
        Assert.True(pcIn.IsReceiving && aOut.IsSending != bOut.IsSending);
    }, () => { foreach (var s in new[] { _laptopSettings, _thirdSettings }) s.Update(x => x with { SoundTarget = SoundTarget.Other }); });

    [Fact]
    public async Task The_pcs_choice_survives_the_third_machine_arriving_first()
    {
        PairDirectly(); AddThird();
        foreach (var s in new[] { _pcSettings, _thirdSettings }) s.Update(x => x with { SoundTarget = SoundTarget.Other });
        using var pcOut = new SoundSender(_pc, _mute, _capture, _pc2);
        using var bOut = new SoundSender(_third, new NoMute(), new FakeCapture());
        using var pcIn = new SoundPlayer(_pc, pcOut.OtherStarts, (p, k, a) => new(p, k, a), _pc2);
        using var bIn = new SoundPlayer(_third, bOut.OtherStarts, (p, k, a) => new(p, k, a));
        _third.Start(); _pc.Start(); _pc2.Start();
        await Until(() => bOut.IsSending && pcIn.IsReceiving); // nobody else is there, so it plays
        Assert.Equal(SoundTarget.Other, _pcSettings.Current.SoundTarget);
        _laptop.Start();
        await Until(() => pcOut.IsSending && !bOut.IsSending && !pcIn.IsReceiving);
    }
}
