# Raid bots

Asked for by the owner 2026-12-24: NPCs with hands fill the raid spots without a player. Same
stats as the game's NPCs, other behavior: looting, using player weapons, squad behavior,
and different kinds with different tactics. See "State of the code" for what exists.
"Default" marks a choice by Claude that the owner can overrule.

## State of the code, 2026-12-24

Built: five squads, two of them per raid, hands and real guns drawn on every PC, own shirts, tags, team
numbers, fear, doors, calm squads closing in from both sides when one of them fights, the Stalker's ambush and
flight, dropped guns, the Hub switch. Code:
`RaidBots*.cs`, `TimmyBehavior.cs`, `BotGear.cs`, `BotTag.cs`. Test: `CheckOwnSaves.ps1 -Raid bots -RaidSeed 6 -Squad Timmy`.

Guns: spread, bullet speed, sound, round and magazine come from the gun itself. The game states no fire
rate. It follows from the moving parts, once per frame. `-Raid rates` fires every gun at 90 frames a second
and `assets/bots/rates.txt` holds the result. At 33 frames a second the same guns fire at less than half that rate.
On top of the gun's spread each bot adds the shaking of his own hands.

Since 0.32.0 one squad also visits normal levels: `RunSquads.cs`, `PresencePlugin.RunSquads.cs`. Test: `-Raid runs` and `-Raid solo`.

Since 0.33.0 each squad has a goal (`RaidBots.Goals.cs`, test `-Raid goals`): Timmies stray and run to a friend, Wardens guard a post
and hunt whoever they spot, Breakers run to shots within 85 m, Magpies steal valuables and leave through an exit, the Stalker picks
whoever is alone or badly hurt. In normal levels each squad that does not belong there comes with a chance of 25%, at most three in all.

Not built: better gear over time, flanking, waking squadmates, and squads
that are worked out roughly while far away. They sleep there instead. A gun cannot be pulled out
of a bot's hands. A backpack taken from a bot loses its decal.

## What the game gives us (read from its code)

| Needed | Already there | Missing |
| --- | --- | --- |
| Hands | `SosigHands`: two hands, aiming, reloading, catching, melee, dropping | They are not drawn. Items float |
| Weapons | `SosigBrain` looks for loose NPC weapons and picks them up | It cannot use player guns. NPC guns (`SosigGun`) are separate, simpler items |
| Squads | `SosigSquad`: a leader, followers, a new leader when one dies | Followers only follow. No plan |
| Enemies of each other | `ThreatFilter`: whoever has another team number is an enemy | Only three numbers are used. All players share one |
| Tactics | `SosigBehaviorCombat` has settings for movement, dodging, crouching, panic range | One style of fighting. No flanking or covering |
| Looting, exits, revives | Nothing | All of it |

## Design

- **Body**: a normal NPC with an existing stats profile, so health, armor and damage work as
  they do now. It wears player clothes, a rig and a pack, with the hands co-op already draws
  for other players placed on the gun.
- **Player weapons**: the bot holds a real player gun. A hidden `SosigGun` lets the NPC brain
  aim and time shots, set to that gun's fire rate, magazine size, round and range. Shots come
  from the gun's muzzle. When the bot falls, the real gun drops with the rounds left in it.
- **Teams**: every raid squad gets its own number, real players included. Bots then fight
  other squads and the guards without special cases.
- **Damage to players** follows the raid rules: 35%, headshots full.
- **Loot** is taken from the raid's fixed amount. A bot carries it, drops it when killed, and
  takes it out of the raid if it escapes. It upgrades its gun by gear tier.
- **Tags**: orange, red after they hurt the squad, as for players. Default: names start with
  "Bot".
- **Never in a squad with real players** (the owner 2026-12-24). Bots only come as whole enemy
  squads. A Hub switch turns them on or off.
- **Number of squads**: the map has three starts, so your squad meets up to two bot squads.
  More squads need more starts or a later arrival by train.

## Squads you can tell apart

The owner 2026-12-24: the difference has to be visible. Each squad has one look, one way to move
and one way to fight. Two different ones are drawn per raid. Timmies and the
Stalker are the owner's; the other squads are proposals by Claude. The shirts were approved by the owner 2026-12-24.

| Squad | Size | Look | Guns | How they fight |
| --- | --- | --- | --- | --- |
| **Timmies** | 3 or 4 | Yellow caps and hard hats, no vest, small sling packs | Pistols and a pump shotgun with the cheapest ordinary rounds | See below |
| Wardens | 3 | All dark, medium helmets with eye protection, racks | Rifles, one marksman | Slow and quiet. One watches the long hallway, two move |
| Breakers | 3 | Gas masks, work packs | Shotguns, SMGs | Fast through a door together, one goes around |
| Magpies | 2 | Green caps, big rifle bags | Whatever they found | Avoid fights, loot, leave early |
| **Stalker** | 1 | Dark, no decal seen from afar, short rifle bag | Quiet gun or blade | See below |

### Decals

The owner 2026-12-24: bots get custom decals like the players. They use the same system as
"My clothes" (`Clothes.cs`): shirt front and back, chest rig and backpack.

- One design per squad. Every Timmy has his own number and face, so they can be told apart.
- First samples, drawn by Claude for this mod: `docs/bot-decals` (`make.py`, `overview.png`).
  Approved by the owner 2026-12-24.
- They ship inside the mod, so nothing is sent over the network, only the squad and number.
- The front, rig and backpack show the emblem, the back the emblem with the name.
- A bot's gear keeps the decal after it falls. A player who wears it shows the own custom
  outfit instead, if there is one (the owner 2026-12-24).

### Everybody is different

Built (the owner 2026-12-25). `RaidBots.Kinds.cs` gives each member all seven of the game's stats, from 1 to 10, and a kit.
Fear is how many seconds he runs after a hit. Health is the same for all.

| Bot | Speed | Strength | Senses | Reflex | Aim | Grit | Nerve | Fear | Guns | Wears |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Timmy 1, bossy | 4 | 3 | 3 | 2 | 2 | 2 | 2 | 5 | Glock 17, 9 mm FMJ | Big helmet, long rifle bag |
| Timmy 2, cheerful | 5 | 2 | 2 | 3 | 1 | 5 | 4 | 2 | Model 37 Stakeout, short No. 4 buck | Yellow cap, food bag |
| Timmy 3, complains | 2 | 4 | 2 | 1 | 2 | 1 | 3 | 4 | Hi-Point .380, FMJ | Hard hat, work pack |
| Timmy 4, jumpy | 7 | 1 | 8 | 7 | 1 | 1 | 1 | 8 | PPC .32 ACP, FMJ | Glasses, sling pack |
| Warden 1, leader | 5 | 5 | 7 | 6 | 8 | 6 | 9 | 0 | SCAR-L, M4A1 | Helmet, sling |
| Warden 2, bored | 3 | 5 | 4 | 3 | 8 | 8 | 10 | 0 | AKM, AK-74 | Gray cap, sling pack |
| Warden 3, by the book | 5 | 4 | 9 | 6 | 6 | 5 | 7 | 0 | M4A1, short SCAR-L | Light helmet, rack |
| Breaker 1, loud | 8 | 7 | 3 | 6 | 3 | 7 | 10 | 0 | P90 | Gas mask |
| Breaker 2, laughs | 6 | 6 | 4 | 5 | 5 | 10 | 9 | 0 | Sterling | Gas mask, bandito pack |
| Breaker 3, slow and deep | 3 | 10 | 5 | 3 | 7 | 9 | 10 | 0 | Two of the M4A1, short SCAR-L or AKM | Operator mask, work pack |
| Magpie 1, greedy | 5 | 4 | 7 | 5 | 5 | 4 | 5 | 3 | P90, short SCAR-L | Green cap, work pack |
| Magpie 2, nervous | 8 | 2 | 6 | 7 | 3 | 2 | 1 | 7 | vz. 61, Sterling Mk7 | Gray cap, food bag |
| Stalker | 8 | 5 | 9 | 8 | 8 | 3 | 6 | 0 | vz. 61, vz. 68, Sterling Mk5 | Gray cap, short rifle bag |

### Next to a level 1 guard

SoSec Guard T0: speed 2, strength 3, senses 2, reflex 2, aim 1, grit 3, nerve 2, a .357 revolver with 6 rounds and a shot every
0.7 to 0.9 s. The owner 2026-12-26: the Timmies had too good guns, so each has one plain gun that fires once per pull
(`BotGear.Plain`). The game has no Shockwave; the Stakeout is its only short pump shotgun.

### Breaker 1's last joke

He drops an M67 with the pin out when he dies (the owner 2026-12-25). The game's own fuse burns, it hurts his friends too, and a quick
player can throw it away. It counts as his.

### Breaker 2 throws grenades

One every 3.5 to 6.5 s while the squad knows where somebody is, and up to 12 s after it lost him. He throws 4.5 to 24 m, only
where the arc is free and no friend stands within 2 m. He uses every grenade that tears or blasts, burns 3 s or longer and does
not go off on touch: M67, M111, Mk2 and the tech frag. He keeps his gun in his hands, so there is no throwing motion.

### Breaker 3 has two guns

The same gun in each hand, with the biggest single magazine it takes: 50 rounds for the M4A1 and the short SCAR-L, 40 for the AKM.
The game fires only one hand's gun and would put one away to reload. TwinGuns fires the other along with it and reloads both
together, which takes 1.7 times as long. Both guns can be picked up when he is dead.

### Everybody avoids grenades

GrenadeSense: any enemy who fights and sees a burning grenade within 9 m, or has one within 3.5 m, runs from it after 0.3 to
0.8 s, best behind something. It does not matter who threw it. This holds in the facility mode too.

### The Stalker is silent

Nobody hears his steps (the owner 2026-12-25). The doors he opens are silent too: the button, the motor, and when they close by
themselves. Once somebody else uses such a door, it sounds again. His shots and his voice are heard as before.
The host marks a quiet door with a third flag in message 10, so the network protocol is 98.

### Timmies

Decided by the owner:

- 3 or 4 members, poor armor at the start, fully automatic guns with frangible rounds.
- Terrible aim, long fast bursts.
- Easily frightened. They scurry around.
- They post up on doors and breach slowly.

How, with the game's own settings (`SosigStatEffects`, unverified in play):

- Health stays that of a normal NPC. Coordination (aim) and Nerve (fear) go to the lowest level.
- Bursts of 10 to 25 rounds with short pauses, so they reload often, crouched behind something.
- A near miss suppresses them. A hit, or a fallen friend, makes them run (`SosigBehaviorFlee`)
  for about 5 seconds, often in different directions. Then they gather at the leader again.
- **Doors**: two stand left and right of it, the others behind. They wait 3 to 6 seconds, one
  opens it, they wait again, then go in one at a time, each checking a corner. Noise from the
  other side makes them step back and shoot at the door.
- They pick up better armor and helmets they find, so late Timmies look less poor.
- They use their frangible rounds until empty, then whatever they looted.

### Stalker

The owner 2026-12-24: tries to ambush at a good moment and flees when spotted.

- Alone. Follows the nearest squad at 20 to 40 m, out of sight, around corners.
- A good moment: the target looks away and is reloading, looting, hurt, alone or in a fight.
- Strikes from behind with a few shots or a blade, then leaves by another way.
- **Spotted** means a player looks at it within a narrow angle, with a clear line of sight,
  for about half a second. Then it runs, breaks the line of sight and starts over elsewhere.
- Cornered, it fights.

## Squad plan

The leader picks one goal at a time: loot nearby rooms, a hot room, the boss, help a fallen
squadmate, or an exit. Goals depend on health, ammunition, loot and time. In a fight one half
shoots while the other moves, one goes around through another of the three ways, and the
squad falls back when half of it is down. They only know what one of them saw or heard.

## Cost

All bots run on the host. Enemies far from players sleep today, and bots spread over the map
would wake them. Default: a bot squad more than 90 m from every real player is worked out
roughly (moves, loots, wins or loses fights) and becomes real when somebody gets close.
The co-op limit of 4 real players does not limit bots.

## Order

1. Squad team numbers, and one bot with visible hands that fires, reloads and drops a player
   gun. Shown on both PCs. This is the uncertain part.
2. Looting, goals and exits, with a squad of bots.
3. The Timmies first, with fear and doors. Then the other squads, flanking, waking squadmates.
4. Far squads worked out roughly, two bot squads per raid, the Hub switch, frame time measured.
