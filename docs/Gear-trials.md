# Personal gear trials

[G2 remains open](Remaining-work.md). The [magazine](Test-history.md#protocol-62-offline-magazine-swap) and [suppressor and stack](Test-history.md#protocol-62-accessory-and-stack-swaps) runs passed with two scripted desktop clients on loopback. They exercised automatic recovery with the guest process still running. Physical trigger input, recovery from a blocked cleanup in VR and ownership of individual cartridges still need verification.

## Repeat the desktop runs

Follow the [lab setup](Development.md#run-the-lab) and rebuild both peers from matching sources. Close the game between runs. Use a fresh PowerShell window in the project root for each run so trial flags do not carry over. Run one pair at a time.

Start each run with these settings.

~~~powershell
$env:RETUBED_COOP_TRIAL_SEED = '-2000510018'
$env:RETUBED_COOP_TRIAL_DISCONNECT = '1'
$env:RETUBED_COOP_TRIAL_GUN_GRID = '1'
$env:RETUBED_COOP_TRIAL_HARNESS = '1'
$env:RETUBED_COOP_TRIAL_DRAW_TETHER = '1'
~~~

Choose one block below. Both swaps use the left hand to hold the removed part while the right hand holds the tethered pistol. Leave other draw and stack modes unset.

### Run 1 • Magazine

~~~powershell
$env:RETUBED_COOP_TRIAL_MAG_SWAP = '1'
./scripts/Start-Hub.ps1 -Pair -Campaign
~~~

The guest should log `PASS removed original three-round magazine and kept same-seed one-round replacement.` Check that the unrelated backpack addition also survives.

### Run 2 • Suppressor and backpack stack

~~~powershell
$env:RETUBED_COOP_TRIAL_ATTACHMENT_SWAP = '1'
$env:RETUBED_COOP_TRIAL_STACK_REMAINDER = '1'
./scripts/Start-Hub.ps1 -Pair -Campaign
~~~

The guest should log `PASS removed original suppressor and kept same-seed offline replacement.` Match all four coin seeds across the logs. Each original should appear in exactly one host drop. Both additions should remain in one guest stack and neither should appear in a host drop.

Use `./tests/CheckPrimerSwap.ps1` for a separate same-count swap. Both magazines carry three rounds and share a seed. Check that the host receives live/live/spent and the guest keeps spent/live/live after losing the original assembly.

For G2.04 use `./tests/CheckPrimerSwap.ps1 -ForeignMagazine -RetryCartridge`.
This includes the same-seed primer check, the loose casing and live round on
a disposable copy, and an interruption after the indexed spare loses the
transferred round. Require the same anchor, sequence and token on retry.
Use `-ForeignMagazine` alone for the uninterrupted path. Add `-RequireLoose`
when replaying newer logs to reject archives missing the chamber proof.

For both runs check the host's 30-second release for one M1911A1 with a loaded chamber, three magazine rounds and one mount. Require both Hub smoke checks to pass and both game summaries under `build/lab` to show zero exceptions.

## What identifies the weapon

The host checks the guest ID and the weapon's nonzero instance token. Two pistols of one model can share a catalog ID and seed while carrying different tokens. Moving one pistol between hands preserves its token. These tokens identify objects within the session and provide no player authentication.

For a personal shot the current hand must match the model and token, be free of shared and rescue grips, and place the muzzle within 0.5 m of the shot. A current conflicting inventory record or a completed transfer rules out that shot. A network acknowledgment alone cannot establish that the host spawned a projectile. [ShotOwnership](../tests/ShotOwnership.cs) checks these distinctions. The swap trials also check the actual local components because two magazines or accessories can have the same seed.

## If automatic recovery stalls

Keep the guest game open and the host in the same level. Check the guest log for `Waiting for transferred gear.` The guest checks the batch against the last confirmed assembly before moving the player. A failed check leaves the host avatar parked. A later native removal can also fail after repositioning. Completed removals stay recorded while the guest retries the remaining items. Recovery requires the complete receipt and a fresh pose.

Use normal grips to restore the original private assembly where possible. Remove newly added accessories and free any original part mounted on another private weapon. Refit the actual original parts if needed. If the log requests an empty backpack, move its remaining contents out. Wait for automatic recovery and confirm each original was removed only once. If a piece is shared, inseparable or missing, record the unresolved state. Avoid deleting objects or changing levels to force a pass. [DropObserver](../tests/DropObserver.cs) covers blocked receipts, delayed replies and retry after partial removal.

## Controller checks still required

Use fresh shells without trial flags. On two PCs launch `./scripts/Start-Hub.ps1` and use the [multiplayer station](Development.md#multiplayer-station) on a trusted LAN. Use isolated co-op profiles and keep the level active.

1. Give the guest two pistols of the same model. Distinguish them by magazine counts and one detachable accessory. Record each hand, holster, chamber and magazine before drawing. Swap hands, holster, draw quickly, reload and detach the accessory. Compare both players' views after each move.
2. Fire each loaded pistol at a controlled target, then try an empty chamber. Compare host impacts, damage and any active Shoot objective. Require one credit per qualifying shot and none for dry fire. Repeat after downing and revival.
3. Hand a weapon over and back through shared pickup. Try simultaneous grabs and a stale trigger pull from the former holder. Only the current holder should consume ammunition or cause damage. Repeat with a trade and check each wallet and stash once the sale settles.
4. Interrupt only the guest connection. First restore it before 30 seconds and check for retained gear. Repeat beyond 30 seconds and wait for the host to see the drop. Change one magazine or detachable accessory offline. Have the host pick up the original before reconnecting. Confirm that the guest keeps only the replacement and cannot fire, deposit or extract the transferred copy.
5. Repeat with a changed nested mount to exercise the blocked path if the original was confirmed. Record whether recovery waits and whether restoring the original assembly unblocks it. Repeat the interruption after recovery and check for duplicate drops. Record unsupported cases separately, including semi-permanent mounts and loose or mixed rounds.

Record build, role, timing, item counts, chamber state, attachment details and objective deltas on each side. Keep profiles, session tickets and raw logs private.
