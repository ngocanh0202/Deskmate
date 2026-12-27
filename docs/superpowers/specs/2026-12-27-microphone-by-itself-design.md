# Sound and microphone that set themselves up

Approved 2026-12-27. For v0.9.4.

**Why.** On a real laptop the microphone stayed silent for three releases: Windows had a dead "Line 1" as the default for calls, the real microphone stood at volume 28, and the card listed every state at once instead of the one thing to do.

**Goals**
- A microphone that does not open makes way for the next one. When none opens, the other machine keeps its own default.
- "Automatic" is the choice unless the user picks a microphone under *Nâng cao*. A picked one comes first; the others still stand in for it.
- While it is shared, a microphone below 50 is raised to 80, and put back afterwards. What was there is on disk first. A level the user sets meanwhile stays, and that microphone is not touched again.
- The switch is locked on a machine without a real microphone, and says why.
- Each card has one line of state and at most one problem, with a button that leads to where it is solved.

**Not automatic.** Sharing the microphone for the first time, installing a cable, and Windows' permission stay with the user.

**Not in this version.** Other cards; choosing from one machine where the other's sound goes.

**Approaches.** (1) Only recognise "Line 1" by name: the next dead device has another name. (2) Try them in order (chosen): needs no names. (3) Listen to all microphones and take the one with a voice: opens microphones the user did not choose.
