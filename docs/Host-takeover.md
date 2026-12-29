# Host takeover in the middle of a level

The user, 2026-12-28: when the host quits, another player becomes the host. "Whatever is unknown to them, gets
randomized. So randomized loot or enemies."

## Way

Every PC builds the same map from the seed, so only what is in it has to come from somewhere. A guest's copy of the
level has its enemies and loot removed, so turning it into the host's in place would mean rebuilding every system by
hand. Loading the same level again on the new host makes enemies and loot the game's own way, freshly rolled.

1. While playing, the host names a successor (pace, ping, upload from the Hub's measurement) and tells everybody the
   room's code and the successor, as `RoomCard` does today for rooms that somebody else leads. Everybody keeps: seed,
   options, stage word, stage number and pointer, squads and marks, who is alive, own place, health and gear.
2. Host leaves on purpose, or is silent for as long as `HostLink.Lost` says: `CheckHostLink` starts a takeover
   instead of `ReturnAfterFailedLoad(false)`. Gear stays with the player.
3. The successor opens the room with the same code (`Hop`, `EpicNet.NextCode`), the others follow. After 25 s it goes
   on with whoever is there. Is the successor gone too, the next one by the same order takes it.
4. The successor starts the same seed, options and stage. `FormSquads` takes the kept squads and marks. The dead stay out.
5. Everybody starts at their last place with their last health. No enemies within 25 m or in sight of a player.
   Where players have been, rooms are cleared: fewer enemies, and boxes that were opened stay empty.
6. A former host that comes back joins like anybody else.

## Look at first

- `ReturnAfterFailedLoad(false)` drops gear. `RestorePosition`, `Newcomer` and `Rejoining` already place a player and
  start at a later stage. `Transit.ResumeStage` starts a run at a later stage for everybody.
- Whether the room can form without going through the Hub. It saves one loading screen.
- Loot must not be farmed: what a player carries plus fresh loot is more than a run should give. See step 5.

## Tests

Two games: host killed in a raid; host quits from the menu in level 2. Three: squads and marks kept.

## The user's answers, 2026-12-28

- A loading screen when the host changes is fine.
- In a raid, whoever is out (extracted or dead) goes back to a Hub at once and does not wait for the others. That
  Hub is still the group's: the leader stays the leader and leads again when they come back.
- Players who leave within a short time of each other must not land in separate lobbies. A squad stays together.

### What that means

- Guests already go home alone (`ReleaseRaider`), and wait in their own Hub until the host opens the room again. They
  should meet in one Hub: the first one out opens the room under the group's code (`RoomCard`, `Led`), the next ones
  look for it for a few seconds before they open one. The leader's token keeps the leadership.
- The host cannot go home while others play on without a takeover: a successor among those still inside becomes the
  host first. With fresh enemies and loot for them, and a loading screen.
- Timer: the host waits a short while (15 s) at the exit. Is everybody out by then, the raid ends for all together
  as today, with no takeover.
