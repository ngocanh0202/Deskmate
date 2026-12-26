namespace Connector.Core.Screen;

/// <summary>Fits the picture's size to the network. Frames that had to be skipped, because too many before them were not answered yet, mean it is too much. Not thread safe.</summary>
public sealed class BitrateControl(int min = 2_000_000, int max = 40_000_000, int start = 15_000_000)
{
    /// <summary>Fewer frames in a second than this say nothing about what the network can carry.</summary>
    const int Enough = 10;

    long _since = -1;
    int _sent, _skipped;

    public int Bits { get; private set; } = start;

    /// <param name="sent">False if the frame was skipped.</param>
    /// <param name="now">Milliseconds.</param>
    public void Frame(bool sent, long now)
    {
        if (_since < 0) _since = now;
        if (now - _since >= 1000)
        {
            if (_skipped * 10 > _sent + _skipped) Bits = Math.Max(min, (int)(Bits * 0.7));
            else if (_sent >= Enough) Bits = Math.Min(max, (int)(Bits * 1.08));
            (_since, _sent, _skipped) = (now, 0, 0);
        }
        if (sent) _sent++; else _skipped++;
    }
}
