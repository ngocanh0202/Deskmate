using Connector.Core;
using Connector.Platform;
using Connector.Platform.Input;
using static Connector.Platform.Native;
namespace Connector.Tests;

internal sealed class FakeSink : IInputSink
{
    public readonly List<INPUT> Sent = [];
    public void Send(INPUT input) => Sent.Add(input);
}

public class InputInjectorTests
{
    static readonly ScreenLayout Two = new([new(0, 0, 1920, 1080), new(-1367, 200, 0, 968)]);
    readonly FakeSink _sink = new();
    InputInjector New() => new(_sink, () => Two);

    [Theory, InlineData(-1367, 0), InlineData(1919, 1079), InlineData(0, 540), InlineData(-1, 967), InlineData(777, 333)]
    public void Absolute_moves_land_on_the_exact_pixel(int x, int y)
    {
        New().Apply(new MouseMoveTo(x, y));
        var m = Assert.Single(_sink.Sent).Mouse;
        var b = Two.Bounds;
        Assert.InRange(m.Dx, 0, 65535); Assert.InRange(m.Dy, 0, 65535);
        Assert.Equal(x, b.Left + (int)((long)m.Dx * (b.Right - b.Left) / 65536));
        Assert.Equal(y, b.Top + (int)((long)m.Dy * (b.Bottom - b.Top) / 65536));
        Assert.Equal(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK, m.Flags);
    }

    [Fact]
    public void Release_all_releases_only_what_is_still_held()
    {
        var i = New();
        i.Apply(new KeyMsg(0x1E, false, true)); i.Apply(new MouseButtonMsg(MouseButton.Left, true)); i.Apply(new KeyMsg(0x1E, false, false));
        i.Apply(new KeyMsg(0x1D, true, true));
        _sink.Sent.Clear();
        i.Apply(new ReleaseAll());
        Assert.Equal(2, _sink.Sent.Count);
        Assert.Contains(_sink.Sent, s => s.Type == INPUT_MOUSE && s.Mouse.Flags == MOUSEEVENTF_LEFTUP);
        Assert.Contains(_sink.Sent, s => s.Type == INPUT_KEYBOARD && s.Keyboard.Scan == 0x1D
            && s.Keyboard.Flags == (KEYEVENTF_SCANCODE | KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP));
        _sink.Sent.Clear();
        i.ReleaseAll();
        Assert.Empty(_sink.Sent);
    }

    [Fact]
    public unsafe void A_nudge_counts_as_activity_without_moving_anything()
    {
        New().Nudge();
        var m = Assert.Single(_sink.Sent).Mouse;
        Assert.Equal((MOUSEEVENTF_MOVE, 0, 0), (m.Flags, m.Dx, m.Dy));
    }

    [Fact]
    public void Pause_and_num_lock_are_told_apart()
    {
        var i = New();
        i.Apply(new KeyMsg(0x45, false, true)); i.Apply(new KeyMsg(0x45, true, true));
        Assert.Equal([0x13, 0x90], _sink.Sent.Select(s => (int)s.Keyboard.Vk));
    }

    [Fact]
    public void Wheel_and_side_buttons_carry_their_data()
    {
        var i = New();
        i.Apply(new MouseWheel(-120, false)); i.Apply(new MouseWheel(240, true)); i.Apply(new MouseButtonMsg(MouseButton.X2, true));
        Assert.Equal((MOUSEEVENTF_WHEEL, -120), (_sink.Sent[0].Mouse.Flags, _sink.Sent[0].Mouse.Data));
        Assert.Equal((MOUSEEVENTF_HWHEEL, 240), (_sink.Sent[1].Mouse.Flags, _sink.Sent[1].Mouse.Data));
        Assert.Equal((MOUSEEVENTF_XDOWN, 2), (_sink.Sent[2].Mouse.Flags, _sink.Sent[2].Mouse.Data));
    }
}
