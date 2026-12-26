# Android phone as a speaker

Approved by the user on 2026-12-26.

**Intent.** Hear the PC's sound from an Android phone. The user has a PC and a laptop; the phone is one more place to play.

**Goals.** Pair like any other machine beside the PC, play with the screen off, install from an APK on GitHub.
**Not now.** Microphone, mouse, clipboard or screen on the phone; sound from the phone; Google Play; iPhone.

**Approaches.** (1) .NET for Android, sharing the connection, encryption and jitter buffer: chosen. (2) Kotlin: smaller, but the protocol would be written twice and has to stay in step. (3) A web page: no installation, but browsers stop it when the screen is off.

**How it works.**
- `Connector.Link` (net10.0) holds what both systems share: `Net`, `Sessions`, the receiving half of the sound. `Connector.Platform` keeps the Windows parts.
- The phone is a `LaptopSession` with one speaker, no mouse or keyboard, and `ControlAllowed(false)`, so the mouse never crosses to it. It says no to a second screen and a microphone. The protocol stays at version 4: a PC with 0.6.0 works with it.
- It takes one of the PC's two places. The PC picks who plays under "Âm thanh", as today.
- A foreground service (media playback) owns the session, with a notification and a "Dừng" button. While connected it keeps the processor and Wi-Fi awake; while not connected it holds nothing.
- Sound yields to calls and other players through Android's audio focus.
- Android 10 (API 29) is the oldest: the first with TLS 1.3.
- The key pair is in the app's private folder and is not backed up.
- A newer version is announced in the app; the button opens the release page.

**Signing.** One key for all versions, in the repo's secrets `ANDROID_KEYSTORE` and `ANDROID_KEYSTORE_PASSWORD`; the user keeps a copy. Builds without the secret are signed with a throwaway key.

**Checks.** Existing tests for the shared code. On GitHub, an emulator (API 29 and 36) pairs with a small PC-side program, plays, goes on with the screen off, and is stopped from the notification.
Not testable there: real sound, delay, Bluetooth, makers that end background apps.

# Plan
1. Split `Connector.Link` out; the whole suite stays green.
2. `src/Connector.Android`: service, player, screen.
3. `tools/PhoneCheck` and `android.yml`: build, sign, try in the emulator. APK in the release.
4. README, checklist, fresh review, one fix pass.

**Review focus.** Wi-Fi changes or the PC restarts while the screen is off; a call or another player during sound; the app is swiped away or the phone restarts; a phone that is the only machine beside the PC; pairing while already paired with another PC.
