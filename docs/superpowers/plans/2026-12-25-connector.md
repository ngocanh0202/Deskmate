# Connector Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One Windows app, installed on a PC and a laptop, that lets the PC's mouse and keyboard cross to the laptop at the screen edge and optionally plays the PC's sound on the laptop.

**Architecture:** All decisions live in a UI-free core library: a switching state machine, a binary protocol, pairing maths and an audio jitter buffer. A platform library wraps hooks, `SendInput`, WASAPI, TLS/UDP and elevation. The WinUI 3 app hosts both roles. The laptop listens and the PC connects; the PC tracks the laptop's cursor position itself, so switching never waits for the network.

**Tech Stack:** C#/.NET 10, WinUI 3 (Microsoft.WindowsAppSDK 2.7.2), NAudio.Wasapi 3.4.0, H.NotifyIcon.WinUI 2.4.1, CommunityToolkit.Mvvm 8.4.2, Microsoft.Windows.CsWin32 0.3.382, xunit.v3 4.0.4, Inno Setup 6.

**Spec:** `docs/superpowers/specs/2026-12-25-connector-design.md`

## Global Constraints

- Windows 11 x64 on both machines; target `net10.0-windows10.0.22621.0` (`Connector.Core`: `net10.0`). Per-monitor-v2 DPI aware.
- Unpackaged, self-contained: users install no extra runtime.
- Runs as a normal user; elevates only after the user agrees.
- UI text is Vietnamese; standard WinUI 3 controls, following the Windows light/dark theme.
- Defaults: laptop on the left, sound on the PC, start with Windows off.
- Never log key data, pairing codes or encryption keys.
- No virtual audio driver without asking the user first.
- No clipboard, file transfer, reverse control, or more than two machines.
- NAudio.Wasapi stays pinned at 3.4.0. NuGet also lists 22.0.0, an unexplained version jump; do not take it without checking where it came from.
- Ports: TCP 47800 (control, laptop listens), UDP 47801 (discovery, laptop listens), UDP 47802 (audio, laptop listens). The PC needs no inbound firewall rule.
- Settings and certificate live in `%LOCALAPPDATA%\Deskmate`.
- The user-facing name is **Deskmate**: window titles, tray, notifications, exe name, installer, install folder, firewall rules and README. Where UI text in this plan says `Connector`, write `Deskmate`. Projects and namespaces stay `Connector.*`.

## Review Focus

1. A key held while crossing (for example Ctrl): neither machine is left with it stuck, and its key-up goes where its key-down went. Tests in Task 2.
2. PC monitors of different heights, or with negative coordinates: crossing happens only at the outermost edge, and the cursor never lands in a dead area. Tests in Task 2.
3. The PC goes silent and later resumes, or Wi-Fi stalls for a second: playback resumes cleanly with no lasting extra delay. Tests in Task 9.
4. A stranger on the same Wi-Fi connects or sends junk to the laptop's ports: the connection is refused, the app keeps running, and the paired PC still connects. Tests in Tasks 3 and 5.
5. A corrupt or half-written settings file: the app starts with defaults instead of crashing, and keeps the bad file as `.bad`. Test in Task 4.

## File Structure

```
Connector.sln, Directory.Build.props, .gitignore
spikes/LoopbackMute/            throwaway audio test (Task 1)
src/Connector.Core/             no UI, no Win32
  Geometry.cs                   RectI, PointI, ScreenLayout
  SwitchEngine.cs               who owns input, what to swallow or send
  Messages.cs, MessageCodec.cs  protocol
  PairingCode.cs                commitment and 6-digit code
  AppSettings.cs, SettingsStore.cs
  LivenessTimer.cs              2-second timeout
  Audio/ AudioPacketCodec.cs, JitterBuffer.cs
src/Connector.Platform/         Win32, WASAPI, sockets
  Net/ MachineCertificate.cs, ControlChannel.cs, LaptopListener.cs, PcConnector.cs, Discovery.cs
  Input/ InputHook.cs, InputInjector.cs, MonitorReader.cs
  Audio/ LoopbackSender.cs, AudioReceiver.cs, PcMuteGuard.cs
  System/ DeviceWatcher.cs, Elevation.cs, AutoStart.cs, SessionWatcher.cs
src/Connector.App/              WinUI 3
  Program.cs                    custom Main; --watchdog runs before any XAML
  Services/ PcSession.cs, LaptopSession.cs
  Views/ SetupPage, PairingPage, PcPage, LaptopPage; ViewModels/ alongside
  Tray.cs
tests/Connector.Tests/
installer/Connector.iss
```

The spec names the platform project `Connector.Windows`. It is `Connector.Platform` here because a `Connector.Windows` namespace hides the system `Windows.*` namespaces inside `Connector.App`.

---

## Milestone 1: audio risk and core logic

### Task 1: Repository and loopback-mute spike

**Files:** Create `.gitignore`, `Connector.sln`, `Directory.Build.props`, `spikes/LoopbackMute/{LoopbackMute.csproj,Program.cs}`, `docs/superpowers/notes/loopback-mute.md`

**Interfaces:** Produces a recorded yes/no: does WASAPI loopback still carry sound while the endpoint is muted? Tasks 10 and 11 depend on it.

- [ ] **Step 1:** `git init -b main`; add the standard Visual Studio `.gitignore`; `Directory.Build.props` sets `Nullable=enable`, `ImplicitUsings=enable`, `TreatWarningsAsErrors=true`. Commit the spec and plan first.
- [ ] **Step 2:** Write the spike as a console app. List render endpoints with name and state; play a quiet 440 Hz tone on the default endpoint; capture loopback for 3 s unmuted, then 3 s muted; print both RMS values; restore the original mute state in `finally`. With no endpoint, print `NO RENDER DEVICE`.
- [ ] **Step 3:** Run `dotnet run --project spikes/LoopbackMute`. Expected: two RMS lines, and the mute state unchanged afterwards.
- [ ] **Step 4:** Publish with `dotnet publish spikes/LoopbackMute -c Release -r win-x64 --self-contained -p:PublishSingleFile=true`. **Ask the user to run the exe on the PC** and send back the output. This laptop's result does not answer for the PC.
- [ ] **Step 5:** Record both machines' output in the note. **Gate:** if the muted RMS on the PC is about 0, or there is no device, stop and ask the user about a virtual audio driver before Task 10. Tasks 2 to 8 can continue meanwhile.
- [ ] **Step 6:** Commit `chore: repository and loopback mute spike`.

### Task 2: Geometry and switching engine

**Files:** Create `src/Connector.Core/{Connector.Core.csproj,Geometry.cs,SwitchEngine.cs,Messages.cs}`, `tests/Connector.Tests/{Connector.Tests.csproj,GeometryTests.cs,SwitchEngineTests.cs}`

**Interfaces:** Produces:

```csharp
public readonly record struct PointI(int X, int Y);
public readonly record struct RectI(int Left, int Top, int Right, int Bottom); // Right/Bottom exclusive
public enum Side { Left, Right }
public enum Owner { Pc, Laptop }
public enum MouseButton : byte { Left, Right, Middle, X1, X2 }

public sealed record ScreenLayout(IReadOnlyList<RectI> Monitors) {
  public RectI Bounds { get; }
  public bool IsBeyond(Side side, int x);          // x < Bounds.Left, or x >= Bounds.Right
  public double FractionY(int y);                  // 0..1 of Bounds
  public PointI Entry(Side side, double fractionY); // outermost pixel column, on a real monitor
  public PointI Clamp(PointI p);                   // nearest pixel on any monitor
}

public abstract record InputMessage;               // Messages.cs
public sealed record MouseMoveTo(int X, int Y) : InputMessage;
public sealed record MouseButtonMsg(MouseButton Button, bool Down) : InputMessage;
public sealed record MouseWheel(int Delta, bool Horizontal) : InputMessage;
public sealed record KeyMsg(ushort Scan, bool Extended, bool Down) : InputMessage;
public sealed record ReleaseAll : InputMessage;

public sealed record EngineResult(
  bool Swallow, IReadOnlyList<InputMessage> ToLaptop,
  IReadOnlyList<InputMessage> InjectOnPc, PointI? SetPcCursor);

public sealed class SwitchEngine {
  public SwitchEngine(ScreenLayout pc);
  public Side LaptopSide { get; set; }
  public ScreenLayout PcLayout { get; set; }
  public ScreenLayout? LaptopLayout { get; set; }  // null while disconnected
  public bool Enabled { get; set; }
  public bool Locked { get; }
  public Owner Owner { get; }
  public PointI Park { get; }                      // centre of the first PC monitor
  public event Action? Changed;                    // Owner or Locked changed
  public EngineResult MouseMove(int x, int y);     // hook's proposed position
  public EngineResult Button(MouseButton b, bool down);
  public EngineResult Wheel(int delta, bool horizontal);
  public EngineResult Key(ushort scan, bool extended, bool down);
  public EngineResult ForceReturn();
}
```

Rules the engine implements:
- While the laptop owns input, every event is swallowed and the PC cursor stays at `Park`. Movement delta is `(x, y) - Park`, added to the tracked laptop position and clamped to the laptop layout.
- Crossing requires a push *beyond* the edge, `Enabled`, not `Locked`, a non-null `LaptopLayout` and no button held. Otherwise the cursor is clamped.
- Key-ups and button-ups follow the machine that got the down. On PC to laptop, keys held on the PC are released there through `InjectOnPc`; on return, `ReleaseAll` goes to the laptop and the later physical ups are swallowed.
- Scan codes: Ctrl `0x1D`, Alt `0x38`, F11 `0x57`, F12 `0x58`; left and right modifiers both count. Ctrl+Alt+F12 returns to the PC; Ctrl+Alt+F11 toggles `Locked`. The function key itself is swallowed, except F12 when the PC already owns input.
- Setting `LaptopLayout` to null or `Enabled` to false while the laptop owns input is always preceded by the caller invoking `ForceReturn()`.

- [ ] **Step 1: Write failing geometry tests**

```csharp
static readonly ScreenLayout Two = new([new(-1280, 200, 0, 1224), new(0, 0, 1920, 1080)]);
[Fact] public void Bounds_cover_all() => Assert.Equal(new RectI(-1280, 0, 1920, 1224), Two.Bounds);
[Fact] public void Only_outer_edge_counts() { Assert.False(Two.IsBeyond(Side.Left, -1)); Assert.True(Two.IsBeyond(Side.Left, -1281)); }
[Fact] public void Entry_avoids_dead_area() => Assert.Equal(new PointI(-1280, 200), Two.Entry(Side.Left, 0.0));
[Fact] public void Clamp_moves_to_nearest_monitor() => Assert.Equal(new PointI(-1000, 200), Two.Clamp(new(-1000, 100)));
```

- [ ] **Step 2: Write failing engine tests.** PC is one 1920x1080 monitor, laptop one 1600x900, laptop on the left, enabled. One test per line:
  - `MouseMove(-1, 540)` → owner Laptop, swallowed, sends `MouseMoveTo(1599, 450)`, `SetPcCursor == Park`.
  - `MouseMove(0, 540)` → owner stays Pc, not swallowed.
  - Crossed, then a move of `Park + (5, 0)` → owner Pc, `SetPcCursor == (0, 540)`, `ToLaptop` contains `ReleaseAll`.
  - Left button held, `MouseMove(-1, 540)` → owner Pc.
  - Not enabled, locked, or null laptop layout → owner Pc.
  - Ctrl down on the PC, cross → `InjectOnPc` contains Ctrl up; the physical Ctrl up then is swallowed and sends nothing.
  - `A` down on the laptop, `ForceReturn()`, physical `A` up → swallowed, nothing sent.
  - Ctrl+Alt+F12 while on the laptop → owner Pc and no F12 message sent.
  - Ctrl+Alt+F11 twice → `Locked` true, then false; while locked on the laptop, pushing at its right edge stays on the laptop.
  - `LaptopSide = Right` mirrors the first and third cases.
- [ ] **Step 3:** Run `dotnet test`. Expected: compile failure, then failing assertions once stubs exist.
- [ ] **Step 4:** Implement both classes until `dotnet test` passes.
- [ ] **Step 5:** Commit `feat(core): screen geometry and switching engine`.

### Task 3: Protocol codec and pairing code

**Files:** Modify `Messages.cs`; create `src/Connector.Core/{MessageCodec.cs,PairingCode.cs}`, `tests/Connector.Tests/{MessageCodecTests.cs,PairingCodeTests.cs}`

**Interfaces:** Consumes the Task 2 messages. Produces:

```csharp
public abstract record ControlMessage;   // InputMessage now derives from this
public sealed record Hello(int ProtocolVersion, string MachineName) : ControlMessage;
public sealed record LayoutMsg(IReadOnlyList<RectI> Monitors) : ControlMessage;
public sealed record DevicesMsg(DeviceSnapshot Devices) : ControlMessage;
public sealed record DeviceSnapshot(IReadOnlyList<string> Mice, IReadOnlyList<string> Keyboards, IReadOnlyList<string> Speakers);
public sealed record ControlAllowed(bool Allowed) : ControlMessage;    // laptop to PC
public sealed record AdminWindowActive(bool Active) : ControlMessage;  // laptop to PC
public sealed record AudioStart(byte[] Key) : ControlMessage;          // 32 bytes
public sealed record AudioStop : ControlMessage;
public sealed record Ping : ControlMessage;
public sealed record Pong : ControlMessage;
public sealed record PairCommit(byte[] Hash) : ControlMessage;
public sealed record PairNonce(byte[] Nonce) : ControlMessage;         // 32 bytes
public sealed record PairConfirm(bool Accepted) : ControlMessage;

public static class MessageCodec {   // frame: u16 LE body length, u8 type, body
  public const int ProtocolVersion = 1;
  public const int MaxFrame = 16 * 1024;
  public static byte[] Encode(ControlMessage m);
  public static ControlMessage Decode(ReadOnlySpan<byte> typeAndBody); // InvalidDataException on anything malformed
  public static Task<ControlMessage?> ReadAsync(Stream s, CancellationToken ct); // null at clean end
}
public static class PairingCode {
  public static byte[] Commit(byte[] nonce);  // SHA-256
  public static bool Verify(byte[] commit, byte[] nonce);
  public static string Compute(byte[] pcCertHash, byte[] laptopCertHash, byte[] pcNonce, byte[] laptopNonce);
}
```

`Compute` is SHA-256 over ASCII `connector-pair-v1` followed by the four arrays in signature order; the first four bytes, big-endian, modulo 1,000,000, formatted `D6`. The commitment order is fixed: the PC sends `PairCommit`, the laptop sends its `PairNonce`, the PC then sends its own `PairNonce`, and the laptop verifies it.

- [ ] **Step 1: Write failing tests:** every message type round-trips (`Theory`; compare re-encoded bytes); Vietnamese machine name `Máy của Ánh` survives; unknown type, truncated body, trailing bytes, length over `MaxFrame`, and list counts larger than the body each throw `InvalidDataException`; 10,000 seeded random buffers into `Decode` throw only `InvalidDataException`; `Compute` returns six digits, is deterministic, and changes when any input changes; `Verify` rejects a one-bit change.
- [ ] **Step 2:** Run `dotnet test --filter "MessageCodec|PairingCode"`. Expected: FAIL.
- [ ] **Step 3:** Implement. Hash comparison uses `CryptographicOperations.FixedTimeEquals`.
- [ ] **Step 4:** Run the same command. Expected: PASS. Commit `feat(core): protocol codec and pairing code`.

### Task 4: Settings and liveness

**Files:** Create `src/Connector.Core/{AppSettings.cs,SettingsStore.cs,LivenessTimer.cs}`, matching test files

**Interfaces:** Produces:

```csharp
public enum Role { Unset, Pc, Laptop }
public enum AudioTarget { Pc, Laptop, Both }
public sealed record PairedMachine(string Name, string CertSha256Hex, string? LastAddress);
public sealed record AppSettings {
  Role Role = Unset; Side LaptopSide = Left; bool InputEnabled = true; bool AllowControl = true;
  AudioTarget AudioTarget = Pc; int LaptopVolume = 100; bool StartWithWindows = false;
  bool RunElevated = false; bool AskElevation = true; PairedMachine? Peer = null;
  MuteState? PendingMuteRestore = null; }
public sealed record MuteState(string DeviceId, bool WasMuted);
public sealed class SettingsStore(string directory) { AppSettings Load(); void Save(AppSettings s); }
public sealed class LivenessTimer(TimeProvider time) { void Seen(); bool IsDead { get; } } // dead after 2 s
```

- [ ] **Step 1: Write failing tests:** a missing file gives the defaults above; round-trip; a file containing `{"Role":` loads defaults and leaves `settings.json.bad`; `Save` writes a temp file then replaces, leaving no temp file; the timer is alive at 1.9 s and dead at 2.1 s using a fake `TimeProvider`.
- [ ] **Step 2:** Run (FAIL), implement, run (PASS), commit `feat(core): settings store and liveness timer`.

## Milestone 2: connect and pair

### Task 5: Encrypted channel, pairing and discovery

**Files:** Create `src/Connector.Platform/Connector.Platform.csproj`, all of `Net/`, `tests/Connector.Tests/NetTests.cs`

**Interfaces:** Consumes `MessageCodec`, `PairingCode`, `LivenessTimer`. Produces:

```csharp
public static class MachineCertificate { X509Certificate2 LoadOrCreate(string directory); string Sha256Hex(X509Certificate c); }
public sealed class ControlChannel : IAsyncDisposable {
  string PeerName; string PeerCertSha256Hex; IPAddress PeerAddress;
  void Send(ControlMessage m);                 // queues; never blocks the caller
  event Action<ControlMessage> Received; event Action<string> Closed; }
public sealed class PairingSession {           // both ends
  string Code; Task<bool> ConfirmAsync(bool accept, CancellationToken ct); } // true only if both accept
public sealed class LaptopListener(X509Certificate2 cert, string machineName, int port) {
  string? PairedCert; bool PairingOpen;
  event Action<ControlChannel> Connected; event Action<PairingSession> PairingStarted; }
public sealed class PcConnector(X509Certificate2 cert, string machineName) {
  Task<ControlChannel> ConnectAsync(IPEndPoint ep, string pairedCert, CancellationToken ct);
  Task<PairingSession> PairAsync(IPEndPoint ep, CancellationToken ct); }
public sealed record FoundLaptop(string Name, IPAddress Address);
public static class Discovery {
  Task RespondAsync(string machineName, int port, CancellationToken ct);                  // laptop
  IAsyncEnumerable<FoundLaptop> SearchAsync(int port, CancellationToken ct); }            // PC, asks every 2 s on every IPv4 interface
```

Decisions:
- TLS 1.3, mutual certificates, ECDSA P-256 self-signed. Store the PFX protected by DPAPI `CurrentUser` and load it from PFX bytes: SslStream on Windows fails with ephemeral keys.
- Outside pairing, a peer whose certificate hash differs from the paired one is dropped before any message is read. While `PairingOpen`, an unknown peer may exchange only `Hello` and pairing messages.
- `NoDelay = true`. Ping every 500 ms; close when `LivenessTimer.IsDead`. Consecutive queued `MouseMoveTo` messages collapse to the newest, never across a button or key message.
- A `Hello` with a different protocol version closes with reason `version`.
- A connection that has not completed TLS and `Hello` in 5 s is dropped. At most four unauthenticated connections at once.

- [ ] **Step 1: Write failing tests** over 127.0.0.1 with ephemeral ports: pairing shows the same code on both ends and both-accept returns true; one side rejecting returns false for both; a paired channel delivers `KeyMsg` in order; an unpaired certificate is refused with no `Connected` event; 1 KB of random bytes sent to the listener is dropped and the paired PC connects afterwards; a wrong protocol version closes with `version`; a peer that stops answering closes in under 3 s; a reloaded certificate keeps its hash; discovery finds the responder on loopback.
- [ ] **Step 2:** Run `dotnet test --filter NetTests` (FAIL), implement, run (PASS).
- [ ] **Step 3:** Commit `feat(platform): encrypted channel, pairing and discovery`.

### Task 6: App shell, setup and pairing screens

**Files:** Create `src/Connector.App/` project, `Program.cs`, `Services/{PcSession.cs,LaptopSession.cs}`, `Views/*`, `ViewModels/*`, `Connector.Platform/System/DeviceWatcher.cs`, `tests/Connector.Tests/SessionTests.cs`

**Interfaces:** Consumes Tasks 2 to 5. Produces:

```csharp
public enum LinkState { Searching, Connected, Disconnected, VersionMismatch, Unreachable }
public sealed class PcSession { LinkState State; DeviceSnapshot? LaptopDevices; string? LaptopName; event Action Changed;
  Task StartAsync(); Task StopAsync(); void ForgetPeer(); }
public sealed class LaptopSession { /* same members, with PcName and AllowControl */ }
public sealed class DeviceWatcher { DeviceSnapshot Current; event Action Changed; static bool HasBattery(); }
```

- [ ] **Step 1:** Create an unpackaged self-contained WinUI 3 project: `WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`, `SelfContained=true`, `RuntimeIdentifier=win-x64`, `DISABLE_XAML_GENERATED_MAIN`, a `PerMonitorV2` manifest and `asInvoker`. `Program.Main` enforces one instance per role with a named mutex; a second launch brings the first window forward. In Debug builds only, `--profile <dir>` changes the settings directory and mutex name so both roles can run on one machine.
- [ ] **Step 2: Write failing session tests:** a paired PC and laptop reach `Connected` and exchange `LayoutMsg` and `DevicesMsg`; after the laptop session restarts, the PC reconnects within 5 s; a changed laptop address is found again through discovery; `ForgetPeer` clears `Peer` and stops reconnecting.
- [ ] **Step 3:** Implement the sessions. Retry delays are 1, 2, then 5 s; try `LastAddress` first, then discovery. Keep sessions free of XAML types so the tests can link their source files.
- [ ] **Step 4:** Implement `DeviceWatcher`: mice and keyboards from raw input device names, speakers from active render endpoints, refreshed on `WM_DEVICECHANGE` and MMDevice notifications.
- [ ] **Step 5:** Build `SetupPage`: the suggested role is Laptop when `HasBattery()`. Build `PairingPage`: found laptops, an IP field, the code in large text, `Khớp` and `Không khớp`. The laptop shows its own IP. After 15 s with nothing found, show guidance: same Wi-Fi, the Private network profile, and allowing Connector through the firewall.
- [ ] **Step 6:** Build `PcPage` and `LaptopPage` as laid out in spec section 5, including the device list. Every control binds to `AppSettings` and saves on change. Controls whose feature is not built yet are disabled.
- [ ] **Step 7:** Run `dotnet test`, then two Debug instances with separate `--profile` folders on this machine. Expected: they pair, show the same code, reconnect after either is restarted, and both list real devices. Screenshot both pages in light and dark.
- [ ] **Step 8:** Commit `feat(app): setup, pairing and status screens`.

## Milestone 3: mouse and keyboard

### Task 7: Hook, injection and switching

**Files:** Create `Connector.Platform/Input/*`, `Connector.Platform/System/SessionWatcher.cs`; modify both sessions; create `tests/Connector.Tests/InputTests.cs`

**Interfaces:** Consumes `SwitchEngine` and `ControlChannel`. Produces:

```csharp
public sealed class InputHook(SwitchEngine engine, Action<InputMessage> toLaptop) : IDisposable {
  Func<ushort, bool>? VolumeKey;    // given VK_VOLUME_*; true = consumed (Task 10)
  void Invoke(Action onHookThread); }
public sealed class InputInjector { void Apply(InputMessage m); void ReleaseAll(); }
public static class MonitorReader { ScreenLayout Read(); event Action Changed; }
public sealed class SessionWatcher { event Action Locked; }
```

Decisions:
- The hook runs on its own high-priority thread with a message loop. The engine is only touched on that thread; other threads use `Invoke`. The callback only calls the engine and queues results.
- Ignore events carrying the injected flag. Ignore scan codes above `0xFF` (the fake Ctrl that AltGr produces).
- The injector uses `MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK` and `KEYEVENTF_SCANCODE`, and tracks held keys and buttons so `ReleaseAll` releases exactly those.
- `ForceReturn` runs on channel close, PC lock, input disabled, `ControlAllowed(false)` and app exit. The laptop calls `ReleaseAll` on channel close.
- Turning off `AllowControl` on the laptop drops input messages immediately, without waiting for the PC.
- Windows silently removes slow hooks: reinstall both hooks every 30 s while the PC owns input and nothing is held.

- [ ] **Step 1: Write failing tests:** normalised absolute coordinates reach the first and last pixel of a virtual desktop with negative origin; `ReleaseAll` after `A` down, Left down, `A` up emits only Left up (use a fake `SendInput` sink); input is dropped when `AllowControl` is false; closing the channel mid-control returns ownership to the PC.
- [ ] **Step 2:** Run (FAIL), implement, run (PASS).
- [ ] **Step 3:** Commit `feat: shared mouse and keyboard`.
- [ ] **Step 4: Two-machine check with the user.** Publish a folder build for both machines. Check from spec section 11: 50 crossings with nothing stuck; Wi-Fi off on the laptop while controlling it, PC usable again in about 2 s; Vietnamese typing with Unikey on both; every corner reachable at different scaling; the PC locked while controlling the laptop. Record the results in `docs/superpowers/notes/two-machine-checks.md`.

### Task 8: Admin windows

**Files:** Create `Connector.Platform/System/Elevation.cs`; modify `Program.cs`, both sessions and both pages; create `tests/Connector.Tests/ElevationPromptTests.cs`

**Interfaces:** Produces:

```csharp
public static class Elevation {
  bool IsElevated(); bool UserCanElevate();      // current account is in Administrators
  event Action<bool> AdminForegroundChanged;     // foreground hook; access denied counts as admin
  bool RestartElevated(); }                      // false if UAC was declined
public sealed class ElevationPrompt(AppSettings s) { bool ShouldAsk(bool adminActive, bool elevated, bool canElevate); void Later(); void Never(); }
```

- [ ] **Step 1: Write failing tests:** asks only when an admin window is active, the app is not elevated, the user can elevate and `AskElevation` is true; `Later` silences until restart; `Never` sets `AskElevation = false`.
- [ ] **Step 2:** Implement. The notification text is `Cửa sổ này chạy quyền admin. Cho phép Connector chạy quyền admin?` with `Cho phép`, `Để sau` and `Không hỏi lại`. Restart uses the `runas` verb with `--wait-pid <pid>`; only close the old instance once the new process has started. If UAC is declined, carry on unchanged.
- [ ] **Step 3:** When an admin window blocks control on either machine, call `ForceReturn` and show the notification on that machine. The laptop also sends `AdminWindowActive`. `RunElevated` is a switch in the settings; hide it when `UserCanElevate()` is false, since elevating with another account would use that account's settings and certificate.
- [ ] **Step 4:** Run tests (PASS). By hand: open Task Manager, decline, then accept; the app reconnects by itself after accepting.
- [ ] **Step 5:** Commit `feat: ask before running as admin`.

## Milestone 4: sound

### Task 9: Audio packets and jitter buffer

**Files:** Create `src/Connector.Core/Audio/*`, `tests/Connector.Tests/{AudioPacketTests.cs,JitterBufferTests.cs}`

**Interfaces:** Produces:

```csharp
public sealed class AudioPacketCodec(byte[] key) {  // u32 LE seq | 960 bytes AES-GCM ciphertext | 16-byte tag = 980
  public const int FrameBytes = 960;                // 5 ms, 48 kHz, stereo, 16 bit
  public byte[] Seal(uint seq, ReadOnlySpan<byte> pcm);
  public bool TryOpen(ReadOnlySpan<byte> packet, Span<byte> pcm, out uint seq); }
public sealed class JitterBuffer {
  public void Push(uint seq, ReadOnlySpan<short> frame);  // 480 shorts
  public void Read(Span<short> output);                   // always fills
  public double BufferedMs { get; } public double TargetMs { get; } }
```

Decisions:
- The nonce is 8 zero bytes plus the sequence number. The key is fresh for every `AudioStart`, so a nonce is never reused.
- Target starts at 60 ms, range 30 to 120. An underrun during active sound adds 10 ms; 30 s without one removes 5 ms.
- Drift correction reads at a ratio of `1 + clamp((BufferedMs - TargetMs) / TargetMs, -1, 1) * 0.005` with linear interpolation. If `BufferedMs` exceeds the target by 100 ms, drop to the target at once.
- A missing frame repeats the previous one, fading to silence over 15 ms. After 50 ms with no data the buffer goes idle and refills to the target before playing again; going idle is not an underrun.
- Frames older than the read position, and duplicates, are ignored.

- [ ] **Step 1: Write failing tests:** packet round-trip and 980-byte size; a flipped bit, wrong key and wrong length each return false; in-order frames come out in order after the prebuffer; swapped neighbours are reordered; one lost frame leaves no sample jump over 25% of full scale on a 440 Hz sine; a sender 200 ppm fast for a simulated 30 minutes keeps `BufferedMs` within 20 ms of `TargetMs`; 10 s of silence then sound resumes with `BufferedMs` within 20 ms of `TargetMs`; a 1 s stall followed by a burst of 200 frames is back within 20 ms of `TargetMs` in 200 ms.
- [ ] **Step 2:** Run (FAIL), implement, run (PASS), commit `feat(core): audio packets and jitter buffer`.

### Task 10: Capture, playback, mute and volume

**Prerequisite:** the Task 1 gate has passed on the PC.

**Files:** Create `Connector.Platform/Audio/*`; modify `Program.cs`, both sessions and `PcPage`; create `tests/Connector.Tests/{PcMuteGuardTests.cs,AudioPipelineTests.cs}`

**Interfaces:** Consumes `AudioPacketCodec`, `JitterBuffer`, `InputHook.VolumeKey` and `MuteState`. Produces:

```csharp
public sealed class LoopbackSender : IDisposable { void Start(IPEndPoint laptop, byte[] key); int VolumePercent; bool Muted; }
public sealed class AudioReceiver : IDisposable { void Start(int port, byte[] key, IPAddress from); double LatencyMs; }
public interface IEndpointMute { string? DefaultDeviceId(); bool GetMute(string id); void SetMute(string id, bool m); event Action Changed; }
public sealed class PcMuteGuard(IEndpointMute mute, SettingsStore store) { void Engage(); void Release(); void RestorePending(); }
```

Decisions:
- Convert any mix format to 48 kHz stereo 16-bit before framing. Apply volume on the PC before sending, so no volume message is needed.
- Target `Laptop`: engage the guard. `Both`: send without muting. `Pc`: send nothing.
- `Engage` saves `PendingMuteRestore` to disk before muting. If something else unmutes the device while engaged, mute it again. When the default device changes, release the old one, then engage the new one.
- While the target is `Laptop`, volume keys change `LaptopVolume` by 2 and mute toggles `Muted`; the keys are consumed whichever machine owns input.
- The watchdog is the same exe: `--watchdog <pid>` waits for that process to exit, calls `RestorePending()` and exits. It starts with the first `Engage`.
- The guard releases on disconnect, exit and target change, and the PC calls `RestorePending()` at every start.

- [ ] **Step 1: Write failing tests** with a fake `IEndpointMute`: Engage then Release restores both a muted and an unmuted original state; state is on disk before `SetMute` is called; an external unmute is muted again; a device change restores the old device; `RestorePending` with an unplugged device clears the state without throwing. Over loopback UDP: a sine sent through codec and buffer arrives with matching RMS; packets from another address or with a wrong key are ignored.
- [ ] **Step 2:** Run (FAIL), implement, run (PASS).
- [ ] **Step 3:** Enable the sound controls on `PcPage`. A target whose machine has no speaker is disabled with the reason `Không tìm thấy loa trên máy này`. If the target is `Laptop` and the link drops, sound returns to the PC and comes back to the laptop on reconnect.
- [ ] **Step 4:** Commit `feat: play PC sound on the laptop`.
- [ ] **Step 5: Two-machine check with the user:** 30 minutes of music on 5 GHz Wi-Fi without stutter or growing delay (log `LatencyMs` once a minute, target under 150); kill the app in Task Manager and the PC has sound again within seconds; volume keys change the laptop's sound while the PC stays silent. Add the results to the notes file.

## Milestone 5: everyday use

### Task 11: Tray, start with Windows and installer

**Files:** Create `Connector.App/Tray.cs`, `Connector.Platform/System/AutoStart.cs`, `installer/Connector.iss`, `README.md`, `tests/Connector.Tests/AutoStartTests.cs`; delete `spikes/`

**Interfaces:** Consumes `AppSettings` and `Elevation`. Produces `AutoStart.Apply(bool enabled, bool elevated)`: `HKCU\...\Run` for normal, a Task Scheduler logon task with highest privileges for elevated, never both.

- [ ] **Step 1: Write failing tests** for `AutoStart` against fake registry and scheduler interfaces: each of the four input combinations leaves exactly the expected entry, and the elevated task is refused when the exe is outside Program Files.
- [ ] **Step 2:** Implement. The start argument `--tray` opens no window.
- [ ] **Step 3:** Tray icon: closing the window hides it; the menu has `Mở Connector`, a connection status line, `Khóa chuyển máy` and `Thoát`. `Thoát` returns input to the PC and restores mute before exiting.
- [ ] **Step 4:** Installer: installs to Program Files; adds inbound rules for the three ports, limited to the exe and the local subnet; uninstall removes the rules, both auto-start entries and any pending mute. Building it needs Inno Setup 6, which is not on this machine: **ask the user before running** `winget install JRSoftware.InnoSetup`.
- [ ] **Step 5:** `README.md` in Vietnamese: installing on both machines, pairing, the two shortcuts, admin windows, and what to check when the laptop is not found.
- [ ] **Step 6:** Install on both machines and rerun every check in spec section 11 from the installed build, including a reboot with start-with-Windows on. Record the results.
- [ ] **Step 7:** Commit `feat: tray, auto-start and installer`.
