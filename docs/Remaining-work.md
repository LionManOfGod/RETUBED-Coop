# RETUBED Co-op remaining work

The first release targets two friends on separate PCs. Design and test capacity for four. Keep the host in charge of the session, use LAN or private internet rooms without port forwarding, and require no paid server. [Architecture](Architecture.md) describes the protocol and implementation. [README](../README.md) covers installation and lab commands.

**How to read this list** — Open means a feature or failure case still needs implementation. Verify means the code exists but the specified evidence is missing. A desktop trial proves only its scripted path. Check off an item when its acceptance test passes and record the build and evidence. The numbers indicate order within each workstream.

## Current priority • Guest restart during a live level (N1)

The host stays online. A lost connection with the guest process still running already supports a port change and position restore. Restarting both games at a saved scoreboard is a separate C1 recovery path. The experimental station now offers Rejoin level to a guest with a matching ticket. Verify on two PCs before release.

| Workstream | Completed in this pass | Next assignment |
| --- | --- | --- |
| Network | Unified disconnect and restart checks for shared grips and stale hand data | N1b and G1, then N2 admission and N3 packet loss |
| Storage | Excluded tickets from co-op backup and support exports | N1c and G2, then C4 interrupted transactions |
| Recovery review | Found that delayed health could activate a guest before the host accepted its pose | Challenge N1b–d with repeated restarts, then C2 payout replay |
| Integration | Bound activation to the post-load challenge and host confirmation. Added a second-facility restart trial | N1d and N1e, then C1 campaign progression |

Keep one integration owner for packet numbers, startup, scene teardown and test registration. Run desktop pairs sequentially because the lab shares ports and profiles. V1, N4 and P2 require hardware or network evidence in addition to local tests.

- [ ] **N1a • Verify ticket lifecycle.** The station checks profile, build, expiry, network mode and private peer membership. Confirm removal during travel and on return to the Hub in a headset session. The project exports exclude the unencrypted ticket. Check third-party backups separately.
- [ ] **N1b • Prove identity and reject old traffic.** The host verifies a parked player and matching room, stage and layout before and after loading. The guest answers the route challenge, resumes host counters and waits for signed confirmation of the post-teleport pose and drop receipts. Reject replay, wrong profile, changed host, occupied seat and previous stage without moving the original player. Separate old and new pose, shot, appearance, voice and transaction sequences on every peer.
- [ ] **N1c • Reconcile possessions before accepting actions.** The host returns supported items by token, filters confirmed world transfers and supersedes earlier snapshots with newer drop receipts. A restarted guest now relinquishes unfinished grid operations once its new pose is accepted. Reconcile missing snapshots and interrupted payment records. Before 30 seconds restore retained gear. From 30 seconds onward leave confirmed drops in the world or with whoever picked them up. Preserve unconfirmed contents and prevent a second starter kit.
- [ ] **N1d • Restore the exact facility.** Rebuild the saved campaign stage, level and seed, including later stages. Check layout before enabling input. Restore position, health and downed state, then apply host enemies, items and objectives. Return safely to the Hub on timeout, level change or host shutdown.
- [ ] **N1e • Prove it with a fresh guest process.** Leave the host running. Quit and relaunch the guest on both sides of the 30-second cutoff. Repeat with a third observer, a picked-up weapon, an outstanding extraction, a repeated disconnect and a level change. Compare gear IDs and balances, check the standing avatar disappears at travel and retain both logs.

## P0 • Protect progress and make the campaign finishable

| ID | State | Work and acceptance test |
| --- | --- | --- |
| C1 | Open | Host checkpoints persist flags and work orders. Scoreboard restart restores the destination, seed, party health and equipment for the tested second facility. Verify story conversations, upgrades, prior run history, alternate exits, later-stage restarts and interrupted recovery on one peer. Close and reopen the host slot and resume through the final facility. Keep a new slot and solo campaign independent. |
| C2 | Open | Cover every host work order, NPC conversation and guest-only objective. Verify procedural reward IDs during an interrupted payout across a process restart, track the actor, reject duplicate credit, and award the same full loot, money, resources and XP to every eligible party member exactly once. Test a disconnect during completion and a restart halfway through payout. |
| C3 | Open | Finish scripted level interactions, alternate routes, puzzles and terminal effects. Verify the host starts naturally without a ready check and any eligible player can move the party through each exit. Confirm stale or locked handles have no effect. |
| C4 | Open | ATM withdrawal now stages the coin before writing the debit. Verify abrupt host shutdown during delivery, undelivered trades, compound withdrawals and interrupted travel. Check item IDs, wallets and stash counts before and after each failure. Restore backups safely and preserve solo saves. |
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

## Latest checks • protocol 48

- **Build and automated checks passed.** All 76 test groups and the checkout compatibility test passed. Both peers must use protocol 48.
- **Second-facility restart passed on desktop.** `./tests/GuestRestart.ps1 -SecondFacility` advanced both players from Upper Reach to Offices, replaced the guest ticket and relaunched only the guest. Host `player_20261221_111439.log` and guests `player_20261221_111451.log` and `player_20261221_111636.log` recorded zero exceptions. Offices matched layout `5A65406F`. The guest returned to the parked position with 73 health, eight confirmed public drops and zero private copies. The script waits for native starter equipment before travel. Very early travel while the spawn room is still giving equipment remains unverified in normal play.
- **Activation and hand ownership passed locally.** A delayed health snapshot and a damaged restart confirmation left gear unavailable. The next authenticated confirmation restored the downed guest. A shared hand and an expired hand visual produced no personal drops or false receipts.
- **Export privacy passed.** `./tests/ExportCoop.ps1` verified nested ticket exclusions, save retention, summary-only diagnostics, overwrite protection and unchanged source tickets.

### Previous checks • protocol 47 and earlier

- **Build and automated checks passed.** The plugin compiled, checkout compatibility passed and 76 test groups passed. These include interrupted carrier transfers, microphone focus transitions, work-order checkpoint selection and fixed-kit packet validation.
- **Live retained gear passed.** `./tests/GuestRestart.ps1 -KeepEquipment` deliberately declined all host drops to exercise the retained path despite process loading time. Host `player_20261221_104956.log` and guests `player_20261221_105009.log` and `player_20261221_105234.log` show an identical facility, 73 health, eight items restored in native carriers, no loose pickups and no host drops. The trial checks weapon and attachment state, ammunition, item seeds, original tokens and carrier membership. A timed sub-30-second desktop restart, exact pocket positions, interrupted transactions and unsupported items still need work.
- **Live private extractor restart passed.** `./tests/GuestRestart.ps1 -PrivateGrid` put loaded pistol 37 in the private grid and closed the guest. Host log `player_20261221_105813.log` confirms the original pistol returned to the world after grace, with no extraction credit. Guest logs `player_20261221_105826.log` and `player_20261221_110037.log` cover the same facility, an injured guest and eight separate equipment drops. A fresh process inside 30 seconds is covered only by the UDP test.
- **Hub rejoin and offline host passed on desktop.** `./tests/GuestRestart.ps1 -OfflineHost` used host `player_20261221_110632.log`, original guest `player_20261221_110644.log` and restarted guest `player_20261221_110754.log`. The station restored the parked guest at 73 health, acknowledged eight public drops and restored zero private copies. After the host closed, guest `player_20261221_110826.log` stayed in the Hub with retry available. This did not test headset input or a host exiting during facility loading.
- **Live ATM handoff passed.** `./scripts/Start-Hub.ps1 -Bank` logged a host payout of 50, a guest deposit of 50 and one public guest withdrawal. Host `player_20261221_110248.log` and guest `player_20261221_110300.log` exited cleanly. This was a two-client Hub trial with temporary wallets.
- **ATM account tests passed.** Reopening the account during coin creation still showed the original balance. A locked save discarded the staged cash once and preserved both the account and its loadout hold. The next payout charged the correct amount. A hard exit after a completed debit still loses loose world cash with the host world.
- **Extractor restart passed over local UDP.** The host returned uncommitted reservations and stored items, cancelled failed saves and left committed deposits and completed draws untouched. The replacement guest could use the extractor again. A separate network interruption with the original guest process still running keeps the grid through the grace period.
- **Retained gear passed local UDP checks.** A pre-deadline guest recovered a belt and magazine with the same seeds and fired-round state. A second guest completed its first position acknowledgment before the deadline. When the host then dropped only the belt, the guest acknowledged the updated receipt and recovered only the declined hat. Repeating the claim returned nothing. A loopback relay duplicated one page, damaged another and dropped the repeated header. Recovery waited until the missing valid page arrived.
- **Live host and restarted guest passed after the 30-second deadline on protocol 45.** Host log `player_20261221_103111.log` records the parked avatar, eight distinct drops and the new endpoint. Guest logs `player_20261221_103123.log` and `player_20261221_103251.log` show the same Upper Reach layout CA803D3E and 73 health before and after restart. The fresh guest teleported to the saved anchor and acknowledged eight unique drop tokens. Reproduce with `./tests/GuestRestart.ps1`. The trial uses an empty replacement profile with only co-op data. It does not prove restoration of retained inventory or interrupted transactions.
- **Guest identity checks passed over local UDP.** A fresh guest socket received the parked pose sequence and time before and after the equipment deadline. An occupied slot, mismatched credentials or facility, wrong generated layout and travel during loading all prevented recovery. These checks leave the host route and avatar unchanged. A separate return test attaches a fresh route, restores position, preserves a downed timer, accepts a revive and verifies shot, appearance, voice and ping counters. Late packets from the original socket cannot take over the active seat.
- **Guest restart components passed local tests.** The route test captures only a playing guest, isolates the live key, rejects capture during travel and checks the next room and layout. File tests cover replacement, expiry, invalid data and cleanup. The station also validates LAN and private network separation, gameplay port and peer membership.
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
