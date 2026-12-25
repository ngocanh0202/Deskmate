using Connector.Platform.Audio;
namespace Connector.Tests;

public class MicrophoneTestTests
{
    const int TenthOfASecond = 9600;
    /// <summary>Two seconds, of which the middle is this loud.</summary>
    static short[] Sound(short peak, int tenths = 10)
    {
        var s = new short[20 * TenthOfASecond];
        for (int i = 0; i < tenths * TenthOfASecond; i++) s[5 * TenthOfASecond + i] = i % 2 == 0 ? peak : (short)-peak;
        return s;
    }
    static readonly short[] Speech = Sound(6000), Whisper = Sound(200), Hiss = Sound(15, 15), Nothing = Sound(0), Click = Sound(20000, 1);
    static readonly double[] Loud = [0, 0, 70, 72, 60, 0], Faint = [3, 3, 3, 3], ClickArrived = [0, 85, 0, 0];

    [Fact] public void Speech_is_good_wherever_it_comes_from() => Assert.Equal([MicrophoneVerdict.Good, MicrophoneVerdict.Good], [MicrophoneTest.Judge(Speech, null), MicrophoneTest.Judge(Speech, Loud)]);
    [Fact] public void A_whisper_is_too_quiet() => Assert.Equal(MicrophoneVerdict.Quiet, MicrophoneTest.Judge(Whisper, null));
    [Fact] public void The_hiss_of_an_empty_room_is_no_speech() => Assert.Equal([MicrophoneVerdict.Silent, MicrophoneVerdict.Silent], [MicrophoneTest.Judge(Hiss, null), MicrophoneTest.Judge(Nothing, null)]);
    [Fact] public void A_click_is_no_speech() => Assert.Equal([MicrophoneVerdict.Silent, MicrophoneVerdict.NothingArrived], [MicrophoneTest.Judge(Click, null), MicrophoneTest.Judge(Click, ClickArrived)]);
    [Fact] public void It_tells_a_silent_other_machine_from_a_broken_cable() => Assert.Equal([MicrophoneVerdict.NothingArrived, MicrophoneVerdict.LostInCable], [MicrophoneTest.Judge(Nothing, Faint), MicrophoneTest.Judge(Nothing, Loud)]);
    [Fact] public void A_microphone_that_does_not_open() => Assert.Equal([MicrophoneVerdict.NoMicrophone, MicrophoneVerdict.LostInCable], [MicrophoneTest.Judge(null, null), MicrophoneTest.Judge(null, Loud)]);
}
