using Connector.Core;
using Connector.Platform.Clipboard;
using Connector.Platform.Sessions;
namespace Connector.Tests;

public sealed class PhoneTests
{
    [Fact]
    public void A_phone_is_known_by_what_it_lacks()
    {
        Assert.True(new DeviceSnapshot([], [], ["Loa"]).IsSpeakerOnly);
        Assert.False(new DeviceSnapshot([], ["Bàn phím"], ["Loa"]).IsSpeakerOnly);
        Assert.False(new DeviceSnapshot([], [], []).IsSpeakerOnly);
    }

    [Fact]
    public void Trading_places_changes_nothing_else()
    {
        PairedMachine phone = new("phone", "1", null), laptop = new("laptop", "2", null);
        var s = new AppSettings { Peer = phone, Peer2 = laptop, LaptopSide = Side.Left, SoundTarget = SoundTarget.Other, SoundToSecond = false }.Swapped();
        Assert.Equal((laptop, phone, Side.Right, SoundTarget.Other, true), (s.Peer, s.Peer2, s.LaptopSide, s.SoundTarget, s.SoundToSecond));
        Assert.Equal(new AppSettings { Peer = phone }, new AppSettings { Peer = phone }.Swapped());
    }
}
