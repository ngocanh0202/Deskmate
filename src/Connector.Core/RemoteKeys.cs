namespace Connector.Core;

/// <summary>Decides which key presses go to a machine controlled from a window. A press ends on the machine where it began. Not thread safe.</summary>
public sealed class RemoteKeys(Action<InputMessage> send)
{
    readonly HashSet<KeyMsg> _held = [];
    bool _active;

    /// <summary>The window is the one being used.</summary>
    public bool Active
    {
        get => _active;
        set
        {
            if (value == _active) return;
            _active = value;
            if (!value) send(new ReleaseAll());
        }
    }

    /// <returns>True if this machine must not see it.</returns>
    public bool Key(KeyMsg k)
    {
        var down = k with { Down = true };
        if (k.Down ? !_active && !_held.Contains(down) : !_held.Remove(down)) return false;
        if (k.Down) _held.Add(down);
        if (_active) send(k);
        return true;
    }
}
