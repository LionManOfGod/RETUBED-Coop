# Raid mode

Status, 2026-12-24: playable by two to four players. See below for what is missing.

## State of the code, 2026-12-24

Since 0.16.0 the facility's own screen has a Raid card (`RaidScreen`). Its lever calls the same `LaunchRaid`.

Built and played by two desktop test games, not yet in a headset, not released.
Start it on the facility screen's Raid page, the only way since 0.16.0. A button there
picks squads: together, pairs or alone. Code: `RaidMode*.cs`, `RaidMap.cs`,
`RaidLoot.cs`, `PresencePlugin.Raid.cs`, `PoseSession.Raid.cs`.

Rooms found in one facility only (read from the game's room lists, 2026-12-26). Supply
and shop rooms are the same everywhere.

| Facility | Its own rooms | Always in a raid |
|---|---|---|
| Upper / Infected Reach | giant arrival cavern, two-story rooms, checkpoints (infected ones in Infected) | the cavern once, a two-story room per piece, one checkpoint |
| Offices | raised and sunken offices on the loop, small offices beside it | three loop rooms with their side offices |
| Warehouses | warehouses above, pits below, collapsed shafts and warehouse stairs | one of each |
| Habs | hub, living quarters, spiral stairs, shafts and greenery halls | hub, quarters, stairs |
| Stilts | one cavern, about 340 by 170 m, one door in at the top, one out ten levels down | the cavern |

One squad starts in the giant arrival cavern (the owner, 2026-12-26), the others in small rooms.
The seed decides which squad. With a single squad it is always the cavern.
Stilts shares its checkpoints with the Offices. So a raid with Stilts has four sections:
Reach, second facility, the cavern, second facility again (`Part.Shared`, both at their
smallest). Everybody passes the cavern's two doors. No bathrooms.

Map size (the owner: about half, key rooms always, others random): `RaidMap.Trim`.
Every room outside the last column has a 50% chance per raid.
Hallways are 30 to 40% shorter, Habs uses two pieces. All 24 planned
maps fit with three ways between sections, at 57 to 89 planned rooms. The game adds
hallway pieces and bathrooms afterwards: 104 in all for seed 6.

Passed with two games (`tests/CheckOwnSaves.ps1 -Raid exit|death -RaidSeed 4101|6`):
squads far apart, enemy and red tags, 35% damage, healing 1% per second, frangible
rounds except small derringers, last exit with its siren, leaving alone, dying
alone, the host playing on, and everyone back in one Hub.

Coded but not played: the boss card exit, looting a downed player, revives within a
squad, coming back after a disconnect, shooting between players with real guns,
more than two players.

Not coded: more than 4 players, host migration. If the host
quits, the raid ends. The other three mods are not merged into co-op. Raids use their
own copy of the gear tiers, ammunition and healing rules.

Lessons: leaving froze for minutes. Each room that went made every object look for its
rooms again, bundles closed one by one in between, and sliding doors had put 123,000
pairs into the physics ignore list, which is searched for every collider that goes.
Train doors wobble by less than a millimetre, so the layout check compares doors on a
quarter metre grid.

Bots for empty spots are planned in [Raid bots](Raid-bots.md), not started.

## Goal

An extraction mode like Escape from Tarkov. Up to 12 players (requested 2026-12-24), in squads, enter one
facility from different places with gear from their own stash. They fight enemies and each
other, loot, and leave when they choose. Those who die lose what they carried.

## What exists

- Shots, blades, punches and explosions between players already do damage.
- Each player uses their own save, stash, recyclers and pneumatic extraction.
- Names, voice by distance and clothes.
- The host runs the enemies and the level.

## What co-op assumes and a raid must not

| Co-op today | Raid |
| --- | --- |
| Everybody starts at one place | Teams start in separate rooms, far apart |
| One player at the exit takes everybody along | A player or team leaves alone, the raid goes on |
| Downed for 60 s, any player can wake them | Only teammates can. With no team, dead at once |
| The run ends when nobody stands | Each player has their own end: out, dead or missing |
| Shared tasks, keys, blueprints and rewards | Off. Each player keeps what they carry out |
| Pings and the player list reach everybody | Teammates only |
| Leaving is harmless | The body stays in the raid, see the rules |

## Rules decided by the owner, 2026-12-24

These win over older text in this file.

**Leaving the game.** A player who disconnects can rejoin. Until then their body stands in
the raid and can be hurt, downed and looted. It stays until everybody else has left.
Proposed: if nobody rejoins by then, it counts as a death. With the last player gone too, the
raid state has to be saved, so a crash of the last player is not a loss at once.

**Looting players.** Guns, packs, rigs and everything in them can be taken from downed
players and bodies, also before they are out. A revived player gets nothing back by itself.

**Exits.** Exactly three in every raid:

| Exit | How it opens |
| --- | --- |
| Hidden | A secret way out, in another place each raid |
| Boss | Needs the card the boss drops |
| Alarm | A lever starts a special alarm and a door that unlocks slowly |

The game has a boss (`Squad_Boss_Warehouse`), a card (`SecCard_WRH`) and exits with a card
lock (`SpecialExit.secLock`). It uses the boss only in Warehouses. Raids spawn that squad in
every raid, in any section. The exit alarm has to sound unlike all other alarms.

**Alarms.** Each facility section has its own alarm, so one going off does not alert the
others. The game keeps one alarm state and one responder pool per level. Values to
copy per section: Upper Reach 1 to 3 responders (SoSec), Infected 1 to 3 (infected), Offices
1 to 3 (CQB), Warehouses 2 to 4 (CQB), Habs 3 to 6 (infected), Stilts 3 to 6 (ranged).

**Starts.** Squads start far apart and out of sight, each with three directions to go.

**Difficulty.** Normal for everything, also between players, except headshots between players,
which do full damage. Each player's own difficulty
setting is ignored in a raid.

**Healing.** Decided by the owner 2026-12-24: starts 1 s after the last damage, 1% of full health
per second, up to 50%. Medical items go to 100%. That is 1 health a second, so it does not
decide gunfights. It takes 50 s from nearly dead to half.

### Gun damage

All guns and rounds: [Gun-damage.csv](Gun-damage.csv), computed from the game's formulas and
item data at close range, all shotgun pellets hitting, full damage, upper chest. Lower on the body
the chest multiplier falls from 0.8 to 0.2. Checked in the game on 2026-12-24 with one bullet
of known speed (.45 FMJ, 150 m/s, hand: 9.42 dealt, about 9.3 expected) and two headshots on
HG2 armor (30.88 down to 7.72, as the armor formula gives). Other guns were not fired.

- damage = (7.5 * sqrt(momentum) + 3 * (energy * 0.02)^0.75) * round multiplier.
- Players have 100 health. Head 1, chest 0.8, hands 0.5.
- Armor below its threshold lets 10 to 30% through. Thresholds: 20, 40, 40, 80, 120, 200.
- Most frangible has an armor value of -1000, so every armor stops it.

**Difficulty.** Damage players take / enemies take: Easy 0.1 / 1.5, Normal 0.35 / 1, Hard 1 / 0.35.
The table is full damage, so it is Hard for players. For Normal, divide the damage by 2.86.

**Unequal damage, fixed 2026-12-24, not released.** Bullets and melee on guests skipped that
setting, so on Normal guests took about 2.9 times the host's damage. They now use
`RemoteTarget.NativeScale`, as explosions did. Without a headset the game triples damage, so desktop
tests run at 1.05 on Normal and did not show the bug. The headset's 0.35 has not been seen in a game.

**Decided by the owner 2026-12-24: Normal for everything**, also between players (35% of the
table), except headshots between players, see below. This replaces Hard between players.

**Where a hit lands**, measured in the game the same day with 13 rounds from .32 to 7.62x51,
14 shots each, on another player's body:

- Head 1, upper chest 0.8, middle of the torso 0.35, feet 0.2. Hands 0.5.
- Every center hit matched the formula to 0.1 or so. Bullets stop inside the body.
- Near the edge (85% of the way out) some shots pass through and do about 20% less. Halfway out
  makes no difference. There is no bonus for the center.
- Enemies are also hurt by the energy a bullet loses in them. No center bonus was found in the
  code, but they were not measured.

**Headshots, decided by the owner 2026-12-24:** a bullet from a player to another player's head does
full damage (100%, before armor). Everything else stays on Normal, enemy headshots on players too.
The hit box and the shooter decide the scale, both in `RemoteHitbox` and for the host's own body,
which goes through `Player.ProjectileHit`. Helmets then matter most: face shields and helmets need
a place in the armor tiers.

### Armor

Decided by the owner 2026-12-24: body armor is extremely rare. Basic helmets may be common.

All protective items in the game's data. RF1, RF2 and RF3 are defined but no item uses them.

| Item | Covers | Protection | Rarity (proposed) |
| --- | --- | --- | --- |
| Hard Hat | top of head | HG1 soft | common |
| Light Helmet | top and back of head | HG1 soft | uncommon, all depths |
| Medium Eyepro, Operator Gas Mask | face | HG1 soft | uncommon |
| Medium Helmet | top and back of head | HG2 hard | rare, middle and deep |
| Face Shield | face | HG2 hard | not in raids |
| Operator Light Vest | chest and back | HG2 soft | about one per raid, deep |
| Operator Officer and Rifler Chest Rig | chest and back | HG2 soft | boss only |

- Enemies wear these too. Their body armor must not be lootable, or it is common again.
- **Vests take off at most 20%, decided by the owner 2026-12-24** (70% in the game). In a raid, use
  a minimum damage passthrough of 0.8 instead of 0.3 for `PlayerArmorDef_Kevlar_HG2`, which only the
  three vests use. The threshold of 40 and the 10 taken off after it stay. Outside raids nothing
  changes. Helmets keep the game's values.
- **Decided by the owner 2026-12-24:** vests may be brought in from the own stash. They stay extremely
  rare as raid loot and are lost on death like other gear.
- **Decided by the owner 2026-12-24:** helmets keep the game's values. The face is the weak spot, so
  face protection (Face Shield, Medium Eyepro, Operator Gas Mask) is what closes it.

**Where armor comes from in the game** (references in the base content file, 2026-12-24; the owner
has never seen the Face Shield, only the boss's gas mask):

| Item | Sources found |
| --- | --- |
| Hard Hat | loot in the first two levels, Maintenance loadout, engineers wear it |
| Light Helmet | loot from level 3 on, Fashion Meat shop, level 13 reward, some enemies |
| Medium Helmet | loot from level 3 on, Fashion Meat shop, level 18 reward, responders, boss |
| Medium Eyepro | level 18 reward, stronger responders wear it |
| Operator Gas Mask | boss, loot during a radiation leak |
| Operator Light Vest | level 29 reward |
| Officer and Rifler Chest Rigs | only in `LT_ChestRigMidArmor`, which nothing uses |
| Face Shield | none |

**Decided by the owner 2026-12-24: no Face Shield in raids**, whatever the rarities above say. Together
with a Medium Helmet it would close the face, the weak spot the owner wants.

### Player tags

**Decided by the owner 2026-12-24.** This replaces the band with cut-out letters from mock-ups 1 to 11.

- Every player has their name on the forehead, above the face, readable from any direction. It turns to
  each viewer and never goes past the shape of the head.
- Bold colored letters with a dark outline, no box and no band. The name is shown at every distance.
- Green (0,240,20) for the own squad, orange (255,140,0) for enemy players, red (255,25,25) for an enemy
  player who damaged the own squad in the last 2 minutes. The outline keeps one shade readable on any gear.
- No tags on NPCs and never through walls.

**Green is built** (`NameTag`) in the working copy, not released, not tried in a headset. It can be turned off
in the options and on the wrist menu. In pictures at about a headset's sharpness the name reads to 30 feet, is
soft at 40 and a blur at 60. It was checked on tan, yellow and white too. Orange and red come with raid mode.

Open: orange and red are hard to tell apart for color-blind players. Proposed: an option for other colors,
and a mark beside a red name.

**Red timer.** Per attacker and per damaged squad. The host applies all damage and knows who did it
(`RemoteTarget.LastAttacker`), so it keeps the time of the last hit and tells the squad when a player
turns red. Every new hit starts the 2 minutes again. Bullets, melee and explosives count, also when
the armor stops most of it. Only that player turns red, not their squad. The time must move along
when the host changes. Damage within a squad never changes a color.

### Crouching and going prone

Asked for by the owner 2026-12-24, for normal co-op too: the body never goes under the floor when the headset
is low, and a prone player can roll on a side or the back to reach gear. **Pose C, lying flat, chosen by
The owner.** Built in the working copy, not released, not tried in a headset.

- `Posture` works the body out from the head alone. The player's own game and the others' use the same
  code, so belt, rig and pack are in the same place for everybody.
- Down to 0.72 m of head height the body folds. Lower, it lies flat behind the head, and gets up over 0.82 m.
- Turning the head on a side or face up rolls the body with it. Turns under 20 degrees and looking around
  do not move it. Looking at the belt from the back keeps the body on its back.
- The hit area lies down with it, on the host's own body too. Chest and feet take their usual shares.
- The head stays where the real one is. Its hidden neck end can be up to 0.08 m under the floor.
- The height bug (under 0.3 m was sent as 1.65 m) is fixed.

## First outline (older)

1. Host picks **Raid** on the station, then a time limit and solo or teams of 2.
2. One facility level with separate start rooms.
3. Raid clock. Anyone inside at the end is lost.
4. Leaving alone through the normal exit, back to the own Hub with carried gear.
5. Death: carried gear drops as loot for the others. The dead player returns to the Hub.
6. End screen: who got out, kills and what was carried out.

Save each player's gear once at the start and settle it once at the end, so a crash or
a lost connection neither copies nor deletes items by accident.

## Loot (proposal, numbers untested)

Starts from Facility Shuffle's gear tiers 1 to 5 (`GearRanks.cs`): 58 guns with their
magazines and ammunition. Each room uses the odds of its depth. Facility Shuffle sets one
gear tier for a whole level today, so this has to become a choice per room.

| Gear tier | Example | Top | Middle | Deep |
| --- | --- | --- | --- | --- |
| 1 | derringers, single shots | 55% | 15% | 0% |
| 2 | M1911A1, coach gun | 35% | 30% | 10% |
| 3 | G17, pump shotguns, M24 | 9% | 35% | 30% |
| 4 | AKM, M4A1, P90 | 1% | 17% | 40% |
| 5 | SCAR, USAS-12 | 0% | 3% | 20% |

- **Hot rooms**: one per facility section, rolled one gear tier higher, guarded, known on the map.
- **Ammunition** follows the gun it is found with. Loose ammunition uses the same odds, so
  armor-piercing is mostly deep.
- **Not ranked yet**: armor, packs, medical items, melee, attachments, blueprints, coins.
  Armor matters most, since it decides fights between players.
- **Enemies** carry gear of their depth, so a fight pays about as well as a search.
- **Loot seed**: rolled by the host for each raid and separate from the map seed, so a known
  map does not give away its loot.
- **Fixed amount per raid**, not per player. Loot does not refill.
- Raid loot goes to the same stash as co-op, so deep loot also speeds up co-op progress.

## Terminal ammunition

Decided by the owner 2026-12-24: frangible comes only from terminals, and only the small
derringers get better rounds there.

In a raid the raid chooses the round, for everybody and whether or not Conventional
Dispenser Ammo is installed. Outside raids that mod works as before.

| Gun put in the terminal | Round |
| --- | --- |
| Sharps Pepperbox (.22 Short), HS22 (.22 WMR), S9R (.32 ACP), Model 95 (.41 Short) | Standard lead or FMJ |
| Everything else, all loose magazines, and the Model 6, COP, Double Down and PK1 derringers | Frangible |

- **Frangible elsewhere**: all 30 frangible rounds have incidence 0, so random loot does not
  pick them. In the base file only `LootGroup_Level*` groups name them, which look like the
  level-up rewards (`ExperienceManager.AwardExperience`). Turn those off during a raid.
  Found guns and enemies' guns still have to be checked in the game for what is loaded.
- The terminal chooses by caliber today (`TryGetFrangibleRound(RoundTypeDef)`). Choosing by
  gun means also looking at the selected gun.
- **Small leak, accepted**: .22 Short also fits the R10/22 and Blondie, .32 ACP the Skorpion
  vz. 61 and PPC. Moving a derringer load of plain rounds by hand is slow. No locking needed.
- Ammunition from the own stash is not changed.
- How frangible does against armor and flesh has not been measured.

## Matchmaking, built 2026-12-25

Code: `PresencePlugin.Matchmaking.cs`, `PoseSession.Match.cs`, `RaidMods.cs`, `Core/MotionCheck.cs`.

- The facility screen has three modes: PvE, PvP online and PvP in your room.
- PvP online looks for waiting rooms on Epic (`open` = 3), joins the fullest, or opens one. Two hosts who wait alone
  look again every six seconds, and the one with the later lobby name goes to the other.
- The host's own room is squad 1. Up to two strangers become squads 2 and 3, because the map has three starts. The raid begins
  when those are filled or the time is up. Bots start where no squad does.
- Late joining is off. A room made only for the raid closes after it. A room of friends goes back to what it was.
- Message 99: guests report mods that are not known, the host reports the time left and who the strangers are.
- A stranger with a changed mod could come back to the room of friends they were in, since they know its code. Host again for a new one.
- Two rooms of friends can meet (0.26.0, protocol 95). The smaller room goes, or the one with the later lobby name. Its host
  tells the guests with message 100: the other room, a random mark, how many they are, and the code of the room they meet in
  afterwards. The guests go first, the host last. In the other room everybody reports the mark with message 99. The raid waits
  until each group is complete, and a group that is not after 45 s has to leave. One mark is one squad, and its members do not mute each other.
- After the raid the old host opens a room with that code, and the friends look for it every 8 s for up to 20 minutes.

### Cheating

| Cheat | What happens |
| --- | --- |
| Unknown mods | The own game refuses to look for players, and the host puts out who reports one or nothing for 10 s |
| Health, damage dealt | The host keeps both. A guest only sends where the barrel points |
| Fire rate | At most 40 shots a second, muzzle within 2 m of the head, no shooting through walls next to the player |
| Flying across the map | Three impossible moves (over 25 m at once or 20 m/s for 4 s) end the raid for that guest |
| A changed copy of this mod, a changed save, seeing through walls | Not noticed |
| A cheating host | Not noticed. The host's game decides everything |

Only a server that no player runs could fix the last two rows, see Dedicated servers. Easy Anti-Cheat is made for the
game's own developer to build in, and this is a mod of somebody else's game.

## 12 players: one mixed map (chosen; one lane built)

Asked for by the owner 2026-12-24: one map, with the facilities divided across it. This replaces
the earlier claim that a joined map is not realistic. Finished levels cannot be joined, but
one level can probably be laid out from several facilities' rooms. Read from the game's
class and field names only, nothing has been run:

- `Cell.hallTileset`: every hallway cell carries its own style.
- `GridLevelGenerator.FixHallTransitions` and `HallwayTileset.compatibilityID`: the game
  already handles different hallway styles in one level.
- `LevelLayout.rooms` is one list of `RoomPlan`. Each facility's creator holds its own room
  pools. Facility Shuffle already adds rooms with `LevelLayoutUtils.InjectRoom`.
- Fog, particles, sound and area belong to the hallway style or room, not only the level.

Plan: our own `LevelLayoutCreator`, three lanes of tier 1, then tier 2, then tier 3, with
cross hallways between lanes. Every PC builds the same map from the seed.

    Tier 1   Upper Reach  -  Infected     -  Upper Reach     squads start here
                 |              |               |
    Tier 2   Offices      -  Warehouses   -  Offices
                 |              |               |
    Tier 3   Habs         -  Stilts       -  Habs            best loot

To find out:

- Do all facilities share `LevelProfile.cellSize`? If not, their rooms do not fit one grid.
- Do tilesets with different `compatibilityID` join, or is a connecting room needed?
- Load time, memory and VR frame rate. Facility Shuffle's largest measured map is 9200,
  and nine normal-size facilities are about 26000. Start with three small ones.
- `FacilitySpawnRoom` is a singleton. Other squads' start rooms need our own spawning.
- Habs, Warehouses and Stilts have special layouts (layers, tall rooms) to copy in part.
- Enemies, loot and alarms use one level's tables. Pick them by room instead.

### One lane, built 2026-12-24

`src/Plugin/RaidMap.cs` joins finished plans instead of making new ones. Each facility's own
creator plans its part, the parts are moved side by side, and a hallway joins the exit of one
to the entrance of the next. The game itself builds a door where hallway styles meet. Each
creator then fills only its own part, with its own loot table, enemies, machines and doors.
Nothing in the co-op mod calls it yet. `tests/CheckRaidMap.ps1` builds maps in the game.

Four maps, desktop, one player, 640x360:

| Map | Rooms | NPCs | Load |
|---|---|---|---|
| Upper Reach, Offices, Habs | 70 | 82 | 16-17 s |
| Upper Reach, Warehouses, Stilts | 63 | 61 | 23 s |
| Upper Reach, Offices, Stilts | 58 | 67 | 33 s |
| Upper Reach, Warehouses, Habs | 74 | 78 | 34 s |
| Upper Reach alone | 16 | 18 | 4-6 s |

- All rooms can be walked to from the start, except one spiral stair room in one map and
  parts of Stilts. Plain Stilts has the same gaps, because players climb there. Every joining hallway
  can be walked.
- Median frame 1.0 ms for Upper Reach alone, 2.3 ms for the first joined map. Physics adds
  about 2 ms on frames that run it. Memory grows by about 290 MB. Not measured in a headset.
- The furthest room is about 860 m on foot in the first map.
- An early reading of 14 ms was the test's own search for the level every frame.

Still missing: more lanes and crossings, special rooms (bonus exits; trapped shopkeepers came with 0.32.0, `RaidMode.Rescues.cs`), fog and
music per facility, alarms per facility, and shorter joining hallways. They are now straight
and up to about 100 m, which favors snipers.

### Hosting one map

One host can run it, since everybody has the same map loaded. The host still thinks for all
enemies, so far ones must sleep and each player is sent only nearby ones. That cuts the
17 Mbit/s estimated below. Migration is then needed only when the host leaves the raid or
vanishes. A dead host keeps hosting while watching. See Host migration below.

## Fallback: zones

Requested: 3 lanes with 3 tiers. Tier 1 is Upper Reach or Infected, tier 2 Offices or
Warehouses, tier 3 Habs or Stilts.

`Facility` and `FacilitySpawnRoom` are singletons and one `GridLevelGenerator` builds
one level, so a PC holds one level at a time. If the mixed map fails, each facility is its
own **zone** instead. A player loads only the zone they are in. The game's exits already lead to the
Hub, to the next level or to a side level.

Proposed layout, so squads meet:

    Tier 1   Upper Reach     Infected       Upper Reach     one squad starts in each
                  \          /      \          /
    Tier 2        Offices             Warehouses            2 zones, shared
                        \            /
    Tier 3            Habs or Stilts                        1 zone, everybody left

Three lanes that never touch would mean no fights between squads until tier 3 or at all.
Every tier has a way out to the Hub. Deeper tiers have better loot and harder enemies.

### Who hosts

- **Zone host**: one player inside a zone runs its enemies, doors and loot.
- **Raid leader**: keeps the clock and the list of who is where, alive or out. Small
  data that everybody has a copy of, so anybody can take over.
- One host for all 12 does not work: a PC cannot run a zone it has not loaded.

Upper bound from today's code: 300 bytes per enemy, 32 enemies, 20 updates a second is
about 1.5 Mbit/s for each guest, enemies only. One host for 11 guests would send 17
Mbit/s. A zone with 4 players sends 4.6 from its host. Send far enemies less often.

### Host migration

Needed all the time, not only when a host dies: a host who takes an exit loads another
zone and has to leave the old one behind.

1. Every zone has a named next host, picked by connection and frame rate.
2. The host keeps sending the next host what guests do not know: enemy health, armor,
   weapons and targets, spawner state, door and machine state, loose items and their owners.
3. Host leaves on purpose: hand over first, then load. Aim for under a second.
4. Host dies: their PC goes on hosting while they watch. Hand over if they leave.
5. Host vanishes: the next host takes over after about 3 s of silence with the last
   state. Enemies pause and nobody takes damage meanwhile.
6. A raised term number makes everybody ignore a former host that comes back.

Risk: guests hold enemies as views without a brain today. Turning a view into a real
enemy in the same pose, wounds and gear is the hardest part. Prove it first.

### Order

The small mixed map (Upper Reach, Offices, Habs) is built. Next: three lanes with crossings, then
step 1, skip step 2, and go on. With zones, follow all steps.

1. Handover of one zone between two PCs, enemies included.
2. Two zones with their own hosts, and players moving between them.
3. Raid rules: leaving alone, death, clock, gear settled once.
4. Raise the player limit from 4 to 12: wrist menu, relays, rewards, tests with
   simulated players.
5. Three tiers, then Find raid through Epic.

## Dedicated servers

Fairest: no host advantage and no migration. It needs an always-on PC running a full
copy of the game without a headset for every raid. Not tested, costs money, and running
copies of the game on rented machines needs a look at its license. Zones could move to
servers later, because a server is only another zone host.

## Limits

- The zone host's PC decides hits, loot and enemies. A cheating host cannot be stopped without
  servers of our own, which cost money. The host also has less delay than the others.
- Seeing where others are is needed to draw them, so a modified game could show it.
