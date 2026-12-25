# Own stash and vendo for each player

Requested by the owner on 2026-12-25. Not started. It comes after 0.16.0.

## What the owner asked for

- **Shared levels.** Everybody in the room plays with the best level that anyone has of each base upgrade.
  Each player still pays for an upgrade with their own resources, and only the buyer's save keeps it.
  This replaces today's one-way rule (`HostUpgrades`), including raising a guest's stash for good.
- **A station for each player.** Their own inventory stash and their own vendo machine side by side, holding
  their resources and upgrades. The player's name is above it.
- **Looking.** Anybody can look at a player's upgrades and at what is in their stash.
- **Permissions.** Each player sets who may do each of these:
  - open and use their stash
  - take items they drop
  - buy upgrades on their vendo
  - use their spawner

  Each is **No one**, **Friends** or **Anyone**. **Friends** is the default.
- **Longer landing.** The facility landing in the Hub is stretched out above the train tracks to fit many
  players. The lever, screen and grinder move to its far end.
- **Unlit until used.** Free stations stand dark and light up when a player joins.
- **The stash next to the mirror** always shows only the player's own stash.

## What it needs

- **Friends come first.** The default is Friends, and the mod has no friend list on screen yet. `FriendIdentity` and
  `FriendList` exist, without a page, and joining does not check them. See Epic-networking.md.
- The three-way settings replace the on/off switches for items and for holsters and backpack in the Hub. In a run
  everything stays shared, as decided on 2026-12-24.
- A stash that another player uses must stay safe: its owner's game approves each item that goes in or out, saves it, and can
  refuse. An item is never in two saves. Get back stays.
- A player who leaves takes their stash with them, including while somebody else has it open.
- Rooms have four places today. Twelve is the goal for raids, so the landing should have room for twelve stations.
- The landing is part of the game's Hub scene. The mod would extend it with copies of the game's own floor and rail
  pieces while the game runs. No game files are changed or shipped.

## Order

1. Shared levels.
2. Friends page and friend codes.
3. The longer landing, with the lever, screen and grinder at the end. Try the walk and the look in the game first.
4. Stations that show name, upgrades and stash, for looking only.
5. Permissions, then use by others.
