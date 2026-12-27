# Sound from several machines at once: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Both machines beside the PC send their sound to it at the same time.
**Architecture:** Receivers in one process share a UDP port; each packet goes to the receiver whose address and key fit. `SoundPlayer` keeps a receiver per session, and Windows mixes their players.
**Tech Stack:** C# / .NET 10, NAudio, WinUI 3, xunit v3.
**Spec:** docs/superpowers/specs/2026-12-27-sound-from-several-machines-design.md

## Global constraints
- The protocol and port 47802 do not change. Older versions on the other machines keep working.
- The PC and the others never send at the same time; the later choice wins.
- Text in the app and the README is Vietnamese.

## Review focus
- One of two receivers on a port closes while packets arrive: the other goes on.
- A machine starts again with a new key while the other plays: only its own receiver is replaced.
- One machine drops off the network: the other goes on.
- The PC starts sending while both send: both stop and go back to "Máy này".
- Another program has the port: nothing breaks, as before.

### Task 1: Receivers share a port
**Files:** create `src/Connector.Link/Audio/SoundPort.cs`; modify `src/Connector.Link/Audio/SoundReceiver.cs`; test `tests/Connector.Tests/AudioPlatformTests.cs`.
**Produces:** `SoundPort.Join(int port, SoundReceiver r)` (throws `SocketException`), `SoundPort.Leave(SoundReceiver r)`; the constructors of the receivers stay as they are.
- [x] Test `Two_machines_share_a_port_and_one_can_leave`: two receivers with different keys each hear only their own sender; after one is disposed the other still hears, and after both the port is free. Fails with `SocketException`.
- [x] Implement, test passes.

### Task 2: Both machines play
**Files:** modify `SoundPlayer.cs`, `SoundSender.cs`, `src/Connector.Android/SpeakerService.cs`; test `AudioPlatformTests.cs`.
**Produces:** `bool SoundSender.OtherStarts(Session from)`, `int SoundPlayer.Receiving`, `double? SoundPlayer.LatencyMs` (the longest).
- [x] Tests for the review focus and for both being set while apart, in place of the two that describe the old rule. They fail.
- [x] Implement, tests pass.

### Task 3: Texts
**Files:** `SoundViewModel.cs`, `SoundCard.xaml`, `README.md`, `docs/superpowers/notes/two-machine-checks.md`.
- [x] Say how many machines are played and the longest delay; the new rule; how to use it with a headset; a check by hand.
- [x] Build the app and run the whole suite.
