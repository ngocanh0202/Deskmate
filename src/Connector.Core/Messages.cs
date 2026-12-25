namespace Connector.Core;

public enum MouseButton : byte { Left, Right, Middle, X1, X2 }

public abstract record InputMessage;
public sealed record MouseMoveTo(int X, int Y) : InputMessage;
public sealed record MouseButtonMsg(MouseButton Button, bool Down) : InputMessage;
public sealed record MouseWheel(int Delta, bool Horizontal) : InputMessage;
public sealed record KeyMsg(ushort Scan, bool Extended, bool Down) : InputMessage;
public sealed record ReleaseAll : InputMessage;
