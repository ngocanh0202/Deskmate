using Connector.Core;

namespace Connector.Platform.Sessions;

/// <summary>The one shared copy of the settings. Every change is saved at once.</summary>
public sealed class SettingsService(SettingsStore store)
{
    readonly Lock _gate = new();
    AppSettings _current = store.Load();

    public AppSettings Current { get { lock (_gate) return _current; } }
    public event Action? Changed;

    public void Update(Func<AppSettings, AppSettings> change)
    {
        lock (_gate)
        {
            var next = change(_current);
            if (next == _current) return;
            store.Save(next);
            _current = next;
        }
        Changed?.Invoke();
    }
}
