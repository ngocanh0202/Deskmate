using Connector.Core;

namespace Connector.Platform.Sessions;

/// <summary>The one shared copy of the settings. Every change is saved at once, or as soon as the disk allows.</summary>
public sealed class SettingsService(SettingsStore store)
{
    readonly Lock _gate = new();
    AppSettings _current = store.Load();
    bool _unsaved;

    public AppSettings Current { get { lock (_gate) return _current; } }
    /// <summary>False while the last change is only in memory.</summary>
    public bool Saved { get { lock (_gate) return !_unsaved; } }
    public event Action? Changed;

    public void Update(Func<AppSettings, AppSettings> change)
    {
        lock (_gate)
        {
            var next = change(_current);
            if (next == _current) return;
            _current = next;
            bool retrying = _unsaved;
            if (!TrySave() && !retrying) _ = SaveLater();
        }
        Changed?.Invoke();
    }

    bool TrySave()
    {
        try { store.Save(_current); _unsaved = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _unsaved = true; }
        return !_unsaved;
    }

    async Task SaveLater()
    {
        while (true)
        {
            await Task.Delay(1000).ConfigureAwait(false);
            lock (_gate) if (!_unsaved || TrySave()) return;
        }
    }
}
