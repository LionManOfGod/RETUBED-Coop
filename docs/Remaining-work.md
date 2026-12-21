# RETUBED Co-op remaining work

The first release targets two friends on separate PCs. Design and test capacity for four. Keep the host in charge of the session, use LAN or private internet rooms without port forwarding, and require no paid server. [Architecture](Architecture.md) describes the protocol and implementation. [README](../README.md) covers installation and lab commands.

**How to read this list** — Open means a feature or failure case still needs implementation. Verify means the code exists but the specified evidence is missing. A desktop trial proves only its scripted path. Check off an item when its acceptance test passes and record the build and evidence. The numbers indicate order within each workstream.

## Next milestone • Keep every item and payment through a restart

Protocol 52 has **10 P0 workstreams**, **7 P1 workstreams** and **4 release checks** below. N1a–e break down N1. These counts describe scope, not estimated effort. P0 protects progress and core play. P1 completes the other multiplayer systems. P2 requires release evidence.

### Next assignments

| Area | Passed in this review | Next action and acceptance test |
| --- | --- | --- |
| Storage helper • C4/E1 | A locked guest deposit retried on desktop. The host stopped after credit and before physical removal. Fresh peers saw only the guest’s 50 and no coin. | Test partial bundle deposits, two competing holders and packet loss. Check that a failed pickup cannot reach the ATM. Track loose cash lost if the host stops after pickup but before a successful save. |
| Network helper • N1b/N1c/G1 | A previous facility ticket failed while the same parked player’s current ticket succeeded. | Loopback passed a reordered holster update and third-player pickup at the deadline. Repeat with a live third player before, at and after 30 seconds. Delay drop receipts, repeat the disconnect and check the previous owner cannot use stale actions. |
| Campaign helper • C1/C2/C5 | A journal interrupted after two of four account writes recovered the two missing payments exactly once. | A fresh pair wiped after a previous six-facility extraction and retained history, wallets and order progress. Next, finish a second full campaign with alternate exits and earn a new shared reward. |
| Integration • C4/G2 | A replacement weapon assembly in the same row at the same price invalidated the original offer. | The loaded pistol preview matched the purchase. Test long reviews, empty and spent chambers and mixed magazine contents in VR. Repeat with competing buyers and a guest seller. |

Keep one integration owner for packet numbers, startup, scene teardown and test registration. Run desktop pairs sequentially because the lab shares ports. Run the combined restart scenario after the independent checks pass.

### Combined restart scenario

- [ ] Record the host and guest balances, stash entries, gear IDs, stage, position and health. Trade a loaded weapon, withdraw it and place it on the guest.
- [ ] Disconnect once through the menu and once by cutting the connection. Confirm the avatar stays put. Rejoin before 30 seconds and check the same retained weapon, health and position.
- [ ] Repeat with a fresh guest process after 30 seconds. Let another player take the dropped weapon. Check that the returning player gets no duplicate. Repeat with a pending private extraction.
- [ ] Travel while the guest is absent. Verify the old avatar clears, the old ticket fails and the next stage loads for the party. Reopen the slot and compare every transfer, payment and extraction against the starting records.

### After restart coverage

1. Finish campaign routes and story progress (C1–C3, C5). Include alternate exits and interrupted travel.
2. Complete equipment, combat, sandbox and machines (G2–G4, A1, E1, S1). Check the same loadout through handoffs, death, revival, scoring and resets.
3. Qualify admission, latency and voice (N2–N4, V1). Run local loss tests before the two-PC LAN and private internet trials. Use P2 for release sign-off.

### N1 • Guest restart during a live level

The host stays online. A lost connection with the guest process still running already supports a port change and position restore. Restarting both games at a saved scoreboard is a separate C1 recovery path. The experimental station offers Rejoin level to a guest with a matching ticket.

- [ ] **N1a • Verify ticket lifecycle.** The station checks profile, build, expiry, network mode and private peer membership. Confirm removal during travel and on return to the Hub in a headset session. The project exports exclude the unencrypted ticket. Check third-party backups separately.
- [ ] **N1b • Prove identity and reject old traffic.** The host verifies a parked player and matching room, stage and layout before and after loading. The guest answers the route challenge, resumes host counters and waits for signed confirmation of the post-teleport pose and drop receipts. Reject replay, wrong profile, changed host, occupied seat and previous stage without moving the original player. Separate old and new pose, shot, appearance, voice and transaction sequences on every peer.
- [ ] **N1c • Reconcile possessions before accepting actions.** The host returns supported items by token, filters confirmed world transfers and supersedes earlier snapshots with newer drop receipts. A restarted guest now relinquishes unfinished grid operations once its new pose is accepted. Reconcile missing snapshots and interrupted payment records. Before 30 seconds restore retained gear. From 30 seconds onward leave confirmed drops in the world or with whoever picked them up. Preserve unconfirmed contents and prevent a second starter kit.
- [ ] **N1d • Restore the exact facility.** Rebuild the saved campaign stage, level and seed, including later stages. Check layout before enabling input. Restore position, health and downed state, then apply host enemies, items and objectives. Return safely to the Hub on timeout, level change or host shutdown.
- [ ] **N1e • Prove it with a fresh guest process.** Leave the host running. Quit and relaunch the guest on both sides of the 30-second cutoff. Repeat with a third observer, a picked-up weapon, an outstanding extraction, a repeated disconnect and a level change. Compare gear IDs and balances, check the standing avatar disappears at travel and retain both logs.

## P0 • Protect progress and make the campaign finishable

| ID | State | Work and acceptance test |
| --- | --- | --- |
| C1 | Open | Host checkpoints persist flags and work orders. Scoreboard restart restored the route, native scores, party health and gear at the second and third facilities. Verify story conversations, upgrades, alternate exits, later biomes and interrupted recovery on one peer. Complete two successful campaigns in one slot and verify both entries. Keep a new slot and solo campaign independent. |
| C2 | Open | Two-player procedural payout recovery and completion while a teammate is offline passed on desktop. Kill health, area and status filters passed on desktop. Guest pickup, powerup and extraction events passed the health attribution check. Movement, equipment and hand filters passed scripted native checks. Verify them with live headset input, personal and shared gunfire conditions, NPC conversations, missing actor handling and further guest interactions. Verify a disconnect during the save itself and a four-player in-game campaign with a parked teammate. Exercise a prolonged storage outage during a native Hub transition. |
| C3 | Open | Finish scripted level interactions, alternate routes, puzzles and terminal effects. Verify the host starts naturally without a ready check and any eligible player can move the party through each exit. Confirm stale or locked handles have no effect. |
| C4 | Open | Fresh desktop pairs recovered uncollected Hub merchandise and ATM withdrawals after abrupt host shutdown. A single native grab collected two recovered coins. Verify partial batches and simultaneous pickup under packet loss. A Hub sale recovered after the host stopped between account writes. Test guest-to-guest sales with four live players, changed offers and disconnects under packet loss. Verify multi-page previews and spent ammunition on additional weapon models. Verify interrupted travel, failure during a partial bundle deposit, and changes to machine layout or coin availability across builds. Check item IDs, wallets and stash counts before and after each failure. Restore backups safely and preserve solo saves. |
| C5 | Verify | Run extraction, wipe and successful completion back to the Hub. Verify completed deposits remain private and unextracted world items receive no credit. Repeat after a fresh process and compare every account and order counter. |

## P0 • Keep players and items consistent

| ID | State | Work and acceptance test |
| --- | --- | --- |
| G1 | Open | Extend the 30-second drop to other harnessed gear, stacked loot and unsupported pocket contents. A tethered pack with supported guns, magazines and simple loot can drop within the 24-slot limit. Loaded belts and chest rigs drop separately from their confirmed contents. Verify an exact-once transfer under packet loss. Keep unconfirmed contents safe, including changes made while disconnected. |
| G2 | Open | Reconcile personal ammunition, magazines, attachments and loadout ownership with the host. Test both directions of handoff, trade, theft prevention, holster, draw, reload, removal, death and reconnect. Ensure a guest cannot spend or fire another player's inventory. |
| G3 | Open | Extend shared weapon and stash support past the tested pistol and rifle. Cover internal magazines, multi-barrel actions, charging handles, accessory modifiers, compound objects, native pockets and bag grids. Round-trip rounds and attachments through travel, extraction and withdrawal. |
| G4 | Open | Finish teammate contact and carrying, downed input restrictions and spectator controls. Check that grabs, remote panels and scripted actions cannot bypass incapacitation. Validate friendly fire, interruption of a three-second revive, one-health return, bleed-out and squad wipe. |
| N1 | Open | Finish the guest restart cases in N1a–e above. Restore the same player, position and health without duplicating dropped gear or accepting another player's identity. Reject a previous level's rejoin and handle host shutdown cleanly. |

## P1 • Complete multiplayer systems

| ID | State | Work and acceptance test |
| --- | --- | --- |
| N2 | Open | Harden room admission and compatibility checks for builds, content and settings. Protect player identity and persistent profiles. Reject stale invitations and give explicit full-room feedback. Prevent a new player ID from reclaiming a timed-out profile using its identifier alone. Current LAN sessions require trusted peers. |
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

## What is already covered

- **Recovery review** • [Protocol 49 automated checks](Test-history.md#protocol-49-recovery-review) cover stale tickets, wallet retries, interrupted payouts and changed offers. The [ATM restart trial](Test-history.md#protocol-49-atm-deposit-restart) also exercised native deposit retries. Native ATM interruption, headset input and real network loss still need separate trials.

- **N1 and G1** • Local desktop pairs rejoined before and after the equipment deadline. Tests include a private extraction in progress, a new guest process in the second facility and a parked guest earning rewards. Third-observer coverage is still limited to simulation.
- **C1 and C5** • A desktop pair traversed all six default facilities from the Hub and extracted with zero exceptions. A copied Warehouses checkpoint also restored scores and gear through Bridge with zero exceptions. A separate wipe checked host history isolation between slots. Protocol 50 also passed a same-slot wipe after a previous extraction using the host’s unlocked Infected Reach variant. Scripted travel alone cannot establish story completion.
- **C2 and C4** • Desktop pairs recovered interrupted task payments and tested the ATM handoff from host to guest through deposit and withdrawal. Storage tests reject refunds with mismatched pre-debit account data. Guest pickup passed after a slot reload. Host pickup passed after abrupt shutdown, a locked save and a retry.
- **Trading** • Protocol 49 includes private stash sales and free offers. A desktop buyer received the exact three-part weapon, including in a restart trial. Four local sockets tested two buyers racing, cancellation and stale actions. Every player needs the same build.
- **N2** • Local UDP tests cover full rooms, invalid profile renewals and a valid port change. Initial registration and attaching an existing profile to a fresh player ID still assume trusted participants.

See [test history and log references](Test-history.md). Record the commit, protocol, player count, level, seed, input devices, network type, log names and before/after account totals when closing a task. Keep private tickets and account files out of public reports.

## Regression checks to keep passing

Run `./scripts/Build.ps1`, `dotnet run --project tests -c Release` and `./tests/BuildCompatibility.ps1`. Use separate disposable game profiles for the desktop checks below. Run one pair at a time and reset trial environment variables between scenarios.

| Scenario | Evidence to retain |
| --- | --- |
| Host and guest save failures | Locked staging files, retry, exact stash count and identical wallet after replay. |
| Guest connection loss | Avatar remains in place, original gear drops after 30 seconds, reconnect on a new port restores position, third observer clears the old pocket, next level releases the absent player. |
| Work orders and economy | Shared counters, identical payouts, duplicate completion, private accounts, ATM holder and public resource output. |
| Combat and travel | Guest shot credit, friendly fire, revive, wipe, host and guest exits, stage load agreement, restored loadout. |

Use `RETUBED_COOP_TRIAL_DISCONNECT=1`, `RETUBED_COOP_TRIAL_SEED=-2000510018` and `RETUBED_COOP_TRIAL_GUN_GRID=1` with `./scripts/Start-Hub.ps1 -Pair -Campaign` for the loaded pistol and disconnect path. See [README](../README.md) for other trials.
