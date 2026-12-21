# RETUBED Co-op remaining work

The first release targets two friends on separate PCs. Design and test capacity for four. Keep the host in charge of the session, use LAN or private internet rooms without port forwarding, and require no paid server. [Architecture](Architecture.md) describes the protocol and implementation. [README](../README.md) covers installation and lab commands.

**How to read this list** — Open means a feature or failure case still needs implementation. Verify means the code exists but the specified evidence is missing. A desktop trial proves only its scripted path. Check off an item when its acceptance test passes and record the build and evidence. The numbers indicate order within each workstream.

## Parallel work assignments

| Workstream | Latest integrated change | Next assignment |
| --- | --- | --- |
| Campaign helper | Native checkpoint recovery, persisted procedural payout IDs and replay trial | C2 replay a generated assignment across a process restart, then verify NPC credit |
| Network and voice helper | Local per-player mute and push-to-talk reset on focus loss | V1 headset and controller checks |
| Sandbox helper | Fixed-kit signal and guarded guest restoration | S1 verify a native fixed-kit course and retry rules |
| Integration | Loaded belt, chest rig and backpack drops, content checks and joint trials | C1 campaign progression and N1 session persistence |

Keep one owner for shared packet numbers, session startup, scene teardown and test registration. The helpers can work independently on the listed areas. Run desktop pairs sequentially because the lab shares ports and profiles.

## P0 • Protect progress and make the campaign finishable

| ID | State | Work and acceptance test |
| --- | --- | --- |
| C1 | Open | Host checkpoints persist flags and work orders. Scoreboard restart restores the destination, seed, party health and equipment for the tested second facility. Verify story conversations, upgrades, prior run history, alternate exits, later-stage restarts and interrupted recovery on one peer. Close and reopen the host slot and resume through the final facility. Keep a new slot and solo campaign independent. |
| C2 | Open | Cover every host work order, NPC conversation and guest-only objective. Verify procedural reward IDs during an interrupted payout across a process restart, track the actor, reject duplicate credit, and award the same full loot, money, resources and XP to every eligible party member exactly once. Test a disconnect during completion and a restart halfway through payout. |
| C3 | Open | Finish scripted level interactions, alternate routes, puzzles and terminal effects. Verify the host starts naturally without a ready check and any eligible player can move the party through each exit. Confirm stale or locked handles have no effect. |
| C4 | Open | Define and test crash recovery for ATM debits before cash appears, undelivered trades, compound withdrawals and interrupted travel. Check item IDs, wallets and stash counts before and after each failure. Restore backups safely and preserve solo saves. |
| C5 | Verify | Run extraction, wipe and successful completion back to the Hub. Verify completed deposits remain private and unextracted world items receive no credit. Repeat after a fresh process and compare every account and order counter. |

## P0 • Keep players and items consistent

| ID | State | Work and acceptance test |
| --- | --- | --- |
| G1 | Open | Extend the 30-second drop to other harnessed gear, stacked loot and unsupported pocket contents. A tethered pack with supported guns, magazines and simple loot can drop within the 24-slot limit. Loaded belts and chest rigs drop separately from their confirmed contents. Verify an exact-once transfer under packet loss. Keep unconfirmed contents safe, including changes made while disconnected. |
| G2 | Open | Reconcile personal ammunition, magazines, attachments and loadout ownership with the host. Test both directions of handoff, trade, theft prevention, holster, draw, reload, removal, death and reconnect. Ensure a guest cannot spend or fire another player's inventory. |
| G3 | Open | Extend shared weapon and stash support past the tested pistol and rifle. Cover internal magazines, multi-barrel actions, charging handles, accessory modifiers, compound objects, native pockets and bag grids. Round-trip rounds and attachments through travel, extraction and withdrawal. |
| G4 | Open | Finish teammate contact and carrying, downed input restrictions and spectator controls. Check that grabs, remote panels and scripted actions cannot bypass incapacitation. Validate friendly fire, interruption of a three-second revive, one-health return, bleed-out and squad wipe. |
| N1 | Open | Rejoin a running level after a guest process restart. Restore the same player, position and health without duplicating dropped gear or accepting another player's identity. Reject a previous level's rejoin and handle host shutdown cleanly. |

## P1 • Complete multiplayer systems

| ID | State | Work and acceptance test |
| --- | --- | --- |
| N2 | Open | Harden room admission and compatibility checks for builds, content and settings. Protect player identity and persistent profiles. Test full rooms, stale invitations and a rejected reconnect. Current LAN sessions require trusted peers. |
| N3 | Open | Finish clock synchronization, buffered poses and latency compensation. Exercise packet loss, jitter, duplication and reordering while moving, firing, using shared machines and changing levels. |
| N4 | Verify | Test private codes on separate networks with free Tailscale accounts and no forwarded ports. Measure direct and relayed play. Track built-in internet matchmaking separately if the installation should work without Tailscale. |
| V1 | Open | Check the right-ear mute gesture on two headsets and resolve controller conflicts. Check focus and pause handling and fresh push-to-talk presses after interruptions. Verify microphone privacy, spatial attenuation, ping selection and resuming after focus loss on two headsets. |
| S1 | Open | Verify a native fixed kit on an empty guest, protect occupied gear on both sides, and finish restarts and full target pages. Verify separate equipment per player, shared target scores, spinners, boundaries, no-shoot penalties and reset without solo rewards. |
| E1 | Open | Complete remaining vending applications and scripted machine effects. Verify personal Hub recycler, resources and stash, shared level pool and public dispenser, private extractor grids and handles, public withdrawals, and deposits credited to the cash holder. Race two users against the same item and balance. |
| A1 | Verify | Test enemies acquiring, switching and losing multiple targets, pursuit, alarm propagation, line of sight, armor and melee. Include downed and disconnected players. Profile busy stock levels before considering an enemy limit. |

## P2 • Release evidence

- [ ] **Two-PC VR.** Check Hub station placement and spawn, disconnect and rejoin, shared origin, mirror body, clothing, gloves, holsters, hand alignment, two-handed weapons, pings, voice and revival. Save logs from both sides.
- [ ] **Full campaign and sandbox.** Run a complete campaign, a wipe and another run with the same accounts. Complete both ranges on moving targets under realistic latency. Record completion, inventories, rewards and solo save comparisons.
- [ ] **Four-player load.** Repeat with four players and measure host CPU, frame times, packet rates, bandwidth, interaction delay and voice quality. Include a crowded fight and a guest leaving mid-level.
- [ ] **Distribution.** Verify a clean install, upgrade, rollback, disabled-mod solo launch, dependencies, version mismatch and save backup instructions. Review the package for game assets and personal files. Publishing requires direction from the project owner.

## Latest checks • protocol 43

- **Build and automated checks passed.** The plugin compiled, checkout compatibility passed and 71 test groups passed. These include interrupted carrier transfers, microphone focus transitions, work-order checkpoint selection and fixed-kit packet validation.
- **Fresh-process unlock trial passed.** `./tests/CampaignProgress.ps1` set the native Bunker 2 Offices flag in a disposable host profile. The second host restored that unlock from only `WorkOrders.json.gz`. Both pairs exited cleanly. See host logs `player_20261221_100245.log` and `player_20261221_100401.log`. The trial did not resume an interrupted run.
- **Scoreboard restart passed.** Host and guest quit at the first scoreboard in logs `player_20261221_101233.log` and `player_20261221_101246.log`. Fresh profiles with only co-op data resumed Bunker 2 Offices. Logs `player_20261221_101529.log` and `player_20261221_101541.log` confirm the matching layout, 30% host health, original guest rig and belt, both equipped pistols and hip item. Use `./tests/TravelRestart.ps1`. Mid-level reconnect after process loss remains open under N1.
- **Two-client facility trial passed on protocol 42.** Host log `player_20261221_095856.log` and guest log `player_20261221_095908.log` show the 30-second drop of a Bandito backpack, chest rig, belt, loaded pistol, two-round backpack magazine, metal container, five-round chest magazine and hard hat. Reconnect removed the confirmed originals and released the tether. A second metal container added while offline survived locally without a host duplicate. A simulated failed item restore kept the unconfirmed item and carrier private.
- **Three-endpoint voice test passed.** A host mute leaves the other guest’s playback intact. Muting and unmuting do not affect other speakers. Headset input remains unverified.
- **Two-client large sandbox trial passed on protocol 40.** Both games exited cleanly after 15 practical layouts, scoring, spinner reset and Hub return. The trial did not trigger a native fixed-kit grant.
- **Two-client reward and Hub return trial passed on protocol 41.** Host log `player_20261221_095236.log` and guest log `player_20261221_095248.log` show a clean return. Replaying a generated assignment from the pre-payment checkpoint kept both saved balances and XP unchanged. A new assignment from the same template paid both players again. Duplicate story completion paid both players once. A separate native checkpoint recovered its objective and generated assignment ID from backup and preserved the truncated primary byte for byte.
- **Still unverified in game.** Interrupted procedural payment across process restart, fixed-kit delivery and restarts, headset voice input, WAN play and four-player load.

## Regression checks to keep passing

Run `./scripts/Build.ps1`, `dotnet run --project tests -c Release` and `./tests/BuildCompatibility.ps1`. Use separate disposable game profiles for the desktop checks below. Run one pair at a time and reset trial environment variables between scenarios.

| Scenario | Evidence to retain |
| --- | --- |
| Host and guest save failures | Locked staging files, retry, exact stash count and identical wallet after replay. |
| Guest connection loss | Avatar remains in place, original gear drops after 30 seconds, reconnect on a new port restores position, third observer clears the old pocket, next level releases the absent player. |
| Work orders and economy | Shared counters, identical payouts, duplicate completion, private accounts, ATM holder and public resource output. |
| Combat and travel | Guest shot credit, friendly fire, revive, wipe, host and guest exits, stage load agreement, restored loadout. |

Use `RETUBED_COOP_TRIAL_DISCONNECT=1`, `RETUBED_COOP_TRIAL_SEED=-2000510018` and `RETUBED_COOP_TRIAL_GUN_GRID=1` with `./scripts/Start-Hub.ps1 -Pair -Campaign` for the loaded pistol and disconnect path. See [README](../README.md) for other trials.
