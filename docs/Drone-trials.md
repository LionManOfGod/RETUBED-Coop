# Campaign drone trial

The first desktop run exposed a guest cleanup exception. The revised trial adds temporary deactivation and reactivation. **A clean rerun is still required.**

## Run the trial

Follow the [lab setup](../README.md#run-the-lab). Close the game, rebuild the matching peers and run one pair at a time from the project root. In a fresh PowerShell window, use the following command for the first facility.

~~~powershell
$env:RETUBED_COOP_TRIAL_DRONE = '1'
./scripts/Start-Hub.ps1 -Pair -Campaign
~~~

To repeat the route that exposed the exception, install Facility Shuffle 1.12.0 as described by the [launcher](../scripts/Start-Hub.ps1). Run this separately with the same trial flag.

~~~powershell
./tests/FullCampaign.ps1 -Seed 313005737 -FacilityShuffle
~~~

Start a fresh campaign. The fixture runs only at stage zero. Close the trial shell before normal play.

## Expected evidence

Both peers spawn a native buffing drone after the first facility opens. The fixture sets its team to hostile, sets buff range to zero and freezes the root rigidbody. The [trial](../src/Plugin/FacilityDrones.Trial.cs) reserves drone ID 1.

| Peer | Checks |
| --- | --- |
| Host | Require a native AI entity. Move it one metre, disable its component for 1.8 seconds and re-enable it with ID 1. Retire it after another 1.2 seconds. |
| Guest | Suppress the native hostile copy. Check that the rendered copy has a mesh and no collider, rigidbody or game scripts. Observe movement over 0.35 m, expiry during the pause, a new view for ID 1 and removal after retirement. |

Check both current player logs in `build/lab/PairHost/logs` and `build/lab/PairGuest/logs`. Require each of these lines once on the indicated peer, successful launcher completion and zero exceptions in both summaries.

~~~text
Host   [Drone] PASS host re-enabled the original native drone with ID 1.
Host   [Drone] PASS host moved and retired native hostile drone.
Guest  [Drone] PASS guest expired and restored the same drone ID before retirement.
Guest  [Drone] PASS guest removed native hostile and followed and retired passive drone.
~~~

## Protocol 63

[Message type 63](../src/Networking/PoseSession.Drones.cs) carries a 72-byte host update in the active campaign. After the 32-byte header come the sequence, facility drone ID, catalog ID and tracked pose. The host publishes active drones every 50 ms. A zero catalog ID retires the drone permanently for this facility. The host sends that packet twice. The guest ignores older updates and rejects a different model for a live ID.

Temporary disablement pauses updates. The [guest view](../src/Plugin/FacilityDrones.cs) expires after one second of silence and can return on a newer update. A received retirement prevents a delayed packet from reviving it. These rules exclude the Hub and sandbox. Friendly actors and objects under a player, storage item or interactable are excluded from drone registration.

## First run and open checks

On 2026-12-21 the shuffled route began in Warehouses with layout `A9F1DE63`. Host `player_20261221_194503.log` and guest `player_20261221_194516.log` recorded the original movement and retirement checks for `WeenieBot_Ammo`. The guest also logged a `NullReferenceException` at lines 4042–4044 in `VisualEffectDef.ReleasePrefab` from `Weenie.OnDestroy` during generation. The revised cleanup deactivates the guest drone immediately and defers destruction while the effect loads. Check the full logs, including the period before the fixture starts.

Facility actor totals count Sosigs separately. Verify naturally generated drones, late spawns, guest rejoin, visibility in rooms away from the host, lost retirement packets and friendly or carried items independently. The passive view displays the host pose. Guest projectile hits, kill credit, module effects and physical headset play still need in-game confirmation.
