# Large-range desktop trials

Run these from the project root in a fresh PowerShell window with the game closed. Build once. Each launch runs a host and guest over loopback with separate disposable profiles. Wait for both to exit before starting another trial or rebuilding. Leave `RETUBED_COOP_RANGE` unset so the large range loads.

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

Close this PowerShell window after testing to discard the trial settings. For a failed run, compare the newest player logs under `build/lab/PairHost/logs` and `build/lab/PairGuest/logs` locally. Record the last successful check and the first exception.

## Recorded restart run

On 2026-12-21, protocol 62 desktop logs `player_20261221_184709.log` (host) and `player_20261221_184722.log` (guest) showed the following results.

- The host kept kit 1 on AdvanceChallenge (course 1909353732) and reported `dropped=9+2`. The empty guest applied kit 2. Both logged `PASS fixed kits=16 preserved=8` and `PASS practical layouts=15`.
- Both recorded 100 bullseye points, `A=1 steel=1 shots=2 time=1.236111 angle=-90.0`, and a successful spinner hit and reset.
- Both recorded the guest lifting equipped pistol 5 and returning to the Hub with unchanged accounts.

Penalties were disabled for this run. Separate PCs, VR controls and real network loss still need testing.
