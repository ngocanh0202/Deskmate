using Connector.Core;
using Connector.Platform.Audio;
using Connector.Platform.Os;
namespace Connector.Tests;

public class VirtualCableTests
{
    const string CableIn = "CABLE Input (VB-Audio Virtual Cable)", Cable16 = "CABLE In 16ch (VB-Audio Virtual Cable)", CableOut = "CABLE Output (VB-Audio Virtual Cable)",
        Line = "Line 1 (Virtual Audio Cable)", Real = "Speakers (Realtek Audio)";
    static VirtualCable? Choose(string[] speakers, params string?[] inUse) =>
        VirtualCable.Choose([.. speakers.Select(s => ("id:" + s, s))], [("m1", "Microphone (USB)"), .. speakers.Contains(CableIn) ? [("m2", CableOut)] : Array.Empty<(string, string)>(), .. speakers.Contains(Line) ? [("m3", Line)] : Array.Empty<(string, string)>()], inUse);

    [Fact] public void With_real_speakers_one_cable_is_enough() => Assert.Equal(new("id:" + CableIn, CableOut, "m2"), Choose([Real, Cable16, CableIn], Real, Real));
    [Fact] public void A_cable_that_plays_this_machines_sound_is_not_free() => Assert.Null(Choose([CableIn, Cable16], CableIn, CableIn));
    [Fact] public void Its_second_speaker_is_the_same_cable() => Assert.Null(Choose([CableIn, Cable16], Cable16, null));
    [Fact] public void Used_for_calls_only_is_in_use_too() => Assert.Null(Choose([Real, CableIn], Real, CableIn));
    [Fact] public void The_second_cable_carries_the_microphone() => Assert.Equal(new("id:" + Line, Line, "m3"), Choose([CableIn, Cable16, Line], CableIn, CableIn));
    [Fact] public void Either_way_round() => Assert.Equal(new("id:" + CableIn, CableOut, "m2"), Choose([Cable16, CableIn, Line], Line, Line));
    [Fact] public void Both_kinds_are_virtual_speakers() => Assert.True(VirtualSpeaker.IsVirtual(Line) && VirtualSpeaker.IsVirtual(CableIn) && !VirtualSpeaker.IsVirtual(Real));
}

public class MicrophoneChoiceTests
{
    static readonly (string, string)[] All = [("steam", "Microphone (Steam Streaming Microphone)"), ("cable", "CABLE Output (VB-Audio Virtual Cable)"), ("usb", "Microphone (USB)"), ("array", "Microphone Array (Realtek(R) Audio)")];

    [Fact] public void The_one_for_calls_is_used() => Assert.Equal(["array", "usb"], WindowsMicrophone.Choose(All, ["array", "usb"]));
    /// <summary>The other machine's microphone is the default here meanwhile, so what was the default before counts.</summary>
    [Fact] public void Behind_a_cable_it_is_the_one_from_before() => Assert.Equal(["array", "usb"], WindowsMicrophone.Choose(All, ["cable", "array", "cable", "array"]));
    [Fact] public void One_that_only_programs_speak_into_is_never_used() => Assert.Equal(["usb", "array"], WindowsMicrophone.Choose(All, ["steam", null, "gone"]));
    [Fact] public void Without_a_real_one_there_is_none() => Assert.Empty(WindowsMicrophone.Choose(All[..2], ["steam", "cable"]));
}

public sealed class VoiceWatchTests
{
    readonly VoiceWatch _watch = new();

    [Fact]
    public void A_microphone_that_stays_silent_is_noticed_after_a_while()
    {
        Assert.False(_watch.Look(true, 0, 1000));
        Assert.False(_watch.Look(true, 12, 8900));
        Assert.True(_watch.Look(true, 0, 9000));
        Assert.False(_watch.Look(true, 50, 9100)); // now the user speaks
        Assert.False(_watch.Look(true, 0, 90_000)); // and then listens
    }

    [Fact]
    public void Each_time_it_opens_counts_anew()
    {
        _watch.Look(true, 50, 0);
        Assert.False(_watch.Look(false, 0, 100));
        Assert.False(_watch.Look(true, 0, 20_000));
        Assert.True(_watch.Look(true, 0, 28_000));
        Assert.False(_watch.Look(false, 0, 28_100));
    }
}

public sealed class MicrophoneTests : SessionTestBase
{
    sealed class FakeMicrophone : IMicrophone
    {
        volatile AudioFrameSender? _to;
        public volatile string? Device = "mic";
        public int Starts;
        /// <summary>Come before Device, but do not open.</summary>
        public volatile string[] Broken = [];
        public volatile string? Opened;
        public string[] Devices() => [.. Broken, .. Device is { } d ? [d] : Array.Empty<string>()];
        public bool Running => _to is not null;
        public void Start(string device, AudioFrameSender to) { Interlocked.Increment(ref Starts); if (Broken.Contains(device)) { _to = null; return; } (_to, Opened) = (to, device); }
        public void Stop() => _to = null;
        public void Speak() { var pcm = new byte[AudioFrame * 20]; for (int i = 0; i < pcm.Length; i += 2) pcm[i + 1] = 0x10; _to?.Feed(pcm); }
        const int AudioFrame = Core.Audio.AudioPacketCodec.FrameBytes;
    }
    readonly FakeMicrophone _mic = new(), _mic2 = new();
    volatile VirtualCable? _cable = new("speaker", "Line 1", "cable mic");

    readonly FakeDefaults _defaults = new("speaker", "mic");
    MicrophoneReceiver Receiver(Platform.Sessions.PcSession? second = null) => new(_pc, () => _cable, _defaults, play: false, second);
    MicrophoneSender Sender() => new(_laptop, _mic) { AskAgain = TimeSpan.FromMilliseconds(300) };
    static bool Heard(MicrophoneReceiver r) { var pcm = new short[960]; r.Buffer?.Read(pcm); return pcm.Any(s => s != 0); }

    [Fact]
    public async Task The_microphone_is_only_open_while_it_is_shared()
    {
        PairDirectly();
        using var pc = Receiver(); using var laptop = Sender();
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        await Task.Delay(300, Ct);
        Assert.Equal((MicrophoneState.Off, 0), (laptop.State, _mic.Starts));

        _laptopSettings.Update(s => s with { ShareMicrophone = true });
        await Until(() => laptop.State == MicrophoneState.On && pc.Microphone == "Line 1");
        await Until(() => { _mic.Speak(); return Heard(pc); });

        _laptopSettings.Update(s => s with { ShareMicrophone = false });
        await Until(() => laptop.State == MicrophoneState.Off && !_mic.Running && pc.Microphone is null);
    }

    [Fact]
    public async Task Programs_that_use_the_default_microphone_get_it_and_then_their_own_again()
    {
        PairDirectly();
        _laptopSettings.Update(s => s with { ShareMicrophone = true });
        using var pc = Receiver(); using var laptop = Sender();
        int taking = 0; pc.Taking += () => Interlocked.Increment(ref taking);
        Assert.All(_defaults.Microphones, m => Assert.Equal("mic", m));
        _laptop.Start(); _pc.Start();
        await Until(() => pc.IsDefault && _defaults.Microphones.All(m => m == "cable mic"));
        Assert.True(taking > 0);
        await Until(() => { _mic.Speak(); return laptop.Level > 50 && pc.Level > 50; });
        await Until(() => pc.Level == 0);
        _pc.Pause();
        await Until(() => !pc.IsDefault && _defaults.Microphones.All(m => m == "mic"));
        _pc.Start(); await Until(() => pc.IsDefault);
        pc.Dispose();
        Assert.All(_defaults.Microphones, m => Assert.Equal("mic", m));
    }

    [Fact]
    public async Task A_cable_taken_for_calls_only_is_freed_by_itself()
    {
        PairDirectly();
        _defaults.Choose("cable 2"); _defaults.Choose("cable 1", NAudio.CoreAudioApi.Role.Communications);
        _laptopSettings.Update(s => s with { ShareMicrophone = true });
        using var pc = new MicrophoneReceiver(_pc, () => _defaults.Speakers.Contains("cable 1") ? null : _cable, _defaults, play: false);
        using var laptop = Sender();
        _laptop.Start(); _pc.Start();
        await Until(() => laptop.State == MicrophoneState.On && !pc.NeedsCable);
        Assert.All(_defaults.Speakers, s => Assert.Equal("cable 2", s));
    }

    [Fact]
    public async Task Without_a_cable_it_stays_closed_until_one_is_there()
    {
        PairDirectly(); _cable = null;
        _laptopSettings.Update(s => s with { ShareMicrophone = true });
        using var pc = Receiver(); using var laptop = Sender();
        _laptop.Start(); _pc.Start();
        await Until(() => laptop.State == MicrophoneState.Refused && pc.NeedsCable);
        for (int i = 0; i < 20; i++) { await Task.Delay(50, Ct); Assert.Equal((MicrophoneState.Refused, true), (laptop.State, pc.NeedsCable)); } // no flicker while it asks again
        Assert.Equal(0, _mic.Starts);
        _cable = new("speaker", "Line 1", "cable mic");
        await Until(() => laptop.State == MicrophoneState.On && !pc.NeedsCable);
        _cable = null; _laptopSettings.Update(s => s with { ShareMicrophone = false });
        await Until(() => laptop.State == MicrophoneState.Off && !pc.NeedsCable);
    }

    [Fact]
    public async Task A_lost_connection_closes_it_and_a_new_one_opens_it_again()
    {
        PairDirectly();
        _laptopSettings.Update(s => s with { ShareMicrophone = true });
        using var pc = Receiver();
        using (var laptop = Sender())
        {
            _laptop.Start(); _pc.Start(); await Until(() => laptop.State == MicrophoneState.On);
            _pc.Pause(); await Until(() => laptop.State == MicrophoneState.NotConnected && !_mic.Running && pc.Microphone is null);
            _pc.Start(); await Until(() => laptop.State == MicrophoneState.On);
            await Until(() => { _mic.Speak(); return Heard(pc); });
            _mic.Device = null; await Until(() => laptop.State == MicrophoneState.NoMicrophone && !_mic.Running);
        }
        await Until(() => pc.Microphone is null);
    }

    [Fact]
    public async Task A_machine_without_a_microphone_leaves_the_others_default_alone()
    {
        PairDirectly(); _mic.Device = null;
        _laptopSettings.Update(s => s with { ShareMicrophone = true });
        using var pc = Receiver(); using var laptop = Sender();
        int taking = 0; pc.Taking += () => Interlocked.Increment(ref taking);
        _laptop.Start(); _pc.Start();
        await Until(() => BothConnected && laptop.State == MicrophoneState.NoMicrophone);
        await Task.Delay(700, Ct);
        Assert.Equal((0, null, MicrophoneState.NoMicrophone), (taking, pc.Microphone, laptop.State));
        _mic.Device = "mic"; // plugged in
        await Until(() => laptop.State == MicrophoneState.On && pc.IsDefault);
        _mic.Device = null; // and out
        await Until(() => laptop.State == MicrophoneState.NoMicrophone && pc.Microphone is null && _defaults.Microphones.All(m => m == "mic"));
    }

    /// <summary>Such as "Line 1", left behind by a removed virtual cable, while Windows still has it as the default for calls.</summary>
    [Fact]
    public async Task One_that_does_not_open_makes_way_for_the_next()
    {
        PairDirectly(); _mic.Broken = ["Line 1", "Line 2"];
        _laptopSettings.Update(s => s with { ShareMicrophone = true });
        using var pc = Receiver(); using var laptop = Sender();
        _laptop.Start(); _pc.Start();
        await Until(() => laptop.State == MicrophoneState.On);
        Assert.Equal("mic", _mic.Opened);
        await Until(() => { _mic.Speak(); return Heard(pc); });
        int starts = _mic.Starts;
        await Task.Delay(1500, Ct);
        Assert.Equal((starts, MicrophoneState.On), (_mic.Starts, laptop.State)); // the broken ones do not interrupt it again
    }

    [Fact]
    public async Task When_none_opens_the_other_machine_keeps_its_own()
    {
        PairDirectly(); (_mic.Broken, _mic.Device) = (["Line 1"], null);
        _laptopSettings.Update(s => s with { ShareMicrophone = true });
        using var pc = Receiver(); using var laptop = Sender();
        int taking = 0; pc.Taking += () => Interlocked.Increment(ref taking);
        _laptop.Start(); _pc.Start();
        await Until(() => laptop.State == MicrophoneState.NoMicrophone && _mic.Starts > 0 && pc.Microphone is null && _defaults.Microphones.All(m => m == "mic"));
        int before = taking;
        await Task.Delay(1500, Ct);
        Assert.Equal((before, null, MicrophoneState.NoMicrophone), (taking, pc.Microphone, laptop.State)); // no flicker
        _mic.Device = "mic"; // plugged in
        await Until(() => laptop.State == MicrophoneState.On && pc.IsDefault);
    }

    [Fact]
    public async Task A_low_microphone_is_raised_only_while_it_is_sent()
    {
        PairDirectly();
        var volumes = new FakeVolumes { ["mic"] = 0.28 };
        using var pc = Receiver(); using var laptop = new MicrophoneSender(_laptop, _mic, volumes);
        _laptop.Start(); _pc.Start(); await Until(() => BothConnected);
        Assert.Equal(0.28, volumes["mic"]);
        _laptopSettings.Update(s => s with { ShareMicrophone = true });
        await Until(() => laptop.State == MicrophoneState.On);
        Assert.Equal(0.8, volumes["mic"]);
        _laptopSettings.Update(s => s with { ShareMicrophone = false });
        await Until(() => laptop.State == MicrophoneState.Off);
        Assert.Equal(0.28, volumes["mic"]);
    }

    [Fact]
    public async Task What_did_not_open_is_tried_again_later_and_when_the_user_asks()
    {
        PairDirectly(); (_mic.Broken, _mic.Device) = (["mic"], null);
        _laptopSettings.Update(s => s with { ShareMicrophone = true });
        using var pc = Receiver(); using var laptop = new MicrophoneSender(_laptop, _mic) { AskAgain = TimeSpan.FromMilliseconds(300), OpenAgain = TimeSpan.FromSeconds(2) };
        _laptop.Start(); _pc.Start();
        await Until(() => laptop.State == MicrophoneState.NoMicrophone && _mic.Starts > 0);
        int starts = _mic.Starts;
        await Until(() => _mic.Starts > starts); // by itself
        await Until(() => laptop.State == MicrophoneState.NoMicrophone);
        starts = _mic.Starts;
        _laptopSettings.Update(s => s with { ShareMicrophone = false }); await Until(() => laptop.State == MicrophoneState.Off);
        _laptopSettings.Update(s => s with { ShareMicrophone = true }); await Until(() => _mic.Starts > starts);
    }

    [Fact]
    public async Task It_closes_when_the_cable_is_taken_during_a_call()
    {
        PairDirectly();
        _laptopSettings.Update(s => s with { ShareMicrophone = true });
        using var pc = Receiver(); using var laptop = Sender();
        _laptop.Start(); _pc.Start(); await Until(() => laptop.State == MicrophoneState.On);
        _cable = null;
        await Until(() => laptop.State == MicrophoneState.Refused && !_mic.Running && pc.NeedsCable);
        _cable = new("speaker", "Line 1", "cable mic");
        await Until(() => laptop.State == MicrophoneState.On);
    }

    [Fact]
    public async Task Sharing_it_with_one_machine_does_not_share_it_with_the_next()
    {
        PairDirectly();
        _laptopSettings.Update(s => s with { ShareMicrophone = true });
        _laptop.ForgetPeer();
        Assert.False(_laptopSettings.Current.ShareMicrophone);
        Assert.False(new AppSettings { ShareMicrophone = true, Peer = new("a", "1", null), Peer2 = new("b", "2", null) }.Without(second: false).ShareMicrophone);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task The_pcs_microphone_never_moves_to_the_second_machine_by_itself()
    {
        PairDirectly(); AddThird();
        _pcSettings.Update(s => s with { ShareMicrophone = true });
        using var there = new MicrophoneReceiver(_laptop, () => _cable, new FakeDefaults("speaker", "mic"), play: false); using var third = new MicrophoneReceiver(_third, () => _cable, new FakeDefaults("speaker", "mic"), play: false);
        using var pc = new MicrophoneSender(_pc, _mic);
        _laptop.Start(); _third.Start(); _pc.Start(); _pc2.Start(); await Until(() => pc.State == MicrophoneState.On && AllConnected);
        await _laptop.DisposeAsync();
        await Until(() => pc.State == MicrophoneState.NotConnected && !_mic.Running);
        await Task.Delay(1200, Ct);
        Assert.Null(third.Microphone);
    }

    [Fact]
    public async Task Of_two_machines_the_first_keeps_its_place()
    {
        PairDirectly(); AddThird();
        using var pc = Receiver(_pc2); using var laptop = Sender();
        using var third = new MicrophoneSender(_third, _mic2) { AskAgain = TimeSpan.FromMilliseconds(300) };
        _laptop.Start(); _third.Start(); _pc.Start(); _pc2.Start(); await Until(() => AllConnected);
        _laptopSettings.Update(s => s with { ShareMicrophone = true }); await Until(() => laptop.State == MicrophoneState.On);
        _thirdSettings.Update(s => s with { ShareMicrophone = true }); await Until(() => third.State == MicrophoneState.Refused);
        await Task.Delay(700, Ct);
        Assert.Equal((MicrophoneState.On, MicrophoneState.Refused, false), (laptop.State, third.State, pc.NeedsCable));
    }
}
