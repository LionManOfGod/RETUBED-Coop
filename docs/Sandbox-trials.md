# Sandbox desktop trials

## Small range

With a current build and the game closed, run the combined check once from the project root.

```powershell
./tests/SmallRange.ps1 -Moving -ResetScore -Handback
```

The pair uses disposable profiles. The script holds the built DLL open for reading and compares solo save state before and after the launch. Use the switches individually to isolate a failure. Omitting them runs the original bay restart and scoring checks.

- **Moving target.** Check target displacement at guest fire and host completion. Both peers must record the 100-point hit.
- **Score reset.** After 37 points, both peers must observe an idle score and clock of zero. The next round must start at zero before reaching 11 points. Compare the three consecutive score revisions.
- **Handback.** The guest lifts a loaded pistol and releases it. The host takes it in the native right hand with firing blocked, then drops it. Require matching owners and pistol ID on both peers. Each release advances the epoch once. The magazine retains three rounds, the chamber stays live and the attachment stays fitted.
- **Return.** The guest requests the Hub through the wrist menu. Check both unchanged account results.

For a read-only replay, use the original switches and add `-ReplayLogs <host-log-name>,<guest-log-name>`. Replay checks logs only. It cannot repeat the solo save comparison. Use `./tests/SmallRangeEvidence.ps1` for synthetic verifier checks. Confirm physical controls, manual handback and lossy network behavior separately on headsets.

## Large range

Run these from the project root in a fresh PowerShell window with the game closed. Build once. Each launch runs a host and guest over loopback with separate disposable profiles. Wait for both to exit before starting another trial or rebuilding. Leave `RETUBED_COOP_RANGE` unset so the large range loads.

### Combined large range checks

Run both directions once per build. Each command starts a fresh pair, holds the DLL open and checks solo saves around the run.

```powershell
./tests/CheckRangeDuo.ps1
./tests/CheckRangeDuo.ps1 -Reverse
```

The first pair leaves the host equipped through the same-course restart. The reverse pair leaves the guest equipped. Both include kit snapshot loss, all 15 layouts, the no-shoot and boundary trial, and a shared practical score. Use the individual trials below to isolate failures. The original two-shot shared pistol trial remains available separately.

1. The guest lifts the equipped pistol. The host drives native fire on that pistol and a separate host pistol. Check shots and outside shots after each event. Guest inside gives 1/0, dry fire stays at 1/0, host outside gives 2/1, moving the boundary stays at 2/1, guest outside gives 3/2 and host inside gives 4/2.
2. Both cards must show the same result. Guest dismissal survives at least two repeated updates and 950 ms. The host keeps its card for at least 2.5 seconds. A fresh setup starts at 0/0 and both peers reach the next idle revision with the same guest pistol, owner and epoch.
3. Both return to the Hub with unchanged accounts. This checks attribution to a shared score. Individual leaderboards, physical trigger input and real network loss are outside this trial.

Run `./tests/RangeDuoEvidence.ps1` to check the verifier using synthetic data. For a read-only replay use `./tests/VerifyRangeDuo.ps1 -Profile <guid> -HostLog <host-path> -GuestLog <guest-path>`. Replay covers the shared result, dismissal, reset and return. The launcher checks kits, penalties and layouts separately.

The following manual recipes use the original guest-only scoring trial.

## Restart with one player equipped

```powershell
& ./scripts/Build.ps1
$env:RETUBED_COOP_TRIAL_SANDBOX = '1'
$env:RETUBED_COOP_TRIAL_KIT = '1'
$env:RETUBED_COOP_TRIAL_KIT_RESTART = '1'
& ./scripts/Start-Hub.ps1 -Pair -Campaign
```

The guest sees the first round running. The host then suppresses the snapshots carrying the first kit, the restart setup and the first two running snapshots with the new kit. The next complete update must restore the same course for the guest. Check for both messages in the newest host and guest player logs.

| Peer | Required message |
| --- | --- |
| Host | `PASS same-course restart host retained kit 1` followed by a positive drop count and `+2` |
| Guest | `PASS same-course restart empty guest received kit 2` |

Both players must retain their own items through the remaining layouts and return to the Hub with unchanged accounts. The launcher checks that all 15 layout summaries match. The test simulates missing target snapshots at the sender. Other traffic continues normally.

## No-shoot and boundary penalties

After both processes exit, keep the same settings and run a second pair.

```powershell
$env:RETUBED_COOP_TRIAL_PENALTIES = '1'
& ./scripts/Start-Hub.ps1 -Pair -Campaign
```

The host places a temporary firing box around the guest’s starting head position and removes the scoring zones from a paper target marked as a no-shoot. The guest shoots that target inside the box, moves outside and hits steel. The host log must show `PASS first guest shot inside on no-shoot paper` before the steel shot. Both logs must show `A=0 steel=1 shots=2` and matching `PASS guest no-shoot=1 outside=1` lines with the same penalty and score. The trial counts one miss, checks the steel points and adds the penalties for untouched paper zones, the no-shoot and the out-of-bounds shot. The final score must equal the steel points minus those penalties.

## Combined run with the guest’s shared pistol

Use the following settings in a fresh window to run the restart, penalty and shared-weapon checks together on the same build.

```powershell
$env:RETUBED_COOP_TRIAL_SANDBOX = '1'
$env:RETUBED_COOP_TRIAL_KIT = '1'
$env:RETUBED_COOP_TRIAL_KIT_RESTART = '1'
$env:RETUBED_COOP_TRIAL_PENALTIES = '1'
$env:RETUBED_COOP_TRIAL_SHARED_RANGE = '1'
& ./scripts/Start-Hub.ps1 -Pair -Campaign
```

After the layout checks, both players return to the range lobby. The guest lifts a loaded shared pistol with its magazine and attachment. The host calls the native firearm code while the guest still owns the pistol. The trial puts the two players on opposite sides of a temporary boundary, then moves the box between shots. This tests attribution of a shared weapon under guest control. Physical trigger input and a manual handback still need separate checks.

1. Both logs must show `PASS guest lifted equipped pistol` with the same item ID.
2. The host must log `PASS shared guest inside and dry fire unchanged`. The first live shot counts once inside the box. Firing again on the spent chamber must leave both counters unchanged.
3. The second live shot counts outside the box. Both logs must show `PASS shared guest score shots=2 outside=1`. The guest checks the practical scorecard before requesting the Hub return.
4. Both players must log `PASS sandbox return with unchanged account`.

If the host loses the guest trigger owner, the pistol has no live round or the host and guest are on the same side of the boundary, the trial fails before scoring that shot. A missing guest scorecard or Hub return also leaves the run incomplete. Check both logs even if one side reports success.

## Reverse restart with only the guest equipped

After the combined run exits, use the following settings in a fresh window. Keep the large range selected.

```powershell
$env:RETUBED_COOP_TRIAL_SANDBOX = '1'
$env:RETUBED_COOP_TRIAL_KIT = '1'
$env:RETUBED_COOP_TRIAL_KIT_RESTART = '1'
$env:RETUBED_COOP_TRIAL_KIT_REVERSE = '1'
$env:RETUBED_COOP_TRIAL_PENALTIES = '1'
$env:RETUBED_COOP_TRIAL_SHARED_RANGE = '1'
& ./scripts/Start-Hub.ps1 -Pair -Campaign
```

The host holds a temporary magazine during the first grant, so only the guest receives kit 1. The trial removes the magazine and checks that the host is empty before restarting the same course. It suppresses the first two snapshots with kit 1, the restart setup and the first two running snapshots with kit 2.

- Host must log `PASS same-course restart empty host received kit 2 dropped=2+2`.
- Guest must log `PASS same-course restart guest retained kit 1`. The trial compares the guest’s original equipment objects after the restart.

## What restart checks cover

Protocol 62 lets the host wait up to 250 ms for a draw pose after receiving a personal shot request. The host discards queued requests if the course or bay changes during that wait. The desktop trial checks that the host changes the round counter on a same-course restart and a same-bay teleport. It does not inject a shot into the queue during the reset.

Protocol 63 adds the round to each personal shot and target snapshot. The loopback test sends an old shot for the first time after a same-course restart. It receives an acknowledgement without firing, while a fresh shot passes. The simulated kit losses affect target snapshots only.

Close this PowerShell window after testing to discard the trial settings. For a failed run, compare the newest player logs under `build/lab/PairHost/logs` and `build/lab/PairGuest/logs` locally. Record the last successful check and the first exception.

## Recorded restart run

On 2026-12-21, protocol 62 desktop logs `player_20261221_184709.log` (host) and `player_20261221_184722.log` (guest) showed the following results.

- The host kept kit 1 on AdvanceChallenge (course 1909353732) and reported `dropped=9+2`. The empty guest applied kit 2. Both logged `PASS fixed kits=16 preserved=8` and `PASS practical layouts=15`.
- Both recorded 100 bullseye points, `A=1 steel=1 shots=2 time=1.236111 angle=-90.0`, and a successful spinner hit and reset.
- Both recorded the guest lifting equipped pistol 5 and returning to the Hub with unchanged accounts.

Penalties were disabled for this run. Separate PCs, VR controls and real network loss still need testing.

## Recorded combined run

On 2026-12-21, protocol 62 passed the combined desktop trial on host `player_20261221_190911.log` and guest `player_20261221_190923.log`. An earlier pair passed the shooting checks but exceeded the original time limit while loading the Hub. The rerun used a 300-second sandbox timeout.

- The first guest shot hit no-shoot paper inside the box. The steel hit came from outside. Both players saw `no-shoot=1 outside=1 penalties=60 score=-55`. The bullseye awarded 100 points and the spinner reset.
- The host retained kit 1 with `dropped=6+2`. The empty guest received kit 2. Both retained eight items across 16 grants and completed all 15 layouts.
- Both saw the guest lift pistol 5. The host verified the first shared shot was inside and dry fire left the counts unchanged. Both recorded `shots=2 outside=1` for the shared pistol. The guest used the wrist return and both accounts were unchanged in the Hub.

## Recorded reverse run

On 2026-12-21, protocol 62 passed the reverse trial on host `player_20261221_191902.log` and guest `player_20261221_191914.log`. The host skipped kit 1, then received kit 2 with `dropped=2+2`. The guest retained kit 1. Both preserved eight items through 16 grants across 15 layouts.

Both logs confirmed 100 bullseye points, spinner reset, `no-shoot=1 outside=1 penalties=60 score=-55` and shared pistol 5 with `shots=2 outside=1`. The host verified dry fire left the counters unchanged. The guest requested the wrist return and both accounts were unchanged in the Hub.

## Recorded interleaved runs

Both protocol 72 desktop pairs passed on 2026-12-22 with plugin SHA-256 `80994E3946CD4579ACD04ACECB4CE349D9581DEBF84455A5551F3534F4D8AB92`.

| Host / guest log times | Retained kit 1 | Received kit 2 | Dropped snapshots | Guest card stayed dismissed |
| --- | --- | --- | --- | --- |
| `025559` / `025611` | Host | Guest | `9+2` | 955 ms across two updates |
| `025757` / `025809` | Guest | Host | `2+2` | 954 ms across two updates |

Each pair completed 15 layouts. Revision 46 counted four shots across both pistols, two outside. The host kept the card open for 2,511 ms. A fresh setup cleared both counters and revision 47 returned to idle with pistol 5 still assigned to the guest at epoch 1. Both pairs returned to the Hub with unchanged accounts. All four processes exited cleanly with zero logged exceptions. Each solo comparison covered two roots and 18 saved entries.
