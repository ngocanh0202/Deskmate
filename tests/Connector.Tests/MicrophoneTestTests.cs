using Connector.Platform.Audio;
namespace Connector.Tests;

public class MicrophoneTestTests
{
    static short[] Sound(short peak) => [0, 0, peak, (short)-peak, 0];
    static readonly short[] Speech = Sound(6000), Whisper = Sound(200), Hiss = Sound(15), Nothing = Sound(0);

    [Fact] public void Speech_is_good_wherever_it_comes_from() => Assert.Equal([MicrophoneVerdict.Good, MicrophoneVerdict.Good], [MicrophoneTest.Judge(Speech, null), MicrophoneTest.Judge(Speech, 70)]);
    [Fact] public void A_whisper_is_too_quiet() => Assert.Equal(MicrophoneVerdict.Quiet, MicrophoneTest.Judge(Whisper, null));
    [Fact] public void The_hiss_of_an_empty_room_is_no_speech() => Assert.Equal([MicrophoneVerdict.Silent, MicrophoneVerdict.Silent], [MicrophoneTest.Judge(Hiss, null), MicrophoneTest.Judge(Nothing, null)]);
    [Fact] public void It_tells_a_silent_other_machine_from_a_broken_cable() => Assert.Equal([MicrophoneVerdict.NothingArrived, MicrophoneVerdict.LostInCable], [MicrophoneTest.Judge(Nothing, 3), MicrophoneTest.Judge(Nothing, 70)]);
    [Fact] public void A_microphone_that_does_not_open() => Assert.Equal([MicrophoneVerdict.NoMicrophone, MicrophoneVerdict.LostInCable], [MicrophoneTest.Judge(null, null), MicrophoneTest.Judge(null, 70)]);
}
