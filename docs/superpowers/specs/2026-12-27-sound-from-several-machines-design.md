# Sound from several machines at once

Approved by the user on 2026-12-27.

**Intent.** Wear one headset on the PC and hear every machine: the PC and the machines beside it. We take the reason to be not having to swap headsets.

**Goals.**
- Both machines beside the PC can send their sound to it at the same time. It is mixed with the PC's own.
- It comes out of the PC's default device, whatever that is: a Bluetooth headset, a wired one or speakers. It follows when that changes.
- The speakers of a machine that sends are silent, as today with "Máy kia".

**Not now.** Anything special for Bluetooth, switching by itself when a headset connects, a switch on the PC for all machines, a volume per machine on the PC, sound from the phone.
**Must not happen.** Sound going round in a loop; a machine left silent while its sound is not on its way.

**Approaches.**
1. Each machine beside the PC chooses "Máy kia" itself, and the PC accepts several. Small, and uses the choice that is there; it is made once on each machine. **Chosen by the user.**
2. One switch on the PC for all. One place to control it, but two places then decide about one machine's sound, and every machine needs the update.
3. Switching by itself when a Bluetooth headset connects. Dropped: the user found it too special.

**What already works (from the code, not tried with a real headset).** One machine can send to the PC, which plays it on its default device. A second one that starts makes the first stop, and sets its choice back to "Máy này".

**Rules.**
- A machine beside the PC that starts sending no longer stops the other one.
- When one stops or disconnects, only its own sound ends.
- The PC and the others never send at the same time, because the PC's capture would include what it plays for them. The later choice wins, as today: if the PC starts sending, both others stop and go back to "Máy này"; if either of them starts, the PC does.
- When all were set to send while apart, the PC goes on, as today. When only the two others were, both do.

**How it works (our calls).**
- The protocol does not change, so only the PC needs the update. Both machines keep sending to the same port, 47802.
- The PC opens that port once and hands each packet to the right machine's receiver, by the sender's address and the key that opens it. No new firewall rule.
- Each machine has its own jitter buffer and its own player. Windows mixes them.
- `SoundPlayer` keeps one receiver per session instead of one in all. `SoundSender.OtherStarts` no longer silences the third machine or refuses it because another is playing.
- The sound card on the PC says how many machines it plays for and the longest delay. "Ưu tiên ít trễ" applies to all of them.
- The README says that both machines can send to the PC, and how to do it with a headset.

**Checks.**
- Tests first: two machines send together and both are heard; one stops and the other goes on; the PC starts and both stop; both were set while apart; packets with a wrong key or address are ignored.
- `Only_one_of_three_machines_sends_and_the_later_choice_wins` and `When_both_side_machines_were_set_to_send_one_of_them_does` describe the old rule and change with it. The others stay green.
- By hand, by the user: a real Bluetooth headset on the PC with two machines sending, and the headset disconnected while they do.
