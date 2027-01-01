# Live co-op checks

Use these cases with the [test plan](Test-plan.md) and [remaining work](Remaining-work.md).
Run cases sharing a session on the same build and accounts. Repeat a case
when its inputs change. Sandbox and both ranges are deferred. Leave the
combined campaign release check open until the deferred checks resume.

## Record each attempt

Use H for the host, G for the guest, B for another buyer and W for a witness.
Keep the evidence private. Omit room codes, network addresses and tickets
from shared notes. Record one line per case and variant.

| Build and date | Case and variant | Players and route | Starting state | Actual result and final state | Evidence | Outcome |
| --- | --- | --- | --- | --- | --- | --- |
| | | | | | | Untested |

- Save the revision, plugin hashes, game build, headset refresh rates, campaign slot, seed, stage, Shuffle version and flags once per session. Retain each player's log and the host's event times. Use the host's last accepted pose to time an absence. A gap measured only on the guest cannot prove which side of the deadline ran.
- Record each item's owner, location, instance ID, magazine and attachment IDs, chamber state and primer order. Track cash and stash counts per player. Distinguish identical models. If a required ID, timestamp or receipt is unavailable, mark that check **inconclusive** and add instrumentation before repeating it.
- Mark **pass** only when every stated result matches. Mark **fail** for any contradiction. Mark **blocked** for a missing device, partner or route. Never count a skipped variant as a pass.
- Stop wider testing on a duplicate, lost payment, damaged checkpoint or solo-save change. Close clients, preserve logs and both copies of affected saves, and reproduce on a clone. Do not overwrite the failing profile.

## LAN headsets

Start with the [station setup](Development.md#campaign-and-rejoin-on-a-trusted-lan). Use disposable co-op profiles. Reuse accounts across L1–L5. Do station and sale checks in the Hub, L5 on separate launch branches and L4 inside the facility. Repeat L6–L8 from equivalent starting gear.

| Case | Actions | Required result and evidence |
| --- | --- | --- |
| L1 · N2, G3 | Check **Network → Back** keeps LAN selected and the Join keypad has six digits. Try a deliberately mismatched guest build, then relaunch with matching builds. Join by station. Stand at the same landmark, turn, crouch, teleport and use each hand. Swap clothing and holster a pistol. | Mismatch cannot enter or alter the slot. The accepted guest spawns once. Use station Disconnect and Join in the Hub before launch. Compare both views against the landmark and mirrors. Left and right gloves, body, holster and item match the wearer after every move. |
| L2 · V1 | With empty hands, double tap right for location and left for danger within 350 ms. Replace one ping before six seconds. H and G each speak while pressing the left stick. Release, move beyond 20 m, return, mute and unmute with an empty right hand at the right ear, looking at the speaker and pressing right primary on the prompt. Lose focus and reconnect while holding push-to-talk. | Both views agree on location, type, replacement and six-second expiry. Check the transmit indicator as well as playback. Each listener hears the correct speaker only in range and when unmuted. Release stops transmission. Focus loss and reconnect require a fresh press. Record each direction separately, including any accidental controller action. |
| L3 · C4, E1, G1, G2 | Record balances. G buys one boxed gun, unzips it, stores it and draws it. H then hands G a loaded, fitted gun. Hand it back, grip with two hands, fire once with a live round, then dry-fire empty. Return the gun to G. | Exactly one buyer debit and one copy of each gun. Both views agree on owner, attachments and spent/live order. One live shot changes ammo and produces at most one intended hit. Empty trigger causes no projectile, damage or credit. |
| L4 · C2, G4, A1 | Give H and G opposite health or equipment conditions for a named task. Try the ineligible action, then the eligible one. Down G, attempt a shot and exit, interrupt revival, keep H standing for over 60 seconds after G falls, move the ragdoll and finish revival. Break line of sight to the last visible player. | Record objective counters before and after each attempt. Zero credit for the rejected action and one increment for the accepted contributor. Downed actions fail, interrupted revival does not complete, G remains revivable throughout and completed revival restores control once at the ragdoll’s feet. Record enemy targets and any pursuit of an unavailable player. |
| L5 · C1, C3, C4 | Join with different merchant rescue histories. Check the host's stage and shops on both peers. Disconnect G after an accepted launch but before dispatch. Repeat with an unlocked paid kit on H's funded disposable account. Rejoin and retry. | For a departure confirmed by H before dispatch, zero level starts and zero debits. Hands and pause recover. One retry loads the same destination on both peers and charges H only the accepted price once. G's balance stays unchanged. Record launch, disconnect, reservation, arrival and balances. |
| L6 · N1, G1 | G holds the tracked gun. Interrupt connectivity until H confirms parking. Restore it before 30 seconds. Separately close G's game, relaunch at normal speed and choose Rejoin level. Hold the original grip as tracking resumes with the trigger released and no conflicting contact. | H sees one stationary avatar until return. Position and health match. For a fresh standing guest, confirm the original hand within 750 ms of signed return. Opening the hand releases once. Log the actual gap for each variant. A slow restart belongs in L7 and leaves the early variant open. |
| L7 · N1, G1, C4 | Repeat beyond 30 seconds. H picks up the released gun. Restart G and try the old grip. Repeat with a private extraction pending and a second loss before refreshed gear arrives. | Avatar stays, gear releases once, H keeps the exact gun, G gets no copy. Trace the pending item to a single final owner or one private receipt. Compare both accounts after two reopens. Use loopback for exact 29,999/30,000/30,001 ms boundaries. |
| L8 · N1, C4, E1 | Leave G absent while H changes stage. Attempt the old ticket. In the lab scripts, separately use a disposable Hub copy for a locked stash withdrawal, then unlock and retry. Mark blocked without a lock fixture. | Old avatar clears and H rejects the absent guest's stale ticket. Check local ticket removal separately on connected clients. No stash change or item on rejection. One fewer stash entry and one item after retry. Wallet unchanged in both cases. Verify balances, stash, task progress and solo state after two reopens. |

## Private internet and campaign

Use the [private room instructions](Player-guide.md#private-internet-rooms-with-tailscale).
Use separate networks and add `-Voice PushToTalk` on both PCs. Record route type before and after each segment.
Confirm the route at both ends for admission, play and reconnect. If the route changes, split the measurements and repeat the missing segment.

Include the station checks in W1 with free accounts and no port forwarding.

- Start the direct run without `-Tailscale`. On a signed-out test PC try **Network → Use Tailscale**. A failed check must leave LAN selected. Choose **Open Tailscale**, check the Windows tray and sign in there. Opening the app alone must leave the mode unchanged.
- Before G joins an otherwise empty test network, H should see a no-peer error. Once both devices are visible, repeat **Use Tailscale** on both PCs without relaunching. Check **Back** preserves Tailscale. Switch to **Use LAN**, check the empty six-digit keypad and switch back. Holding the trigger must never activate the next button.
- H hosts and G joins with all twelve digits. Check one admission and no network switching while connected. On G's fresh L6 launch in LAN mode, the private **Rejoin level** action must stay hidden until **Use Tailscale** restores the eligible ticket. Keep H on the same floor and record both L6 gaps.
- For the relay run, relaunch both with `-Tailscale` and repeat admission and recovery. Mark unavailable sign-in or peer-change checks as blocked. Never record account details or raw status output.

| Case | Actions | Required result and evidence |
| --- | --- | --- |
| W1 · N3, N4, V1 | Run L2, L3 and L6 over a confirmed direct path. Relaunch over a confirmed relay and repeat with the same roles and gear. | Preserve the LAN outcomes. Record latency, jitter, packet loss, reordering, duplicates, voice interruptions and time from grip to visible handoff per route. Label unavailable measures. |
| W2 · C1–C5, E1 | On a direct route finish a campaign using a natural mission turn-in, a guest exit and a private extraction. Repeat the affected stage with an alternate exit and with Shuffle enabled on both PCs. | At every transition compare host seed, destination, layout, doors, rescue flags and recorded scores. Match each task to its contributor and each reward to one receipt. Confirmed grids settle once on exit. Abandoned loot outside those grids stays out of private storage. |
| W3 · C5, E1, A1 | On a relay keep the accounts, finish a native task, deposit at an ATM, leave other loot behind, wipe and play again. Reopen twice. | Only the depositor receives the deposit. No abandoned loot or duplicate reward. Record both histories, native objectives, enemy behavior, final balances and unchanged solo progress. |

## Four live players

| Case | Actions | Required result and evidence |
| --- | --- | --- |
| F1 · G1, C4, E1 | H offers the same item to competing G and B. W watches. Repeat with a guest seller. Race two purchases, then at one ATM race two deposits using distinct recorded coins. | Exactly one buyer, one item and one payment. Losing balance unchanged. Each accepted coin credits its holder once. Retry a refused holder after the 200 ms cooldown. All four views and the reopened records agree. |
| F2 · N1, C2, G1, G4 | During combat park G with a payout pending. B attempts pickup before and after expiry. W watches the belt, hand and pack. Disconnect W as well, return G in a fresh process, then W. Repeat with private extraction pending. | Record both gaps independently. No early pickup, one later owner, no gear reappearing on either return. One payout to the eligible owner. Repeat L8 with one guest absent. |
| F3 · N3, V1, A1 | Capture equal-duration idle and crowded combat samples at two and four players in the same area. Include a voice exchange, revival and mid-fight disconnect. | Record duration, hardware, player and actor counts, host CPU, frame-time median and p95, packets and bytes per second in each direction, interaction delay and audible gaps. Report stalls, dropped inputs and desync with timestamps. No performance budget is approved yet. Leave performance sign-off open until measured results are reviewed. |

## Distribution on an isolated copy

| Case | Actions | Required result and evidence |
| --- | --- | --- |
| D1 · Distribution, N2 | Start clean, follow the installation instructions, test missing dependencies, install the candidate, then repeat L1. | Record versions and file inventory. Missing dependencies produce a clear failure without touching saves. Matching installs connect. Incompatible builds stay out. |
| D2 · Distribution, C4 | Back up each profile, upgrade, resume a saved game and compare records. Close both games. Roll back on a separate copy with its matching pre-upgrade backup. Disable co-op and launch solo. | Preserve player identities, inventories, receipts and solo progress. Never load a pending transaction with an older build. Record backup and restore results, both version hashes and solo comparison. |
| D3 · Distribution | Review the exact candidate inventory and run `../Test-CoopReleaseFiles.ps1` after commit on the development PC. Inspect the actual package contents independently and match the hashes to the tested revision. | No game assets, personal saves, private logs, credentials or tickets in the package. Keep the candidate local. |
