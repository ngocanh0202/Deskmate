# Android: new look and updates in the app

**Why:** the first Android screen was plain text and grey buttons, and a new version had to be fetched by hand.

**Goals:** a screen that shows at a glance what the phone is doing; update without leaving the app.
**Not goals:** controlling the PC from the phone; installing without the user's say.

**Approaches:** Material 3 library (chosen by the user: modern look, light and dark, a larger APK) or drawing everything with Android's own parts (small, more work, uneven between versions).

**Main screen:** one card with a ring that follows the sound, the state in words and one line of detail. Its colour follows the state: waiting, connected, playing, giving way, trouble. Below it, only what matters now: play the PC again, stop or start, the pairing steps, the code with "Khớp" and "Không khớp", a new version.
**Settings:** less delay, battery limits, forget the PC, version and check for updates.
**Colours:** blue and green of the icon, not those of the wallpaper.

**Updates:** `Updater` (shared with Windows) reads `latest.json`, which now also has `apkSha256`; without it, the checksum GitHub's API gives. The file is checked, then handed to Android's `PackageInstaller`, which always asks the user and refuses another signature. Android's own window for allowing this app to install is used. After the update the service starts again if it was on.

**Review focus**
1. The user leaves the app during the download: Android forbids opening its window from the background, so the card offers "Cài đặt".
2. The user says no in Android's window, or closes it: the card can start again.
3. No network, GitHub's limit, not enough room: say so, and offer the download page.
4. Screen off/on, dark mode and rotation in the middle of pairing or a download: nothing is lost.
5. Large text and small screens: everything can be scrolled to.
