# Enemies run by the nearest player

Status 2026-12-26: a design. Nothing of it is built. Asked for by the owner: guests run the enemies near them, as in the
BONELAB mod Fusion, and enemies must not jump quickly from one computer to another.

## Today

The host runs every enemy. Guests see copies (`EnemyView`) and report hits (`StrikeHost`). A guest's shot travels to the host and the
reaction travels back. When everybody splits up, the host's computer carries every fight.

## What Fusion does

Read in its public source (MIT licence, `Lakatrazz/BONELAB-Fusion`, 2026-11). Ideas only, no code copied.

- Every computer has the real enemy. Only its owner moves it. The others pull their copy toward the received pose with its muscles off.
- A player takes ownership by grabbing it, by hitting it, or when it wakes up near them while it sleeps for its owner.
- The server passes each request on to everybody without judging it, so the last request wins.

Two players who hit the same enemy by turns therefore pass it back and forth. There is no waiting time, no comparison and no numbering
of owners, and members of a group can end up on different computers.

## Our rules

**Runner**: the computer that runs an enemy. **Host**: decides who the runner is. Nobody takes an enemy by themselves.

1. **Groups move together.** A squad, or guards within 20 m of each other that fight the same players, always have one runner.
2. **Clearly closer, for a while.** A player takes over when they are at least 15 m closer than the runner and at no more than two
   thirds of the runner's distance, for 3 seconds without a break. Between the two limits nothing changes.
3. **A fixed term.** After a change the group stays for 10 seconds. Each further change within a minute doubles that, up to 60.
4. **Never in the middle of something.** Not during a burst, a throw, a melee swing, a fall, or while anybody holds or stabs it.
5. **Hitting is not taking.** Shots by somebody else go to the runner, as they go to the host today.
6. **A lost runner is replaced at once.** Silent for a second, dead, extracted, loading or gone: the host takes the group back from the last full state.
7. **A slow computer is left alone.** Below 60 frames a second it gets no more. Each guest has a limit, and the host can turn it all off.
8. **Not in raids with enemies in the room.** Whoever runs an enemy could cheat with it, and it would react faster to its runner.
   There the host keeps everything.

Rules 1 to 3 together mean at most one change per group in 10 seconds, however the players move.

## Handing over without a jump

1. The host asks the new runner to prepare and sends the full state: body, health, wounds, lost limbs, clothes, gun, rounds, team, what it
   does, whom it saw and where.
2. The new runner builds the real enemy, invisible and asleep, and says it is ready. The old one still runs it.
3. The host names a moment a little ahead. At that moment the old runner sends the last state and stops, and the new one starts from it.
4. Each turn has a number, and every message about the enemy carries it. Messages from an older turn are ignored, so two computers never
   move one enemy.
5. Not ready within 3 seconds: called off. The old runner never stopped, so nobody notices.

## What stays with the host

Players' health, deaths, loot, money, orders, spawning and who is in which squad. The runner reports a kill once, and the host settles it.

## Order of work

Each step has a trial with three copies before the next begins. Until the last one passes, it stays off by default.

1. Turn numbers and the decision rules as plain code with unit tests: players who pace back and forth on the border, leave, or freeze.
2. The full state of one guard, saved and restored on the same computer.
3. One guard handed to a guest and back. Compare how long a hit takes to show, with 100 ms of delay added.
4. Shots and grenades of a guest-run guard against the host and another guest.
5. All guards and the infected, then the squads with their goals.
6. A runner that crashes in the middle of a fight. Then the cost on both computers.

## Not known yet

- Whether everything an enemy remembers can be restored. If not, it looks around for a moment after a change.
- How long building the real enemy stops a guest's picture. `Heavy` already spreads such work over frames.
