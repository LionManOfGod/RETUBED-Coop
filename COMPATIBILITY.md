# Playing together with other mods

The rule: a mod keeps players apart only when their games would really show different things, and then the game says which mod or version it is.

| Mod | Who needs it | State |
|---|---|---|
| Facility Shuffle (separate) | Nobody | From 0.40.0 the built-in version takes over from a separate one of another version, so it no longer stops anybody from joining. In 0.39.0 it does: turn the separate mod off. Tested with a separate 1.16.0 |
| Sprint Bob, Hit Feedback, Quiet Facility, Conventional Dispenser Ammo (separate) | Nobody | Not part of the join check |
| Configurable Wrist Menus, ShoulderTweaks, NoIntros, GimmeABreak, Blueprint Indicators, TubeKit | Only who wants them | Not part of the join check |
| Flick Pull, Grenade Pin Bite | Only who wants them | Code read, no change needed. Not tried in the game |
| GRatta's Nuketown | Everybody | Shared from 0.40.0. Damage passes its test |
| GRatta's GameModes | Everybody | Shared from 0.40.0. A Gun Game and a Survival match pass their test |
| F45-Redux | Everybody, and each needs their own H3VR for it | Shared from 0.40.3. Pots, standees and cans break for everybody, and the guns on the tables come from the host. Two players on the Friendly 45 Range pass their test. Dents and paint on the steel targets are each player's own |
| DoomTubed | Only who wants it | One player only: monsters and doors are not shared. From 0.40.3 a room says so instead of taking everybody along. Code read, not tried in the game (no Doom WAD here) |

Everybody needs the same game version. From 0.49.3 two versions of Multiplayer can play together as long as their protocol and the number `Together` in `RoomBrowser.cs` are the same. The message says which of the two differs.

# Guns and gear between players

| What | State |
|---|---|
| Folding and collapsing stocks, guns that fold up, flip-up sights that are part of a gun | Up to 0.39.0 the others always see them unfolded. Shared since 0.40.0 for a gun in the hand. Tested for 0.40.3 with 14 guns: 13 look right, the USAS-12's stock did not move in the test |
| Folded guns in a holster or lying on the ground, folding sights that are put on a gun | Shared from 0.40.3, also after a hand-over. The game itself hides what hangs on the Pocket Sling, for its owner too |
| Rounds in a magazine in somebody's hand, or in the gun they hold | Reported 2026-12-26: looks empty until it is dropped. Every magazine was drawn without its rounds. Shared since 0.40.0. From 0.40.3 also for magazines in a pouch. Passes its test for both players |
| New melee weapons (sword, BrassKnuckles_Beat, BrassKnuckles_Meat, bayonets, cleaver, nightstick) | Reported 2026-12-26: no damage to be seen. A guest's blade left one small spot on an enemy instead of a cut as long as the blade. Written for 0.40.0. Damage and knocks pass their test, the marks have not been looked at. On each other: the damage arrived, but its mark was a dot sized for a bullet. Cuts, stabs and bruises now have their own marks |
| Loot in raids | Reported 2026-12-26: a thing that one player took still lay there for the other. Loot that loaded after the count was never shared (test raids: 190 things on the host, 205 and 211 on the guests). Fixed in 0.40.0: six test raids had the same count for every player |
| Laser traps, alarms, fuses, turrets and things that break | Reported 2026-12-26: a laser trap that the host shot stayed on for the guest. In Habs and Offices guests ignored all of these, because one moving part made the two PCs disagree. Fixed for 0.40.0. **Not tested yet** |
| Holographic sight on a gun (probably the EXPS3) | Reported 2026-12-26: neither player sees the dot. Cause not found. All ten reflex sights pass their test. Since 0.40.2 the game brings back a dot that is dark, missing or far off, and logs what was wrong ("[Sight]") |

To check before each release:
- in Habs and in Offices: the guest's log does not say "Host hardware differs", and a laser trap shot by either player is off for both
- hold up a loaded magazine: the other player sees its rounds, and the right ones after a different magazine
- a guest cuts an enemy with the sword and with a bayonet on a gun: both players see a long cut. Brass knuckles: the hit counts and dents
- hit another player with the sword, brass knuckles and a fist: a long cut, a hole, a wide bruise, seen by both
- a stab at a player with a bayonet on a gun counts as a stab, not as a blow ("[Knock] item=" lines)
- in any level: field machines only offer blueprints from the game's VendO list, never mustard, meat or money
- in a raid: guards that were switched off beyond 90 m walk on after they are switched on again
- with a real gun in the Hub: the guide says "Don't shoot me" and runs ("[Guide] Shot."), for the host's and a guest's bullets
- "[Claim] Watches 3 ways", and a guest's bullet that lands on the host is not paid for twice
- grab a downed friend, travel to another level and back, grab a downed friend again: the room stays open and the glove closes
- voices: normal speech on AlwaysOn is sent, a quiet room is not, words keep their start, a voice at 100% is twice as loud as in 0.39.0 (needs ears)
- with Knockback on for the victim: a hand pushes a player along, a light touch does not, a good punch moves them about half a meter
- with Heavy punches on enemies: a hand moves an enemy, 4 m/s knocks it down, not again for 4 s, the guide and off are unchanged, a guest's blow counts too
- melee damage grows with speed: a fist on a player about 5 at 2 m/s, 14 at 4, 25 at 6. Enemies the same way with Heavy punches on
- health comes back up to 20% in a raid, and by default elsewhere with healing on
- Bosses page: a toggle and six sliders that fit and keep their values; level N has its boss at 100%, also with a shuffled map order; all five fit in one level at 100% additional; how much that costs
- raid maps, 30 seeds: every section has its facility's own rooms, no bathrooms; with Stilts, the cavern has the second facility before and behind it, no way around it, and the alarm exit is behind it
- raid: one squad starts in the arrival cavern, lands on its feet there, and its door leads into the map
- guide test (`RETUBED_COOP_TRIAL_INVENTORY=guide`): "the guide's hand gives way"; with two players, both see the same hand held, and pulling moves him
- `-Raid walk`: every bot squad gets more than 12 m away from its start while no player is near
- a bot with an M4 and a double or wheel magazine (Pentamag) that dies does not close the room; bots no longer get such magazines
- in a raid: 4 map pieces (5 with a third squad, one more with Stilts), the same layout number for every player, all three exits and all five bot squads placed
- in a raid: "[Loot] Eligible generated items" is the same number for every player, and "still missing=0"
- fold a gun in the hand: the other player sees it fold, and unfold
- one player with an older separate Facility Shuffle that is on, one player without it: both can host and join
- a player with another Multiplayer version reads "another Multiplayer version"
