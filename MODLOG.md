# RETUBED Co-op development log

Use BepInEx 5 with a passive Unity component for the fixed-room tracking test.
The local Player already exposes Head and both InteractionHand transforms.
Keep remote markers independent of Player, collisions, AI and save state.
Build against installed managed references through RETUBED_ROOT.

Start with standalone protocol tests and four local sockets. The first game
test requires independent redirected userdata and the same fixed scene on
two PCs. Validate tracking and disconnects before introducing gameplay hooks.

## Desktop verification

The 100,000-frame codec test and four-socket relay tests passed. In the
two-process Hub test, both clients received remote poses. Interrupting guest
tracking expired the host marker and resuming recreated it. The native AI
writer ran and the native team filter accepted both targets for a synthetic
opposing observer. Live enemy decisions and damage remain untested.

The first pair produced a VirtualJoint shutdown exception in the guest.
The game log was more reliable than buffered BepInEx output at shutdown.
Default primitives used an error shader, so markers now find the bundled
URP Unlit shader among loaded assets. Simultaneous startup once timed out.
With staggered startup the final pair exited with zero reported exceptions
and both Hub checks passed. Headset testing is pending.

## Native guard and guest damage

The desktop Threat trial uses the native AI manager to place a hostile
Operator Guard near the Hub player. The native AI writer and filter ran on
the host. A real guard selected the remote entity and landed projectile hits.
One early run reported VirtualJoint.ResetToLockedPose at teardown.

The first independent guest exited after one damage update. The revised
Pair + Threat test stops the guard after a burst and compares final values
in both game logs. Two hits reduced the guest from 100 to 82.46253 and
then 51.5744247. Host and guest agreed exactly, with zero game exceptions
on that run. This verifies damage in a desktop Hub with offset guest poses.
The guest still needs a replicated enemy representation and weapon effects.

## Host enemy rendering on guests

The host streams four body poses, joint state, equipment references and
gunshot state. The guest uses a rendering-only skeleton and local content
handles. The first camera capture showed the outfit but barely showed the
weapon. The sender now samples the held pose at firing time and the view
snaps the weapon on a shot. An off-axis camera confirmed the weapon
alongside the torso.

The two-process combat test loaded one body mesh, four clothing parts and
two APC9K meshes. The guest's two health revisions ended at 53.249157,
matching the host. Both game summaries reported zero exceptions in this
run. An earlier run logged two VirtualJoint errors at host teardown.
Desktop runs are silent. VR, audio and guest return fire remain unverified.

## Guest return fire

Added bounded retries, replay filtering and host simulation of compatible
single-projectile guest shots. The two-process ReturnFire trial fired one
M1911A1 round after two guard hits. The host credited the guest and both
clients observed head integrity fall from 100 to 99.37641. Guest health
matched at 54.86246. An earlier run hit a VirtualJoint teardown exception.
After explicitly cleaning up trial equipment and waiting two frames before
exit, both summaries reported zero exceptions and no crash. All six test
groups passed. VR firing and live inventory reconciliation remain untested.

## Remote firearms and aim

Protocol v2 carries two held firearm slots. Combat peers render rigid meshes
and host AI receives each remote muzzle through ArmedComp. Added dual wield,
invalid pose, reach and holster checks. All six test groups passed.

The first paired trial built 13 M1911A1 meshes and recorded seven armed
writes. The host again logged VirtualJoint.ResetToLockedPose during Unity
shutdown. This remains intermittent. The final paired run required an unarmed
AI write after six armed writes. It passed with matching health 46.6935959
and zero exceptions on both sides. The scripted trial uses a captured pistol
pose, so real VR grip detection and visual alignment still need headset tests.

## Host-controlled revives and wipe

Type 2 now broadcasts each teammate's health, life phase, remaining bleed
time and progress. Combat mode intercepts lethal Player.Damage through its
native event. A scoped fire gate covers locally held firearms. Red teammate
markers turn green during rescue. Wipes remain terminal in the Hub lab.

Seven standalone groups passed, including four-member rescue arbitration,
tracking interruption, bleed-out and same-stream reconnect. Initial desktop
revive attempts correctly refused contact through Hub geometry. The desktop
head was 20 cm above the raised floor and the scripted chest was below it.
The Revive trial now places each test head 1.65 m above measured ground.
Both clients reported 100 standing, zero down, 30 standing and zero wiped.
Both exited with zero exceptions. Damage to the guest and hand movement
are scripted. Native host lethal damage uses Player.Damage. The trial
does not verify VR grip detection, locomotion limits or campaign teardown.
The ReturnFire regression also passed with matching health 66.7507553 and zero exceptions on both clients.

## Location and danger pings

Added empty-hand trigger double taps, host-validated ping relay with short
retries, and six-second world markers. Plain Pair now waits for both kinds,
compares coordinates and verifies expiry after interrupted tracking. Fixed
the launcher to pass Combat to both processes when requested.

Both paired desktop runs matched positions with no exceptions or crash.
The first screenshots showed rotation near the floor. Using the viewer's
up direction kept both symbols upright in the second capture. All eight
standalone test groups passed. The desktop pair exercises placement with
scripted rays. Live controller gesture and aim alignment still need VR.

## Proximity voice

Added 20 ms mono Opus packets, range-limited host relay, per-speaker
buffering and loss concealment, head-mounted spatial audio sources and
opt-in push-to-talk. Launch defaults to listen-only. Plain Pair uses
synthetic 400 Hz and 700 Hz signals without microphone or sound output.

The 1.1.7 codec built in .NET but required System.Runtime.Extensions in
Unity. That host also hit the intermittent VirtualJoint shutdown exception.
Switched to the pinned Concentus 1.1.6 net35 package and verified matching
binaries in the build and both lab clients. Both decoded the other tone,
matched ping coordinates and exited with zero exceptions. Nine standalone
groups passed, including malformed frame recovery, jitter, packet loss,
replay filtering and guest-to-guest proximity outside host hearing range.
Hardware capture, audible playback and VR control conflicts remain untested.

## Shared melee handoff

Protocol v3 adds grip requests and host-only item snapshots. The host
simulates one body, locks local pickup during guest control and restores
physics on release or tracking loss. Ownership transitions now publish
immediately after a trial exposed stale owner information.

Ten standalone groups passed. The paired Handoff trial spawned a Hammer,
used native host pickup and drop, lifted it over 35 cm via a scripted guest
hand, released it and confirmed native host pickup again. Both clients saw
item 1 at epoch 3 and exited with zero exceptions. The silent desktop trial
disables grip audio on its test item and skips glove collider repositioning
during scripted drops because desktop hands lack initialized VR motion data
and physics. VR grips and throws, native guest inventory, melee attribution
and firearm transfers remain unverified or pending.

## Shared firearm handoff and firing

Protocol v4 carries grip trigger pressure and shared chamber, shot, muzzle
and seated magazine state. The host runs native fire control and assigns
the guest damage source during firing. Guest visuals include the magazine,
muzzle flash and basic shot audio. A fresh trigger release is required
after pickup or a tracking gap.

The first M1911A1 desktop trial exposed a separate native grip safety.
After supplying grip input for the active lease the chamber-only trial
passed. Two paired Magazine trials fired both rounds, including the one
fed by the native magazine. The host recorded two guest damage source
assignments. The final guest observed the magazine and both flashes.
This checks firing and attribution, not projectile hits. Both processes
exited successfully. The last Magazine guest logged one intermittent
VirtualJoint.ResetToLockedPose exception during scene teardown.
The Hammer regression passed with zero exceptions on both clients.
VR aiming, audio playback and guest reloads remain unverified or pending.

## First synchronized campaign entry

Added opt-in Hub departure with the main campaign, host seed, frozen
endpoints, map comparison, a separate gameplay room and facility tracking.
Guest non-friendly Sosigs are removed after generation. The host supplies
the enemy views. Guest repopulation is disabled.

All twelve standalone groups passed, including lost loading messages,
invalid senders, stale seeds, timeout, mismatched layouts and late joins.
Three desktop pairs agreed on the first Upper Reach facility. The first
run checked 17 rooms and resumed tracking. With guest cleanup enabled,
the second pair matched 20 rooms in Nanite Leak weather and 12 replicated
actors. The last pair matched 17 rooms and 9 actors, removed 9 local guest
copies and passed the launcher comparison. All processes exited with code
zero. Teardown logged exceptions in Throwable and VirtualJoint after the
trial checks. VR, later stages, mission state, loot and extraction remain
unverified or incomplete.

## Facility door synchronization

Added host door and lock snapshots, hand-proximity requests for ordinary
controls and campaign layout checks for door positions and control counts.
All thirteen standalone groups passed. A paired desktop run with 32 doors
verified guest opening and host closing. A second seed with 25 doors and
23 controls verified opening, closing, host rejection of a direct guest
request while locked, and unlocking. Both clients saw 11 replicated actors.
Both exited normally with the previously observed Throwable and VirtualJoint
exceptions during teardown. Scripted hand input does not establish VR
alignment, and guest payments, keycards and ranged activation remain open.

## Generated facility loot and guest hip storage

The campaign compares eligible physical loot content including duplicate
counts before admission. Guests deactivate their generated copies and use
host IDs. A host storage transition suspends the generated body and advances
its ownership epoch. Guests can keep a shared item at each hip until drawn,
incapacitated or tracking is lost. These are session-only slots.

All fourteen standalone groups passed, including competing grip requests,
stale ownership, full slots, timeout and slot serialization. Desktop pairs
showed 40, 47 and 49 matching loot views. The first trial moved a generated
scanner. The last two stored, retrieved and released a generated item on
both clients at epoch 3. The last host also stored and removed a Squoin_50
from a native pocket with the same ID. The final run matched 20 actors.
Both clients exited with code zero and logged Throwable and VirtualJoint
exceptions during shutdown. Guest item-specific behavior, native pockets,
currency transactions, persistent inventory and headset testing remain open.

## ATM handoff

Local ATM screens use separate session balances. The host processes
withdrawals and credits the current physical coin holder on contact.
The initial straight-line trial missed the slot. Approaching the native
trigger from the front passed. The host withdrew 50, the guest grabbed
and deposited that coin, and only the guest received 50. The guest then
withdrew it, leaving one shared coin and both balances at zero. Both
desktop games exited with zero exceptions. Fifteen standalone groups
passed. Real hands, multi-grab and persistent accounts remain unverified.

## Public level dispenser and shared recycler

Hub VendOS, inventory and pneumatic extraction remain client-local.
Facility clients request actions through their own RecyclR panels. The
host applies the native resource rules, rescans the chute before consuming
items and shares physical resource packs detected on the shelf.

The first dispense trial produced one shared 200-metal pack. A subsequent
seed failed admission with 35 eligible drops on the host and 36 on the
guest. Admission now compares the available item catalog instead of
asynchronous spawn counts. The host supplies actual drops. Replaying that
seed matched 944 catalog IDs and generated 35 drops on each client.
A guest native dispense action reduced metal from 200 to zero and both
clients saw item 36. The desktop fixture placed it in the native chute.
Guest recycling restored 200 metal on both clients and the pack disappeared.
Both processes exited normally with previously observed Throwable and
VirtualJoint exceptions on teardown. Sixteen standalone groups passed.
Guest transfers into native private extractors, other VendOS apps and
persistent personal savings still need implementation and verification.

## Public pack pickup across players

The host registers native resource packs on spawn near a running dispenser.
The shelf scan remains a fallback. In the two-client campaign replay with
seed -2000510018, the guest dispensed and recycled pack 36. The host then
spent the restored 200 metal and the guest lifted pack 37. Both clients
reported the same pack and zero metal. The runner compares those results.
Both processes exited successfully with the existing shutdown exceptions.
All 16 standalone test groups passed. The pickup used simulated hand poses.

## Private guest extraction of public resource packs

Added host reservations for held resource packs near extraction stations.
Guests hold the pack near the open grid for 550 ms. Failed grid placement
restores the original host body with a fresh grip epoch. Accepted packs
move into the guest's native container and leave shared circulation.

On seed -2000510018, the desktop fixture repositioned public pack 37
at the station after guest pickup. Six test packs filled the guest grid.
Both clients saw the same pack 37 return to the level. After removing
the fillers, the guest grabbed it again and sent the container. Native
facility extraction counts increased by one on the guest and zero on the
host. Both processes exited with code zero. Existing Throwable and
VirtualJoint exceptions appeared on shutdown. All 18 standalone groups
passed, including receipt recovery after a route timeout.

A permanent disconnect can strand a reservation. General shared loot,
durable co-op saves, and actual VR controls remain unverified or unfinished.

## Local extraction grids and shared withdrawals

The host now keeps stored bodies dormant. The guest monitors its native
grid locally and reports individual withdrawals or final extraction.
Returning a stored item reuses its host identity with a new grip epoch.
The host checks the depositor, original epoch and content. The transfer
also carries the instance seed for single-root loot without saved component
state. The grid and lever are never replicated.

In the first desktop trial the item checks passed but the host timed out
waiting for the guest after reconnect. Removed the obsolete four-second
host wait once the final receipt arrives. The replay on seed -2000510018
passed on both clients, including tracking recovery. The fixture removed
pack 38 through GridStorage.Remove, then used simulated hand poses to
retrieve it and move it clear of the grid. Both peers saw it move. The
guest stored it again and sent it. Guest extraction increased by one,
host by zero. Existing shutdown exceptions persisted. All 19 standalone
groups passed. Actual VR removal, non-pack loot and permanent disconnect
recovery still require validation.

## Standalone magazine extraction

Protocol 5 carries up to 200 ordered ammunition IDs and fired flags in
the private reservation response. The guest validates the catalog,
capacity and compatible round container before rebuilding the magazine.
Unsupported compound items remain in shared play.

Set RETUBED_COOP_TRIAL_MAG_GRID=1 and RETUBED_COOP_TRIAL_SEED=-2000510018
for the -Pair -Campaign desktop test. The fixture loaded the generated
HPoint380_Magazine_8rd with three rounds and marked the middle round
fired. The full grid returned item 21. After clearing space, the guest
stored and withdrew it. Both clients saw the same ID move. The host
checked the original magazine on withdrawal. The guest checked the
stored contents twice and verified all three catalog references and
fired flags in the game's extracted loot after sending the container.
Only the guest gained an extracted item. Both processes exited normally
with the existing shutdown exceptions. This used simulated hands.
All 20 standalone groups passed, including a 200-round UDP transfer.

## Host-owned campaign accounts

Added a persistent local player ID, host campaign slots, per-player
wallet and stash files, atomic replacement with one backup, and a
private profile announcement on the trusted LAN transport. Desktop
profiles keep all trial accounts under their session directory.

All 22 standalone groups passed. Tests included file reopen under a new
stream ID, slot and player isolation, duplicate profile refusal, failed
writes, truncated data and payout refunds. The first pair trial saved a
guest HPoint magazine to the host account directory. The saved JSON held
three ordered rounds, including the spent middle round. The second run
reopened the guest's resource pack and separately called native host
extraction with a fixture item. Both account files reopened with one
item each. The host wallet reopened at 40 after a deposit of 50, failed
payout of 30 and successful withdrawal of 10. Both clients exited with
code zero and existing shutdown exceptions.

The Hub still needs stash retrieval and level progression. LAN profile
IDs are unauthenticated. No live player profiles or solo saves were used.

## Private stash panel and campaign travel

The Hub panel shows only the current player's stash. The host checks
the sender, current holder and lease epoch before storing an item.
A withdrawal creates one shared body beside the player's hand.
The host starts the run through the native panel and grinder. There
is no ready prompt. Any player can use the unlocked next-level handle.

The standalone suite passed, including stash retry and paging, duplicate
profiles and both exit directions with three peers. Two isolated desktop
clients used seed -2000510018 with RETUBED_COOP_TRIAL_NEXT=1. Both saw
Hub bodies 1 and 2. The guest stored body 2, both saw it disappear,
only the guest gained a stash row and both saw the redraw as body 3.
The trial simulates the grip and sends the deposit command directly.
Real controller reach and Store dwell still need headset testing.

The host launched Upper Reach through the native campaign screen.
Both peers agreed on AC270918 and 14 enemies. The guest pulled the
next-level handle and both reached Offices with layout C62E434A and
30 enemies. Both exited with code zero. Native Throwable and VirtualJoint
exceptions were logged during cleanup. Guest grips and Hub drops still
do not carry to the next scene. Compound gear remains unsupported.

## Multiplayer station beside the Hub respawner

Default isolated launches begin offline. The local panel beside the main
extruder hosts a campaign, joins by six-digit LAN code or disconnects.
Guests use the native extruder on admission and rejoin. Explicit direct
connection flags still work.

All 26 standalone groups passed. The station trial used two desktop
clients over loopback with RETUBED_COOP_TRIAL_MENU=1 and seed -2000510018.
The guest entered the code, emerged, disconnected, rejoined with one
saved item and emerged again. The stash, campaign, public dispensing
and private extraction tests then passed. Both processes exited with
code zero. Existing Throwable and VirtualJoint cleanup exceptions remain.
The trial simulated button touches. Physical headset reach and broadcast
discovery across separate LAN devices still need testing.

## Guest gear through Hub departure and the next-level handle

The host snapshots active guest hand and hip leases with native object
serialization before clearing tracking. Fresh destination poses determine
where the replacement bodies appear. The new lease allows 750 ms for
the first grip echo. Once acknowledged, normal release rules resume.

All 27 standalone groups passed. Two disposable desktop clients used
seed -2000510018 and RETUBED_COOP_TRIAL_NEXT=1. The guest gripped a
redrawn Hub container. The host saved and restored its right-hand record
in Upper Reach. The exit trial assigned two container fixtures to a
right hand and left hip. Both peers reported a retained right grip
and a successful left hip draw in Offices. The host log passed the
additional count and content checks for all three transfers. Both
games exited with code zero. Existing Throwable and VirtualJoint
cleanup exceptions remain. Compound gear, interruption recovery and
physical controller behavior still need testing.

## Campaign squad wipe and return to the Hub

When the host finds nobody standing, the party uses the native death
sequence and returns through the scoreboard. The host sends a new session
GUID to the admitted guests. Each peer reconnects in the Hub using its
original campaign profile. A wipe skips the hand and hip transfer path.

Two isolated desktop runs with RETUBED_COOP_TRIAL_WIPE=1 and seed
-2000510018 passed. Both clients returned with full health, one saved
item per account and a host wallet of 40. The second run also enabled
RETUBED_COOP_TRIAL_MENU=1. The guest emerged at the central respawner on
join, rejoin and return after death. Both processes exited with code zero.
Existing native Throwable and VirtualJoint cleanup exceptions remain.

The final build passed 28 standalone groups including the three-peer
wipe protocol and delayed receipt. After the desktop runs, the host
also gained a first-pose grace period to avoid a premature wipe while
guests finish loading. A guest with a confirmed map can receive the
wipe even if the Play datagram is lost. Real VR and multi-PC tests remain.

## Successful party extraction

A guest pulled the available Upper Reach Hub handle in a two-client
desktop trial with RETUBED_COOP_TRIAL_HUB_EXIT=1 and seed -2000510018.
Both games ran the extraction scoreboard and returned with one saved
item each and the host wallet at 40. Both exited with code zero.
Native cleanup reported Throwable and VisualEffectDef exceptions.
All 29 standalone groups passed, including host and guest Hub exits.

## Remote appearance and native holsters

All 30 standalone groups passed. Two isolated desktop Hub clients with
simulated controllers rendered Handy and Security outfits, different
headwear, rookie belts, shooting and camo gloves with 26 bones per hand,
and an M1911A1 in Pocket_Holster_R0. Removing the guest pistol cleared
the host's view of it. Both clients exited with zero exceptions.
The Upper Reach trial passed the body, clothing and glove checks on
both peers. Game logs still recorded Throwable and VirtualJoint errors.
Headset alignment, attachment variants and other gear combinations
remain unverified. Remote holster contents are display only.

## Weapon fittings in player views

The appearance trial now seats a magazine in each pistol and uses
ForceGrab on the guest after removing it from Pocket_Holster_R0.
The desktop trial translates the captured root and muzzle to the
simulated hand. In the 21:21 run the host confirmed an empty holster
and a magazine renderer attached to the drawn M1911A1. Both desktop
clients exited with zero exceptions. All 30 standalone groups passed,
including wrong parent rejection and the full pocket packet limit.
Other mounted accessories, shared world attachment changes and actual
VR controller alignment still require in-game verification.

## Shared weapon attachments

Type 8 now carries native mount contents and relative poses. A guest
lease keeps the current compound grab root reserved across changes.
The 21:29 desktop appearance run showed an M1911A1 with a magazine
and Magma45 in each portrait. The host verified both components after
the guest drew. The 21:30 Magazine run confirmed the suppressor through
guest pickup and host recovery on both clients, with two credited shots
and a successful feed. All four processes exited without exceptions.
The trial uses zero turns to seat the threaded suppressor. With it
fully unscrewed both peers previously saw the attachment disappear.
All 30 standalone groups passed. Actual VR, additional mount types,
accessory operation and attachment persistence remain unverified.

## Private stash and equipped firearm travel

A host can save and withdraw a connected firearm assembly for its
holder as one private row. The two-client desktop trial on seed
-2000510018 saved the guest M1911A1 with a magazine and Magma45,
hid it, withdrew it and carried it into Upper Reach. After the door,
loot and recycler probes the trial moved the original firearm back
to the simulated hand and resumed the guest grip. Instance 1314267445
survived both transitions into Offices. Both peers verified a live
chamber, three magazine rounds, one attachment and left hip retrieval.
The separate single-item regression and all 30 standalone groups
passed. All clients exited successfully. Native Throwable and
VirtualJoint cleanup errors and asset handle warnings remain.
Guest pneumatic grids still exclude multi-part weapons.

## Private guest firearm extraction

Two desktop clients ran the Upper Reach seed -2000510018 with
RETUBED_COOP_TRIAL_GUN_GRID=1. A full grid returned the original
M1911A1. The empty guest grid took the 3 by 1 assembly and both peers
saw item 38 on withdrawal. Sending it credited the guest only. The
host reopened the guest account and restored the same catalog IDs,
instance seeds, chamber, three ordered rounds and Magma45 mount.
The separate magazine trial passed on item 24, including a fired
middle round. All 30 standalone groups passed. Native Throwable and
VirtualJoint exceptions remain in scene cleanup. Other firearms, VR
and permanent disconnect recovery remain unverified.

## Campaign scene cleanup

The paired desktop runs on seed -2000510018 at 22:00 (guest Hub exit),
22:02 (next facility) and 22:03 (wipe) exited successfully with zero
exceptions across six processes. The Hub exit host completed four
deferred effect releases. The loaded pistol and hip retrieval checks
passed in Offices. Both return paths restored health and private stashes.
The launcher now rejects throwing, virtual joint and effect release
exception frames and attempts to add components to a dying object.
All 30 standalone test groups passed. Asset handle warnings remain in
the game logs. Headset and multi-PC runs are still outstanding.

## Open room list (0.3.0)

Join lists rooms on known Tailscale peers. RoomBrowser asks each peer on UDP
28762 and a private host answers with its selector and player count. Another
build gets no selector. Picking a room uses the typed-code join path.
Two desktop games joined, left and rejoined from the list on loopback with six
mods and no errors. The six-digit LAN path ran again as well. Two real
Tailscale PCs and a headset remain untested.

## Hosting alone and missing guests (0.3.1)

Start checks required a connected guest. They now require that everyone who
joined is ready. Loading guests report every 200 ms. A host whose level is
ready drops one after 30 seconds of silence, or at 120 seconds, instead of failing
the run. The Hub room reopens after at most 30 seconds without a receipt.
The offline suite passed. Native -Solo, -GuestLeaves and -Rooms runs of
CheckOwnSaves.ps1 completed. The guest process was killed on the loading
screen; the host continued, advanced, extracted, returned and started again.
Base-game GridStorage errors appear when the stash screen is still filling
at departure. It skips saving a partial page; stored item counts held.

## Host level sizes (0.3.2)

Facility Shuffle 1.13.0 has a size setting per level. Every PC generates the
level itself, so the host's size travels in bits 5 to 9 of the stage word that
Load, rejoin replies and checkpoints already carry. The host reads the size for
the level being entered, because a coin exit can skip one. Enemies need nothing
new: guests already remove their own copies.
Two desktop games ran two levels with the host at 150% size and 100% enemies and
the guest at 50% and 400%. Both built the same layouts at the host's size. The
offline suite passed. Rejoin and checkpoint sizes are covered offline only.

## Checked joins and a new name (0.4.0)

A mod list review found that joins sent the room code in the clear, that any PC
could answer first and that the station ran a Tailscale installer from
Downloads. RoomExchange now proves the code on both sides and SecureLink
encrypts all game traffic. The installer launch is gone. The mod is now
LionMan Coop, ID lionmanofgod.coop, and refuses to load beside org.retubed.coop.
Save folders keep their retubed.coop name so existing progress still loads.
The host runs the campaign, so a guest's game now treats its totals as requests.
SaveGuard pays a charge only against a purchase, withdrawal or trade the guest
started in the last 15 seconds, asks before large rewards and checks each
delivered item. Two desktop games ran a host that sent a false $3 charge and
$50,000: the charge was refused, and the money waited until the guest accepted it.
Counter and hand scanner purchases still completed. A host can still
misreport ordinary rewards, so the trust warning stays.
The tube trial always pulled the item along world +Z, into the wall behind
stations facing the other way. It now pulls the way the station faces. Seed
1255314201, which failed every time, and seed 736228739 both pass.

## No co-op stash screen (0.4.1)

Normal play no longer creates the stash panel beside the station, which also held
manual storage and trading. Rewards and extracted loot still go to each player's
own inventory. The lab scripts keep the panel for their trials.

Without the panel a guest had no way to keep a shared item, because it only sees
copies of them. HubInventory now asks the host for the item when a guest lets go
over the open Hub inventory. The first native trial lost the item instead: the
inventory's throw-in zone on the host took it as the guest's hand came close. The
zone now ignores items a guest holds or has just thrown.

The co-op checkout used to spawn the contents and remove the box, so the zipper never
appeared. In normal play the box now stays closed. Item states carry a sold
flag, the guest draws its own tag and tear strip, and a full tear asks the host to
open the box. Protocol 74. Two desktop games bought, tore open and stored items on both
sides. `CheckOwnSaves.ps1 -Inventory` and `-Boxes` repeat that.

## Shared facility hardware, manual guns and Hub items (0.5.0)

Protocol 75. Alarms, lasers and fuses, turrets, breakables, exploding cans, wall
machines, nanite growth, container contents, dropped packs and gravity and time
storms now follow the host. Guests can take, fire, open and reload revolvers,
bolt-actions and break-actions. A guest can put its own item down in the Hub for
anyone to use; what nobody keeps goes home as it is.
Loading a lent magazine into a lent gun used to lose the guest that magazine, and a
fired gun came back full. Both are fixed. Trials used two desktop games on one PC.
[Test history](docs/Test-history.md) lists them and
[Remaining work](docs/Remaining-work.md) lists what is still unchecked.

## Original mechanics for guests (0.6.0, protocol 76)

- A guest who picks up loot, a gun, magazine, accessory, pack or keycard in a
  facility holds the real item and uses the game's own controls.
- Shared items can be pulled from 5 m away. Gear a guest puts down is shared.
- Guests see and hear the game's own explosions.
- Each guest can buy a starting loadout with their own money.
- Guests slide keycards in by hand. Door buttons click at once and accept a
  guest's shots.
- Fixed: gear a guest sent up the extraction tube was lost in 0.5.0.

## Real items everywhere (0.7.0, protocol 77)

- In the Hub a guest now holds the host's real guns and items, with the game's
  own controls. They go back to the host unless the guest keeps them.
- Coins, capsules, grenades, bought boxes and fuel cells are real items for
  guests too, with the 5 m pull and native pockets.
- Fixed: a guest lost what they carried in the Hub when a run started.
- Fixed: since 0.6.0 a guest could not give an NPC an item in a facility.

## Updates from the launcher (0.7.1, protocol 77)

The manifest names the GitHub repository, so the launcher can offer new releases.
Nothing in the game changed. It does not connect to 0.7.0, because rooms compare builds.

## Host Shuffle options (0.7.2, protocol 77)

Facility Shuffle 1.15.0 can turn seven features off, and most of them change the
level each PC builds. Six travel in bits 10 to 15 of the stage word beside the
level size. The seventh, map order, is the route's existing Shuffled flag: clear
now means the run kept the game's order, not that Shuffle is missing. A resumed
run takes the order from its saved route. CheckShuffleOptions.ps1 gives host and
guest opposite options and compares every level.

## Fighting, bodies and sounds (0.8.0, protocol 78)

- A guest's punches and melee weapons now hurt enemies. Earlier notes said
  melee was covered. Since 0.7.0 guests hold real items locally, so it was not.
  The guest's game measures each hit and the host applies it (packet 75).
- Reviving works anywhere along the fallen body: 45 cm to take hold and 65 cm
  to keep it. Before, it took 25 cm from one of four hidden points.
- A downed player sees their own body. Players bump into each other.
- Hits leave the game's damage marks on teammates and in the guest's wrist menu
  (packet 78).
- Players hear each other's world sounds (packet 76). Menu sounds stay private.
  The other player's gun shows its slide or bolt and a muzzle flash.
- The respawner plays its burst and sound when another player arrives.
- Guests get the kind of loadout the host picked, with their own items. Before,
  they got whatever their own campaign panel had last selected. A paid loadout
  is charged to each player, and a guest who cannot pay gets the free one.
- A guest can grab a dropped pack anywhere and pull packs or hats off enemies
  where the game allows it.
- Players can take held items from each other, except holstered and worn ones.
  Held items are solid to the other player's items.
- Hub characters follow the host's movements, and a guest's blows reach the
  host's character (packet 77). Talking and trading stay each player's own.

## Shared guns, gear and knockback (0.9.0, protocol 79)

- Both players can hold one gun. Free parts can be worked, both hands steer the
  aim, and grabbing the spot a hand is on makes that hand let go. A hand slips
  off once the gun is 25 cm from it.
- Players can take items from each other's holsters and body.
- A guest's fists, weapons and thrown items push enemies by the physics engine's
  own rule: closing speed over the two effective inverse masses. Blades push
  too, and Muscle Meat adds its extra. In a trial the guest's hammer gave 0.9
  per m/s and the host's own 0.6 to 1.0, depending on where it landed.
- Punches and melee weapons knock players back, from the other player and from
  enemies (packet 79). The player takes off as fast as the struck part of an
  enemy would, 10 kg. A held weapon counts 5 kg more for the hand behind it.
- Options: Knockback (on), Comfort vignette (off), Melee damage between players (off).
- The other player's gun shows the game's own muzzle effect.
- A guest holds a real box before it is paid for. The host's box follows it.
- Build 200599 has no airguns. The code treats one as a break-action gun, untested.

## Voice page and talking heads (0.9.1, protocol 79)

- Before this, normal Play set voice to listen-only, so nobody could talk. Only
  the lab scripts could turn the microphone on.
- The wrist menu has a Voice tab, copied from the game's own tab and buttons. It
  sets the microphone (hold left stick, always on, off) and each player's volume
  (0 to 200%) and mute.
- A talking player's head leans in random directions, 9 to 24 degrees by
  loudness. A muted player is decoded at zero gain, so the head still moves.
- Opening the microphone blocks the game for about 1 s. It used to happen at each
  press. The device now opens once per scene and is read only while talking.

## Microphone choice (0.10.0, protocol 80)

- The Voice tab has a button that steps through the Windows default and each
  connected microphone. Before this the mod always used the Windows default.
- The choice is saved by name. If it is not connected, the default is used.
- The new device opens a second after the last press, so stepping does not stop
  the game at each one.

## Letting go as a guest (0.10.0, protocol 80)

- A guest's gun was replaced by the host's copy about 0.1 s after it left the
  hand. That copy showed an older position and had lost its spin, so it looked
  as if the host caught it. The guest's own gun now goes on falling until it lies
  still, and the host's copy takes over from there.
- Catching it again keeps the same object. The host only has to agree.
- This covers guns, magazines, attachments and melee weapons.
- The transfer header grew by 12 bytes for the spin.

## Blows between players (0.10.0, protocol 80)

- Punches never landed in a headset. While nothing solid is near, the game places
  an empty hand and sets its speed to zero, so each punch counted as a touch. The
  speed now comes from the hand's velocity estimator. The older test swung a
  hammer, so it missed this. It now punches with the game's own hand as well.
- Melee damage between players is on by default, under a new setting name, because
  the old one was saved as off.
- A blade that lands point first stabs and one that lands edge first slashes. Both
  hurt more than a blunt blow, and a stab pushes less.
- Damage follows the game. A punch uses `HandCollider`'s strength, 2(sqrt(v + 0.5) - 1),
  three times that for a closed fist. A held item does what it does to a player in an
  enemy's hands (`playerMeleeDamage`), scaled by the same curve to 1 at 6 m/s and at
  most 1.5, or `MeleeWeapon`'s own strength if that is more. Slashes count 1.5 times
  and stabs twice. Muscle Meat, weight class and the victim's armor all apply.

## Buying from the shelf (0.10.0)

- The hand scanner sells a box that nobody holds, and its strip opens it on the shelf,
  as in the game. `InReach` takes one empty hand for a box that stands free.

## The host's base upgrades (0.10.0)

- Guests use the host's recycler efficiency and shop discount. Resource limits, stash
  pages and the extraction container use the higher of both levels. Each save keeps its own levels and stash, except the stash upgrade: a lower
  one is raised to the host's level in the guest's save and stays. Items on
  borrowed pages turn into the game's own overflow pages at home: out, but not in.
- `HostUpgrades` redirects five readers of `FlagManager.GetFlagValue`, not the upgrade
  screen. Type 80 carries the levels. `AddCurrency` no longer cuts what is over the limit.

## Health regeneration (0.10.0)

- Hit Feedback & Regen raised the game's own number, which co-op set back every frame.
  The host now heals the whole party at the rate set in the host's copy of that mod.
  Guests need no copy, and their own setting does nothing in co-op.

## Hands that touch (0.10.0)

- Empty hands stop at the other player's empty hands, head and body. The target that the
  game steers its hand to is held back, so no collider is in the way of bullets, items or
  reaching. Two hands that meet faster than 0.8 m/s clap, with a sound and a buzz.
- More than 40 cm behind the surface, the hand is let through.

## Melee weapons and shields of enemies (0.10.0)

- The host only told guests about guns in an enemy's hands. Knives, bats and shields were
  invisible to them. `EnemySnapshot` now carries what both hands hold, 300 bytes.

## Rounds, pouches and holsters on the other player (0.10.0)

- A pile of loose rounds was never shown, in a pouch or in a hand. Rounds save whether
  they were fired, and the check for plain loot turns down whatever saves anything.
  Up to six rounds of a pile are shown now.
- Worn belts and rigs have no model for their pouches, only the game's marks. Those were
  left out on purpose. `PlayerView.Pouches` copies them, so belts are no longer bare.

## One ammo terminal for everybody (0.10.0)

- The terminal that fills magazines (`TippyTerminal`) was never shared. Each PC counted
  its own metal. A magazine a guest laid in belongs to the host's game, so the guest's
  screen kept asking for one and the levers did nothing.
- `Handovers.Terminals.cs`: the host runs the machine for anybody near it. Guests send
  levers, knob turns and metal used. The host sends metal, screen text and effects.
- A magazine in a guest's hand is filled in that guest's game and charged to the host.
- Rounds that the machine puts out are shared at once.
- An item that left the bay for another player's hand no longer raises errors.
- Hub machines, if any, stay personal. The other player's lever does not move on screen.

## Barrel stuck open after another player's hand (0.10.0)

- `ManualGun` keeps a tipping barrel latched and only shows it open. That suits a gun
  the host works for a guest. On a gun its owner holds, it left the barrel up but
  latched when the second hand let go. `Release` now hands over the game's own open or
  closed state, for hinged and sliding barrels.
- Resting a hand on the barrel flipped it at once. The hand must now move 2.5 cm.

## Knockback was too strong (0.10.0)

- In a real session half of the blows read 20 m/s, the cap, and threw the player at
  about 7 m/s. The game drags a held item after the hand by setting its velocity to
  cover the gap in one physics step, so a lagging or bounced item looked that fast.
  The hand's own motion, wrist turn included, now limits the speed.
- The bounce also made one swing land several times. One swing is now one blow for
  0.35 s, and a player who already flies that way gains only the difference.

## Options page (0.10.0)

- The toggles were only in the settings file and the launcher. `OptionsPage` adds a
  Co-op page to ConfiguR through the port's own page support.

## No pausing in a room (0.10.0)

- The game's pause also empties both hands, which gave a guest's gun to the host.
- `LivePause` opens the menu without pausing. Losing focus does nothing either.

## Voices, footsteps and arrivals (0.11.0)

- Unity asked the streamed voice clip for 4096 samples at a time, but at most 3200 ever
  waited, so half of all speech was silence. `VoicePlayer` now writes a two-second loop
  90 ms ahead of where it plays. Measured in game: silent frames went from about 45% to 0.
- The 20 m limit is gone from the relay and the receiver. `VoicePacket.Loudness` fades to
  7% at 25 m and 4% from 120 m. The source sits 1 m from the ear in the right direction,
  so nothing else changes the loudness.
- `Audio.GetOcclusionFromPlayer` with the Near group, which the game uses for characters'
  speech, drives a low-pass filter. A wall close by barely counts there, so a solid
  obstacle weighs more for voices.
- `PlayerView.Walk` is `SosigBody.TickFootsteps` with the same curves and sound. The lowest
  part follows the whole hop, the next 40%, the chest 10% and the head nothing.
- `PlayerView.Emerge` moves the figure as `SosigExtruder` moves its characters. Hands and
  held things stay hidden until the body is out. It also runs in the Hub for the host.
- Trial: `RETUBED_COOP_TRIAL_GUNS=walk`.

## Joining partway, enemy steps, leaning and levers (0.12.0, protocol 81)

- The host keeps answering room searches during a level. A newcomer connects and asks with
  type 81. The host answers with type 82: wait, refused with a reason, or a return ticket
  for the running level. From there it is the ordinary rejoin, with Hub gear, the saved
  level seed and a starting kit from `Facility.GetStartingEquipment`.
- A player whose seat is still kept gets it back. Three guests fill the party.
- `Footfall` holds the walk curves and sound. `PlayerView.Walk` and `EnemyView.Walk` share it.
- `EnemyShove` gathers 50 ms of steady contact and sends a `Lean` strike. `EnemyLean` on the
  host pushes the limb toward the hand's speed on each physics step, for .12 s at most.
  Measured: 107 N arrives of the 111 N the hand gives. A standing enemy braces itself
  and moves about 1 cm, the same as for the host's own hand.
- Ammo terminal requests and states carry both lever positions, one byte each.
- Leaving a level with an item in the hand can log one base-game error from
  `GrabPoint.OnDisable`. The item is saved before that and arrives.
- Trials: `walk`, `knock` and `grip`, and `tests/CheckOwnSaves.ps1 -Late` for joining partway.

## Waking, carrying and blueprints (0.13.0, protocol 82)

- `Squad.Wake` counts damage in hundredths and replaces the three second hold. `Holders` lists the
  hands on a body, up to two for each player.
- `FallenBody` copies the capsules, joints and masses of an enemy (`Enemy.Body`). The host simulates
  it. Guests move the same parts kinematically. Held parts follow the game's rule for a limp enemy:
  at most 100 m/s² for each hand, 500 with the strength effect, 1 kg for each part, dropped at 1 m.
- The body ignores layer 10. The solid copy of what a player held can be inside the body when it
  appears, and threw it several metres up.
- `Shove` remembers the last blow. `Fell` spreads 60% over the body and puts 40% where it hit.
- `BodyHold` clones the grips of an enemy and lets `GrabPoint.AlignShapeOffset` wrap the glove
  around them, moved out 9 cm for the jacket. Enemy grips have no haptic clip.
- `Stars` copies `status_concussed`. The game always draws six, so the count is ours.
- An enemy's links have no impact sound, so `Listen` plays the blunt hit sound from the motion.
- `PresencePlugin.Bodies.cs`: `Trail` and `CatchUp` bring the downed player's view along.
- A grip has to close at the body to take hold, so a closed fist can punch it.
- `DownedFireGate` renews `Storable.suppressReharness` while its owner is down. Otherwise the game
  puts a strapped item back in its holster a second after it falls.
- `PresencePlugin.Blueprints.cs` hooks `UploadPanel.StartUpload` and copies the upload button.
- Healing reads `Regeneration.Limit` from Hit Feedback 1.2.0. Older versions heal all the way.
- Wounds are only drawn, and health does not depend on them. The host sends the share of the
  missing health that came back as a wound packet with a negative amount. Each game multiplies
  its damage textures by what is left, so marks stay in place, and clears them at full health.
  The wound list keeps the same share for bodies that are drawn again later.
- Trials: `Start-Hub.ps1 -Smoke -Pair -Revive`, `tests/CheckOwnSaves.ps1 -Blueprints` and `voice` with Hit Feedback.

## Tailscale by default (0.13.0)

The multiplayer screen checks Tailscale when the Hub loads and selects it. Host and Join wait for the first
answer. If Tailscale is not ready, the screen says why, uses LAN and looks again every 15 seconds. **Use LAN**
stops that until the game closes. `CheckOwnSaves.ps1 -Solo -Network` passed: a pretended signed-out start,
then the real Tailscale on one PC. Two PCs have not tried it.

## Guide and custom clothes (0.13.0)

The two-game Hub trial (`tests/CheckOwnSaves.ps1 -Guide`) passed: the guest waved, got the four
choices, wore the shirt, reloaded it from the save and beat the guide awake. Both games saw the
stars go down and heard the shot and cut lines. Two generated WAV files, 16 bits mono and 24 bits stereo, played.
A guest's own pictures (146 KB) reached the host and showed on shirt, rig, backpack and in the
guest's mirror. The default outfit for one player and turning all custom clothes off both worked.

The guide was invisible at first. `SosigSkeleton` gives bone matrices relative to its own
transform, and the second skeleton stood at the origin.

Not tested: a headset, a real wave, real fists, bullets and blades on the guide, other rigs and
backpacks, and grabbing the shirt out of the air by hand.

The shirt's back is Martin Schongauer's engraving *Saint Michael* (Met object 367021, public domain), cut
out of its background. The front has a plain cross. The question about where the shirt is from is off: it
needs a `shop.txt` in the build. `RETUBED_COOP_EXTRA` can name a private folder with other art; such a build
is not for release.

## Player names (0.14.0, protocol 83)

Packet 89 carries a name. Everybody repeats their own each second and the host passes
on the others. Names are plain ASCII, cleaned when typed and refused when received
unclean, because labels read rich text tags. The station has a keyboard page. The solo
network trial types a name through the real buttons.

## Guest damage and difficulty

Bullets and melee hits on guests ignored the player damage setting (0.1, 0.35 or 1), so on
Normal a guest took about 2.9 times what the host took. RemoteHitbox now applies
RemoteTarget.NativeScale like the blast code. Desktop trials hid this: without a headset the
game triples damage, 0.35 * 3 = 1.05. The armor pair trial checks the scale on hand melee, chest
melee and blasts and passed on 2026-12-24. Not tried in a headset.

## Lying down and name tags

A headset under 0.3 m was sent as 1.65 m, so a prone player was drawn and hit as if standing, and the
folded body went through the floor from about 1 m. `Posture` now places the limbs from the head: folded
while they fit, flat behind the head below 0.72 m, rolled to a side or the back with it. The same code
moves the player's own torso frame after `Player.Update_TorsoTransform`, and the torso hit area after
`Update_Hitboxes`. The game eases that frame toward the head at speed 2, so lying down starts from there.

`NameTag` wraps a patch around the head, fitted to what is worn, and turns it to the viewer. Letters come
from the distance field of the game's own font, taken outside their edge to make them bold, with a dark
outline farther out. Under a brim the name moves toward the viewer until it is in front of it.

`RETUBED_COOP_TRIAL_LIE=1` with `Start-Hub.ps1 -Smoke -Threat` lowers and rolls a figure, shoots it, checks
the floor, the belt and the tag, and saves pictures. It passed, as did the pair armor trial. The Threat room
downs the player early, so damage to the host's own lying body was read from the game's formula, not measured.
Not tried in a headset or on two PCs.

## One-lane raid map, 2026-12-24

RaidMap joins the plans of three facilities into one level. Creators look things up by layer
index and in the whole level, so while one works, the level's layers, cells, hall pieces and
rooms are narrowed to its part and restored afterwards. Machines come from a scene-wide list
and need their own filter. The removed start and exit rooms leave open doorways, which are
closed before the joining hallway is drawn. Four maps passed in the game. Not used by co-op yet.
Timing lesson: FindFirstObjectByType every frame cost 8 ms on this map. Look up once.

## Raid mode, 2026-12-24 (0.14.0)

The raid runs from the Hub and back for two test games on both map families.
See docs/Raid-mode.md, "State of the code". The regular join test (`-Late`) still passes;
its enemy check now waits up to 9 more seconds.

## Intermission (0.14.0)

`PoseSession.Rest` keeps the session in the travel state while people stand at the scoreboard. Packet 91 is
the host's step (wait, count, go) and 92 carries a scoreboard as packed texts. Each game copies its own
scoreboard once per player and writes the texts into the copy by their place in the tree. Player views are
the ones used in levels. A host at the scoreboard counts as loading for people who want to join. The
Hub's shop list gave up after 20 seconds in that case, which also hit slow level loads. It waits now.
The scene has its own player without a motor. `KeepPlayerCentered` pulls it back and `RotateMenuCardinal`
turns the scoreboard after the head, so `Settle` stops both once somebody else is there, and the stick moves
the play space. Leaving there is tested with `CheckOwnSaves.ps1 -Late -RestLeaves guest` and `host`.

## Leaving a level (0.14.0)

Unloading took 9.9 s in the join test. Every sliding door tells physics to ignore the shapes around it, and
that list is searched for each shape that goes. `RaidMode.CloseLevel` removes the doors' shapes first.
It used to run for raids only. With that, unloading took about 0.4 s in the same test.

## Own body, the guide's stunts and voices (0.15.0, protocol 84)

A hidden head bone gives a zero matrix and pulls the neck into a spike, with a hollow collar under it. The
own body therefore keeps the head bone inside the chest. Without a headset the head height is zero, so the
trials lift the head before the game places the torso.

The host only sends which state the guide's shirt is in and whom it is for. Every PC runs the movement by
itself, so nothing about it has to arrive on time. A shirt that was stored and saved in the same frame is
already destroyed when he looks, which counts as taken. See docs/Architecture.md for the voices.

## Internet rooms and levers (0.16.0, protocol 85)

Two games on one PC need two Epic device IDs, or the guest talks to itself. The trial makes a new one for the guest.
Found on the way: the Hub has two range machines (challenges and sandboxes) and the old code knew one, so the
other lever would have left the guests behind. The party used to leave when the machine started. It now leaves when it
is done, as with the facility. The ticket for a running level refused the stand-in addresses of Epic players.
Some raid maps never started, because the boss exit shared a door with its neighbour (seed -1303690088).

## Stations, friends and countdowns (0.17.0, protocol 86)

The Hub's vendo switches its screen off when nobody is close, so its apps are not found then. Ask its `_vendOS` field.
A lever that has to wait is refused and pulled again by the mod ten seconds later, so the game's own checks and
charges run once, at the real start. The friend check signs a fresh number together with both player IDs and the room.

## Even movement, fair shots and real vendos (0.18.0, protocol 87)

Drawing the newest packet and easing towards it made speeds vary by a third on an uneven connection. Showing everything a
fixed moment late is even, and costs about the same delay, because the easing itself was slow. "Send again in 33 ms" sent 22
poses a second, since each wait ended at the next frame; add 33 to the planned time instead.
A copy of a machine has to be made in `sceneLoaded`: after that its screens hold entries that would appear twice.

## Bundles and the game's pointer (0.20.0, protocol 89)

Message types 28 and 29 are the fingers of each hand, not clothes. They were two thirds of what a guest sent in the Hub.
The game's ray is the XR toolkit's Near-Far Interactor. It finds canvases that carry a `TrackedDeviceGraphicRaycaster`, on layers
0 and 5, up to 10 m away. A canvas without one is invisible to it.
