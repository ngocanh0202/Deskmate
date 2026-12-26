using Connector.Core;

namespace Connector.Platform.Os;

public interface IDeviceSource { DeviceSnapshot Current { get; } event Action? Changed; }
public interface ILayoutSource { ScreenLayout Current { get; } event Action? Changed; }
