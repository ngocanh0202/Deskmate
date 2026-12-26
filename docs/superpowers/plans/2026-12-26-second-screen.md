# Second screen implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:executing-plans. Chosen: native, in one session.

**Goal:** the first other machine can show an extra monitor of the main machine.

**Architecture:** pure parts in `Connector.Core/Screen`, Windows parts in `Connector.Platform/Screen`, one card and one full screen window in the app. A worker on each side is driven by the session's messages, like `MicrophoneSender` and `MicrophoneReceiver`.

**Tech stack:** .NET 10, Vortice.Direct3D11 and Vortice.MediaFoundation 3.9.0, WinUI 3 `SwapChainPanel`.

**Spec:** `docs/superpowers/specs/2026-12-26-second-screen-design.md`

## Global constraints

- Driver zip `https://github.com/VirtualDrivers/Virtual-Display-Driver/releases/download/26.12.3/VirtualDisplayDriver-x64.Driver.Only.zip`, SHA-256 `9238068C6288E05445381E7BFB111D71E1A554D44F5F9293D5156D181C83C066`. Never use its pipe.
- TCP 47804; protocol version 4; AES-256-GCM; at most 3 frames unanswered; 2 to 40 Mbit/s.
- Tests that need the driver, a window or a real desktop are explicit and run on GitHub only.

## Review focus

1. The app or either machine dies while the screen is attached: no window may stay on a monitor nobody sees.
2. The laptop's user leaves with Esc just as the PC starts again: it must not reopen by itself.
3. A frame larger than expected, a wrong key or a stranger connecting first: refused, and the real one still gets in.
4. The desktop cannot be copied for a while (UAC, lock screen, resolution change): the picture comes back by itself.
5. The graphics card's encoder fails at start or later: the Windows one takes over.

## Tasks

1. **Core.** `ScreenStart(byte[] Key, int Width, int Height)`, `ScreenReady(bool Ok)`, `ScreenStop`; `ScreenRecords` (seal/open, u32 length, direction in nonce); `ScreenModes.Choose`; `ScreenLayout.Beside`; `BitrateControl`; `Nv12`. Unit tests first.
2. **Codec.** `VideoEncoder`/`VideoDecoder` over Media Foundation with hardware first; test: colours survive encode and decode at 1920x1200 and 1366x768, new bitrate and key frame on request.
3. **Stream.** `ScreenStreamer` (source, encoder, socket) and `ScreenViewer` (listener, decoder, renderer); test over loopback with a drawn source, wrong key, reconnect, slow viewer.
4. **Sessions.** `SecondScreen` on the PC, `ScreenReceiver` on the laptop, `PcInput` does not cross to a machine that is a screen; tests with fakes on `SessionTestBase`.
5. **Driver.** `DisplayDriver` (install, remove, `--display-setup`), `VirtualDisplay` (attach, detach), `DesktopCapture`; explicit tests and a `second-screen.yml` workflow on GitHub.
6. **App.** `SecondScreenCard`, `ScreenWindow`, host, watchdog, uninstall, firewall rule, README, two-machine checks.
7. **Review** of the whole branch by a fresh reviewer, one fix pass, full suite, GitHub green.
