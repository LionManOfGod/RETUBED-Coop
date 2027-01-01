# H3VR2 RETUBED Multiplayer remaining work

The first release targets two friends on separate PCs. Design and test capacity for four. Keep the host in charge of the session, use LAN or private internet rooms without port forwarding, and require no paid server. [Architecture](Architecture.md) describes the protocol and implementation. [README](../README.md) covers installation and lab commands.

**How to read this list** — Open means a feature or failure case still needs implementation. Verify means the code exists but the specified evidence is missing. A desktop trial proves only its scripted path. Check off an item when its acceptance test passes and record the build and evidence. The numbers indicate order within each workstream.

Start with the [actionable work checklist](Work-checklist.md). Each row has one primary session and a pass condition. These headings retain the full workstream criteria and prior evidence.

## Facility screen and individual loadouts

This is the new scope of C4.11 for campaign and raids, replacing the old shared kit choice. Keep the row open until the screen flow and individual equipment are verified together.

- [ ] Campaign host sees **Bosses**, **Destructible doors**, **Better guns at exits**, **Guaranteed shopkeepers**, **Difficulty** and **Friendly fire**. Enabling Bosses automatically enables Destructible doors.
- [ ] Include the six existing Facility Shuffle controls on the campaign page. Use **Shuffle map order**, **Difficulty follows progress**, **Better loot chances**, **Gun rooms**, **New blueprints only** and **Keep taking blueprints**. Reuse the VendOS settings and keep the configuration menu consistent. Put **Continue** at the bottom.
- [ ] **New blueprints only** excludes only items already unlocked by **every** player, counting uploads and XP unlocks. If anyone in the lobby or match still needs a blueprint, it remains eligible regardless of squad. Ignore bots and dedicated server profiles. Test a blueprint known only to a guest, one known only to the host and a shared unlock against a fully unknown control. **Keep taking blueprints** leaves the machine unlocked after a chip is taken. Test both settings independently and together, including the one-chip lock when disabled. Verify matching stock for everyone without modifying upload sharing.
- [ ] Raid hosts can customize only settings that affect PvE or lobby PvP. Keep the existing raid loot rules and omit loot options, campaign progression and settings that have no effect in raids. Online PvP locks applicable raid settings to the all-on defaults. Switching modes must not leak campaign choices into raid defaults.
- [ ] **Continue** opens **Select loadout**. Keep the launch lever unavailable until the host selects a loadout. Verify back navigation and switching modes do not bypass this requirement.
- [ ] Guests always see **Select loadout** directly. Each guest starts on **Scavenger** and receives that standard loadout if they do nothing. Choosing a different kit changes only that player's selection. Guests never need to confirm a default to let the host launch.
- [ ] Test separate free and paid choices, an unaffordable kit, cancellation and reconnect. Each player pays only for their own selection. Verify no stale charges or extra kits after a retry. Record the host and guest screens and actual starting items on both PCs.

## Current scope

Sandbox (S1) and both ranges are on hold at the user's request. Continue
campaign co-op, multiplayer and recovery. Keep the range requirements
listed for later. Defer the Range checks session and the range portions
of shared playtests. Counts below describe the full release plan.

Normal play uses each player's own save. Stash withdrawal, trading and
stash sales remain in the lab scripts only. Players hand items over in
person. Trade and stash results below apply to the lab paths. The Combined
restart scenario uses a direct handover for normal play.

## Version 0.57.2

[Recovery checks](Test-history.md#downed-return-after-layout-refusal) cover a downed guest returning to Habs, refusal of a mismatched layout and refusal of a substitute guest on a pending travel save. Physical station checks and internet testing remain open.

## Version 0.31.0 (protocol 99)

| Change | Still to check |
| --- | --- |
| Sprint Bob replaces the stick's sprint (0.31.1) | How it feels in the headset |
| Five extra mods inside this one | The switches by hand in the headset, and one player with a separate mod beside one with the built-in one |

## Version 0.30.1 (protocol 99)

| Change | Still to check |
| --- | --- |
| RETUBED 0.3.2 with game build v200609 | A headset raid for both players, and internet play |
| Fewer long frames in raids, for host and guest | How smooth it feels in the headset |
| Recorded voices go through the game's sound, voice chat follows its volume | How loud they are |
| Loot that a guest wears or carries counts for the host's orders | A real walk out with loot |

## Version 0.30.0 (protocol 99)

| Change | Still to check |
| --- | --- |
| Guests see wounds and mustard on enemies | Real shots, stabs and blows from both sides, long fights, a guest who joins after the shooting (earlier wounds are missing) |
| The guide shows wounds and bleeds | The same, and how long he should stay hurt |

## Version 0.27.0 (protocol 96)

| Change | Still to check |
| --- | --- |
| The guide flees, jumps over a railing and hides | A real shot, stab and punch, that high fives never scare him, and how his voice sounds in the headset |

## Version 0.26.0 (protocol 95)

| Change | Still to check |
| --- | --- |
| Groups of friends meet in PvP online | Two full pairs, three against one, a friend who leaves on the way, real houses |

## Version 0.25.0 (protocol 94)

| Change | Still to check |
| --- | --- |
| Resting items are repeated less often, and vanish at once when stored | Real play with much loot, and a player who joins late |
| Far enemies are sent less often | Whether an enemy over 35 m away moves evenly through a scope |

## Version 0.24.0 (protocol 93)

| Change | Still to check |
| --- | --- |
| Raid modes PvE, PvP online and PvP in your room | Real players in different houses, three and four players, two friends against a stranger |
| Only known mods in PvP online | A real unknown mod, and the message on the screen in a headset |
| Guests who fly across the map are put out | Whether teleport movement or a bad connection is ever taken for cheating |

## Version 0.23.0 (protocol 92)

| Change | Still to check |
| --- | --- |
| Empty bytes left out of bundled messages | A real internet connection between two houses |
| Fewer messages for far drones | Whether far drones look smooth in a headset |

## Version 0.22.0 (protocol 91)

| Change | Still to check |
| --- | --- |
| Get back removes the other player's copy | Guns with attachments in real play, and taking an item back after the other player left and returned |
| Nothing lost in a raid with enemy squads can be had back | A raid with two real squads |

Known gap: if a friend borrows an item and loses it to an enemy in a raid, the owner can still get it back, and the enemy keeps theirs.

## Version 0.21.0 (protocol 90)

| Change | Still to check |
| --- | --- |
| Smaller enemy and drone messages | How enemies aim and move in a headset |
| A guest's own item stays in their hand in a run, whatever the host says | A host that really lies in a run. The Hub has a test for it. |

## Version 0.20.0 (protocol 89)

In the code. Desktop test games passed.

| Change | Still to check |
| --- | --- |
| The game's ray on the mod's menus | Pointing and selecting with real controllers, from near and far |
| Bundled messages and smaller finger poses | A real internet connection between two houses, three or more players |

## Version 0.19.0 (protocol 88)

In the code. Desktop test games passed.

| Change | Still to check |
| --- | --- |
| Sharing panel beside each vendo | Pressing it in a headset, and whether it is in the way there |

## Version 0.18.0 (protocol 87)

In the code. Desktop test games passed, also over a simulated bad connection.

| Change | Still to check |
| --- | --- |
| Even movement of players and enemies | How it looks and feels in a headset, over a real internet connection |
| Guest shots at moving enemies | Hitting running enemies from two houses. Punches and blades are not corrected |
| The game's own vendo for each friend | Pressing it in a headset, filling magazines on its shelf, recycling a real item in it |
| Less traffic for things that stand still | A run with four players |

## Version 0.17.0 (protocol 86)

In the code. Desktop test games passed.

| Change | Still to check |
| --- | --- |
| [Stash and vendo for each player](Player-stations.md) | In a headset: taking and storing by hand. Three or more players. Losing the connection in the middle of a change |
| Permissions and friends | Two PCs in different houses |
| Longer landing and ladder | Walking it and climbing the ladder in a headset |
| Shared upgrades | A stash that shrinks when the other player leaves, with things on the extra page |
| Countdowns | Whether the text is comfortable to read |

## Version 0.16.0 (protocol 85)

In the code. Desktop test games passed.

| Change | Still to check |
| --- | --- |
| Co-op settings beside the multiplayer screen | Pressing the switches in a headset, and whether the angle is comfortable |
| The question before the first join | In a headset |
| Raid on the facility's screen | Pressing the card with the laser and pulling the real lever |
| Get back | Several items, and guns with attachments |

## Version 0.15.0 (protocol 84)

In the code. Desktop test games passed.

| Change | Still to check |
| --- | --- |
| Your own body in first person | In a headset: its place under the head, crouching, lying down, and gear on it |
| The guide's hands, punch and shirt | By eye, and grabbing the shirt with a real hand |
| Recorded voices | Real recordings: loudness, and how often each moment plays |
| Voice booth page | A real phone and a headset browser, and sending the file from them |

## Version 0.14.0 (protocol 83)

In the code. Desktop test games passed. Check each one on two PCs with headsets.

| Change | Still to check |
| --- | --- |
| Intermission: everybody stays at the scoreboard until the host continues | Reading the scoreboards, walking about, voice, saving and leaving alone |
| Raid mode, see [Raid mode](Raid-mode.md) | The boss card exit, looting downed players, revives in a squad, coming back after a disconnect, more than two players |
| Bot squads, see [Raid bots](Raid-bots.md) | Real gunfights with each squad, and frame rate |
| Leaving a level no longer freezes for about 9 seconds | The black screen in a headset |
| Name tags, player names and going prone | By eye |
| Joining while the host is between levels | A slow PC |

Missing: the final scoreboards after an extraction or a wipe still move on by themselves.

## Known sync gaps

The December 22, 2026 comparison of the 0.4.1 source with game build 200599
found eight systems that each computer ran alone. Protocol 75 now shares all
eight. [Paired desktop trials](Test-history.md#protocol-75-sync-gaps) passed
for each one. The tasks stay open until two PCs with headsets confirm them.

| Order | System | What is shared now | Still to check | Task |
| --- | --- | --- | --- | --- |
| 1 | Security alarms | An alarm from either player starts once on the host. Everyone gets its siren and timer. The host's responders are the only ones. | Responders and a second alarm in live play | A1.03 |
| 2 | Laser grids and security power | The host owns fuses, emitters and the time a grid is disabled. A pulled fuse becomes one shared item. | A rejoin after a fuse is pulled | A1.06 |
| 3 | Turrets | The host aims and fires. Guests see its heading, shots and disabled time. | Shots at a guest, and cleansing an infected turret | A1.07 |
| 4 | Revolvers, bolt-action and break-action guns | A guest can take, open, load, close and fire them. Every chamber is saved for reconnects and extraction. This game build has no airguns. | Reload by feel, and handing one back | G3.03, G3.08 |
| 5 | Breakable objects | Props, wall machines and nanite growth break once for everyone. Fuel cells, jerry cans and similar cans are shared items that shatter for both players. | Damage from each explosion | C3.04 |
| 6 | Bags and containers | Items in cases and crates have one host copy, and lids open for both players. Packs, weapons and hats dropped by enemies are shared. A guest empties a held pack with the trigger. | Guests cannot store a pack or put items into one | G1.07 |
| 7 | Guest items in the Hub | An item a guest puts down becomes one shared item. It returns to the guest as it is now unless somebody keeps it. | The item is not shown to others while still in the guest's hand | G1.06 |
| 8 | Gravity and time storms | Guests follow the host's strength and speed. | Three full bursts of each type | C3.05 |

Checked and covered: poses, voice, pings, enemies, hostile drones, generated
loose loot, magazine-fed guns and the Model 37, grenades, capsules, money, sealed
boxes, doors, card and coin locks, shops, ATMs, vending stock, work orders,
health, revival, travel and rewards. The sections below list what still
needs two PCs or headsets.

Earlier versions of this list counted melee as covered. That was wrong for
guests. Since 0.7.0 a guest holds real items locally, and their punches and
weapons did not hurt enemies until 0.8.0.

## Version 0.8.0 (protocol 78)

These changes are in the code. Check each one on two PCs with headsets.

| Change | Still to check |
| --- | --- |
| Guest punches and melee weapons hurt enemies | Damage, cuts and shove with several weapons and bare hands |
| Grabbing a fallen body anywhere | Grabbing by feel |
| A downed player sees their own body | Its position from the fallen player's view |
| Players bump into each other | Doorways and tight rooms, with no one thrown around |
| Wounds on teammates and in the guest's wrist menu | Placement of the marks, including over clothes |
| The guide in the Hub | Waving with real hands, taking the shirt out of the air, waking him with fists and weapons, shots and cuts, and his recorded voice |
| Custom clothes, and outfits on rigs and backpacks | Other rigs, vests and packs, four players at once, a slow connection, and a mirror |
| Relayed speech, hit, impact, handling, shot and reload sounds | Volume and position on both PCs, and that menu sounds stay private |
| Slide or bolt movement and muzzle flash | Several gun types |
| Respawner burst and sound on arrival | Joining and each new level |
| Guests choose independently with Scavenger selected by default | A free pick, a paid pick and a guest who cannot pay |
| Grabbing dropped packs and pulling packs or hats off enemies | Each pack and hat type |
| Taking an item from the other player's hand | No duplicate or loss, and holstered and worn items stay put |
| Held items are solid to the other player's items | Contact while both players move |
| Hub characters follow the host's movements (packet 77) | Punching, cutting and shoving them, and talking to one while the host moves it |

## Version 0.13.0 (protocol 82)

Desktop pairs passed for these, except where noted. Check each one on two PCs with headsets.

| Change | Still to check |
| --- | --- |
| Dragging, carrying and throwing a downed teammate | Weight and grip by feel, with one and both hands, stairs, doorways and two carriers |
| Falling when downed | How far bullets, blasts and melee throw the body, and the thud |
| Stars over a downed player | Size and place, and one or two fewer with each blow |
| The downed player's view follows their body | Not tried over a distance yet. Comfort, ledges and doorways |
| Blunt hits wake a downed teammate | How many punches feel right, and gun butts |
| Uploaded and shared blueprints reach everybody's save | Uploading a real chip, and the button by hand |
| Strapped items stay on the ground while you are down | Not tried yet with a strapped item |
| Healing stops at the host's limit | The new slider by hand |
| Wound marks fade with healing | How it looks on a teammate and on your own figure |

## Version 0.12.0 (protocol 81)

Desktop pairs passed for all of these. Check each one on two PCs with headsets.

| Change | Still to check |
| --- | --- |
| Joining a running level for the first time | A crowded level, a third player, a real internet connection, and the room code in the wrist menu |
| Enemies' footsteps for guests | Volume and distance by ear |
| A guest who leans on an enemy pushes it | By feel, with hands and long weapons, on standing and limp enemies |
| Ammo terminal levers move for both players | Both players at the machine at once |

## Version 0.11.0 (protocol 80)

Desktop pairs passed for all of these. Check each one on two PCs with headsets.

| Change | Still to check |
| --- | --- |
| Voices across the whole map, muffled behind walls and doors | Loudness of real speech far away and through a closed door |
| Voice playback without holes | Clear speech over a real connection |
| Players squeezed out of the respawner | Joining, each new level, and somebody who walks off at once |
| Footsteps and the hopping lower body | Walking, sprinting, crouching and stairs |

## Version 0.10.0 (protocol 80)

Desktop pairs passed for all of these. Check each one on two PCs with headsets.

| Change | Still to check |
| --- | --- |
| Shelf buying, base upgrades and the raised stash level | A guest with a lower and a higher level than the host |
| A guest's falling gun, catching it again, and the open menu | By feel, with several guns |
| Punches, stabs and slashes between players | Damage and knockback of real swings |
| Hands that stop at hands and bodies | High fives, and grabbing things right beside the other player |
| Shared ammo terminal | Filling magazines from both players |
| Pouches, loose rounds and enemies' melee weapons | Placement on several belts and rigs |
| Healing at the host's rate | Rate 0 and a downed player |

## Differences from solo

A December 23, 2026 review compared guest controls with game build 200599.
Protocols 76 and 77 fix the causes below. Desktop trials cover them on one PC. The
tasks stay open until somebody plays them on headsets.

| What a guest noticed | Now | Task |
| --- | --- | --- |
| Packs could only be emptied with the trigger | The guest holds the real pack | G1.08 |
| Loose loot was a picture of the host's item | The guest holds the real item | G1.09 |
| Magazines, slides, bolts, cylinders and rounds used trigger gestures | Native controls in facilities and the Hub | G3.09 |
| Only some accessories could be fitted or removed | Every accessory | G3.10 |
| Items snapped to a pocket within 14 cm. Two hip slots existed without a holster | Native storage | G1.11 |
| Shared items had to be within 25 cm | The 5 m distance grab | G1.12 |
| Own gear dropped in a facility was invisible to others | It is shared once put down | G1.10 |
| The extraction grid pulled in a held item after 0.55 s | Placed by hand | E1.08 |
| A matching keycard slid itself in | Slid by hand | E1.09 |
| Door buttons gave a guest no click or spark, and shots at them did nothing | Both work | E1.10 |
| Explosions used stand-in sparks and sound | The game's own effects | A1.08 |
| Coins, capsules, grenades, bought boxes and fuel cells stayed with the host | The guest holds the real one. The host repeats what it does to the level | G1.09 |
| A guest arrived in a run without the gear they carried in the Hub | It comes along | G1.09 |
| Guests started with the free loadout | Replace the shared 0.8.0 kit choice with independent selections and a Scavenger default | C4.11 |

### Version 0.9.0 (protocol 79)

Desktop trials on one PC cover these. Check each one on two PCs with headsets.

| Change | Still to check |
| --- | --- |
| Both players can hold and work one gun | The 25 cm slip distance, and aiming by feel |
| Taking holstered and worn gear | Each holster, pack and hat, and stacks such as coins |
| Guest shoves on enemies follow the game's physics | Several weapons |
| Players get knocked back by each other and by enemies | Strength by feel, and going over ledges |
| Knockback options | The comfort vignette in a headset |
| The game's own muzzle effect on the other player's gun | Suppressed guns and several calibers |
| A guest holds a real unpaid box | The counter till, and throwing a box |

Build 200599 has no airguns, so there is nothing to share yet.

The host's copy of an unpaid box follows the guest's, because the till has to
see it. Containers with lids cannot be carried in solo either.

Some differences are part of playing together and stay: one player's Slowmo
slows everyone, difficulty and shop stock follow the host, a level's recycler
resources are shared, and nobody can join a shooting range partway.

## Delivery and test plan

Use the [six implementation groups and shared test sessions](Test-plan.md)
to select work. Run `./tests/PlanChecks.ps1 -Work G1,N1,C4` to see the
overlapping sessions once. Use `-Group Recovery,Transactions` to combine
work groups and `-Related` for broader regression coverage. The planner
checks ten P0 workstreams, seven P1 workstreams and four P2 checks.
For a focused repeat run, supply a matching victory with
`./tests/PlanChecks.ps1 -Work C5 -CompletedProfile <guid>`. Otherwise the
planner schedules the default victory once before the dependent tests.
Use `./tests/PlanChecks.ps1 -Tier P0,P1,P2` for a combined first pass
or add `-Related` for all sessions. The combined plan currently has 19
first-pass sessions and 30 overall. [Shuffled victory and vending stock](Test-history.md#protocol-70-shuffled-victory-and-vending-stock) share a single pair. These are session counts. Some sessions require multiple launches. The four P2 checks are named VR, Campaign,
Load and Distribution in the plan.

The first usable milestone is a two-PC trial on disposable profiles. Budget
**2–4 focused working days** to prepare that build and **several weeks** for
full qualification, assuming compatible headsets, test partners and both
network routes are available. These are planning estimates. Re-estimate
after the combined restart and the first two-PC session. A duplicated item,
lost payment or solo-save change blocks wider testing.

| Order | Work and tests | Evidence required to move on |
| --- | --- | --- |
| 1. Local checks | Run `./tests/CheckLocal.ps1` from an idle lab after restoring dependencies. Use `-TwoWorkers` to run independent synthetic suites in two processes. Add `-Compatibility` after build or dependency changes and for release. Run `../Test-CoopReleaseFiles.ps1` after committing on the development PC. | Matching builds across paths, all automated groups passing, private exports and restores intact, clean source inventory |
| 2. Save safety | Use the combined restart scenario below. Add a save lock and repeat a real withdrawal. Compare snapshots before pickup and on two reopens. Verify isolated install, backup, rollback and solo launch. | No duplicate gun, lost extraction, extra debit, replayed payment or change to solo progress |
| 3. Two-PC playtest | On LAN, combine hand tracking, gun handoff, voice, revival and a disconnect in one play session. Keep natural quest progression, alternate exits, vending and unsupported equipment fixes running in parallel. | Paired logs, retained position and health, audible mute checks, correct ownership and objective credit |
| 4. Network and campaign | Repeat the critical interactions over direct and relayed Tailscale. Finish a campaign, wipe and repeat with the same accounts. Complete both ranges under latency. | Route measurements, matching rewards and inventories, successful rejoin and unchanged solo progress |
| 5. Four-player and distribution | Exercise simultaneous pickup, trade, payout and mid-fight disconnect. Measure performance. Repeat clean install, upgrade and rollback on the exact candidate. | All four P2 checks below have recorded evidence |

**Run policy** — Build once per code revision. Assign independent work to
helpers while a single native pair uses the shared ports. Start with the
smallest affected trial, then combine compatible checks on a fresh profile.
Replay archived logs for verifier-only edits. Never count replay as a new
game run. Repeat the end-to-end checks on the release candidate. Keep
headset and network measurements separate from desktop evidence.

### Estimated desktop launches

Use the smallest selection that covers the changed code. These counts assume
a clean start and one successful run of each required branch. They exclude
local checks, diagnostics, retries, manual play and installation.

| Selection | Sessions | Desktop commands | Host and guest pairs | Additional game starts |
| --- | ---: | ---: | ---: | ---: |
| Recovery and Transactions first pass | 6 | 8 | 14 | 6 |
| All tiers first pass | 19 | 35 | 43 | 7 |
| All tiers with related checks | 30 | 73 | 98 | 15 |

The full estimate includes twelve replacement guests, one offline guest,
one observer and a single guard run. One shop pair reconnects without restarting either game.
The full selection includes the first pass. When expanding coverage on an
unchanged build, retain eligible evidence and run the missing cases only.
Recheck all required paths on the release candidate.

## Next milestone • Keep every item and payment through a restart

[Two shuffled six-floor routes](Test-history.md#protocol-63-shuffled-exit-and-crowd-replication) passed on desktop. Test the same Shuffle build on two PCs with different unlock histories and physical controls.

Protocol 75 has **10 P0 workstreams**, **7 P1 workstreams** and **4 release checks** below. N1a–e break down N1. These counts describe scope, not estimated effort. P0 protects progress and core play. P1 completes the other multiplayer systems. P2 requires release evidence.

### First fixes

1. **C2 • Live task credit.** [Desktop pistol trials](Test-history.md#protocol-52-shooter-credit) passed guest attribution for personal and shared shots. Use opposite health and equipment conditions with physical controllers. [Loaded handback and rejected shot](Test-history.md#protocol-54-loaded-handback) passed on desktop alongside dry fire and missing shooter checks. Verify these in a live campaign with both players tracking the same task.
2. **C4/E1 • ATM transactions.** [Two holders](Test-history.md#protocol-53-atm-handoff) split a bundle on desktop. [Competing grabs](Test-history.md#protocol-53-competing-grips) passed with simulated pose loss. Repeat over a lossy network with VR controllers. Loose coins follow ordinary game behavior after pickup. Only outstanding withdrawals and committed deposits get transaction recovery.
3. **N1/G1 • Equipment recovery.** Test delayed and lost outfit updates through a second disconnect on separate PCs. Check the original owner cannot fire, deposit or extract a transferred item. Extend drop support to the remaining gear listed under G1.

### Current assignments

Protocol 75 • [Current test evidence](Test-history.md). Keep each workstream open until its in-game checks pass.

| Owner | Immediate work | Next in-game check |
| --- | --- | --- |
| Network helper • N1b–e, G1 | Check item-instance ownership and ammunition for fresh shots and extraction after a second disconnect. | Disconnect twice, delay receipts and try pickups just before, at and after 30 seconds with a live third player. Verify one owner and no duplicate after restart. |
| Storage helper • C4, E1 | Check bought boxes and guest inventory storing with two controllers in VR. | Buy, unzip and store an item as each player. Interrupt a committed deposit and verify that only its holder gets paid once. |
| Voice helper • V1 | Test voice replacement during pause, focus loss and local mute. | Reconnect with push-to-talk held and confirm the microphone stays silent until the user releases and presses again. |
| Campaign • C1–3, C5 | Verify shared shot attribution on headsets. Exercise a new shared reward on a later campaign and verify NPC progression. | Give host and guest opposite task conditions. Fire each weapon once and verify the guest advances the host’s task exactly once. Repeat with a rejected shot and expect no progress. |
| Integration • C4, G2 | Run the combined suite and coordinate the restart scenario below. | Hand over a gun with spent and mixed ammunition. Compare the exact weapon assembly on both sides. |

One integration owner handles packet numbers, startup, scene teardown and test registration. Run desktop pairs sequentially because the lab shares ports. Use separate disposable profiles. Keep the same protocol and build on every peer.

### Test environments

- **Local automation** covers message ordering, ownership, save failures and replay. Run this before opening the game.
- **Desktop lab** covers native interaction and restart paths. Start with two processes. Add a third for pickup and observer checks. Record the host and each guest separately.
- **Two PCs with headsets** are needed for physical controls, voice and movement. Check LAN first, then private Tailscale rooms across separate networks. Keep WAN qualification open until both direct and relayed connections have measurements.
- **Four live players** are needed for payout, simultaneous trade and performance sign-off. Local sockets cover protocol behavior only.

### Combined restart scenario

[The combined desktop trial](Test-history.md#protocol-64-combined-restart) passed an 8.089-second tracking interruption, a second loss with a late process restart, stack transfers, a pending extraction, reward recovery and an offline host. [Protocol 65](Test-history.md#protocol-65-shared-hip-deadline) checks the shared hip deadline separately. [Parked trade](Test-history.md#protocol-65-parked-trade) passed a blocked withdrawal and retry, travel, then separate early and late process returns. The shared pistol kept its belt slot on the early return with shortened startup waits and stayed in the world after late return. [Delayed confirmation](Test-history.md#protocol-65-delayed-confirmation) also passed with only head and hands available during recovery. [Host pickup](Test-history.md#protocol-65-host-pickup) passed a scripted takeover after release with a fresh guest observing the host's grip. [Buyer extraction](Test-history.md#protocol-65-buyer-extraction) passed a scripted draw and a locked grid save with retry on that same weapon. Both accounts stayed byte-identical across two fresh game reopens of successive restored pairs. [Host interruption](Test-history.md#protocol-65-host-loss-after-extraction-save) also passed after the save and before confirmation, including both reopens and a before/after comparison of 18 solo save and Vault entries on one PC. [Recovery before account replacement](Test-history.md#protocol-65-recovery-before-account-replacement) passed when the ordinary save stage was locked. [Arms Procurement](Test-history.md#protocol-65-arms-procurement-recovery) retained one firearm credit across host loss after the objective checkpoint and before confirmation. Keep the integrated checks open for normal startup before expiry, competing live pickups, a third observer, menu departure, solo checks on both PCs and other objectives beyond [Arms Procurement](Test-history.md#arms-procurement-before-credit). [Blocked guest extraction](Test-history.md#blocked-guest-extraction) restores an unanswered transfer if the slot directory remains writable. If that folder also fails, keep the host open until the item is saved or returned. [Shared hand return](Test-history.md#protocol-71-shared-hand-return) preserved the same loaded purchase across an early desktop restart. Test physical same-hand recovery and release without a grip. A scripted hand crossed the floor in the new trial. The cause of earlier intermittent losses before holstering remains unconfirmed.

- [ ] Use a fresh co-op slot and record solo save state. Agree on a unique ID for each test item and log every change of owner. Keep a copy of the starting slot.
- [ ] Record the host and guest balances, stash entries, gear IDs, stage, position and health. Hand a loaded weapon to the guest and have them holster it.
- [ ] Use station Disconnect in the Hub. In the level interrupt the connection, then repeat with a full guest restart. An in-level menu disconnect remains open. Confirm the avatar stays put. Rejoin before 30 seconds and check the same retained weapon, health and position.
- [ ] Confirm the disconnected avatar stays at the last position through the drop. At 30 seconds verify each supported item drops once and the avatar remains until rejoin or travel.
- [ ] Repeat with a fresh guest process after 30 seconds. Let another player take the dropped weapon. Check that the returning player gets no duplicate. Repeat with a pending private extraction.
- [ ] Travel while the guest is absent. Verify the old avatar clears, the old ticket fails and the next stage loads for the party. Reopen the slot and compare every transfer, payment and extraction against the starting records.
- [ ] Repeat with a forced save failure. Reopen both profiles twice. Require one copy of each surviving item, one credit per completed transfer, no credit for abandoned loot and unchanged solo progress.

### After restart coverage

1. Finish campaign routes and story progress (C1–C3, C5). Include alternate exits and interrupted travel.
2. Complete equipment, combat, sandbox and machines (G2–G4, A1, E1, S1). Check the same loadout through handoffs, death, revival, scoring and resets.
3. Qualify admission, latency and voice (N2–N4, V1). Run local loss tests before the two-PC LAN and private internet trials. Use P2 for release sign-off.

### N1 • Guest restart during a live level

The host stays online. A lost connection with the guest process still running already supports a port change and position restore. Restarting both games at a saved scoreboard is a separate C1 recovery path. The experimental station offers Rejoin level to a guest with a matching ticket.

- [ ] **N1a • Verify ticket lifecycle.** The station checks profile, build, expiry, network mode and private peer membership. Confirm removal during travel and on return to the Hub in a headset session. The project exports exclude the unencrypted ticket. Check third-party backups separately.
- [ ] **N1b • Prove identity and reject old traffic.** The host verifies a parked player and matching room, stage and layout before and after loading. The guest answers the route challenge, resumes host counters and waits for signed confirmation of the post-teleport pose and drop receipts. Reject replay, wrong profile, changed host, occupied seat and previous stage without moving the original player. Separate old and new pose, shot, appearance, voice and transaction sequences on every peer.
- [ ] **N1c • Reconcile possessions before accepting actions.** The host returns supported items by token, filters confirmed world transfers and supersedes earlier snapshots with newer drop receipts. A restarted guest now relinquishes unfinished grid operations once its new pose is accepted. [Delayed hand updates](Test-history.md#protocol-54-delayed-hand-updates) now confirm held items within 500 ms in loopback. [Equipment repair](Test-history.md#protocol-56-equipment-repair) covers up to two missing personal records per outfit. [Outfit backup](Test-history.md#protocol-56-outfit-backup) covers a missing primary outfit. [Native loss and recovery](Test-history.md#protocol-64-native-outfit-loss) passed after two missed copies and a three-record burst followed by a recoverable outfit. [Four missing records and an interrupted debit](Test-history.md#payment-during-four-missing-equipment-records) reconciled after both outfit copies were lost on three desktop clients. Before 30 seconds restore retained gear. From 30 seconds onward leave confirmed drops in the world or with whoever picked them up. Preserve unconfirmed contents and prevent a second starter kit. [Repeated guest recovery](Test-history.md#protocol-65-repeated-guest-recovery) now tracks untouched hand pickups after a fresh outfit. Test a second abrupt crash, full inventories, loss during pickup and withdrawal into a different hand on separate PCs. Unreported pickups beyond the 24-slot limit remain at risk.
- [ ] **N1d • Restore the exact facility.** [Active host silence](Test-history.md#protocol-71-active-host-silence) returned a guest to the Hub with the ticket and unchanged account. [Abrupt host shutdown](Test-history.md#active-host-exit-comparison) matched the desktop silence control. Repeat on two PCs. [Late Warehouses return](Test-history.md#protocol-68-closed-rescue-room) restored the same room and released captive with the entrance closed. A fresh return with the original equipment inside 30 seconds remains open. Rebuild the saved campaign stage, level and seed, including later stages. Check layout before enabling input. Restore position, health and downed state, then apply host enemies, items and objectives. Return safely to the Hub on timeout, level change or host shutdown.
- [ ] **N1e • Prove it with a fresh guest process.** [Upper Reach desktop restarts](Test-history.md#protocol-64-immediate-guest-restart) reached 25.992 seconds with shortened presentation waits and 32.299 seconds at normal startup speed. Both preserved the host deadline. Repeat before the cutoff at normal speed on separate PCs. Leave the host running. Quit and relaunch the guest on both sides of the 30-second cutoff. Repeat with a third observer, a picked-up weapon, an outstanding extraction, a repeated disconnect and a level change. Compare gear IDs and balances, check the standing avatar disappears at travel and retain both logs.

## P0 • Protect progress and make the campaign finishable

| ID | State | Work and acceptance test |
| --- | --- | --- |
| C1 | Open | [Warehouses](Test-history.md#protocol-67-warehouses-rescue-room) matched with opposite rescue flags in both directions. [Staged guest recovery](Test-history.md#protocol-69-interrupted-travel) rejected conflicting merchant eligibility before recovering both scores and uploads in shuffled Habs. [All four merchant rooms](Test-history.md#protocol-69-merchant-rooms) followed host progress, including every Offices combination. [Starter Meat L0 rescue](Test-history.md#protocol-70-merchant-releases) changed only the host checkpoint. Both selective Offices releases left the other captive locked. Hoarding Meat passed L0 refusal and L3 release. Track the missing Infected_Zombie profile in Room_Office_212_F, verify merchant unlocks through return to the Hub. [Facility Shuffle 1.12.0](Test-history.md#protocol-63-facility-shuffle) passed a six-stage desktop campaign and a staged host restart into shuffled Habs. [Opposite rescue progress](Test-history.md#protocol-70-infected-reach-restarts) matched the host through two early Infected Reach rejoins and a late return in Habs. [Infected Reach](Test-history.md#protocol-64-repeat-campaign-with-shuffle) matched on a second run and during [fresh guest rejoin](Test-history.md#protocol-64-shuffled-guest-restart). Verify other routes, VendOS interactions and drones. [Delayed guest arrival](Test-history.md#protocol-62-delayed-facility-arrival) passed on desktop. Host checkpoints persist flags and work orders. Scoreboard restart restored the route, native scores, party health and gear at the second and third facilities. [Staged host and guest recovery](Test-history.md#protocol-62-staged-guest-checkpoint) passed with a complete write before rename. Verify story conversations, upgrades, alternate exits, later biomes and interruptions before a peer saves. [Two successful runs in one slot](Test-history.md#protocol-52-second-campaign) passed scripted desktop checks on the default route and Warehouses shortcut. Keep a new slot and solo campaign independent. |
| C2 | Open | [Two shop connections in one Hub](Test-history.md#protocol-72-repeat-shop-connection) passed on an isolated desktop pair. [Lobby reconnect and held scanners](Test-history.md#protocol-72-lobby-shop-lifecycle) passed on an isolated desktop pair with the station opt-in. [The Lobby uses the host slot by default](Test-history.md#protocol-72-host-shops-in-the-lobby). [Starter shop and checkout](Test-history.md#protocol-72-host-shop-progress) and [cold checkout recovery](Test-history.md#protocol-72-cold-checkout-recovery) passed on disposable profiles only. Core tests cover process exit on either side of the stock replacement. Test game termination during the payment write. The isolated station passed repeated join, role reversal and held scanner tests. Verify other held gear, nonzero account balances and wipe recovery on two PCs. [Pocket, Fashion and Hoarding](Test-history.md#protocol-72-merchant-role-reversal) passed visibility and restoration checks. Verify purchases at each seller and conversation state. [Host-controlled departure](Test-history.md#protocol-71-captive-departure) passed a delayed rescue with opposing progress. A late guest replayed departure once behind the closed door. Verify full dialogue and arrival at the grinder. [Guest rescue](Test-history.md#protocol-68-guest-rescue) changed only the host flag. [A fresh guest](Test-history.md#protocol-68-closed-rescue-room) replayed release once after the host closed the entrance. Verify a normal conversation and later Hub visit. [Threat Assessment 2](Test-history.md#protocol-65-threat-assessment-2) credited two distinct cell types from opposite hands, rejected a repeated pistol offer and preserved both payments after restart. [Threat Assessment 1](Test-history.md#protocol-65-threat-assessment-1) retained one guest ammo-cell delivery and zero kills on reopen with scripted NPC availability. [Host rescue state](Test-history.md#protocol-66-rescued-host) restored before delivery orders and appeared on a locked guest. [Reverse progress](Test-history.md#protocol-66-hidden-hub-npc) hid the guest's actor during play. Test active conversations, grabbed equipment, repeated joins and natural rescue. Freeze the host's rescue-room eligibility at the start of each stage for guests with different progress, including shuffled Warehouses. Verify the exact room on cold rejoin after rescue and a reclosed door. [Acknowledged guest extraction](Test-history.md#protocol-65-acknowledged-extraction) retained both scripted counters through two reopens. Two-player procedural payout recovery and completion while a teammate is offline passed on desktop. Kill health, area and status filters passed on desktop. Guest pickup, powerup and extraction events passed the health attribution check. Movement, equipment and hand filters passed scripted native checks. Personal and shared pistol shots passed guest health and count checks on desktop. [Contributor checks](Test-history.md#protocol-56-task-contributors) passed for missing and retired actors and an incomplete replacement outfit on desktop. [Guest NPC discovery](Test-history.md#protocol-57-guest-greetings) and [procedural and story assignment acceptance](Test-history.md#protocol-58-guest-assignments) passed in the desktop Hub. [Host story offers](Test-history.md#protocol-59-host-story-offers) passed with the guest still in the tutorial. [Guest item handoff](Test-history.md#protocol-60-guest-item-handoff) passed a scripted Hub objective. [Two successive deliveries](Test-history.md#protocol-60-delivery-payouts) passed native NPC pickup, task completion, replay and equal payouts with a test objective. [Procedural previews](Test-history.md#protocol-61-procedural-previews) matched the accepted task and reward on both peers. [Saved conditions](Test-history.md#protocol-61-saved-conditions) survived a process restart with interrupted payout. [Partial task progress](Test-history.md#protocol-61-partial-task-progress) reached the guest wrist after restart and advanced on the host. [Arms Procurement](Test-history.md#protocol-65-arms-procurement-recovery) saved a guest extraction at 1/3 across two fresh sessions after a scripted order unlock. Verify live waves, facility NPCs and natural story progression with guests ahead and behind, verify simultaneous procedural choices and natural multi-step NPC tasks after the [scripted sequential test](Test-history.md#protocol-61-sequential-steps-and-recovery), synchronize other dialogue choices, test natural delivery through payout with multiple guests, and test delayed kills and other guest actions with headsets. Verify a disconnect during the save itself and a four-player in-game campaign with a parked teammate. Exercise a prolonged storage outage during a native Hub transition. |
| C3 | Open | Breakable objects and storm timing are not replicated. [Canned Meat](Test-history.md#protocol-68-guest-rescue) passed the guest L1 unlock and door press on the shuffled rescue room. [Two-button selection](Test-history.md#protocol-62-checked-door-controls-visit-and-blocked-gear) passed in a controlled desktop fixture. Finish scripted level interactions, alternate routes, puzzles and terminal effects. Verify the host starts naturally without a ready check and any eligible player can move the party through each exit. Confirm stale or locked handles have no effect. |
| C4 | Open | Trade, stash withdrawal and sale checks apply to the lab scripts only. [Campaign recovery](Test-history.md#protocol-72-protected-campaign-recovery) blocked stash removals until arrival and rejected an absent guest before preparation. Verify a wrong guest and repeated interruption in VR. [Interrupted debit and public pickup](Test-history.md#protocol-72-interrupted-debit-and-public-pickup) passed in isolated core processes and a separate desktop replay. [Blocked and ordinary ATM handoffs](Test-history.md#protocol-72-blocked-atm-handoff) passed on desktop with a simulated account block. Verify failed refund through physical ATM contact in VR. [Delayed recovery](Test-history.md#protocol-72-delayed-atm-recovery) preserved a paid receipt through an inactive second ATM and a missing denomination. [Relocated ATM and split purchase](Test-history.md#protocol-64-interrupted-purchases) passed on desktop. [Interrupted deposit](Test-history.md#protocol-61-sequential-steps-and-recovery) rejects a second holder after commit in automation. Fresh desktop pairs recovered uncollected Hub merchandise and ATM withdrawals after abrupt host shutdown. A single native grab collected two recovered coins. [Partial purchase and held-bundle pickup](Test-history.md#protocol-62-interrupted-pickups-and-voice) passed on desktop. Verify simultaneous pickup under packet loss. A Hub sale recovered after the host stopped between account writes. Test guest-to-guest sales with four live players, changed offers and disconnects under packet loss. Verify multi-page previews and spent ammunition on additional weapon models. [Interrupted campaign launch](Test-history.md#protocol-72-interrupted-campaign-launch) released a test-funded reservation before dispatch and charged once on retry. Verify with earned funds, loss after dispatch, competing ATM pickups and changes to machine layout or coin availability across builds. Check item IDs, wallets and stash counts before and after each failure. Restore backups safely and preserve solo saves. |
| C5 | Verify | [Scripted shared rewards](Test-history.md#protocol-53-second-campaign-payouts) passed after early extraction, wipe and six-facility completion. Fresh processes verified both accounts, spending, history and work-order data for each route. [Deliberately abandoned loot](Test-history.md#protocol-62-abandoned-loot) stayed out of both accounts after early extraction. Repeat with a natural task turn-in and a private ATM deposit. Check only the holder keeps the deposit and no unextracted item earns credit. |

## P0 • Keep players and items consistent

| ID | State | Work and acceptance test |
| --- | --- | --- |
| G1 | Open | Container contents and a guest's Hub drops are not shared. [Occupied tethered slots](Test-history.md#protocol-52-tethered-equipment) passed a desktop disconnect trial. Desktop draws passed with either hand and both together, including moving a pistol to the other hand offline and replacing it with another pickup. [Repeated drop receipts](Test-history.md#protocol-54-equipment-drops) cleared a dropped hand weapon despite a lost outfit packet in loopback. [Outfit replay](Test-history.md#protocol-54-parked-outfit-recovery) recovered the correct pocket layout in loopback. Verify the rendered pockets and attachments with three players under packet loss. Backpack and [belt pocket stacks](Test-history.md#protocol-52-stacked-pocket-loot) passed desktop trials with an offline addition. A [right-hand coin stack](Test-history.md#protocol-53-handheld-stacks) passed on desktop and both hands passed in loopback. [Guest restart](Test-history.md#protocol-53-guest-restart-with-stacks) passed with belt and backpack stacks, both retained and dropped. Cover physical grips, stack placement in VR, larger stacks and unsupported pocket contents. [Both hands](Test-history.md#protocol-53-handheld-travel) kept their original coin stacks through the first level change on desktop. [Stored stacks](Test-history.md#protocol-53-cross-level-stacks) survived the first level change on both peers. A tethered pack with supported guns, magazines and simple loot can drop within the 24-slot limit. Loaded belts and chest rigs drop separately from their confirmed contents. Verify an exact-once transfer under packet loss. Keep unconfirmed contents safe, including changes made while disconnected. |
| G2 | Open | [Spent chamber restoration](Test-history.md#protocol-72-spent-chamber) passed on a private M1911A1 replica. Check ejection, trigger behavior and other models. [Omitted suppressor](Test-history.md#protocol-64-omitted-suppressor) rejection passed with a synthetic Hub token and a native device snapshot. [Muzzle chain validation](Test-history.md#protocol-63-round-boundaries-and-personal-state) covers contradictions with fresh equipment samples. [Magazine](Test-history.md#protocol-62-offline-magazine-swap) and [single accessory](Test-history.md#protocol-62-accessory-and-stack-swaps) swaps passed on desktop with same-seed replacements. [Same-count swap](Test-history.md#protocol-71-same-count-magazine-swap) preserved different primer orders in two otherwise matching magazines. [One live round](Test-history.md#protocol-72-transferred-cartridge-retry) moved to a replacement magazine survived interrupted cleanup without duplication. Changed nested accessories, additional round destinations and spent transfers remain open. Follow the [gear trial checklist](Gear-trials.md) to verify instance checks through swaps and reconnect in VR. Reconcile personal ammunition, magazines, attachments and loadout ownership with the host. Test both directions of handoff, trade, theft prevention, holster, draw, reload, removal, death and reconnect. Ensure a guest cannot spend or fire another player's inventory. |
| G3 | Open | Revolvers, bolt-action and break-action guns are not shared as working guns. [Private preview guards](Test-history.md#protocol-64-private-preview-isolation) passed pistol fire and attachment isolation. [Model 37](Test-history.md#protocol-64-model-37) passed a closed-action desktop handoff, native JSON round trip and host stash withdrawal. Verify pump cycling and guest tube contents. Cover internal magazines, multi-barrel actions, charging handles, accessory modifiers, compound objects, native pockets and bag grids. Round-trip rounds and attachments through travel, extraction and withdrawal. |
| G4 | Open | Finish teammate contact and carrying, downed input restrictions and extended rescue checks. [Standing-player checks](Test-history.md#protocol-52-downed-controls) cover a downed host at an unlocked exit and delayed guest requests in loopback. [Loopback](Test-history.md#protocol-54-delayed-controls) covers delayed poses and first copies of exit, door, ATM withdrawal, handheld scan and recycler requests across revival. [Keycard and coin contacts](Test-history.md#protocol-53-downed-slot-contacts) rejected a simulated downed phase with a live grip. [Both scanners](Test-history.md#protocol-53-interrupted-checkout) canceled a funded scan across scripted damage and revival. Test physical falls during slot contact and checkout delay, other vending panels, scripted actions, downed guest lever use and physical controls on headsets. Check that a downed body ragdolls and a teammate must maintain a continuous grab. Validate friendly fire, interruption of a three-second revive, one-health return at the ragdoll’s feet, indefinite down time with a standing teammate and squad wipe. |
| N1 | Open | [Repeated disconnection](Test-history.md#protocol-72-repeated-disconnection-and-observer-repair) passed three-peer loopback with reordered equipment drops and two-player desktop loss. [Third desktop client](Test-history.md#protocol-72-third-client-equipment-removal) verified removal and redraw. Verify physical pickup on headsets. [Two successive transfers](Test-history.md#protocol-64-reconnect-and-shared-controls) passed with a loopback observer. [Blocked gear cleanup](Gear-trials.md#if-automatic-recovery-stalls) now waits for the full transfer before acknowledging. Verify the wrist message and retry on headsets. [Pre-return shots](Test-history.md#protocol-61-sequential-steps-and-recovery) were rejected on loopback. Finish the guest restart cases in N1a–e above. Restore the same player, position and health without duplicating dropped gear or accepting another player's identity. Reject a previous level's rejoin and handle host shutdown cleanly. |

## P1 • Complete multiplayer systems

| ID | State | Work and acceptance test |
| --- | --- | --- |
| N2 | Open | Harden room admission and compatibility checks for builds, content and settings. Protect player identity and persistent profiles. Reject stale invitations and give explicit full-room feedback. Verify Hub timeout recovery with a new stream ID and the original room key across two machines. Room codes are proved without sending them and session traffic is encrypted. An outside security review is still missing. |
| N3 | Verify | Clocks, buffered poses and shot compensation are in since protocol 87. Exercise packet loss, jitter, duplication and reordering while moving, firing, using shared machines and changing levels. |
| N4 | Verify | Test private codes on separate networks with free Tailscale accounts and no forwarded ports. Measure direct and relayed play. Track built-in internet matchmaking separately as a follow-up if Tailscale-free play is required. |
| V1 | Open | Check the right-ear mute gesture on two headsets and resolve controller conflicts. Automated tracking loss, focus, input-stall and [audio replacement](Test-history.md#protocol-61-sequential-steps-and-recovery) tests passed. Verify fresh push-to-talk presses after interruptions and pause during reconnect with real microphones. Verify microphone privacy, spatial attenuation, ping selection and resuming after focus loss on two headsets. |
| S1 | Open | [Interleaved shots](Sandbox-trials.md#combined-large-range-checks) passed in both kit directions. Verify live muzzle movement and player boundaries in VR. [Score reset and handback](Test-history.md#protocol-71-range-reset-and-handback) passed with a moving hit and unchanged accounts in one small-range pair. Repeat with physical controls. [Small range](Test-history.md#protocol-64-moving-range) passed a moving bullseye shot and a bay restart on desktop. [Late first shots](Test-history.md#protocol-63-round-boundaries-and-personal-state) and retries across a round change passed loopback tests. [Fixed kits](Test-history.md#protocol-54-fixed-kits) passed on two desktop clients and full pages passed on loopback. [Same-course restart](Sandbox-trials.md) passed on desktop in both directions with one player equipped and simulated snapshot loss. Repeat over a lossy network. [Guest penalties and shared pistol](Sandbox-trials.md) passed on desktop with unchanged accounts. Verify physical triggers, handback, separate equipment and score resets on two headsets. |
| E1 | Open | [Three two-coin recoveries](Test-history.md#protocol-65-two-coin-recovery-branches) passed from the same interrupted ATM save. [Personal VendOS uploads](Test-history.md#protocol-63-personal-vendos-uploads) survived a shuffled desktop restart and stayed separate from the native file. [Field stock](Test-history.md#protocol-64-field-stock) repair passed with matching sockets. Verify different chip counts, physical removal, reader effects and security alerts. Complete remaining vending applications and scripted machine effects. Verify personal Hub recycler, resources and stash, shared level pool and public dispenser, private extractor grids and handles, public withdrawals, and deposits credited to the cash holder. Race two users against the same item and balance. |
| A1 | Open | Alarms, laser grids, security power and turrets are not replicated. See [Known sync gaps](#known-sync-gaps). [One native guard switched both ways](Test-history.md#protocol-52-enemy-target-switching) in a scripted Hub trial. A campaign guest restart also passed scripted threat memory checks before, during and after parking. Verify switching and losing targets in live levels, including parked guests, no remaining visible targets, pursuit, alarm propagation, line of sight, armor and melee. Profile busy stock levels before considering an enemy limit. |

## P2 • Release evidence

Use the [live case list and evidence template](Live-checks.md) for L1–L8, W1–W3, F1–F3 and D1–D3.

- [ ] **Two-PC VR.** Check Hub station placement and spawn, disconnect and rejoin, shared origin, mirror body, clothing, gloves, holsters, hand alignment, two-handed weapons, pings, voice and revival. Save logs from both sides.
- [ ] **Full campaign and sandbox.** Run a complete campaign, a wipe and another run with the same accounts. Complete both ranges on moving targets under realistic latency. Record completion, inventories, rewards and solo save comparisons.
- [ ] **Four-player load.** Repeat with four players and measure host CPU, frame times, packet rates, bandwidth, interaction delay and voice quality. Include a crowded fight and a guest leaving mid-level.
- [ ] **Distribution.** Verify a clean install, upgrade, rollback, disabled-mod solo launch, dependencies, version mismatch and save backup instructions. Review the package for game assets and personal files. Publishing requires direction from the project owner.

## What is already covered

- **[Host difficulty](Test-history.md#protocol-60-host-difficulty)** • The host controls player damage, enemy damage and power-up duration. Verify headset interaction, fixed-difficulty modes and live sandbox changes on separate PCs.

- **[Protocol 52 shooter credit](Test-history.md#protocol-52-shooter-credit)** • Guest pistol shots advanced a native objective once in each trial. The shared gun passed left and right support palm alignment and a host handler check after handback.
- **[Protocol 52 ownership and cash](Test-history.md#protocol-52-ownership-and-cash-review)** • Three-peer UDP rejected stale grips and re-registration of a transferred weapon. Overlapping withdrawal claims preserved unclaimed receipts through a journal failure and reopen.
- **[Repeated restart](Test-history.md#protocol-52-repeated-restart)** • UDP tests cover a second loss before the first live outfit, retained and transferred items, a second weapon drop and two relayed outfits arriving together. Repeat on separate PCs with real tracking and packet loss.
- **[Partial deposits](Test-history.md#protocol-52-partial-atm-deposit)** • A scripted native bundle paid the holder 50 and retained the second coin during a save lock. Retry paid the remaining 50 once. The guest account stayed unchanged.
- **Recovery review** • [Protocol 49 automated checks](Test-history.md#protocol-49-recovery-review) cover stale tickets, wallet retries, interrupted payouts and changed offers. The [ATM restart trial](Test-history.md#protocol-49-atm-deposit-restart) also exercised native deposit retries. A locked deposit recovered after interruption following credit. [Recovery before wallet replacement](Test-history.md#protocol-52-deposit-recovery) and locked native grabs passed. Headset input and real network loss still need coverage.

- **N1 and G1** • Local desktop pairs rejoined before and after the equipment deadline. Tests include a private extraction in progress, a new guest process in the second facility and a parked guest earning rewards. Third-observer coverage is still limited to simulation.
- **C1 and C5** • A desktop pair traversed all six default facilities from the Hub and extracted with zero exceptions. A copied Warehouses checkpoint also restored scores and gear through Bridge with zero exceptions. A separate wipe checked host history isolation between slots. Protocol 50 also passed a same-slot wipe after a previous extraction using the host’s unlocked Infected Reach variant. Protocol 52 verified second-run extraction with preserved private stash entries on two routes. Scripted travel alone cannot establish story completion.
- **C2 and C4** • Desktop pairs recovered interrupted task payments and tested the ATM handoff from host to guest through deposit and withdrawal. Storage tests reject refunds with mismatched pre-debit account data. Guest pickup passed after a slot reload. Host pickup passed after abrupt shutdown, a locked save and a retry.
- **Trading (lab scripts only)** • Protocol 49 includes private stash sales and free offers. A desktop buyer received the exact three-part weapon, including in a restart trial. Four local sockets tested two buyers racing, cancellation and stale actions. Every player needs the same build.
- **N2** • Local UDP tests cover full rooms, invalid profile renewals and a valid port change. Fresh stream IDs must present the same room key after a timeout. Room-code proof and encryption cover the session. A player who has the code is still trusted.

See [test history and log references](Test-history.md). Record the commit, protocol, player count, level, seed, input devices, network type, log names and before/after account totals when closing a task. Keep private tickets and account files out of public reports.

## Regression checks to keep passing

Run `./scripts/Build.ps1`, `dotnet run --project tests -c Release` and `./tests/BuildCompatibility.ps1`. Use separate disposable game profiles for the desktop checks below. Run one pair at a time and reset trial environment variables between scenarios.

| Scenario | Evidence to retain |
| --- | --- |
| Host and guest save failures | Locked staging files, retry, exact stash count and identical wallet after replay. |
| Guest connection loss | Avatar remains in place, original gear drops after 30 seconds, reconnect on a new port restores position, third observer clears the old pocket, next level releases the absent player. |
| Work orders and economy | Shared counters, identical payouts, duplicate completion, private accounts, ATM holder and public resource output. |
| Combat and travel | Guest shot credit, friendly fire, revive, wipe, host and guest exits, stage load agreement, restored loadout. |

Run `./tests/RepeatHands.ps1` for repeated guest recovery before expiry. Run `./tests/GuestRestart.ps1 -Stacks -VerifyDrops` for [avatar cleanup](Test-history.md#protocol-62-avatar-cleanup) or `./tests/GuestRestart.ps1 -Stacks` for a guest process restart after the 30-second drop. Add `-KeepEquipment` to test private restoration after the host declines drops. Add `-SecondFacility` to travel with both stacks on each player before the restart. Use `-HandStacks` in place of `-Stacks` to check both hands on each player across the same level change.

Use `RETUBED_COOP_TRIAL_DISCONNECT=1`, `RETUBED_COOP_TRIAL_SEED=-2000510018` and `RETUBED_COOP_TRIAL_GUN_GRID=1` with `./scripts/Start-Hub.ps1 -Pair -Campaign` for the loaded pistol and disconnect path. Add `RETUBED_COOP_TRIAL_HARNESS=1` to exercise tethered wearables and the holstered pistol. Also set `RETUBED_COOP_TRIAL_DRAW_TETHER=1` to draw before losing contact. Use `Left` for a left draw and offline right-hand pickup, `Both` for a two-handed draw, or `Swap` for a right-to-left transfer while offline. Add `RETUBED_COOP_TRIAL_STACK=1` for the backpack stack test or `RETUBED_COOP_TRIAL_POCKET_STACK=1` for a worn pocket. Use `RETUBED_COOP_TRIAL_HAND_STACK=1` on its own with the disconnect trial for a right-hand stack. See [README](../README.md) for other trials.
