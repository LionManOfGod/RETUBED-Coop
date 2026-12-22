# Co-op work and test plan

[Remaining work](Remaining-work.md) is the acceptance checklist. [Test history](Test-history.md) records individual results. This plan assigns each of the 17 workstreams to one implementation group. Four release checks reuse the same sessions. No single desktop pass closes a live requirement.

## Implementation groups

| Group | Primary IDs | Work to finish | First evidence |
| --- | --- | --- | --- |
| Recovery | G1 N1 | Reconcile ownership, parked avatars, retained equipment and stage changes. | Track one gun, both sides of the 30-second cutoff, fresh process, no second copy. |
| Transactions | C4 E1 | Complete vending interactions, ATM transfers, purchases, trades and private extraction. | One durable owner per item and one debit or credit per receipt after two reopens. |
| Campaign | C1 C2 C3 C5 | Finish native objectives, story, variants, doors, alternate routes and rewards. | Same layouts, correct contributor, exact history and payouts across extraction, wipe and repeat. |
| Combat | G2 G3 G4 A1 | Validate weapon state, additional assemblies, downed interactions, rescue and targeting. | One valid discharge or hit, zero credit for rejected actions, no controls while down. |
| Connections | N2 N3 N4 V1 | Verify admission, timing, voice privacy, tracking and WAN recovery. | Reject mismatches, measure direct and relayed routes, confirm push-to-talk stays muted until pressed again. |
| Sandbox | S1 | Finish both ranges, resets, moving targets, individual equipment and replicated scores. | Same targets and score on all peers, clean reset and unchanged campaign accounts. |

Start recovery and transactions together on separate files. Work on campaign and combat against the same item and objective IDs. Connection and sandbox work can proceed independently of save fixtures. One integrator owns shared hooks, protocol changes and builds. One native job owns the shared ports and latest-log folders. Use independent helpers for implementation, review and archived evidence during a run.

## Shared test sessions

Run `./tests/PlanChecks.ps1 -Work G1,N1,C4` for the first checks to run on a change. Add `-Related` to include every session that also exercises those IDs. A dash indicates follow-up coverage. Omitting `-Work` lists the full plan. Commands are examples from the repository root. Each named session appears once, even if several selected IDs need it. Each session may involve multiple launches. The focused cases below supplement the detailed acceptance tests in the checklist.

| Session | First check for | Covers | Action | Keep as evidence |
| --- | --- | --- | --- | --- |
| Local checks | All | All | `./tests/CheckLocal.ps1 -Compatibility` after dependency restore, with the lab idle | Build hash, checks across paths and line endings, loopback, backup and restore results. |
| Ownership restart | G1 N1 | N1 G1 G4 C2 C4 C5 E1 A1 | `./tests/GuestRestart.ps1 -Stacks -VerifyDrops -PrivateGrid -ParkedReward -OfflineHost` | Same guest identity in a new process, twelve distinct drops, private gun returned, one reward, AI reacquisition, offline fallback. |
| Lost equipment | - | G1 G2 N1 N3 | `./tests/OutfitLoss.ps1` | Exact missing and recovered sequences, item tokens, actual host drops, separate offline coin. |
| Loaded trade | C4 | G1 G2 G3 C4 E1 N2 | `./tests/Trade.ps1 -FacilityShuffle` | Successful startup with matching plugins, original chamber, magazine, attachment, both account deltas and no outstanding trade. |
| Private gun | G3 E1 | C1 C2 C3 C4 E1 G2 G3 | In a fresh shell set `RETUBED_COOP_TRIAL_GUN_GRID`, `RETUBED_COOP_TRIAL_GRID_GUARD` and `RETUBED_COOP_TRIAL_SAVE_RETRY` to 1 and `RETUBED_COOP_TRIAL_SEED` to -2000510018. Run `./scripts/Start-Hub.ps1 -Pair -Campaign -FacilityShuffle`. | Require refused swaps and fire, unchanged withdrawal, one durable extraction after retry. Verify using `./tests/VerifyRestartAccounts.ps1 -Profile <guid> -GuardPistol`. |
| Payment recovery | C5 | C4 E1 C5 | Run `./tests/StoreRestart.ps1` separately with `-SplitPurchase`, `-MovedOutlet`, `-BeforeCredit`, `-Deposit` and `-Trade`. Run `./tests/PayoutRestart.ps1 -BlockJournal` on its own slot. | Require one holder credit on both sides of wallet replacement. Compare accounts and receipts after each interruption. Use `./tests/VerifyRestartAccounts.ps1 -Profile <after> -BeforeProfile <before> -SplitPurchase` on the matching merchandise pair. |
| Campaign continuity | C1 C2 C3 | C1 C2 C3 C5 G1 E1 A1 | `./tests/FullCampaign.ps1 -AutoGrid` with `$env:RETUBED_COOP_TRIAL_GRID_LATE_DRAW='1'` in that shell only, then a separate `./tests/FullCampaign.ps1 -FacilityShuffle` | Six paired layouts, actor counts, carried IDs, single extraction, saved history. Reuse a completed profile as a read-only seed for later fixtures. |
| Shuffled recovery | - | C1 C3 C4 G1 N1 N2 E1 A1 | `./tests/ShuffledGuestRestart.ps1 -CompletedProfile <guid> -SecondFacility` and separately `./tests/TravelRestart.ps1 -FacilityShuffle -Uploads -InterruptedPeer Guest` | Guest with different history follows host and rejoins Habs. Staged save recovers each player's own uploads. |
| Weapons and rescue | G2 G4 A1 | G1 G2 G3 G4 C2 A1 | Run `./scripts/Start-Hub.ps1 -Pair` separately with `-Magazine`, `-Pistol`, `-Rifle`, `-ReturnFire` and `-Revive`. Add `./tests/InternalMagazine.ps1 -Stash` for tube changes. | Native credits, manual slide and reload, supports, rejected shots, rescue, exact rounds and chamber state. |
| Range checks | S1 | S1 G2 N3 | `./tests/SmallRange.ps1 -Moving` and [large range trials](Sandbox-trials.md) | Motion at shot and score, both restart directions, return to Hub, no campaign changes. |
| Clean installation | Distribution N2 | Distribution N2 | Before play, install in a clean isolated location and record solo state. After play, test upgrade, rollback and disabled-mod solo launch on separate copies. | Dependencies, mismatched client refusal, matching DLL hashes, restored accounts, unchanged solo files and package review. |
| LAN headsets | VR V1 | VR N1 N2 V1 G1 G2 G3 G4 C2 C4 E1 | Two PCs. Test station, shared origin, mirrors, gloves, pings, mute and focus loss. Trade a loaded gun, withdraw, hand it back, dry-fire, revive and reconnect before and after 30 seconds. | Both perspectives, physical grip and holster alignment, microphone privacy, health, position, ownership and balances. |
| Direct internet | Campaign N3 N4 | Campaign N3 N4 C1 C2 C3 C4 C5 E1 A1 S1 V1 | Confirm direct Tailscale path on separate networks. Play a full campaign, native mission turn-in, guest exit and both ranges. | Record route, latency, jitter, targets, shared credits, extraction, score and solo state. |
| Relayed internet | Campaign N3 N4 | Campaign N3 N4 N1 G2 C5 S1 V1 | Confirm a relayed route after relaunch. Repeat the same interaction and moving-target segment. Wipe, replay and reopen twice with the same accounts. | Compare delay and voice against direct play. Verify history, stashes and ledger changes. |
| Four players | Load | Load N1 N2 N3 V1 C4 C5 G1 G4 E1 A1 S1 | Four live players. Repeat required campaign and range cases, include a crowded fight, competing buyers, a parked payout and a third player taking dropped gear. Travel while a guest is absent and reject the old ticket. | All logs, CPU, frame times, packet rate, bandwidth, interaction delay, voice quality, unique ownership and receipts. |

## What must stay separate

- Manual send, parked extraction and automatic exit are different outcomes. Test them separately. The before-credit and after-credit failures also require different stops. Reuse a matching archived fixture for recovery branches where supported.
- Keep the same accounts for continuity and repeat play. Fork disposable copies for intentional corruption, interrupted payments and rollback. A new empty profile cannot prove ownership recovery.
- Simulated refusal to drop equipment does not test a real early rejoin. Use a timed reconnect before 30 seconds and another after the deadline. Repeat the combined restart checklist with the save locked on an isolated copy.
- Record actual direct and relayed connections. A local latency simulation cannot substitute for either. Test both on the same candidate and retain each peer's logs.
- Recheck only affected sessions during development. Rerun all release evidence on a single final candidate. If a build changes, mark affected evidence for retest. Never infer sign-off from a coverage row or from archived logs alone.
