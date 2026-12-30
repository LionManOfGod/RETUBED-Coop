# Own stash and vendo for each player

Requested by the owner on 2026-12-25. In the code since 0.17.0. Desktop test games passed. Not tried in a headset or on two PCs.

## What the owner asked for

- **Shared levels.** Everybody in the room plays with the best level that anyone has of each base upgrade.
  Each player still pays for an upgrade with their own resources, and only the buyer's save keeps it.
  This replaces today's one-way rule (`HostUpgrades`), including raising a guest's stash for good.
- **A station for each player.** Their own inventory stash and their own vendo machine across from each other, the host at the game's own places, holding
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
- **Empty until used.** Nothing stands at a free place since 0.47.0, and up to six players have every second place, so the chip slot is free.
- **The stash next to the mirror** always shows only the player's own stash.

## What it needs

- **Friends come first.** The default is Friends, and the mod has no friend list on screen yet. `FriendIdentity` and
  `FriendList` exist, without a page, and joining does not check them. See Epic-networking.md.
- The three-way settings replace the on/off switches for items and for holsters and backpack in the Hub. In a run
  everything stays shared, as decided on 2026-12-24.
- A stash that another player uses must stay safe: its owner's game approves each item that goes in or out, saves it, and can
  refuse. An item is never in two saves. Get back stays, and takes the item from whoever has it.
- A player who leaves takes their stash with them, including while somebody else has it open.
- Rooms have four places today. Twelve is the goal for raids, so the landing should have room for twelve stations.
- The landing is part of the game's Hub scene. The mod would extend it with copies of the game's own floor and rail
  pieces while the game runs. No game files are changed or shipped.

## How it works

- `HubLanding` builds the longer floor, walls and ladder and moves the machine. `HubStations` fills the 12 places.
- Each player's game publishes a card (type 96) with what it allows whom, its resources and a stash revision.
  Everything else is a call (type 97) that the owner's game answers: read a page, change a page, buy, list, spawn, add and take resources.
- `VendoTemplate` copies the Hub's vendo while the scene loads, before its screens start. `FriendVendo` is made from that copy, so
  the screens, shelf, recycler and resource dispenser are the game's. Its `VendOS` calls for money, levels and items are answered with the
  owner's card, and each change is a call to the owner's game. ChipR and the chip sockets are off there.
- `SharePanel` stands beside each vendo. The owner's card carries the five choices, two bits each at byte 80, for others to read. Only the owner's own
  game has a panel that can be pressed.
- `StationDesk` is the owner's side. It checks the permission again, changes the page in one go, records what went
  out for Get back and saves before it answers. `FriendStash` holds the visitor's copy and undoes a refused change. If no
  answer comes, the item is listed under Get back on the visitor's side.
- The host sees all calls, since they pass through it, and must be allowed too for items that are put down.

## Order (done)

1. Shared levels.
2. Friends page and friend codes.
3. The longer landing, with the lever, screen and grinder at the end. Try the walk and the look in the game first.
4. Stations that show name, upgrades and stash, for looking only.
5. Permissions, then use by others.

## Recyclers in the Hub

The game opens the basket only where the recycler's screen is open. What a guest lets go of is moved by the host's game, so a basket that was shut
there let items fall past it. `HubRecyclers` tells everybody who has which recycler open (call 20), and each game opens that basket. The host counts
what lies in it (call 21). A guest's Recycle button sends those items to the host (call 22), which removes them once and answers with their worth.
The owner's **Use the spawner** choice decides who may do it. With a host before 0.53.0, a guest keeps the item in its own basket and recycles it itself.
