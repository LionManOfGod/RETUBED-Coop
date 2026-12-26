# Enemies in co-op: who runs them, and how a guest's hit feels

Asked for by the owner: guests handle the enemies near them, as in the BONELAB mod Fusion, better than Fusion, and enemies
must not jump quickly from one computer to another. Three studies on 2026-12-26: other games and mods, handing over in theory, and this
code. This replaces the first draft.

## What the studies say

- **Nobody calm uses "the nearest player".** Fusion gives an enemy to whoever hit or grabbed it last, with no waiting time and no numbers.
  It jumps. MTA, Valheim and Skyrim Together keep the runner until it leaves the area. Skyrim Together numbers every change.
- **Guests only reach each other through the host.** If guest A runs an enemy, guest B's hits go B, host, A, host, B: twice as far as
  today. With `w` as A's share of the fight and `R` as A's round trip, everybody together gains `R x (2w - 1)`. Handing over only helps
  while one guest does clearly more than half of the fighting. In a shared fight it makes things worse for the others.
- **The delay a guest notices is its own hit.** Wound and blood come after a round trip, a stagger 60 to 190 ms later still.
- **The game cannot save a living enemy.** `Sosig.SaveState` returns nothing. A handover has to rebuild one from private fields.
- **Other players exist for enemies only on the host.** An enemy run by a guest would see and hurt only that guest until every guest's
  game has stand-ins for the others.

## Decision

1. **The guest shows its own hits at once, the host stays the runner.** `HitGuess`. No enemy ever changes hands, so none can jump, and it
   helps in shared fights as well as alone. Never guessed: health, a lost limb, a death.
2. **The host makes up for the delay** for shots at enemies (since 0.2x) and at players (`PoseSession.AimShift`), also between two guests.
3. **No resting of far patrols in normal levels.** Nobody has measured a gain, and a guard who rests does not come when others call. Raids
   already do it (90 m, and awake again at 80 m). Measure a real slow session first.
4. **No handover.** A guest's hit shows 133 to 178 ms sooner than the host's answer, which was the part a guest notices. The rules below stay
   in case that is ever not enough.

Checked 2026-12-26 with three games on one PC, 35 ms and 1 % loss (`-Raid trio`, `-Raid triohub`).

## Rules for a handover, if it is ever built

- The host alone decides. Each group (squad, or enemies that fight the same players) has a turn number, and every message about it carries it.
- By share of the fight, not by distance: a guest gets a group at 70 % or more for 1.5 s with at least 25 ms to gain. Back to the host below
  40 % for 3 s. At least 6 s with one runner, and not back to the last one within 15 s. Never from guest to guest directly.
- Never during a burst, throw, swing, fall, stagger or while somebody holds it. Hitting is not taking.
- Prepare, ready, stop with a last state, grant, active. The one who is not ready is skipped. Silent for 1.5 s: the host takes over.
- Each hit has a number and is addressed to the enemy, not to its runner. The host sends it again until a stored state contains it.
- Death and lost limbs only go one way. Skyrim Together had enemies come back to life and multiply without this.
- Existence, death, loot, money, orders and squads stay with the host. Never in raids with enemies in the room.
- First proof: save, destroy and rebuild one guard on one computer, with health, joints, rounds, loot and target, and no kill counted. If
  that fails, stop there.
