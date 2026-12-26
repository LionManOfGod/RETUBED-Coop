# Co-op prototype

The shared code uses value types and byte arrays. The .NET test runner builds
those same sources without game references. The plugin build uses RETUBED's
compiler and managed assemblies. The launcher copies the loader core, codec and
this plugin to an ignored lab directory. Every fresh session has a separate
userdata path. Pair mode also separates host and guest loaders, profiles and logs.

## Own saves

`OwnSaves` is active when no `RETUBED_COOP_SESSION` was supplied, which is
the launcher's normal Play. The lab scripts supply one and keep their
separate profiles. In this mode the co-op records live at
`SaveData/ProfileN/retubed.coop/campaign` inside the chosen slot.

The host still owns one account per player. `CashLink` records a base so
that `balance - base` is the running total co-op has paid or charged. A
joining player sends its save's money and the total it has already applied
(type 18). Each wallet update (type 12) returns the current total. The
save's `SaveLedger` stores the applied total beside the money, so repeated
or lost packets cannot pay twice. Meat, metal, mustard and XP use the same
difference rule for each `RewardId`. Nothing is reversed at disconnect.

`OwnOutbox` gives each departing stash item one persistent ID. In the Hub,
type 65 sends its compressed record in chunks and type 66 acknowledges
them. The guest writes the item and ID to its save before the final
acknowledgement. The host removes its copy afterwards. A repeated ID is
acknowledged without adding another item. The host uses the same IDs for
its own items. An item without an inventory size stays in the stash.

The host's live tasks and merchant flags are authoritative. Old order
checkpoints are not restored over them. A guest's own tasks use the
game's normal payout.

## Host work orders

CampaignOrders copies the ten native WorkOrderSaveData collections to a
detached save component. Its scope provides the game's reference converters.
The live manager continues to use the disposable profile. Only a campaign
host can replace the slot file. The host checkpoints before range travel,
skips sandbox updates and restores the checkpoint when the Hub reopens.
A guest keeps an in-memory snapshot of the original Hub orders in case
they later host a new slot in the same process. An existing slot takes
precedence. Loading uses the game's version migration before modifying
live collections, then rebuilds running orders, wrist UI and NPC offers.

The same file stores the host's native flag values keyed by content reference.
This covers campaign level and loadout unlocks, dialogue choices, upgrades
and work-order flag rewards. The default outfit grant remains local to
the disposable profile. The host restores the flag dictionary before
rebuilding orders and NPC offers. Direct restoration avoids replaying
flag change events. A legacy checkpoint has no flag history and gains
a snapshot on its next save. This records progression separately from
the in-progress run, its seed, destination and carried equipment.

Desktop campaign trials insert an objective counter in disposable host
data. Returning to the Hub requires reading the counter from disk.
This checks persistence separately from gameplay event attribution.

### Guest wrist menu

Type 42 carries a read-only display snapshot from the host once per
second in the Hub and facilities. Bytes 32, 36 and 40 hold the revision,
total byte length and page offset as unsigned 32-bit values. Up to 64
pages carry 1156 bytes each except the final page. Identical snapshots
reuse their revision, so retransmission fills missing pages. A new
revision discards incomplete pages. The last complete list stays visible
until the next one decodes. Travel resets assembly for the new room.

Protocol 59 appends a little-endian unsigned 16-bit offer count after
the last card. Up to 64 pairs of NPC and story references follow in
ordinal NPC order. Each reference has a one-byte length and 1–192 bytes
of strict UTF-8 with no control characters. Duplicate NPCs, malformed
references or trailing bytes invalidate the entire revision. If offers
cannot fit, the host sends the cards with zero offers.

Protocol 66 uses the top two bits of the story offer count for Canned Meat
visibility. Values 00, 01 and 10 mean unspecified, hidden and visible.
Reject 11. Protocol 72 uses bit 8 for a known merchant list and bits
9–12 for Starter, Pocket, Fashion and Hoarding Meat respectively.
A known empty list hides all four shops. No list leaves local state
unspecified. Reject shop bits without bit 8, reserved bits 7 and 13
and counts above 64. This adds no bytes. Lobby connections use host shop projection by default. The observer starts
before native shops load and claims a role only after connection. The
station mode contributes to the room and return ticket fingerprint.
Direct connections and disposable smoke cases have separate entry paths.

A station guest starts observing before its first network poll. The first
complete known decision binds the four merchant bits for this Hub. A
changed or withdrawn decision ends the session. Host pose freshness and
the complete list are checked separately. A new revision every five
seconds renews an unchanged list without rebuilding the display. A repeat
of the same page cannot renew the 20-second limit. Retries advance the
first page by a quarter of the list, rounded up, to cover burst tail loss.
Travel and accepted return tickets discard the watch.

Remote checkout requires a published list matching host stock. Guest grips
and handheld requests wait for the corresponding local shop state. A
scanner held during disconnect delays shop restoration and station input
until released. The previous room socket closes during that wait.
The visibility bits survive both fallback encodings even when no offers fit.
Guests use only a complete board for this Hub. They keep their own rescue
flag. Facilities leave the field unspecified.

The host reads the slot checkpoint before restoring orders. A rescued
Canned Meat must register its spawner before the native order attaches
a delivery behavior. The host reuses the selected snapshot after the wait.
A missing flag in a saved dictionary uses the native default. Legacy slots
without saved flags use the pre-guest snapshot when available, or the
local native value.

A hidden controller closes its conversation and stops taking guest or host
items. The native spawner detaches its actor. For an idle actor the mod
records rendering, collision and body state before suspending it. If a
player holds a link or the mod cannot establish ownership of a compound,
it leaves that body untouched and retries after the grip clears. A guest
leaving the same Hub gets the original controller and actor state back.

Protocol 61 appends a second unsigned 16-bit count and up to 64 procedural
offers in ordinal NPC order. Each record carries the NPC, template and
a unique 32-character lowercase GUID token using the same reference
encoding. A 16-bit native ID (1–9999) and an 8-bit objective count
(1–128) follow. Each objective has a signed 32-bit target and two
unsigned 16-bit indexes for constraint and reset groups. Index 65535
means no group. Guests validate the template against the NPC's local
catalog and check target ranges and group indexes before building the
dialogue. A board over budget drops procedural offers first.

The host makes weighted choices using the game's incidence values and
a separate random stream. Each NPC keeps its offer until it becomes
ineligible, the template is accepted or the scene changes. Both peers
build the same task from those choices and local template assets.
Previewing leaves the native objective target table untouched. Only
acceptance stores the counts and starts the work order. The host drops
other offers using that same template. The token belongs to the actual
dialogue node data, so an older open menu cannot accept a replacement.

The host scans each NPC's story matrix column for the first unfinished
group and skips active tasks within it. Negative groups block offers.
The guest resolves the host reference only within the matching NPC's
local column and supplies a detached copy when the game builds dialogue.
A missing reference hides the offer. A refreshed board changes future
dialogues. The host rechecks an already open choice against the game's
current list before unlocking anything.

OrderCard carries display strings, NPC name, completion and unlock
states, and each objective's progress and target. The guest uses detached
rows in the native wrist list and detail dialog. It keeps read marks
in memory for the scene, hides and blocks abandonment, and never adds
display rows to the guest's running orders. The host remains the only
source of campaign progress.

### Contribution and shared rewards

On the host, generic and procedural kill handlers accept the host or any
tracked squad entity after the game's filters run. The damage source
stays unchanged. A kill uses the source entity to select the shooter’s
health, head position and host-managed capsule effects. For guest grabs,
capsule use, personal and shared discharges and both confirmed tube events the host
binds the contributor to the native event kind and exact argument array
for the synchronous dispatch. Campaign Hub and facility relays require a
connected guest whose actor is still registered in the host squad. If a
lookup fails or a retired actor reaches the relay, the host discards that
event before calling the native tracker. A distinct payload cannot inherit this
context, and the previous binding is restored even on listener failure.
For a shared gun, SharedTriggers routes the existing FirearmBase.Fire
event through this binding only when the event source is the firing
control's gun. Host shots keep the original tracker and payload. No
second event is emitted for the guest.
Guest movement and worn-item conditions are evaluated against the actor
before the remaining native filters run. Missing movement samples and
missing or stale outfits cannot satisfy a positive or negative condition.
A newer personal record or outfit page also invalidates the older worn
item conditions while the host waits for the complete outfit.
Hand checks use the current shared grip and lease, personal weapon pose
or recent held-item appearance. Movement and personal gear are reported
by the guest and assume trusted participants.
The host publishes native grab and capsule events for
accepted guest actions. A committed guest tube deposit emits both native
extraction events per serialized part. Opening a grid, withdrawing from
it and rejected transfers give no extraction credit.

For a guest send the host compares the live order list and objective
progress, targets, completion and unlock state before and after the
whole event batch. If they changed, the host attempts a work-order
checkpoint before acknowledging the extraction. Unsaved rewards still
block that checkpoint. A checkpoint failure cannot resubmit an already
committed item. Recovery of a guest account alone never dispatches the
events again. A crash before the events or checkpoint can still leave
objective progress behind the inventory.

Protocol 57 relays guest NPC discovery in the campaign Hub and facilities.
The guest listens for the native FindSosig event and matches the supplied
identity with the conversation's spawner. Type 59 carries the last pose
timestamp at byte 32, health revision at 36 and 1–192 bytes of strict UTF-8
NPC reference text from byte 40. Retries run every 90 ms for 350 ms.
The guest waits 500 ms between greetings. The host checks the registered
route, pose age, life revision, interaction permission and a 400 ms cooldown.
Each pose timestamp gets one decision. On reconnect the first accepted pose
sets a lower bound on future requests.

The host looks up a living, available NPC with that reference and checks
the tracked guest's head against the NPC's interaction radius with 0.5 m
tolerance, the native facing test and an environment line cast. The host
passes its own conversation component and identity to the task tracker
with the guest as contributor. It does not open a host dialogue, select a
response, accept an assignment or grant a reward directly.

Protocol 58 binds one assignment decision to each guest's last confirmed
greeting for up to 90 seconds. Type 60 carries the greeting pose stamp at
byte 32, current pose stamp at 36, life revision at 40 and procedural flag
in bit 0 at 44. Bytes 45 onward contain a strict UTF-8 story
reference (1–192 bytes) or, since protocol 61, the procedural offer token. Type 61 echoes the request with approval in bit 1.
The guest retries every 100 ms for up to 1.5 seconds. The host caches
both approvals and denials so a retry cannot create another task.

The guest pauses the native assignment node and skips local creation.
The host rechecks the same NPC, proximity, facing, visibility and permission
to give work. Story requests must match the next available unfinished
story in the host's refreshed list. The host unlocks the story asset,
checks whether the game already started it and starts it only if needed.
Approval requires a matching running entry. This avoids creating a second
copy when unlocking a story starts it automatically. Procedural templates must belong to
that NPC, meet the host's level limits and pass active order checks.
The host uses the offered objectives and template reward. Approval resumes the next dialogue
node. Denial or timeout ends that branch. A lost approval can leave an
accepted task on the shared board even after a timeout.

For Give objectives, the host extends the native item search in the
NPC's priority probe and take tick. Local offers have priority. Guest
offers require an active actor and a confirmed shared hand grip no older
than 200 ms. The host checks the NPC's range, facing, sight, 33 cm of
horizontal hand extension and at most 75 cm between hand and item. It
excludes full bags, unpaid stock and assemblies with other claimed parts.
The native item chooser and an unfinished Give objective must match the
offered definition and NPC. An individual unlock is normally required.
A running, unlocked nonsequential story can also use a visible objective
with no prerequisites or uniqueness rule if the registered script owns
the canonical order and its two filters require an item and that NPC.
The native game can leave the individual unlock unset on these orders.
For this filter pair the synchronous Give event checks the delivered
item and recipient before native evaluation so a second held item cannot
satisfy a different request.

A probe never transfers ownership. During the actual take, the host runs
the native Give event with the guest as contributor while the grip is
still valid for hand filters. Then it retires shared copies and restores
physics. The NPC grabs the original and handles its destruction. Guest
work-order AI cannot take an independent item. Personal gear outside
the shared item registry and non-destructive NPC exchanges are outside
this path. No additional network message is needed.

The host intercepts the native completion payout after the loot roll.
It serializes each reward once and writes a pending payout in the slot
before paying anyone. Each account update includes the full payout and
its receipt. A restart replays remaining recipients before wallet binding.
The first outstanding payment uses `work-order.pending`. Additional
payments use `work-order-<guid>.pending` in the same slot. Each file
contains the original host and guest profiles, reward amounts, serialized
loot and receipt. A temporary file is flushed and renamed before delivery.
An account write failure leaves that recipient pending while others can
receive the reward. The host retries every five seconds, resolving the
current account for a reconnected profile and refreshing live wallets
and stash pages. Once every account has the receipt, the host removes the
record. A failed cleanup is safe to repeat.

If the slot's primary staging file is locked or already exists, the host
leaves it untouched and tries a unique file in the slot's `host` folder.
Recovery scans both folders. When both writes fail, the original JSON
remains in a per-slot buffer owned by the plugin. A Hub transition can
rebuild the session without losing the buffer. The host retries before
paying anyone or persisting removal of the task. A forced checkpoint
tries the write immediately. Another procedural assignment cannot commit
until its own receipt is durable. The buffer cannot survive process exit
during a complete storage outage.

The native generator starts a script with the original task and puts a
copy on the running list. The host links these two objects at creation.
The first completion closes both and uses one payout receipt. A duplicate
callback is skipped before native loot generation, task removal or unlocks,
even when another assignment now uses the same template. An exception
during completion permits a retry with the same receipt. The link lasts
only as long as the in-memory task objects. Checkpoint receipts cover
fresh objects created after a restart.

Named story receipts use the work order reference. Generated orders use
one receipt per saved assignment. The co-op checkpoint stores a parallel
array of receipt IDs in native template list order. The host validates its
length, format and uniqueness before loading. A new assignment using a
previous template gets a new ID. The host saves before paying a generated
task. Older checkpoints lack this history and receive IDs on the next
save. Tasks without a persistent template have only a session receipt.
Campaign unlock flags stay host-side.

The host checkpoint also stores `CoopRolls` in assignment order. Each
entry binds the NPC and template to a native task ID, target counts,
constraint group indexes and reset group indexes. The host resolves
the saved choices against local assets before restoring the checkpoint.
Each restored objective loads its progress, completion and unlock state
from the native save tables before the script starts. The host copies
those fields to the running list at creation and after procedural events.
This includes resets that occur after the game's counter update. The
guest wrist and the next host checkpoint both read the running list.
For sequential procedural tasks the host skips locked steps throughout
the native event loop. Only after the event finishes does it unlock the
next incomplete step. A single action cannot count toward both steps.
The host removes stale completion and unlock flags from the checkpoint
when a new assignment reuses the same template.
When the game asks to regenerate a saved assignment, the host creates
the script and running copy from those choices. Removing the assignment
also removes it from the next checkpoint. Older saves and custom jobs
without matching template groups use native generation. The original
choices cannot be recovered from a save that never recorded them.

The account's optional reward section stores a marker, ledger GUID, four
nonnegative totals and length-prefixed receipt strings. Earlier accounts
load with zero totals. The private balance packet carries cumulative
amounts so repeats cannot issue additional rewards. Native resource
spending is recorded locally per ledger. Each native currency event
samples the balance so spending followed by recycling in the same frame
is counted. The guest flushes changes on update and disconnect. XP updates avoid replaying
native level-up loot when a player reconnects.

## Hub station

The default launch creates no network sockets until Host or Join.
The local menu uses the Hub manager's main extruder transform and
ground plane. Host creates a fresh session GUID and a six-digit LAN
selector. Join broadcasts 16 bytes on UDP 28762 with a marker, build
fingerprint, selector and request ID. The host echoes a matching
request with the session GUID appended while space remains. A guest
uses the responder's IP on UDP 28761. Discovery is plaintext. Session traffic is encrypted after the room-code proof.
A transient UDP route error drops the affected datagram. Discovery
retries on its normal schedule. Binding and configuration errors propagate.

If the selector matches but the build differs, the host returns its own
fingerprint, the request ID and an empty GUID. The guest keeps listening
for a compatible host until the 12-second deadline because LAN selectors
can collide. Only then does the station report the mismatch. Incorrect
selectors get no reply. Older hosts can time out without reporting a mismatch.

With `-Tailscale`, the launcher reads [CLI status](https://tailscale.com/docs/reference/tailscale-cli)
once and passes only the local and peer IPv4 addresses to the mod.
The first seven digits encode the hosting node's offset within
[100.64.0.0/10](https://tailscale.com/docs/concepts/tailscale-ip-addresses).
The last five select the room. A guest resolves the prefix against known
peers and unicasts discovery only to that address. Both sockets bind to
the local Tailscale IPv4 address and reject sources outside the peer
list. The guest also checks that the discovery reply came from the
selected host. A fresh Hub session after extraction or wipe retains the
network restriction. There is no automatic fallback to LAN.

After receiving a private stash page and a live pose, the guest calls
the native extruder once. An explicit Hub disconnect sends type 22
with just the session header three times. The host retires the stream
ID and releases its profile for rejoin. After a timeout, a new stream ID must present the same room key to reclaim the profile. A host disconnect closes
the room. Discovery stops when the campaign begins.

## Wire format

Protocol 60 carries the host's effective DifficultyManager result with
every configured host pose in the Hub, campaign and sandbox. Type 62
appends one byte after all variable pose fields. Bits 0–1 encode player
damage received, 2–3 enemy damage received and 4–5 power-up duration.
Each uses the game's enum values 0 through 2. Bits 6–7 must be zero.
Hosts reject type 62 from clients and relay guest poses as type 1. Guests
accept changes only after host endpoint, room and pose checks, including
the current leader in a level. A dropped update heals on the next pose.

While joining, the guest uses Normal until the first host value arrives.
The last accepted value remains active across travel or a tracking gap.
The guest overrides the difficulty query and locks the three ConfiguR
sliders without writing to Settings. On disconnect, the mod removes
these hooks and restores the original control states and labels.

Each pose datagram has a 331-byte base, an optional 8-byte revive target, up to 28 additional 29-byte pocket entries and two optional 28-byte hand references (1199 bytes maximum before the optional host difficulty byte since the rescuing hand has no grip reference). All numbers are little endian.
Header offsets are in bytes.

| Offset | Field |
| --- | --- |
| 0 | ASCII RC |
| 2 | Version 78 |
| 3 | Pose type 1 or host pose with difficulty 62 |
| 4 | Session GUID in .NET ToByteArray order |
| 20 | 32-bit room and build fingerprint |
| 24 | 64-bit random stream ID |
| 32 | 32-bit sequence |
| 36 | 32-bit monotonic elapsed milliseconds at sender |
| 40, 68, 96 | Head, left grip and right grip |
| 124, 184 | Left and right firearm, each a uint32 content ID, root pose and muzzle pose |
| 244, 252 | Left and right grip requests, each a uint32 item ID and uint32 ownership epoch |
| 260, 261 | Left and right shared trigger pressure, zero to 255 |
| 262, 263 | Left and right holster capacity, 0 absent, 1–4 small through extra large, 255 occupied |
| 264, 292 | Left and right holster world poses, zero if absent, otherwise within 1.5 m of head |
| 320 | Bits 0–27 mark additional pockets. Bits 28 and 29 indicate left and right empty-hand slide grips. Bits 30 and 31 indicate left and right grip references |
| 324 | Foregrip selection. Zero is idle, 1–127 select built-in grips, 128–151 select mounted parts |
| 325 | Bits 0–1 rescue hand (0 idle, 1 left, 2 right), bits 2–3 cap button (0 idle, 1 primary, 2 secondary). Upper bits must be zero. |
| 326 | Guest campaign movement. Bits 0–5 indicate jumping, crouched, grounded, still, climbing and falling. Bit 6 marks a sample, bit 7 is reserved. Zero means unavailable. |
| 327, 329 | Left and right uint16 personal item tokens, zero when unidentified |
| 331 | If rescuing, the other player's nonzero 64-bit ID |
| After rescue field | In increasing set-bit order, one nonzero capacity byte and one world pose per pocket |
| After pockets | Optional left then right controller-relative references. Each requires a grip request for that hand and a position within 25 cm of the controller |

Empty slots are zeroed. Firearm roots and muzzles must lie within 2.5 m of
the head. Two hands on the same firearm transmit one model. In combat mode,
peers render rigid meshes from local firearm assets. The host updates the
native ArmedComp for each guest with the two muzzle positions and forward
directions. This is an aim signal only. Inventory and shot authorization
remain separate. Both PCs must use the same plugin build.

Each pose contains seven binary32 values, world position XYZ in metres and
rotation XYZW. Use the same fixed Hub world origin on each participant.
The fingerprint covers Unity version and game and plugin module IDs. It
cannot verify procedural layouts, arbitrary mods or runtime content changes.

The host binds each guest ID to its UDP endpoint and forwards accepted poses
to other guests. Clients take packets only from the configured host endpoint.
Every update processes at most 64 datagrams. Sequence and timestamp comparisons
use signed differences modulo 2^32. Only a newer valid packet extends a track.
After three seconds of silence the visible track expires. A bounded history
retains the latest sequence so a delayed duplicate cannot revive it.
Use a fresh session GUID for each new run.

## Sandbox travel and spawners

On sandbox departure the travel options word is 0x80000000 and the
seed field identifies the selected range by its catalog reference hash.
Both peers check the actual scene and the ordered item catalog before
play. The host owns loose items. Guests hide local copies on entry.

Type 30 is a 52-byte sandbox spawn request. After the header it carries
a request sequence, pose time, device key, item ID and count. A device
key combines the component type and position rounded to centimeters.
Ambiguous keys are disabled. Type 31 returns the sequence and a boolean
admission result in 40 bytes. A guest retries every 100 ms for up to
800 ms. The host caches the last result per guest and answers duplicates
without invoking the machine again. Actual items arrive over the normal
shared item stream. Campaign and Hub sessions reject both message types.

Range vending keeps browsing local. A sleeping host screen has no app
binding, so the host checks the machine's serialized game modes and
unlock lists before dispensing. Only rounds with the native batch
option can be ordered eight at a time. The host extends the shelf,
queues up to 32 items and dispenses one every 125 ms after an initial
300 ms delay. Leaving the range discards pending orders.

Type 32 carries a 136-byte range score snapshot from the host. The
sequence orders packets and the revision identifies a change of phase.
Clock and point updates run at 10 Hz. Idle, failed and completed states
repeat every 400 ms so a missed transition recovers. Guests apply a
result once per revision and dismiss their cards independently. The
practical result includes hit counts and percentages, misses, points,
penalties and per-zone weights.

During a range session the mod intercepts Challenge_Manager.CompleteChallenge
before solo scoring, online submission or profile changes. It uses the
native card and the host's usual dismissal coroutine. The desktop trial
feeds known values into ChallengeScene and checks the displayed text.
The trial skips teleportation after dismissal. It does not simulate
a complete two-shooter course.

Type 33 is a 44-byte host message for movement within the current
range. The revision changes when the host teleports to a native bay
spawn or lobby, even on a restart at the same location. The remaining
fields identify the bay (zero for the lobby) and guest slot. Guests
are ranked by player ID within the frozen party. The host repeats the
latest destination every 250 ms and each guest applies a revision once.
The guest waits for the entrance extruder to finish and resolves the
destination using its own scene. It checks floor slope and capsule
clearance before teleporting. If no offset fits it uses the native
spawn point. The desktop fixture moves both players away before
repeating a bay teleport, then checks their head locations on return.

Type 34 carries standard challenge bullseyes from the host. A 48-byte
header includes sequence, bay revision, total count and page offset.
Each 48-byte entry contains native instance ID, scoring type, pose and
scale. Up to ten pages of 24 targets fit in a snapshot. Each datagram
is at most 1200 bytes. The guest displays the last complete snapshot
until every page of a newer one arrives, or a new bay revision clears
the view. An empty snapshot removes all targets. The host samples
active challenges every 50 ms. Guests copy the native mesh and material
without running local movement or collision scripts. Guest shots use
the existing host projectile path. The host's native challenge runner
owns hit detection, points and group progression.

Practical courses reuse type 34. The first entry identifies a course
by a stable hash of its definition name. Its kind is 3 for setup,
4 for running or 5 for finished. The header uses its X scale field
for the optional entrance laser grid type. Y holds four visibility bits
for the hand panel, start page, timer page and end page. Z holds the
hold timer fraction from 0 to 1. The panel includes a physical barrier.
Guests apply the panel state without firing local start events. In target snapshots the count word at byte 40 carries the count in the low 11 bits and the current round in the upper 21. Guests adopt that round after receiving all pages. Targets
follow in scene hierarchy
order, paper first and then steel. Kinds 6 and 7 represent upright
and scored steel. For paper, subtract 8 to obtain two bits each for
A, C and D hit counts plus bit 6 for the miss indicator. Kind 136
hides an inactive or invalid target without changing other indices.
The three-gun course appends spinner hubs (139) and plates (137 intact,
138 broken). Guests follow the host's hinge and plate transforms and
hide broken plates. Native course reset restores the plate model and
mass. The mod also restores its health for the next round.
An optional last entry of kind 140 carries a fixed-kit grant serial while
a practical course is active. The host announces a grant even if already
equipped. Each peer restores equipment from its local course definition
at most once per grant. The guest waits for arrival. Occupied hands,
noncosmetic slots, pockets or tethered equipment skip the grant. A course
header and 239 targets can fill ten pages. Only a final grant on an active
course can use an eleventh page.
The guest applies poses and glow changes to existing course objects
and restores their prior transforms and physics on course exit.

A guest projectile accepted by the host advances the running course's
shot count and last-shot clock once. The host tests the shooter's
tracked head against course bounds for penalties. Native hit zones,
steel scoring and final score calculation stay on the host. The
co-op hooks bypass the solo global firearm and magazine cleanup and
open-carry inventory restore. Fixed kit grants still run on the host.

## Remote player appearance

The Hub mirror supplies the body mesh, materials and four bind poses.
The renderer estimates the spine from head pose and standing height.
Worn skinned clothing uses the same skeleton. Rigid pieces attach to
the appropriate link. Chest, belt and backpack models without mirror
parts use the wearer's actual mounted transform. Visible pocket props
are reconstructed with the native pocket origin. No other player's
inventory scripts, physics or interactions are instantiated.

Players send a complete appearance snapshot at most every 100 ms. It
includes sequence, pose timestamp, height, pocket count, nine wearable
IDs, three gear mounts, six pairs of wearable tokens and instance seeds
and up to 24 items across pockets, handheld stacks, backpack grids and restored floor pickups. Each pair occupies eight bytes starting
at offset 168. Six 32-bit carrier masks follow at offset 216. Bits 0 through 23
reference occupied pockets and hidden grid entries below the transmitted
count. Bits 24 and 25 reference left and right hand records for drawn
tethers. Higher bits and overlapping carrier claims are rejected. A zero token excludes that slot from physical drops. Each pocket item
uses 36 bytes for catalog ID, pose relative to head yaw and scale.
At offset 44 bits 0–4 count item slots and bits 8–12 count trailing
40-byte fittings. Bits 5–7 and 13–14 hold the low three and high two bits
of the restored pickup count. Bits 16–20 count hidden grid items, 21–25
count left-hand stack members and 26–30 count right-hand stack members.
Bits 15 and 31 are reserved. The item order is pockets, left stack,
right stack, hidden grid, then hidden restored pickups. A nonempty
hand stack requires at least two members. Their poses use the corresponding
controller frame. Carrier masks cannot claim those members or a tether in
the same hand. The host registers supported members of its own held bundles as world
items. Each uses the host hand that holds the compound body. The avatar
omits stacks already represented by shared items. For a guest's personal
stack the host checks shared grips, rescue and gun conflicts at
drop time and uses the frozen hand pose for the drop. Grid slots must belong to the backpack mask. Restored pickups cannot
belong to any carrier. Neither kind of hidden slot can be a fitting parent. Each fitting identifies a pocket
or hand, base item, fitted item and local pose. Pockets use the native
pocket origin and hands use the firearm transform. A new snapshot
replaces the entire list, with up to 24 fittings even at full pocket capacity.
Type 27 carries snapshots up to 1200 bytes. Larger snapshots use type 35
for the first 1200 bytes and type 36 for the remainder with a repeated
40-byte header, sequence and timestamp. Each receiver buffers at most one
incomplete snapshot per player (2064 bytes). Pages may arrive in either
order. Only a complete, validated snapshot replaces the visible gear or
gets relayed. The next full update recovers from loss.
Types 28 and 29 send left and right glove roots relative to the
controller and 26 local bone poses each. An optional 32-byte suffix adds
a nonzero personal item ID and a controller-relative pose within two
metres. Omission clears that hand's item. The receiver copies rigid meshes
from a storable prefab. Firearms and registered shared items use their
existing replication paths. Hosts validate sender route,
freshness, local bounds and ordering before relaying. Full snapshots
replace previous state and expired tracks lose their appearance.

For a confirmed guest grip, SharedHands copies the native grab pose for
the correct hand and transforms the wrist from the grab point into
the local animator frame. Trigger pressure above 10/255 approximates
touch. Pressure drives the press layer with the game's masks and
handedness. The guest samples these bones after shared-item updates
and sends them in the existing hand packets. A late animation pass
reapplies the pose to the same glove rig. Each frame restores only
bones that still match the override. Native grabs take priority.
Releasing, holstering or losing the grip stops the override.

## Test boundaries

Each guest gets one AI entity on the host. Its native writer follows
the remote head. Tracking expiry disposes that player's entity and markers.
Combat mode adds separate head, torso and hand colliders, configured from native
PlayerHitbox layers, materials, radii and multipliers. Each guest's torso
tracks their height and head yaw. The host resolves the nine worn item IDs
against its own wearable definitions and ignores incompatible slots.
For overlapping armor it keeps the highest WornPriority for each region,
rebuilding the selection when gear changes. Native sub-hitbox comparisons
select coverage at the local impact point. The native ballistic calculator
applies protection before the body multiplier, lower torso scaling and
Shield. Worn IDs are reported by trusted guests.

The host listens for PortGameEvents.Explosion during combat. For a
ForceExplosion with overpressure enabled it checks each standing guest
against the outer radius and the game's optional environment line cast.
The native head and torso transforms share a position, so one sample at
the tracked head combines both half-strength contributions. The calculation
uses squared falloff, the blast's player scale, difficulty, platform and
guest resistance. Self-inflicted overpressure counts. Only host explosions
drive this path.

Type 45 is a 56-byte cosmetic host event. Bytes 52–55 hold a hash of the
explosion prefab name. A guest finds that prefab among its loaded content,
removes every component except particles, lights and timers before it wakes,
and plays its sounds. The burst described below is the fallback.
 The header identifies the host,
followed by a sequence at 32, effect kind at 36 and XYZ floats at 40–48.
The host sends two copies. Guests check the host endpoint and room, reject
invalid positions and kinds, and track 32 sequence numbers across wraparound.
The receiver combines cues within 10 cm and 80 ms, allowing a specific
effect to replace a generic force tint. Up to twelve pooled particle bursts
play within 65 m using a generated mono clip and spatial audio. No cue
spawns a native grenade payload or changes health. Both copies can be lost.
Shared HandGrenade items with a spoon and spoon pin keep their physical
instance on the host. The guest uses the free-hand squeeze while holding
the main grip. Contact starts within 12 cm of the visible pin, allowing
16 cm on the host for tracking lag. The host requires a 10 cm pull relative
to the grenade, a final separation of at least 12 cm, a clear path and
a pose no older than 150 ms. Each pin needs a separate squeeze.
A guest grip temporarily holds the native spoon until release, including
when tracking expires. The native game handles spring motion, fuse,
detonation and payload. Type 8 stores safety, ring and lever removal
in bits 4–6 of the word at offset 84. Guests hide the corresponding
meshes and retire the grenade on consumption. Detached pins and caps
have no independent shared pickup.

Bit 7 selects threaded-cap mode. In this mode bit 4 means the cap
is off and bit 5 means the ribbon detached. Byte 87 carries normalized
cap travel instead of bolt travel. Only a detached cap can report 255.
The host projects the free wrist's relative rotation onto the thread axis
using the prefab's pitch, signed turn count and dead zone. Releasing the
grip preserves partial travel. Guests rotate and translate the cap mesh
on a separate pivot. The No. 69 uses the native ribbon and impact logic.
Grenade throws also transfer angular velocity from successive hand poses,
limited to 18 radians per second. Samples over 150 ms apart or over
90 degrees apart supply no spin. A cap button requires an offhand
squeeze and an opposite grip. The host checks physical contact, tracking
age and the prefab's button setting before applying the configured step,
direction and return stroke. Buttons use the cap hand's mapping and
leave weapon trigger values intact. Pressing both supplies no turn.

Remote hitboxes derive from PlayerHitbox for native melee overlap queries.
A session hook redirects MeleeHit for these volumes to the corresponding
squad member. The melee calculator receives the armor region at the
world contact transformed into local space. Self-hits are ignored. The
projectile interface has one receiver per volume. Guest colliders skip
EventOnPlayerEnter and CloseDoorsWhenPlayerEnters to avoid firing solo
scene events. The armor trial uses a native melee probe and controlled
contact summaries, plus a host projectile aimed at a tracked guest hand. The desktop threat test requires
the hostile guard's visible MainThreat and the projectile source to match
the tracked target and guard respectively.

On a combat host, session patches narrow the native `ThreatFilter.Include`
and `Threat.IsValid` results. The former excludes incapacitated players
and parked guests from recent observations before ranking. The latter
invalidates a selected threat even if the query finds no replacement.
The host's native 1 HP while down cannot make them eligible. Remote
players must be connected with positive squad health. On return to standing
or reconnection the host records the scene time using the same scaled
clock as native threats. A remembered sighting older than that boundary
stays invalid until the guard sees the player again. The target entity
remains stable for damage attribution and ownership. Native team,
visibility, scoring and memory rules still apply to eligible targets.
Both patches are removed with the local incapacitation controls.

Health snapshots are 52 bytes. Type 2 uses the stream ID of the player whose
health is reported. Offsets 32 and 36 hold a uint32 revision and binary32
absolute health. Offsets 40, 44 and 48 hold uint32 life phase, bleed time
remaining in milliseconds and waking progress in hundredths of a point of damage (4000 wakes). Only the host broadcasts
these, on phase or health change and every 150 ms. Guests check the host
endpoint, session, room, tracked subject, values and per-player revision.
The host retains health across tracking stalls for the same stream ID.

## Health and timed capsules

The host records the actual gain from Player.Heal. Each guest has a separate
native status effect collection on the host. HealingStatusEffect restores
health there. Ghost, Shield, Float, Quad Damage, Muscle Meat and Infinite Ammo use status timers with no player
callbacks on the host. The remote AI writer sets perceived range to zero
while Ghost is active. The hit receiver applies Shield before changing
health. These modifiers update on use and on each subsequent tick. The
host reads duration, magnitude and difficulty scaling from the game.
Only a standing guest with a matching grip, item epoch and pose no older
than 150 ms can use a capsule. The trigger must first be released and
then exceed 80 percent. Alternatively the held item must come within
10 cm of the mouth, estimated from the host rig's headset-to-mouth offset.
Personal effects clear on disconnection, incapacitation or scene teardown.

Type 39 carries only the holder's effects to their current endpoint.
The 88-byte snapshot contains a sequence at 32, the most recent Cleanse
item ID at 36, and six pairs of float32 seconds remaining and magnitude
at 40 (Ghost), 48 (Shield), 56 (Float), 64 (Infinite Ammo), 72 (Quad Damage)
and 80 (Muscle Meat). Only Muscle Meat allows magnitude above one, up to 16.
The host sends on use and every
150 ms afterward. The guest rejects stale sequences and invalid timers and
processes a given Cleanse ID once. The holder's native player receives
the status indicators and LowGravityStatusEffect. Repeated snapshots
update existing timers. Teardown removes the specific mirrored instances.

Muscle Meat is personal. The host reads the guest's active strength for
shared pistol recoil and scales the capped release velocity by the square
root of the magnitude, as in the native throw calculation. While a guest
holds a shared melee weapon, its host body stays kinematic. The native
collision handler admits contacts with dynamic bodies for that holder.
Blunt and cutting calculations query the holder's effect collection. The
damage source carries the holder's entity. A fresh hand release keeps a
separate thrower reference for collisions while the unowned body is moving.
Both the release and previous movement must be younger than 150 ms. Rest
uses the native sleeping or combined squared speed below 0.1 check, outside
collision processing so a stopping impact still counts. Pickup, storage,
suspension, disconnection and incapacitation clear attribution. A revoked
grip or stale tracking only drops the object. Guest-local
equipment uses the mirrored native player status. Shared melee still uses
the host's weight-class coefficient.

Slowmo uses the facility clock. A guest capsule starts the host's native
powerup slowdown using the reciprocal magnitude, difficulty-adjusted
duration and 0.25-second easing at each end. Native host use already enters
this same group. The host samples only the merged powerup group, excluding
pauses and unrelated local slowdowns. Type 41 is a 40-byte host broadcast
with sequence at 32 and float32 scale at 36 in [0.1, 1]. Samples repeat at
100 ms while active and 35 ms during changes. Normal speed ends the stream.
Each guest replaces only its co-op slowdown, affecting movement and world
time together. If updates stop, its last sample expires after half a second
of unscaled play. The desktop test checks quarter speed after guest use,
half speed from the native host status callback and a return to normal
after each interval.

For Quad Damage the host matches the projectile source entity to an active
guest at impact. Only a boosted guest enters the native multiplier branch.
The host retains its own status check. The two general damage calculations
and both native Sosig checks retain their separate multipliers, so a Sosig
hit passing through both checks can receive the bonus twice, as in solo play.
Player hitboxes retain the game's separate player damage calculation.

In campaign play, a discharge from a single-barrel self-loading gun records
the active holder, seated magazine, round count and top cartridge on the host.
The next feed consumes that record. It must occur within half a second
with the same holder, active effect and unchanged magazine contents.
A successful feed from index zero that removes exactly one round restores
one fresh cartridge of the same type to that slot. The chamber keeps its
own round. Empty magazines and manual cycling without a shot earn no refill.
The desktop trial checks both peers after two shots with the effect and
a third after Cleanse.

For an explicitly consumed campaign item in the Hub or facility, the host sends type 38 with
the item ID at offset 32. The 36-byte message repeats three times.
Guests discard the loose view, suppress further updates for that ID
in this scene and require grip release before another pickup. Lost
messages still allow the ordinary item view timeout.

## Downing and recovery

The host decides life state. Standing (0) becomes downed (1) on lethal
damage. A 60-second timeout leads to elimination (2). If no connected
player is standing, the whole squad enters a terminal wipe (3). The standalone
Hub lab keeps the wiped session open for observation until the players exit.

In a facility the host announces a fresh Hub session GUID using type 23
with the current gameplay header. Type 24 echoes it from each admitted
guest endpoint. Both are 48 bytes. Retries run every 200 ms during the
death sequence. The host waits up to 120 seconds for missing receipts.
The party uses native death and the scoreboard's exit to Hub. Gear
carryover is skipped. Each client replaces its socket and squad, then
binds the original player profile to the same campaign slot. Station
hosts resume discovery using the same six-digit code.

The host simulates four linked body sections. Type 44
sends the fallen player's ID, sequence and four world poses (148 bytes)
to every guest every 50 ms, including the fallen player, who sees their own
body. The mirror skeleton follows these links.
The downed player's headset remains under local tracking.

The body is four capsules of 10, 10, 30 and 11 kg with the joints of an enemy. The host
runs them as rigid bodies on layer 0, and guests move kinematic copies along with the
packets. It starts with the player's own speed, the twist of an enemy that goes limp and
the last blow of the past 600 ms: the impulse of a melee hit, or 120 Ns times the share of
full health for other damage.

A free hand that closes on the body holds it. The host takes hold within 32 cm of
the body's middle line, after checking 1.5 m arm reach, line of sight and tracking
within 250 ms. Byte 325 of a pose has the hands in bits 0 and 1 and the strength
effect in bit 4. Each hand pulls its nearest section with at most 100 m/s², or 500 with
the strength effect, as the game does with a limp enemy. A section more than 1 m from its
hand is lost until the hand lets go. On release, the body keeps its speed. While held off, the fallen player's own controller moves
toward the body, and teleports to a free spot beside it if it cannot follow.

Blunt blows on the body wake its player. The striker's game measures the blow and sends a
knock (type 79) of kind Wake. The host relays it to the fallen player, checks that the
striker stands within 3 m, and adds the damage, 25 at most for one blow. At 40 the player
wakes with 1 HP. Blows from several players add up, and the total lasts until the player
wakes or bleeds out.

Type 83 carries up to 256 blueprint IDs after a uint32 sequence and count. A player sends
their uploads, or all their blueprints with the share button. The host relays them. Each
player adds the ones that are missing to their own save. It is sent again after .7 and 2.5
seconds, since learning one twice changes nothing.

On departure to a new facility, the host packs eligible gear before
resetting life states. With a connected survivor, the host restores downed
and eliminated members to 30 percent health, clears old poses and revive
timers, and increments their health revisions. Standing health is unchanged.
The stage number prevents duplicate recovery or a heal on first entry.
A wiped squad cannot recover by advancing.

Player.Damage raises OnTakeDamage before it starts solo death. The plugin
uses this callback and a one-hit-point native floor while incapacitated.
For an accepted personal campaign volley the host raises one Shoot event
when a hand with no shared lease reports the same weapon and its muzzle
is within 50 cm of the shot. If the shot arrives before the draw pose,
the host waits up to 250 ms for a matching pose on the same connection.
Damage and objective credit both wait. The hand and shot must agree on a
nonzero item token that has not transferred. A conflicting private record
at the pose timestamp blocks spawning. A shared grip cannot authorize a
personal projectile. This checks consistency of reported gear and does
not establish a host inventory for unsupported assemblies. The event uses the catalog firearm. Filters
that inspect live gun position or instance state may miss this credit.
Shared firearms already emit a native event when fired on the host.

The host blocks guest shots from downed players. A session-scoped Harmony
prefix stops FirearmBase.Fire on locally held guns while incapacitated.
The local hand drops held items and blocks direct and distance grabs.
While incapacitated, the local locomotion controller skips input and
clears the teleport release latch, arm swing momentum and move vector.
Headset tracking, gravity and scene-directed travel continue. Returning
to Standing restores normal input. Local pneumatic summon and send
controls also check incapacitation. The native animation can finish
if the lever was pulled before the player went down.

The host checks the initiating member for facility and Hub exits, door
presses, keycard readers, coin locks, ATM deposits and withdrawals, checkout, recycling,
dispensing and new private grid requests. Static and handheld checkout
recheck the buyer after the scan delay, before delivery and debit. A standing
guest can still operate controls while the host is down. Rejected guest
requests consume their sequence or exit timestamp so a retry after
revival cannot reuse the same action. At revival the host remembers the
latest guest pose timestamp. Exit, door, ATM withdrawal, scan and recycler
requests at or before that timestamp are rejected even on first arrival.
Protocol 54 also includes the guest's last received health revision in
each request. The host remembers the first standing revision it sends
after incapacitation and accepts only revisions from that point through
the latest one sent. This rejects older requests even if their pose was
in flight at revival. Ordinary health changes leave the lower bound intact.
The guest drops queued retries as soon as a non-standing health update
arrives, including when revival arrives in the same network pump.
A denied grid draw or send after
the preview disappears returns the original to the world. A committed save remains final.
Pending retries require the player to retain interaction rights. Spectator controls, scripted interactions
and native machine paths still need in-game coverage.

The local Player.Died prefix intercepts Kill and SetHealth(0) during
co-op combat. It keeps native health at one and suppresses the solo
transition. The host downs its own squad member directly. Guests send
a 36-byte type 43 packet with their last observed health revision at
offset 32. The host checks the room, endpoint, pose freshness (500 ms),
standing state and revision before downing only the sender. A guest
retries every 100 ms for up to 2.5 seconds with the latest revision.
A non-standing snapshot or level change clears the request. A lost
connection can still exhaust the retry window. When a scripted death occurs during a fall more than
50 cm below the last recorded floor, the next health update attempts
recovery outside the physics callback. The mod samples grounded positions
every 150 ms and keeps up to twelve distinct positions relative to their
supporting colliders. It checks newest first, verifies the surface is
still present and checks capsule clearance before teleporting with the
current head direction. If none are usable, the player remains down
without a teleport. The desktop test uses a temporary native death plane
and separate moving, obstructed and removed floor fixtures. Campaign
hazards and headset comfort still need playtesting.
The test uses a common maximum health for all players. Free hand colliders follow
controller anchors. For shared grips, guns and visible personal items,
the host computes the palm center from the rendered glove using the
native HandPose offset. Missing bones or a center over 30 cm from the
controller fall back to the controller. The desktop rifle trial checks
both hitboxes within 2.5 cm of the native grip palms, including after
foregrip reinstallation. Headset tracking and unscripted melee encounters
still need playtesting.

## Enemy replication

[Hostile facility drones](Drone-trials.md) use type 63. The host sends a 72-byte packet with a sequence, facility-local actor ID, content ID and pose at offsets 32, 36, 40 and 44. Only the current host may send updates during active campaign play. A zero content ID retires the actor. Temporary loss of updates hides the passive guest view after one second. Guest AI is disabled before native registration, and destruction waits for the pending effect load.

The game controls spawn counts. The host tracks all supported non-friendly
Sosigs in the active AI registry. Each guest gets a separate update schedule
at up to 20 Hz. With 32 or fewer actors every actor gets a snapshot each
tick. Above 32, the nearest 16 living actors get priority. Remaining slots
rotate by actor ID, with at least 16 slots and enough for a full rotation
in ten ticks for a stable roster. Native gunshots send immediately to
every guest, independent of distance. Each snapshot is 300 bytes. Type 3 reuses the common header with an enemy ID in
place of a player ID. Offsets 32 through 52 contain six uint32 fields for
sequence, body ID, held weapon ID, cumulative shots, severed joints and hidden
links. Offset 56 holds eight uint32 outfit IDs. The four link poses begin
at 88, weapon pose at 200 and last muzzle pose at 228. Remaining mustard and
head integrity are floats at 256 and 260, followed by a uint32 death flag. Whatever
the other hand holds, such as a shield, is an item ID at 268 and a pose at 272.
Body, weapon and outfit references are stable hashes of the installed content reference IDs.

The guest accepts enemy updates only from the host. A render-only skeleton
uses local bind poses, materials and meshes. Link motion is smoothed, with
an immediate weapon correction on firing. Each new shot count triggers a
short positional light and requests local spatial audio. Multiple missed
shots can coalesce into one visual event. Disappearing enemies expire after
three seconds. Local asset handles are released when views expire.

The trial offsets the desktop guest pose to avoid overlapping the host.
Headset play uses real tracked positions.
## Campaign entry

Both clients opt in with a distinct Hub fingerprint. The host starts through
the native campaign panel and grinder. Guests cannot start the run.
The panel uses the host's available co-op balance and native unlock flags.
The launch checks the selected config again, then reserves any paid
loadout price before activating the grinder. The reservation reduces
ATM availability without changing the saved total. Deposits and valid
withdrawals still update the total during this interval. The native
purchase chime plays without a solo currency deduction. The host commits
the price once the party agrees on the map and the local player enters
play with the selected configuration. Session teardown releases any
outstanding reservation. Guest launch uses the free procedural selection.
Type 9 normally uses a 48-byte packet with the previous scene header, phase at
byte 32, signed seed at 36, layout fingerprint at 40 and route options at 44. Bit 0 selects random weather. Bit 31 is reserved for sandbox. Bit 30 marks Facility Shuffle. Bits 1–29 encode the sorted campaign index followed by one variant index per stage in biome order, least significant first. Each radix is its catalog size. The host reads the baked route after native launch. Guests use those choices during native run construction before weather generation, bypassing local play counts and unlock filters for this run. With Facility Shuffle, peers include the plugin module ID in their room fingerprint. Co-op inverts the installed plugin's seeded permutation before encoding the native choices. It lets the plugin apply its own permutation at launch and repeats the reference swap on the isolated checkpoint preview. Unknown variants and overflow fail closed. Load (1) carries
the seed and uses byte 40 for the previous map's exit ID, zero on first
launch. On Load, protocol 69 uses bits 8 through 12 of the phase word
for the host's current room eligibility. In order these represent Canned
Meat, Starter Meat, Pocket Meat, Fashion Meat and Hoarding Meat. Other
phases and sandbox reject nonzero eligibility. The host samples eligibility before travel and
keeps it through retries and mid-level restarts. The native campaign
mode, seed, probability and placement rules still decide whether the
room appears. A guest uses the supplied value for the layout modifier
and suppresses the local rescue flag write. Ready (2) echoes the seed
with the guest fingerprint. The host sends
Play (3) only after every admitted endpoint agrees, or Reject (4) on
mismatch. Load, Ready and Play retry every 200 ms while awaiting progress.
A first valid facility pose confirms Play. The host keeps the entire
deployed party eligible for rewards through the current facility. At an
exit it removes parked guests and any guest who never sent a first pose
after the three-second grace period. The same rule applies to a Hub return
after extraction or a wipe. Within the grace period a guest who confirmed
the layout but missed Play can advance directly on the next Load. It must name the confirmed gameplay
room, seed, campaign options and a nonzero exit. Old control packets
cannot advance the same stage twice. Loading times out after 120 s.
A resumed campaign's first Load is 68 bytes. The host includes a 16-byte
transition identifier at offset 48 and a stage number in 1–65535 at 64.
Both peers start in the saved stage. Later advances use normal packets.
The identifier selects a local file and grants no access to another
player's save. Ready is an automatic map comparison. There is no player ready prompt.
Type 21 requests a level and type 25 requests Hub extraction. Both use
44 bytes with pose time at 32, a one-based exit ID at 36 and the guest's
health revision at 40. Sandbox
returns use zero. Facility exits are numbered by world X, Y and Z in
centimetres. The layout fingerprint includes the exit positions, door
presence and destination biome and stage. Each peer resolves the host's
selected ID against that table before leaving the current map.

The host checks the sender, pose age, exact destination type, distance
within four metres and the grinder and door locks. Rejected pulls cannot
become valid on retry after unlocking. Host pulls use the same local
lock checks. Normal, special and warp routes use the native destination.
After the scoreboard, each peer checks the loaded biome, stage, level ID
and seed against the selected destination before confirming the layout.
The party repeats the layout check in a fresh gameplay room with the
same campaign seed.

Type 26 announces successful extraction with a fresh session GUID. It
uses the same type 24 receipt as the wipe path. Only the first result
can end a run. Each peer uses the game's successful facility exit and
scoreboard continuation. The scoreboard's native inventory deposit
is skipped for that exact extracted loot list since the co-op account
already received it when extraction completed.

The socket and player stream ID survive loading. The gameplay room changes
and old pose tracks, pending shots, pings and replicated state are cleared.
Each game creates a native main campaign and starts the facility scene.
The fingerprint covers baked level IDs, weather and seeds, room profiles,
positions, rotations, open entrances and grid cells with connectivity.
This checks layout consistency only. The world runs locally while waiting.
There is no full content manifest or general reliable event channel yet.

Native generation assembles patrols from live actors. When the facility
reports Playing and generation is complete, the guest removes non-friendly
Sosigs with the native destruction method, including their equipment.
The guest disables native repopulation and checks again for local actors
during play. Host snapshots drive the guest views. Other enemy types,
friendlies, loot, alert behavior and events before cleanup need further work.

## Level resources and personal extraction

The Hub uses each client's native inventory and resource panel. Pneumatic
station controls, storage capacity and extraction remain client-local.
Guests can pass standalone magazines, assembled self-loading firearms,
resource packs and simple loot from a live
hand into an open extraction grid. The host checks the item ID, content, grip epoch, active holder and
distance to an extraction station. The guest checks the private container
and grid capacity. No container inventory is sent to peers.

Types 16 and 17 have a 60-byte header. A sequence, item ID, epoch, content ID and
phase start at offset 32. A reservation carries the native instance seed
at offset 52. The uint32 at 56 is zero for ordinary items or one plus
the number of rounds for standalone magazines. Each ordered round uses
a uint32 catalog ID and a one-byte fired flag. Only reservation responses
carry rounds. The maximum is 200 rounds, or 1,060 bytes for the datagram.
The receiving client checks ammunition compatibility and capacity and
compares the reconstructed magazine with the snapshot before storage.
A high bit at 56 identifies a firearm. The lower bits give its inserted
round count. Offsets 60, 64 and 68 hold magazine ID, magazine seed and
chamber round ID. Zero IDs mean absent. Offset 72 contains the part count
and a spent chamber flag in bit 8. Each 20-byte part stores a catalog ID,
instance seed, parent, socket, mount slot, attachment point, rail direction,
rail position and thread turns. Bit 9 of offset 72 is a cocked hammer. Its top
two bytes count extra chambers and rounds in a fixed magazine. Parents must precede children. Up to 24
parts and 200 ordered rounds fit subject to a 1,200-byte packet limit.
The guest rebuilds the assembly using native parts and checks a fresh
snapshot against the received data before storing it in the private grid.
The host saves the original native assembly to the guest account. Preview
state never replaces the authoritative save.

Each guest has one outstanding transfer. The host suspends
the physical body and invalidates its grip before replying. A guest
stores the item once and retries the result every 150 ms until acknowledged.

The host keeps the original body dormant against the depositing player,
item ID, content ID and grip epoch. On withdrawal the guest retires the
local copy. The host checks that receipt and resumes the same item with
a fresh grip epoch through normal shared snapshots. On final extraction
the host saves the guest account before discarding the dormant body and
acknowledging success. Publishing the fallback decision counts as a save.
If neither path commits, the host keeps the private receipt and the same
transfer sequence. Retries arrive on the ordinary 150 ms
schedule but disk writes are spaced at least 500 ms apart. While a save
is pending, a different request cannot supersede it. Loss of interaction
rights cancels a pending save and returns the original. After the third
write failure the host restores the original to the level and returns
Rejected. Duplicate packets receive the settled result without another
save or release. A tracking timeout also cancels any outstanding write
when the receipt is recalled. These messages describe individual
item transitions. Neither grid layout nor lever motion is transmitted.
After 30 seconds without a pose the host returns both pending reservations
and confirmed private grid items to the level. It restores the original
body with its invalidated grip epoch and removes the private receipt,
without granting extraction credit. A completed extraction no longer
has a private receipt and is unaffected.

On a successful handle pull, the host saves confirmed private grid items for active guests before changing stages or returning to the Hub. Each successful save retires its receipt. If a later write fails, the group stays in the level, paid previews are cleared, and another pull can retry the remaining items. A manual send already retrying must finish before a fresh pull. A wipe, an unconfirmed reservation or an inactive owner earns no automatic credit. If a live guest has a reservation awaiting its Stored or Return message, the host holds that one exit attempt for at most 500 ms. This lets normal packet retries finish. A second pull cannot change the destination or extend the wait. The host rechecks the original player and handle before departure and refuses new reservations during that interval. Items still unconfirmed at the deadline receive no credit.

Host-native pneumatic extraction uses a different recovery path. If the
host stash write fails before commit, the host saves the entire batch in
a separate file scoped to the slot and host profile. Recovery runs on the
next update, every five seconds while pending and when reopening that
profile. A receipt and the items commit together against the latest
account. An interruption before journal removal cannot award another copy.
Recovery never repeats native scoring or task events. If both writes fail,
the batch survives only in memory until a write succeeds. Keep the host
session open in that case. Set RETUBED_COOP_TRIAL_HOST_RETRY=1 for the
paired campaign test to lock the host staging file and reload the batch.

On route recovery the host sends a 60-byte type 17 Recall (step 11,
sequence zero) for each item, one at a time per owner. The guest matches
the item, epoch and content, removes any matching native preview and
pending exit, then acknowledges with type 16 Cleared (step 12). Duplicate
recalls can be acknowledged after removal. The host checks the returning
endpoint and the exact receipt and retries every 150 ms until acknowledged.
The queue expires on scene change. Recovery covers interrupted tracking
in the same campaign session, not a restart or a new player ID.

In protocol 64 the host sends type 64 field stock snapshots once per second while the original chips remain seated. Each datagram contains one station ID, revision and up to eight ordered sockets, capped at 1200 bytes. Only the leader in the current facility can publish. The guest validates the entire station before applying the host's item list and refreshing the UI without a removal event. Reconciliation runs once per matching station. Insertion and removal retire the station. Personal XP, uploads, nonzero seeds, different socket arrangements and app changes stay outside this repair.

In campaign facilities, native VendOS owns one host pool of meat, metal
and mustard capped at 5,000 each. The pool resets with the level. Menu
navigation stays local. Guests signal an open chute, recycling or dispensing
with type 14. The host checks the endpoint, sequence, player state, pose age,
distance, machine and available resources. A fresh chute scan excludes held
shared items. Only the host executes recycling and spawns physical packs.
The host registers resource packs in the shared item stream when the
native spawn completes near an active dispenser. Shelf scans retry
registration by object identity. Any player can take the pack, regardless
of who used the dispenser.

In a raid each squad has its own pool (`SquadStock.cs`). The native static stays the host squad's. Another
squad's amount takes its place while the host recycles, dispenses or charges for that squad, and each guest is
sent its own squad's balances. `RecyclR` uses the best RecyclerEfficiency in the acting player's squad. Shop
discounts and the extraction container stay room-wide, because every game has to agree on them. A guest that
buys at a level machine sends action 5 (Spend), and the host subtracts it once. When a squad is out and
somebody in it died, the host turns its pool into packs of 1000, 500 and 200 inside living enemies' backpacks.
A remainder under 200 is lost. When everybody got out, the pool ends with the raid.

Types 14 and 15 are 64 bytes. The request has sequence, pose timestamp,
station ID, action and three resource amounts at offsets 32 through 56.
The request includes the guest's health revision at offset 60.
Requests repeat every 150 ms. Responses include sequence, acknowledged
request, station ID, result, three level balances and a status word at 60.
Status bits 0 and 1 indicate the extended shelf and open chute. The object
count starts at bit 8. Other VendOS applications still need integration.

## Personal ATM balances

ATM navigation and the displayed balance are local. Each host wallet is
keyed by player stream for this session. Type 12 is an 88-byte direct
balance update with the recipient in the header, sequence at byte 32
and nonnegative balance at 36. Cumulative task meat, metal, mustard and XP
occupy bytes 40 through 55. Bytes 56–71 identify the recipient’s
reward ledger for local spending. Bytes 72–87 hold the host slot ID for private VendOS uploads. The client combines this ID with its own persistent profile so unlocks stay independent before any task payout. Type 13 is a 52-byte withdrawal request
with sequence, tracked pose time, outlet position hash and denomination
at offsets 32, 36, 40 and 44, followed by the guest's health revision at 48.
Requests retry for 450 ms. The host checks
the sender, current pose, proximity, player state, machine availability,
denomination and funds. The wallet holds the amount in memory while the
host creates and registers a physical coin. The host then saves the debit
before the next physics or network tick. Failed registration releases
the hold. A failed payment retracts the staged coin. In the campaign
Hub the host uses the same payment journal as checkout. An incomplete
debit follows the checkout refund path. A committed withdrawal records
one public pickup per coin under the outlet hash and denomination,
with the catalog ID and a unique delivery GUID. This leaves shelf stock
unchanged. Recovery waits for a matching active ATM, valid denomination,
matching coin and room in the shared item registry. The first successful
pickup retires the record. A native multi-grab clears its pending records
in a single replacement. Held or dropped coins, level withdrawals and
standalone sessions do not use these recovery records.

Only the host processes physical ATM contacts. It checks the native host
hand or a fresh matching guest grip. A remote contact requires the active
owner's latest pose to be at most 200 ms old. The same hand must still
request this item and epoch within 1.5 m of the head, without holding a
personal gun. Even during a save retry, the host repeats these checks
before paying the current holder. The pickup hook clears the public
delivery receipt on grab. The ATM refuses a coin with a pending receipt.
The host checks the hand after native Grab returns and forces release
if recording collection fails. For a compound grab it also checks the
finished bundle after the native children have been attached.

A failed wallet stage leaves the coin in play for retry after 500 ms.
The host flushes the credited account to `.account.new`, then publishes
a per-holder `.account.deposit` decision with the profile and before/after
file fingerprints. This commits the coin. Replacement can finish on the
next account open or write. If the credited file is already in place,
recovery removes the decision without another payment. A mismatched file
blocks recovery. Keep the whole campaign slot together during backup,
including pending files. A crash before the decision can still lose a
loose coin picked up earlier. Collected loose cash follows normal item
rules and gets no separate recovery record. A drop or transfer never
reopens a withdrawal or refunds the original owner. Each successful contact
credits one coin. The game returns the last coin of a two-coin bundle
to the hand, and the next contact checks its current holder again.
Dropped and hip-stored coins cannot credit an account. Campaign wallets survive
Hub departure and relaunch. Other modes use session wallets.
Balances are sent to individual clients over the trusted lab transport.

## Host campaign accounts

Type 18 is an 80-byte private profile announcement with the 16-byte GUID
at offset 32 and a 32-byte room key at 48. A guest derives it from a local
secret in `guest.ticket.hub` using HMAC-SHA256 over the session, room,
profile and host endpoint. Campaign exports exclude the secret. Only
the room key goes to the host. Guests send this every 350 ms
in the Hub until departure. The host requires a matching tracked endpoint,
binds a profile once per session and waits for all active bindings before
departure. The host keeps its own account in a separate namespace.
IDs are plaintext and unauthenticated. Use trusted LAN peers only.

The host maintains one account per profile per campaign slot. A record
contains the format marker, profile GUID, balance, stash count and
length-prefixed UTF-8 native item records. Each change flushes a temporary
file before replacement and keeps the previous revision as a backup.
Limits are 10,000 items and 32 MiB per account. Invalid accounts stop
loading. Backups require manual restoration. Hub withdrawals use the store journal
to restore uncollected payouts. Facility cash has no Hub delivery receipt.

Host extractions append the game's new facility loot records. On a guest
send the host serializes its own reserved body and checks the account
against the live balance, stash and reward ledger. Grid withdrawals never
append to the stash. Each run starts with a fresh facility.

If the ordinary guest save fails with an I/O or access error and the
account still matches, the host writes and flushes a full replacement to
`.account.extract`. It publishes a DEP2 decision by renaming the flushed
`.account.deposit.new` file to `.account.deposit`. The 84 bytes contain
the four-byte format, owner GUID and SHA-256 hashes of the previous and
replacement files. An absent previous account uses 32 zero bytes.
Cash deposits use DEP1 with the ordinary `.account.new`
stage. Neither path accepts an unmarked stage as a completed deposit.

After publication the deposit belongs to the guest even if file replacement
has to wait. The next open or save checks the owner and both revisions,
installs the matching stage once or clears the marker if the new primary
already exists. Conflicting trade or account data stops recovery. There is
no extra payment or XP receipt. A crash before publication can still lose
unsaved loot if both writes fail. Recovery installs account contents only
and does not replay native objective events or restore the old room.

## Scene cleanup

The isolated co-op plugin tracks the departing scene from the game's
BeforeSceneExit callback until Unity reports that scene unloaded. During
application shutdown all scenes are departing. Destruction callbacks
unlink multi-grab children without applying throws. Connected bodies in
the departing scene detach without rebuilding local rigidbodies. The
compound parent still unregisters each child, but skips adding inherited
components during teardown.

If the last visual effect reference is released during teardown while
its asynchronous load is pending, the plugin retains that reference.
LateUpdate releases it through the native API after the handle is ready.
Campaign smoke tests check both logs for the corresponding exception
frames and Unity's component creation warning.

## Scoreboard restart

Before continuing from a successful facility exit each PC writes its
native player state, campaign configuration, seed and destination into
a staged file. The host directory is slot-specific. Each guest uses its
own co-op directory. A shared transition identifier is derived from the
session and stage. The game reads the file back before making it active.
The host records player profile IDs and health after handling revives.
Each shared item references the owner's stash row and exact saved record.

Version 3 and later snapshots and newer version 2 saves include the host route options for replay when unlocks have changed. Completed saves without a route fall back to native host selection and destination checks. Staged recovery requires an explicit route. Version 2 also saves the completed levels, their exit destinations, native
score fields and cumulative total. A restart validates the level references,
seeds, weather, game mode and path to the destination against the regenerated
map. It restores played flags and score results before loading. The extracted
loot lists stay empty to prevent a second deposit. After layout agreement
each PC compares the restored scores and total before retiring its file.
Version 1 checkpoints can resume without the missing scores. A guest that
restarted mid-level may have only a partial score history.

Version 4 stores the stage's room eligibility as an integer from 0 to 31
alongside a boolean that must agree with bit 0. The host uses the saved
mask even when current flags have changed. The guest checks it against
Load before promoting a staged copy. Version 3 preserves only the Canned
Meat decision. The host samples the other four flags at resume for v3
and all five for earlier saves.

With `-ResumeCampaign`, the host requires one pending transition and the
original party. Both sides regenerate the campaign and compare destination
reference and seed. The game receives the saved player state immediately
before scene exit. Gear is rebound using current peer IDs and checked
against the original account and stash contents. Layout agreement retires
the file before shared gear is debited. This covers the scoreboard window.
Each peer stages validated JSON under a name containing its transition
key and SHA-256 checksum. Recovery accepts a complete staged file only if
the key, role, party, route and saved state validate. Promotion repeats
the checksum and collision checks. An incomplete write or two candidates
for the same key prevent resumption. Older final checkpoints remain readable.
There is no cross-PC atomic commit when one PC exits earlier than another.

## Completed campaign runs

While the campaign session owns the game hooks, native history calls use
the host slot's `run-history.json`. The host records the final date, biome,
floor, death flag and total score once per run on extraction or wipe.
A temporary file is flushed and replaced with a backup of the previous list.
Guests receive an empty history view. Guest writes and clears are ignored.
The host can clear the list in the Hub. Removing the co-op hooks restores
the game's profile history calls.

## Guest gear during travel

Immediately before clearing pose tracks the host saves native item
records for active guest grips and occupied shared equipment slots. Items in native storage,
inactive bodies and unclaimed drops are excluded. Host equipment uses
the native game transition. Before loading, the host writes all of one
guest's records together using the same atomic account replacement as
an ordinary stash deposit. Each saved record has a distinct in-memory
reference, even when its serialized contents match another item. This
lets the host debit the exact row after restoration. An interrupted load
leaves ordinary stash rows for the next session without replaying any
operations. No account format change is required.

After layout agreement and fresh tracking, each item gets a new body
ID in the destination room. The host checks the target hand for a gun
or shared grip and checks pockets for occupancy and capacity. It checks
the restored object's native pocket permission and size again before
assigning the lease and debiting the stash. Missing extra pockets stay
unavailable. Primary holsters retain their fallback hip positions. A guest has 750 ms to acknowledge the new hand ID through a
normal grip pose. Once acknowledged, ordinary release rules apply
immediately. The host removes each recovery row when its item has been
restored and assigned to the destination slot. A failed debit removes
the newly restored assembly. If a slot is unavailable or the owner
lacks a usable pose for ten seconds after admission, the recovery row
stays in the stash. This covers the interval between the account write
and destination debit. It does not persist an active run after that point.

## Private Hub stash

The host resolves the account from the sender's bound profile. Type 19
is a 144–1040 byte page sent only to that player. Offsets 32, 36 and 40 give
the last applied sequence, first row index and item count. Offsets 44, 48 and 52 carry
the stash revision, page sequence and status. Six catalog
IDs start at 56. Zero means unavailable or unused. Save JSON stays on
the host. Four 16-byte public offers start at 80. Each has an offer token,
base item ID, price and a packed word with recipient ownership at bit 0 and detail count from bit 8. Bits 1–7 are zero. Unused entries are zeroed. At 144 the page appends up to 28 eight-byte details per offer in board order. Each carries a catalog ID and a word containing kind (low byte), live count (12 bits) and spent count (12 bits). Kinds 1–7 mean part, magazine, empty chamber, live chamber, spent chamber, unknown and truncated. Receivers validate all counts, kinds and the exact page length before updating the board. Type 20 sends 52 bytes with sequence and action at 32 and 36. Actions 0–5
withdraw a visible row, 6 and 7 change page and 8 deposits a held body
using its ID and lease epoch at 40 and 44. Action 9 lists a row and price,
10 accepts a token and price, and 11 removes the sender's token. Offset 48
must match the current stash revision. Stale actions receive an updated
page without applying the request. The guest retries one pending
action every 150 ms. The host applies it once and repeats pages every
200 ms.

The host checks the current holder and epoch, saves the item and
removes its shared body. Guest views expire after 600 ms without updates.
Withdrawing restores a fresh public body by the player's right hand.
A failed debit removes the restored assembly. Individual items and
firearms with attached magazines or accessories use a single stash row.
The host verifies one connected group rooted at the firearm, checks
the included parts and rejects multi-grabs or separately leased parts.
The account stores the game's complete object record. Withdrawal checks
the restored group before debiting the account. The visible page still
sends only the base item ID.

## Party trades

The Hub allows one listing per connected player. Listings live in memory
for the current Hub session. The host binds each one to a specific saved
object in the seller's account. Listing does not remove or replicate the
saved JSON. At listing time the host reads the saved assembly once for the
review panel. It sends catalog IDs for included parts and counts live and
spent magazine rounds separately. Chamber details come from saved barrels.
Missing data is marked unavailable. Longer reviews cycle four lines at a
time. If more than 28 entries would be needed, the last line indicates
truncation. Removing that row invalidates the offer. The first accepted
buyer gets the complete object, including all serialized attachments.
The host rechecks owner, price, current listing, available funds after
reservations, account capacity and the contents of both files.

The host stages both complete account files beside their originals with
the suffix `.trade`. It flushes a TRD1 decision to `trade.pending.new`,
then renames it to `trade.pending`. The decision contains the two profile
IDs, host flags and SHA-256 fingerprints before and after the exchange.
It installs the seller first and buyer second. Reopening the slot validates
both sides before installing missing changes. It skips completed writes
and refuses conflicting files. Normal account writes are blocked while
the decision is pending. Keep all files together for recovery. Pre-decision
staging files alone never authorize payment. This assumes a single local
host writer and trusted co-op peers.

## Facility doors

Both clients enumerate up to 200 active doors in world position and yaw
order. The map check includes door transforms and each control's action. For multiple controls it also includes position rounded to centimetres and forward vector. Only otherwise indistinguishable controls use the hierarchy path and component ordinal. The host
sends type 10 every 100 ms. Each snapshot carries a 240-byte base.
Byte 32 starts the sequence word. The next word contains the door count
in its low byte and the coin lock count in bits 16–23. Protocol 72
uses bit 8 for a known Canned Meat encounter and bit 9 for release.
Bits 24–27 indicate known merchant encounters and bits 28–31 their
respective releases, in the same merchant order as Load. Bits 10–14
record which of the five freed captives started heading for the grinder.
Reject departure without release, release without a known encounter,
reserved bit 15 and any encounter bits
during sandbox or for ineligible rooms. The host repeats
the release even after the door closes. The guest latches release for
this facility only and invokes native departure without writing the
host's progress to the guest profile. A closed door can therefore report
a freed NPC. Guest conversations and distance checks cannot start departure
before the host observes the behavior. This describes the start of movement.
It does not establish arrival at the grinder or death. A missed room roll
sets no encounter bits.
One byte per door starts at offset 40. Bit 0 is desired
open and bit 1 is locked. Guests discard stale snapshots and apply native
lock and animation targets. The host owns automatic closing.

The facility fingerprint also covers coin slot positions and costs.
Starting at byte 240 each coin lock adds one little-endian word with
the balance in bits 0–30 and the unlocked flag in bit 31. Up to 200
locks fit in a 1,040-byte snapshot. The host checks physical slot contact,
a held coin and a 200 ms deposit interval. It removes the coin before
calling the native deposit routine. A guest applies the balance display,
lights and slot availability without firing the native unlock event again.
Only registered facility coin locks use this path. ATMs keep their separate
account rules.

Guest presses use type 11, a 48-byte request with sequence, tracked frame
time, door index at byte 40, control ordinal at byte 41 and the guest's health revision at offset 44. Bytes 42 and 43 must be zero. A press repeats for up to 350 ms. The host checks
the endpoint, sequence, rate, tracking age and player state. It requires
an active unlocked control within 45 cm of either hand and 1.8 m of the
head, unless the control also accepts shots and thrown items. Then the hit was
judged in the guest's game, and one press per half second counts. The guest
hears the native click and sees the spark at once. The host runs the specified open, close or toggle control's native
press behavior. A closer button cannot replace an ineligible one. Arbitrary scripted button
side effects remain open.

### Security cards

The layout check includes the position, yaw and lock definition of each
reader. The host checks native trigger contact, current grip and whether
the holder is standing before the reader can accept or reject a card. A guest
card that fails the game's clearance check stays in hand. A valid card
uses native automatic insertion. Only the host runs the acceptance event.
The guest renders the seated card at the insertion endpoint, removes its
loose view and applies the result lights and sound.

The host sends type 37 every 100 ms in facilities with readers. Byte 32
starts a sequence word followed at byte 36 by up to 128 nine-byte entries.
Each carries a status byte (0 idle, 1 accepted, 2 rejected), a content ID
and the previous loose item ID. Only accepted entries carry IDs. The
maximum packet size is 1,188 bytes. Guests reject stale snapshots and
ignore snapshots with the wrong reader count.

## Proximity voice

Each session keeps a local set of muted player IDs. The host relays
eligible voice whatever its own mute says. A muted voice is still received and
decoded at zero gain, because its loudness moves the speaker's head. The wrist
menu's Co-op page sets mute and a volume of 0 to 200% per player. The right-ear gesture selects the closest head to the direction
of gaze within ten degrees. A button release on that target arms the next
press. Moving away, changing targets or losing focus disarms the control.

The build uses Concentus 1.1.6 from NuGet. Its net35 assembly only requires
mscorlib and System.Core. The 1.1.7 netstandard build required an assembly
absent from the tested Unity runtime. Get-Codec checks the archive hash
before extracting it. The managed codec is a separate local dependency.

Type 7 carries a 20 ms mono Opus frame at 16 kHz, fixed at 24 kbit/s.
The 100 bytes include the common header, uint32 sequence and sender time
at offsets 32 and 36 and 60 bytes of audio at 40. There are no retries.
Each stream has a 32-packet replay window and an eight-frame burst budget
refilling at 50 Hz. Receivers check the bound sender, frame age and recent
tracking. Guests submit to the host, which forwards only to other players
at any distance. The listener sets the loudness from the distance. The host
can relay a nearby pair even if the host is elsewhere. Combat allows
standing and downed senders. This transport provides no confidentiality.

A per-speaker jitter buffer waits 60 ms, reorders frames and uses Opus loss
concealment across small gaps. Decoding runs on the main thread. A bounded
PCM ring feeds a two-second looping clip, written 90 ms ahead of where it
plays and low-passed by the game's occlusion value. The source sits 1 m from
the listener towards the remote head, with Doppler disabled. The trial reads the same
ring directly in silent mode and checks the expected remote tone frequency.
The device opens once per scene, since `Microphone.Start` blocked the game for
a second in a trial. Frames are read and sent only while the gate allows speech:
enabled, focused and with a peer present. Release, pause, focus loss or
incapacitation beyond downed state stops that. Turning the microphone off or
leaving closes the device. The chosen device is kept by its Windows name. A change
closes the old one at once and opens the new one after a second without another
change. A name that is not connected falls back to the default. An open microphone also needs a frame above .012 RMS
and holds for 400 ms.
Pause and focus loss clear local speaker queues. After interruption the
stick must be released and pressed again before capture resumes.
The plugin remembers focus and pause across voice recreation. A gap of
500 ms or more between input samples disarms the microphone on the next
poll and discards buffered capture. A microphone error disables transmission
until the player picks a microphone setting again.

The talking head is drawn only. `PlayerView.Talk` leans the head link 9 to 24
degrees by loudness, in a new random direction about every 55 ms. Hitboxes,
revives and the sound source keep the real head.

## Teammate pings

Type 6 is a 56-byte message. The stream ID identifies the sender. Offsets
32 and 36 are sequence and sender milliseconds. Offsets 40, 44 and 48 are
binary32 world coordinates, followed by a uint32 kind at 52 (0 location,
1 danger). The host checks the bound endpoint, recent tracking, sequence,
sender timestamp, life phase in combat, a 64 m head-to-point limit and
a 750 ms cooldown. It echoes accepted points to the whole room. Only the
sender raycasts. The host does not resolve the surface or attach a marker
to moving objects.

Guests display their own ping only on a matching echo. The guest retries
until echoed and the host repeats accepted pings, with a 125 ms scheduler
and a 500 ms send window. Duplicate packets cannot extend the six-second
lifetime. A disconnected stream loses its marker. The last accepted
sequence survives tracking stalls. Each client draws at most four unlit
mesh markers with no physics or scripts attached to the marker objects.

## Store checkout

Guests hide locally generated sale boxes and restore them when leaving
co-op. The host sends shared box poses with a type 8 variant. The word
at 84 is exactly 0x00010000. A 12-byte suffix at offset 160 gives the
product catalog ID, quantity (1–100) and discounted price (0–2147483647)
as uint32 values. Sale boxes cannot carry weapon state, attachments or
pocket ownership. Guest views use the native box shape, decal and labels.

For static checkout the host checks the box barcode against the scanner
volume every 50 ms while held. For handheld checkout a guest sends type
40 (84 bytes) with sender ID in the header, sequence at 32, pose timestamp
at 36, box ID at 40, grip epoch at 44, displayed price at 48 and reader
pose at 52. The guest's health revision follows at 80. Retries stop after 300 ms. The host validates the endpoint,
sequence, timing, matching grip and reader proximity to the opposite
hand. It transforms the barcode into the matching scanner volume and
checks orientation and line of sight. The host uses its own price.

Only one checkout can be pending per box. After the native scan delay,
the same player must still hold the same offer with the same epoch.
The host records the buyer's interaction revision at scan start. A fall
or disconnect increments it, invalidating the pending purchase even if
the buyer revives or reconnects before the callback. Ordinary damage
leaves the scan valid. A new scan must pass all checks again.
An unavailable merchant, insufficient funds or failed delivery leaves
the box for sale. A partial delivery is removed before publication.
A successful sale retires the box and publishes the contents as shared
items. The purchase skips the native solo store save and uses the
buyer's co-op wallet.

The host hides native stock and places separate sale boxes. Guests hide
their own stock. Disconnecting removes scanner references to discarded
boxes and reveals the original ones. Hub sales write the remaining
inventory to `stores.bin` in the host's campaign slot. Each store uses
its definition ID. Each entry records the product ID, quantity, original
price before discount, store section and pose relative to the store.
Discounts apply when the box is displayed and charged. The host saves
the shelf pose captured at setup, even if someone else is holding a box.

A missing record uses the current host inventory. An empty record keeps
the shop empty. Always omits the record, AfterSoldOut clears it on the
last sale, and Never retains even an empty record. The native successful
level event clears AfterCompletingFacilityLevel records in the host slot.
Neither peer applies that event to solo store saves during co-op.
Stores within generated levels use their own scene stock.

The host prepares the merchandise before charging. For a paid Hub sale
it first replaces `stores.bin` with the previous shelf records and a pending
payment. The pending file uses STK2 (STK4 with outstanding deliveries) and a 25-byte suffix
containing the profile GUID, a host flag and the two expected balances.
After the account debit, one atomic replacement writes the new stock and
clears the payment by returning to STK1 or STK3. Only then can the goods enter the
next world broadcast. Free Hub sales have no account debit.

When opening a slot, the host resolves a pending payment before binding
wallets. Refund only when the balance matches the debit and the backup matches the pre-debit wallet, inventory, resources and receipts. The original balance
requires no change. If recovery stops after refunding, the next open sees
the original balance and only clears the marker. A missing account,
unexpected balance or malformed record stops loading. The store backup
keeps the last clean inventory.

If a checkout exits with a pending payment, the bound account becomes
read-only before another coin contact can change its balance. A deposit
for the price of a missing refund would otherwise look like a completed
refund. Reopen the slot to recover and bind a fresh wallet. The stale
account stays read-only even after the files have been repaired.

STK3 and STK4 add a count and one record per uncollected Hub item after
the shelves and before any payment suffix. Each record contains a unique
GUID, shop key, catalog ID and shop-relative pose. A committed batch and
its shelf change share the same atomic write. The host respawns these
items as public pickups when the shop becomes available. The first native
grab or accepted guest grip removes its record. If saving fails, the
pickup is refused and the record stays available. Restocking does not
clear uncollected goods. Once collected, normal loose item rules apply.
Older builds cannot load the extended file while deliveries remain.

## Shared items

Hub combat tracks up to 24 melee objects and single-barrel self-loading
firearms first picked up by the host. The campaign Hub allows 128 objects including store stock. Facilities allow 512 shared
objects including up to 480 initial drops. Each client reads spawned loot
from active loot points and checks a sorted catalog of item IDs at
admission. Spawn counts can differ. Only host drops are replicated. Structural containers are excluded.
After admission the guest deactivates its copies. The host registers the
physical bodies before anyone grabs them. Type 8 uses a 160-byte base snapshot. Its header holds a session-local item ID. Offsets 32, 36 and 40
are uint32 content ID, ownership epoch and sequence. Offset 44 is a uint64
owner stream (zero if loose). Offset 52 is a uint32 hand selector. Offset
56 is a world pose. Offset 84 stores chamber state (none, empty,
live or spent) in the low byte, a mounted part count in bits 8–15,
the store offer marker in bit 16, visible cartridge count in bits 17–23
and normalized bolt travel (0–255) in the high byte. Offset 88 holds cumulative shots. Offset 92 holds the muzzle pose.
Offsets 120 and 124 contain magazine content ID and round count. The
magazine pose starts at 128. Offset 156 holds the former shared ID of a guest-inserted magazine so peers can retire its loose view, or zero. Up to 24 attachments follow at offset 160.
Each uses a 4-byte catalog ID, a 28-byte pose relative to the base
weapon and a 4-byte former loose ID (zero for an untracked part).
Guests retire that loose ID and ignore delayed snapshots for it. The
maximum item packet is 1200 bytes. Submounts use that same frame. Guests replace the full list on
each accepted update and release unused models. Unused fields are zero.
The host publishes ownership changes immediately and
repeats complete state at up to 20 Hz. Guests discard old sequences and
remove visual copies after 600 ms without an update. Sleeping loose
facility bodies refresh every 350–449 ms with a budget of 16 per tick,
and loose views in the facility expire after 1.6 s.

Grips travel with poses. A guest requests the nearest loose object within
25 cm of each free controller. The host checks the epoch, standing state,
tracking freshness, arm length, a 30 cm reach limit and the environment.
Nearest eligible hand wins, with stream ID breaking ties. A held body
uses the main grip for self-loading firearms or the first defined grab
point for magazines. The guest sends its palm or controller reference
relative to controller center. Invalid palm tracking falls back to controller
center. The host solves the hand-specific grip
against the physical item, falling back to the pickup offset for items
without a usable grip. A confirmed owner renders against the local
controller while the epoch matches, the update is at most 150 ms old
and the predicted root is within 35 cm of the host position.
Host grabs are disabled
while the guest holds it. Release, a blocked path or incapacitation restores
native physics and increments the epoch. In the Hub a tracking gap over
350 ms also releases the item. In a running level the host freezes the
guest's shared hand and pocket items after 350 ms of silence, cancels
trigger pressure and releases them without throwing at 30 seconds from
the last pose. The deadline matches private extractor recovery.
If a valid return pose arrives at or beyond that deadline before the next
scene update, the host compares against the previous pose time and revokes
that guest's leases on acceptance. The scene restores physics and publishes
the new epoch even for sleeping objects. An early teleport acknowledgment
alone cannot extend the lease.

During an authenticated fresh restart, anchor packets omit native pockets
until the new process restores its wearables. The host freezes existing
shared leases on previously available numbered pockets for 1.5 seconds
from the first accepted return pose. If authenticated restart packets still
contain only head and hands, the hold can continue until the original
15-second confirmation deadline. A live pose with movement, grips or mounts
ends the extra wait. An outfit arriving first cannot cancel the hold.
A report for the pocket ends either wait even when that pocket is occupied. The old sample cannot issue a grip,
move the item or operate a trigger. Hands and fallback hips do not receive
this allowance. Guests rebuild the native pocket list before publishing
their first live pose. The original 30-second cutoff still revokes the
lease before this logic runs.

A separate hold covers a guest's previously shared hand item. A bare
post-teleport pose preserves only its side, ID and epoch until the signed
restart expires. The first live pose allows up to 750 ms for the matching
grip within that deadline. During this wait the host freezes the body and
clears trigger and slide input. The returning guest can select the original
shared gun from a fresh view by pressing the same free hand. Conflicting
equipment or rescue input cancels that side. Rejection survives later packets
in the same update, so a stale grip cannot operate, swap or store the item.
A new loose pickup still uses the ordinary selection rules.

After three seconds the route expires. Each peer retains the last avatar
in the level. The host disables its hitboxes, AI targeting and participation
in revives and wipe checks. Health is retained. For simple noncosmetic wearables, the host checks
the latest appearance was received within one second of the last pose,
validates the catalog slot and reconstructs one physical item with the
same seed. Only successful registrations clear the visual. Type 50
(40 bytes) repeats the appearance sequence and dropped-slot mask to the
remaining observers every 500 ms. Bits 0 through 5 represent physical
wearables, 6 through 29 are pockets and grid contents and the last two bits are
the left and right hands. If an observer misses the final outfit, a newer
drop receipt can still clear fixed hand and worn slots. Pocket and stack
indexes require a matching outfit sequence because their contents can move.
Before caching an accepted outfit or relaying it, the host hides physical
wearables already transferred from that player. For occupied carriers it
keeps the validated pocket mask and token so independent records keep
their indices. Only host relays can hide a carrier with a nonempty mask.
Clients must run the same build. A different token for the same model
remains visible.

The host caches each guest's most recent complete, validated outfit before
any drop changes it. Starting 500 ms after the drop receipt, the host
relays that original snapshot every five seconds while the guest stays
disconnected in the level. Only an observer missing the exact sequence
named by a host receipt can accept a replay for that parked avatar. Once
all pages validate, the observer applies the receipt to the new layout and
refreshes surviving pockets and attachments. This path never accepts a
pose, renews a route or creates an item. A live pose cancels the pending
visual repair.
Cosmetic clothing stays on the avatar.
Belts, chest rigs and backpacks can drop as separate physical items after the host
successfully registers every occupied pocket in the carrier's mask.
Guest cleanup removes confirmed contents first. The host rejects
overlapping masks or references to missing pockets. Unmapped contents,
over-capacity grids and mismatched tethers prevent carrier transfer.
A drawn tether must point back to an empty pocket and match the held
root. A two-handed item uses the same left-first rule as the personal
snapshot. The carrier waits for the host to restore the held item.
Missing hand records and failed spawns leave the carrier private.
On reconnect, removal checks each hand against the transferred assembly's
current root and releases the support grip before the primary grip.
An unrelated pickup in the other hand stays held.
Protocol 65 reports untouched floor pickups from an authenticated guest
restart in the remaining inventory slots. The host records eligible
carrierless tokens only after accepting the corrected pose. Each loose
record must match that player's token, content and serialized state.
Only the current confirmed outfit can restore or transfer a pickup.
A matching pose alone cannot fire an item still marked loose. A new
hand or pocket record retires the loose claim. A second disconnect
starts a fresh 30-second period before the normal transfer checks.
When the 24 slots fill, worn and held gear takes priority. An omitted
pickup has no recovery guarantee.

A physical wearable or pocket item can be tethered to its own occupied slot.
Both ends of the tether must agree, including a virtual pocket linked to
its physical source. A backpack's supported guns,
magazines and simple loot occupy the hidden grid slots. Each supported
child of a native backpack stack uses its own hidden slot and item token.
A pocket stack uses one visible slot per child, aligned to the pocket proxy.
The carrier can only transfer when all members fit and have confirmed drops.
A restored native grid can index the stack by one member. Capture resolves
that member to its full group. Splitting first removes the entry actually
indexed by the grid, even if a different child is being transferred.
The host restores each as a separate item with its original seed. Seeds
can repeat. The transfer token distinguishes copies. A partial restore
leaves the carrier and missing children private. During cleanup the guest
splits the confirmed child out of its current stack, then tries to return
the remainder to storage. The last pair dissolves to individual items.
Loose leftovers are separated in front of the guest with their inherited
velocity cleared. This transfers physical items only. It creates no
deposit, wallet credit or extra loose-cash recovery record.
On reconnect the guest clears
confirmed originals, releases any remaining contents locally, then detaches
the wearable and pocket tethers before destroying the original. The host removes disconnected
members from the travel list when changing levels or returning to the Hub.

With protocol 56 a guest sends type 57 after each nonempty batch of
personal records and type 58 when the batch contains at least two items.
Both carry the type 51 sender, outfit sequence and pose timestamp. The
word at byte 40 is a 26-bit slot mask. In each input the high 16 bits of
the token word carry the original packet length. Shorter records receive
zero padding to the longest record. The maximum datagram remains 1200 bytes.

From byte 44, type 57 carries the bytewise XOR of the records. Type 58
uses the same sum with each byte multiplied by the one-based slot number
in GF(256) with reduction polynomial 0x11d. Either row can recover one
missing record. For two missing records, the host removes one slot's
contribution from the weighted sum using the plain sum and divides by
the XOR of the two distinct weights. The plain sum then yields the other
record. No round trip to the disconnected guest is required.

The host keeps one pair of buffers per active guest. It combines records
from the same sequence and timestamp for up to 500 ms. The slot mask and
packet length must agree between rows. The host checks recovered lengths
and padding, restores slot indexes and tokens and applies normal personal
item validation. Repair packets may arrive first. Parking and travel clear
the buffers. Three missing slots require another update. Repair cannot
replace a lost outfit or hand visual.

After sending the personal records and repair packets, the guest repeats
the exact outfit bytes once, including both pages for a large outfit.
The original sequence and timestamp let the host combine surviving pages
or ignore a duplicate. No extra hand updates are sent. At ten updates per
second this adds up to 21,040 payload bytes per second per guest.

The host tracks the newest sequence observed in an accepted outfit page,
personal record or repair row separately from the last complete outfit.
When the complete layout is older, the host cannot use it for a public
drop or a private restore. A restarting guest resumes its counter from
the newer observed sequence. This protects against a different instance
of the same catalog item occupying an old slot. Losing every packet of
a newer batch leaves no sequence evidence at the host.

Guests send the host type 51 for supported personal self-loading firearms,
magazines and simple loot alongside each full appearance update. Guest
extractor previews remain under their original host leases and are excluded. The packet uses a
sequence, pose timestamp, pocket or hand index, item token and catalog ID
at offsets 32 through 48. The extraction format from byte 52 carries the
instance seed, ordered rounds, chamber, magazine and fitted parts.
Snapshots are limited to 1200 bytes. The host checks the route, freshness,
appearance sequence, identical outfit timestamp and visible catalog item.
For out-of-order packets the host keeps one early record per pocket or
hand separately from confirmed gear. Only a matching complete outfit
within 500 ms can promote that record. If a held magazine or simple item
arrives before its hand visual, the host rechecks the pending record when
the hand updates. The original 500 ms window still applies. A shared grip,
rescue, stack or conflicting gun disqualifies the single-item record.
Parking the guest or changing
levels clears pending records. A missing or mismatched snapshot cannot
trigger a public drop. Restarting the guest process can still lose gear
for which the host never received a complete snapshot. Reconstruction uses local
catalog prefabs and native insertion and attachment checks. For seed-only
drops the source, host prefab and spawned object must each be a standalone
storable with one serialization root and no saved component state. Wearables,
attachments, firearms, ammo containers and grids use separate rules. A round trip
must match the snapshot before the host registers a shared item. Only
one physical drop per guest token is allowed during the level. The
disconnect trial uses a holstered M1911A1 with a loaded chamber, a
three-round magazine and a suppressor.

A fresh pose from the original guest ID and party endpoint requests a
return. The host sends type 46 (200 bytes) with the last accepted sequence,
head pose, height, 32 dropped item tokens and the outfit sequence at byte 196.
The sequence identifies the magazine and accessories that belonged to a transferred gun.
The guest checks all affected items before teleporting. If a changed assembly cannot be separated safely, a wrist message requests a correction. The host holds the avatar until a complete receipt arrives. Older anchors and smaller transfer masks on the same anchor cannot release that hold. The guest teleports once,
removes only the original objects identified by those tokens and
acknowledges with type 47 (44 bytes), including the anchor sequence,
last pre-teleport sequence and cleared-slot mask. Retries repeat the acknowledgment. The guest records each cleared token for the level so duplicate receipts cannot repeat native removal. Additional transfers on the same anchor still clear when the 30-second deadline passes. The host accepts movement
again only after a newer pose. There is no host migration.

A fresh process rejoining from the Hub sends type 55 (96 bytes) in
place of type 47. It includes the same anchor, last pre-teleport pose
and mask, plus the last host extraction sequence at offset 44 and the
16-byte post-load nonce at offset 48. The last 32 bytes are HMAC-SHA256
of the first 64 bytes using the guest route key.
The host checks the parked player, current endpoint, anchor, mask,
sequence and signature. Only after accepting the new post-teleport pose
does it return the old private grid's uncommitted originals to the level.
A committed deposit stays in the guest account and a completed draw
stays public. The fresh process has no stale previews to clear. An
ordinary socket reconnect keeps the original grid during the grace period.

For a restarted guest the host sends type 56 (92 bytes) alongside health
updates for up to 15 seconds of tracking after the first accepted pose.
The first 52 bytes follow the health format with the new packet type.
The accepted pose sequence follows at offset 52 and the latest host door
sequence at offset 56. The final 32 bytes are
HMAC-SHA256 using the route key over the type 55 tag and the first 60
bytes of this response. The guest verifies the tag and checks that the
accepted pose came after teleportation and was already sent. Only then
can it enter play and claim retained equipment. The guest accepts only
door snapshots newer than the confirmed sequence. Ordinary health snapshots
cannot activate a restarted guest.

The first accepted restart pose contains only tracking. For equipment
checks the host keeps the pose and time of the previous live sample
during confirmation. A second disconnect in this window can still
recover untransferred gear. The host continues using the latest position
and disconnect time for the avatar and 30-second deadline. A live
movement sample, interaction, complete outfit or tracking beyond the
confirmation window retires the previous equipment sample. Earlier drops
remain excluded. The host combines removal masks for observers of the
same outfit but acknowledges only newly transferred tokens with the owner.
Guests accept consecutive valid outfits relayed in a single receive pass
because the host already applied the sender rate limit. Sequence checks
and two-page validation still apply.

After six seconds without previously established host tracking, a guest
tries a fresh UDP socket on the same local interface. Further attempts
are spaced 15 seconds apart. If binding fails the original socket stays
open. A newer pose from an unclaimed endpoint for a parked guest starts
a route check. The host sends type 48 (48 bytes) with a fresh 16-byte
nonce. The guest returns type 49 (64 bytes) containing HMAC-SHA256 of
the challenge using the private Hub session key. Only the challenged
endpoint can answer within 750 ms. A successful check updates the party
endpoint and starts normal position recovery on the next pose. The
Tailscale peer filter remains in effect.

Every gameplay datagram passes through SecureLink: an 8-byte sender, 8-byte
counter, AES-256-CTR data and a 16-byte HMAC-SHA256 tag, with keys derived from
the session ID. HubDiscovery releases that ID only after RoomExchange, a
CPace-style key exchange over the 2048-bit MODP group, proves the guest knows
the room code. The guest proves first, so a host counts wrong codes and stops
at 100. Everyone in a room shares the session keys. They keep outsiders out
and do not separate guests. Limits on the host are in the guest's own game:
OwnRewards passes the host's running totals through SaveGuard before writing the
guest's save. A falling cash total is paid only against amounts from Withdraw,
ScanOffer, BuyItem or a box held at a counter, each valid for 15 seconds and
used once. An unpaid remainder is recorded in the ledger so it is not charged later.
Rises above the visit limits stay unapplied, and are offered again on the next visit.

A fresh guest process can check a saved facility before loading it.
Types 52 and 53 are 140 bytes each. The guest header and fresh 16-byte
nonce precede the last accepted pose sequence and time (both zero on
request). The next 48 bytes contain the last shot, voice, ping, press,
scan, withdrawal, resource and extraction counters, three appearance
sequences and the highest transferred gear token. These are zero on
request. At offset 104 the guest requests gear only after loading (1).
Before loading, the host returns the same five room eligibility bits there
as an integer from 0 to 31. After loading, the host returns the full 32-bit retained slot mask. A 32-byte
HMAC-SHA256 covers those 108 bytes plus the registered
profile GUID, host ID, layout, stage, seed and options in that order.
The host replies only for parked campaign members. The guest retries
every 500 ms for 15 seconds and accepts one matching reply. After up to
120 seconds for loading it compares the generated layout and repeats
the exchange with a new nonce. The parked pose must still match. This check
does not attach the endpoint or release equipment.

Each type 54 reply carries one private slot from the host's last confirmed
snapshot. The header precedes the mask, slot, token, content and placement
at offsets 32–48. Placement is the carrier slot plus one, zero for no
carrier, with bit 8 set for grids. The extracted item format starts at
offset 52. A 32-byte HMAC-SHA256 over the challenge nonce followed by
the packet body binds each page to this attempt. The guest waits for
every advertised slot and rejects duplicate ownership tokens. A retry
requests the entire set. New drop receipts supersede retained entries
until the host accepts the post-teleport pose.

The returning guest then sends tracking samples
through the ordinary route challenge. It waits for a teleport, a newer
sample and its own host health snapshot before enabling gameplay. The
new process continues the saved packet clock and counters. Supported
private gear is rebuilt once, with wearable carriers before their contents.
A compatible pocket or grid in the original carrier is preferred. The game
checks whether an item fits a stack in an occupied pocket before the mod
tries an empty pocket. The original pocket number and stack boundaries
are not transmitted, so compatible items may regroup within a carrier. Held
or unmatched items become local pickups near the player's feet.
During uninterrupted level travel, the game restores hands through its
native player save. When restoring a stack without an explicit grip point,
co-op supplies the bundle's grab point on the first grab. This avoids a
drop and second grab while the new player is initializing. Missing
snapshots and unresolved transactions can still lose state.

The Hub station saves one local ticket per guest after confirming a
campaign layout. The station checks the profile and build, requires the
same LAN or private mode and restricts private addresses to the current
peer list. A guest seeing travel or Hub return retires the old ticket.
Quitting mid-level leaves it available for 24 hours. A guest offline
during travel may still see the button, but the host rejects the old
facility. A failed initial check leaves the guest in the Hub. The guest
can cancel using Disconnect while the check is pending.

During active campaign play, the guest checks the last accepted leader
pose after processing incoming packets. A missing first pose starts the
timer at entry to that stage. Stale packets and other guests cannot
refresh it. After three seconds, display the wrist warning. After six
seconds the guest can try a new endpoint. While the host cannot reply,
that endpoint cannot complete admission and the host parks the guest.
After 60 seconds, skip retries, close the session and return locally to
the Hub with the ticket. No death, reward or exit request is part of
this return. The host's equipment deadline remains 30 seconds from
its own last accepted guest pose.

For a paired campaign lab run, RETUBED_COOP_TRIAL_DISCONNECT=1 pauses
guest pose traffic for 32.5 seconds and checks a physical belt item,
avatar retention, changed guest endpoint and return. Add
`RETUBED_COOP_TRIAL_HARNESS=1` to tether the hat, rig, belt and loaded
pistol and check that confirmed originals release their tethers. Also set
`RETUBED_COOP_TRIAL_DRAW_TETHER=1` to draw the pistol before the pause
and verify that cleanup releases the guest's hand on reconnect. Use
`Both` instead of `1` for a right main grip and left support grip, or
`Left` for a left main grip with a new right-hand pickup during the outage.
`Swap` starts with the right hand, moves the pistol to the left while
offline and then picks up an unrelated item in the original hand.
`RETUBED_COOP_TRIAL_STACK=1` adds a native two-coin stack to the pack
before disconnect and a third coin while offline. Use
`RETUBED_COOP_TRIAL_POCKET_STACK=1` instead for the same trial in a rig pocket.
`RETUBED_COOP_TRIAL_HAND_STACK=1` exercises a right-hand stack and checks
that the third coin remains in the guest's grip.

An old request cannot reclaim the released object. Release speed is capped
at 8 m/s. Native host storage suspends generated items, invalidates
outstanding grips and retains their IDs for later retrieval.

For a guest in the campaign, releasing within 14 cm of an available hip
slot transfers the lease to that slot and advances the epoch. The host
checks the physical item is within 42 cm of the slot. Hand selectors 3 and
4 indicate left and right hip. Stored items are kinematic with collisions
disabled and shared trigger control removed. Only the owner can draw one
by gripping near it. Slots are temporary and drop items on tracking loss.
For belt pockets named Holster with _L or _R, the guest supplies the live
transform and occupancy. The host checks the item's native pocket permission
and size, then aligns its PocketOrigin to the mount. The saved hand-relative
offset and rotation survive storage and travel so the owner can draw with
the original grip. A newly occupied pocket
releases the shared item. Shared items remain physical host objects, outside
the guest's personal inventory. In addition to two primary holsters, selectors 5–12 address belt
pockets, 13–22 chest pockets and 23–32 backpack pockets. Order follows the
wearable hierarchy including inactive entries, with primary holsters skipped.
Only active pockets are sent. The base game backpack definitions inspected
use invisible wear mode. Backpack grid contents do not use visible pocket leases.
The host chooses the nearest free native pocket that fits. A missing
additional pocket releases its lease. Only primary holsters have a
headset-relative fallback in levels. The Hub requires an equipped mount.

While a guest holds a shared firearm, scoped Harmony patches supply the
trigger and grip inputs to the host's native fire control and attribute
damage to that guest during the native firing call. A fresh trigger release
is required after pickup or a 150 ms tracking gap. The native selector,
chamber, bolt and first magazine well determine the result. Guest views
render rigid meshes, magazine pose, muzzle flashes and base gunshot audio.
Host-held shared guns are excluded from the ordinary hand mesh stream.
On shared pistols, a free controller within 10.5 cm of the native
support point selects support when that point is closer than the slide
handles. The guest reads the serialized PistolGrip.offHandGrip because
the current game's OffHandGrip getter returns the main grip. Each
offhand choice is bound to the primary item ID and epoch until release.
Support sends neither a slide request nor a second pickup. The support
glove follows the firearm within 16 cm and the main glove applies the
native TWOHANDED layer alongside trigger layers. Both poses travel in
the hand packets. For a matching main-hand lease and epoch, the host
aligns the opposite hitbox to the rendered palm within 16 cm of the
support point. Proximity alone grants no ownership. The main hand controls aim. Releasing it while the other hand still
supports the pistol sends the same ID and epoch on the receiving grip
in one ordered pose. The host requires an empty previous grip, a matching
owner and epoch, a pose at most 150 ms old, normal arm reach and a
clear path from the head to the receiving hand and on to the native
support point within 16 cm. A successful switch takes priority over
storage and preserves ownership. The host recalibrates the grip, clears
throw velocity, releases slide and reload state and disarms the trigger
until the receiving hand sends a released trigger. Slide pulls cannot
promote a hand on the guest.

For a rifle, the guest selects the nearest eligible native Aimable grip
within 12 cm. Each peer enumerates distinct grip points in prefab order.
Eligible points have a hand pose, sit over 4 cm forward of the main
grip and span at least 6 cm but less than 80 cm from it. Each braced
pose repeats the chosen index and the same item ID and epoch on both
hands. Only the main hand sends calibration. The support hand can
send trigger pressure for mounted grips. An
out-of-range index cannot steer the weapon. The original hand retains its lease and
calibration. There is no second pickup or slide request. Both peers
rotate the authored grip axis toward the support hand around the main
grip pivot. The host requires a clear path to a free support hand within
1.5 m of the head and a pose at most 150 ms old. Steering rejects
angles over 65 degrees, spans below 5 cm and length errors above 14 cm.
When the support grip disappears, main-hand calibration restores aim.

Mounted accessories use 128 plus the zero-based attachment index from
the shared firearm snapshot. The host retains the corresponding native
attachment references in snapshot order and checks the selected part
is still attached. Built-in enumeration excludes attachment children.
The guest prefers the first Aimable grip, falling back to a native
attachment grab point with a hand pose. Only Aimable grips steer.
The guest transforms the anchor and glove pose through the mounted pose.
Removing the mounted visual cancels steering. For guest removal the
host requires a released support trigger followed by at least 500 ms
at 180/255 or above on the same attachment and lease. A sample gap
above 150 ms, rifle trigger pressure above 10/255, a blocked path or
a support hand over 12 cm from the grip cancels the gesture.
Semi-permanent mounts are excluded. The host calls native Detach,
registers the actual accessory as a shared body and assigns it to the
support hand with the existing 750 ms carry acknowledgement window.
The guest replaces the support contact with the new item's grip.
A dropped accessory remains available as a loose item.

To install an accessory the guest must hold the gun and accessory
in opposite hands with fresh matching leases. The host uses the same
trigger release and press checks as magazine insertion. It checks
visibility and native rail or threaded mount compatibility and takes the best native fit
within 7.5 cm. Semi-permanent mounts, accessories with attached children
and full attachment lists are excluded. Successful native attachment
retires the loose body and repeats its former ID in the mounted snapshot.
Guests must release their support grip before grabbing the mount again.
After detachment the host immediately locks the rebuilt firearm root
to preserve guest ownership until the next simulation step.

An empty hand can grip a single spring-loaded slide within 16 cm.
The host checks the active gun lease, pose age, reach, clear path and
released gun trigger. Hand displacement along the gun axis drives native
bolt motion. A temporary cyclic event limits spring return until the
hand releases, loses tracking or leaves the pull path. The guest moves
the slide's rigid meshes along local Z using the replicated bolt fraction.
The guest caches the firearm's native cyclic bolt handle grab points.
At squeeze, distance in slide space and controller orientation select
the grip, distinguishing nearby palm and pinch poses. The selected pose
follows the replicated slide transform until release. Missing handle
assets leave the tracked glove unchanged. The host's Magazine trial
checks the offhand finger rotations at full pull and verifies release
after chambering, before the first shot.
After the attachments each visible cartridge uses 33 bytes. Its catalog ID
occupies four bytes, followed by a 28-byte pose relative to the item root
and one byte for fired (bit 0) and chambered (bit 1). Only the first entry
may be chambered and its fired flag must agree with chamber state. Magazine
entries use the host's active native round displays. The packet holds 31
entries with no attachments and five with all 24. The guest reuses native
RoundDisplay meshes, removes stale models and creates no physical rounds.
Full magazine contents stay authoritative on the host, including hidden
rounds and those beyond the display limit.

Custom handle animations, attachment modifiers and native storage remain open.

## Guest-local fire

One native firearm discharge submits a type 4 request. Each invocation of
`FirearmBase.Fire` collects its own pattern and sends only after observing
all the projectiles specified by the cartridge. A retry repeats the entire
shell with one sequence number, one rate-limit charge and one receipt. The guest observes the velocity passed
to `IgnoreOwnColliders` inside `FirearmBase.Fire`, after native spread and
muzzle processing. It also captures the native random sample immediately
after the velocity variance lookup. The 106-byte base includes the shooter
stream ID, sequence at 32, shooter clock at 36, weapon and ammunition content
IDs at 40 and 44, and muzzle position and projectile rotation at 48.
The float32 sample at 76 must lie in [0, 1]. Four uint32 muzzle device IDs
at 80 through 92 run from the barrel outwards with zero padding at the end.
The zero-based barrel index and total projectile count occupy bytes 96 and 97.
The rotation in the muzzle pose at 48 describes the first projectile.
Each additional pellet contributes three float32 direction components in
world space from byte 106. The word at 98 packs the item token in its low 11 bits and sandbox round in its upper 21 bits. The word at 102 carries the last observed health revision. Outside the sandbox the round must be zero. Retries keep the original round. The host acknowledges old rounds without spawning a projectile. At most 92 projectiles fit in 1198 bytes.
A type 5 receipt echoes the stream
ID and sequence. It confirms delivery only. Clients retry every 75 ms for
up to 750 ms and keep at most 32 outstanding requests.

A pre-shot personal snapshot at most 150 ms old follows the weapon token across both hands. If the snapshot contradicts the requested muzzle chain, the host waits up to 250 ms for matching equipment evidence. On supported single-barrel guns the host also checks a bare claim against a known direct muzzle device on the barrel socket. A confirmed detach can release the queued shot. Truncated nested chains, unsupported models and authoritative ammunition remain open.

The host requires an active endpoint and a recent tracked pose. A 64-entry
sequence window permits reordering and prevents duplicate shots. The host
checks the selected barrel's chamber compatibility, cartridge projectile
count, muzzle reach and obstruction. It rejects a malformed length, non-unit
direction or backward pellet before spawning any of the pattern. It uses
the local round's base velocity multiplied by its velocity curve at the
host prefab's barrel length when that curve exists. The host scales that
speed by the round's variance using the received roll. It checks each
device's mount type against its predecessor and resolves default muzzle
overrides, added barrel length, downstream velocity factors and accelerator
momentum using cached host catalog data. Incompatible chains are rejected.
The native projectile attributes damage to the remote AI entity. The guest
supplies no victim, speed or damage. Mount compatibility does not prove
ownership. Full inventory ownership and magazine reconciliation are pending.

## Protocol 87

`Playback` maps a sender's clock to local time from its quickest packets and shows its state 20–140 ms late, depending on
the packet interval and on how uneven they arrive. `Motion` keeps the last 16 places and interpolates between two, but not
across a jump of more than 1.5 m. Poses carried a sender time already; `EnemySnapshot` gained the host's time at byte 304.
All enemies share one clock, so a guest sees them all at one moment. A shot request carries that moment at byte 106.

The host keeps the same history for its enemies. `EnemyReplication.Shift` finds the enemy that the shot's line passed
within 0.35 m of at that moment, at most 500 ms ago, and moves the muzzle sideways by as much as that body part has moved
since. The projectile, its speed, the walls and the damage stay native. No shift goes through a wall or exceeds 1.5 m.

`Pace` sends enemies and drones that have not changed every 250 ms instead of every 50 ms. Poses keep a steady 30 per second.

`RETUBED_COOP_TRIAL_NET=delay,jitter,loss` (ms, ms, percent) makes a trial's connection bad in both games, and
trials log what they send every 10 seconds.

## Protocol 92

Messages in a bundle leave out their empty bytes (`ZeroPack`). The top bit of a part's length says that it is packed. A loose item takes 49
bytes instead of 136. A drone more than 25 m from every guest moves at most 10 times a second, and 4 times beyond 50 m.

## Protocol 89

`PoseSession.Queue` collects what goes to one player in one frame and sends it as one sealed packet of type 98, up to 1,080 bytes. The
first 24 bytes of the header are shared, and each message adds its length and type. `Flush` runs when the plugin's frame ends, so
nothing waits. The receiver takes a bundle apart and judges each message by itself. Larger messages travel alone, as before.

A hand message packs each finger joint into 10 bytes instead of 28. Fingers that keep their grip are sent every 250 ms.

`ScreenPointer` gives the mod's screens the raycasters that the game's screens have. The XR toolkit's ray and finger then find
the buttons, and a click arrives as it does on any Unity button. Trials click through the same raycaster.

## Protocol 90

An enemy message is 236 bytes instead of 308, and a drone message 60 instead of 72. Places keep their full precision. A turn takes
4 bytes (`PosePacket.WriteWorldPose`) and is exact to about 0.1 degrees. The muzzle keeps full precision because shots start there.

## Remaining gates

The [prioritized work list](Remaining-work.md) tracks acceptance criteria and release evidence.

The desktop lab covers Hub sessions, selected facility transitions, host
work orders and payouts, private accounts, extraction, sandbox challenges
and selected combat interactions. A passing desktop trial covers its
scripted path only. Four network endpoints do not establish four-player
VR performance.

### Implementation work

- Finish full campaign progression, NPC and guest-only objective credit,
  scripted facility interactions and save cleanup. Check each party
  member receives exactly one full reward, including after interruptions.
- Reconcile guest ammunition and attachment ownership with host state.
  Extend support for internal magazines, accessories, charging handles,
  compound storage and extraction. Test item counts across trading,
  holstering, death, scene changes and reconnects.
- Complete physical teammate interactions and incapacitation restrictions.
  Resolve spectator controls and fixed-kit restarts in sandbox. Verify the
  individual mute gesture on headsets.
- Finish session admission, identity protection, content and settings
  compatibility, clock synchronization and buffered movement. Account for
  packet loss and client restarts. Private internet rooms currently require
  Tailscale on each PC. Built-in internet matchmaking remains open.

### Release verification

- Start with two headsets on separate PCs. Check the shared origin, mirror
  gear, grip alignment, teammate contact, friendly fire, revives, live
  microphone and spatial playback, controller conflicts and solo save isolation.
- Repeat across a real private internet connection. Measure direct and
  relayed latency, reconnect behavior and recovery under loss.
- Complete campaign runs through the final facility and Hub return. Check
  alarms, pursuit, target selection, progression, wipes and account reloads.
  Run both sandbox ranges with moving targets and network delay.
- Repeat with four players and measure frame time, host CPU, bandwidth and
  interaction latency under load.

## Facility hardware

`FacilityWorld` finds fuses, breakable props, nanite growth, wall machines,
laser grids, container lids and turrets when the level is built. It sorts
each kind by position, so both computers give the same object the same
number. A signature of counts and positions must match before a guest
follows the host.

Type 67 carries the host's full state: one bit per object, the alarm timer,
turret headings and shot counts, and storm strength. Because it is a full
state, a lost packet or a rejoin needs no repair. Type 68 carries a guest's
requests: up to 64 object numbers and one alarm token. The guest repeats a
request until the host's state shows it. Native code on the guest never
breaks an object or raises an alarm by itself.

Lids swing freely on each computer. Whoever moves one past the middle opens
or closes it for everybody. The angle comes from the lid's rotation because
Unity reports none for a sleeping hinge.

## Manual guns

`ManualGun` works a revolver, bolt-action or break-action gun on the host
from the guest's hands. The off hand's grip opens and closes the action and
its trigger loads a round, stripper clip or speedloader.
`ExtractedItem` stores the first chamber as before, then up to 15 more
chambers and 31 rounds in a fixed magazine. Each is a catalog ID and a fired
flag. The guest rebuilds the gun, captures it again and compares every byte.

A type 38 notice also tells guests when an item shattered, so they can show
the game's own pieces. The pieces are local decoration.

## Items that change hands

Protocol 76 moves the real item to whoever holds it. `SharedItems.Movable`
decides which items qualify. When a guest grips one, `Handovers` saves it
with the game's own object state, contents and attached parts included, and
sends it in type 71 chunks. The host keeps its copy hidden until type 72 says
Taken, then removes it. The guest restores the item and uses native controls.

| Case | Result |
| --- | --- |
| The guest answers Refused, or the host withdraws first | The host's copy reappears |
| Nothing is heard for 30 seconds | The host's copy reappears. A late Taken is answered with a revocation and the guest's copy goes |
| The guest lets go for 120 ms | The item returns through types 69 and 70 and is settled at once |
| The level ends | Unfinished transfers are dropped on both sides |

The guest's own gun, magazine, attachment or melee weapon keeps moving after the
host has settled it (`Handovers.Falling`). Until it lies still, or 4 s at most, the
host's view stays hidden and follows it, then eases to the host's position. The
falling copy reports no hits and does not count in the extraction tube. Catching it
sends the usual request, and the gift that answers is matched by instance seed,
so the object in the hand stays. If nothing arrives within 2 s it is dropped.

`LivePause` keeps every player's game running while a room is open. It replaces
`PauseMenu.TogglePause`, and skips `Pause.PauseGame` and the focus events.

`FarGrab` puts the game's `IDistantGrabbable` on a guest's view of a shared
item, so the native 5 m line, highlight and pull work. Items a guest sends up
the extraction tube are deposited in that guest's own save by `GuestTube`,
which also reports them to the host for shared work orders.

A held keycard slides into the guest's own reader. Accepting it sends the card
back marked for that reader, and the host runs the card through its reader,
which fires the unlock once. The host remembers each card a guest carries and
puts another down if that guest is gone for good.

Types 73 and 74 are a guest's loadout purchase: seed, loadout hash and price,
answered with paid or refused. The host checks the price against its own
content, charges once per run and repeats the same answer to a retry.

### The host's items in the Hub

`Handovers` runs in the Hub as well since protocol 77. The host keeps its own
item hidden but present (`HiddenItem`) while a guest has the copy, because
nothing there may be lost. The guest reports what became of each part.

| Case | Result |
| --- | --- |
| The guest puts it down | It is in the room again, and the hidden original goes |
| The guest stores it or takes it into the run | The original goes, and the guest saves at once |
| The guest leaves or the connection ends | The original reappears |
| The guest bought it, or it was theirs before | It is theirs at once, with no original kept |

### Items that act on the level

`Handovers.Native` lets the guest's game do the handling and has the host do
the effect once. Byte 28 of a type 69 item transfer holds the command.

| Command | The guest | The host |
| --- | --- | --- |
| 205 Used | crushed a capsule | gives that player the effect |
| 206 Blown | set off a grenade in the hand | restores it there and explodes it |
| 207 Broken | broke a fuel cell or can | shares it, then breaks it after 250 ms so everybody sees the pieces |
| 208 Paid | put a coin into a lock or cash machine | counts it, or drops the coin back if the lock opened meanwhile |
| 209 Asked | is asked by an NPC what is in one hand | sent by the host as a type 71 gift |
| 210 Shown | answers with that item | puts it in the guest's grip if the NPC wants it, otherwise returns it |

The game does not save pulled pins, a missing lever, a turned cap or the time
left. `Charge` adds them, and a cracked cell's health, between the header and
the item record. The last header byte has their length. A live grenade is sent
the moment it is let go. If it goes off while it is on its way, only the host's
copy counts.

Coins and rounds gather in the hand. While a guest grips one, free items of the
same kind within 7 cm are requested too, or within 20 cm just after the grip.
An unpaid box stays the host's: a distant pull moves it to the guest's hand and
leases it there.

## Guest items in the Hub

The game returns loose Hub items to their owner's inventory. A guest's item
keeps that protection. `HubLoans` sends a copy to the host in type 69 chunks
and hides the guest's own item once type 70 reports the copy in the room.
The hidden item stays active, so leaving, quitting or losing the connection
returns it through the game's own storing.

| Status | Meaning |
| --- | --- |
| 0 Sending | One chunk arrived |
| 1 Placed | The copy is in the room. Repeated every 250 ms |
| 2 Refused | The host cannot share this item |
| 3 Returned | The copy is gone and the item is the guest's again |
| 4 Settled | Somebody stored, used or carried the copy away |

When a run starts, an unchanged item gets Returned. One that was fired,
loaded or taken apart gets Settled, and the host saves what is left of it in
that guest's account. Normal delivery brings it to the guest's inventory in
the Hub. A magazine seated in a lent gun follows that gun. If somebody keeps
only one part, the other parts still belong to the guest. After a lost
connection the guest keeps the originals, and a magazine from the host's own
gear is taken out of the copy first.

Only Settled removes the guest's item, and the guest saves at once. The host
remembers each final answer. A guest that hears nothing for three seconds
asks, and gets the same answer again. When a run starts, the guest waits up
to four seconds for the host to decide about every item. If the connection
ends in the moment between a host storing the copy and the guest hearing it,
both can keep one. A copy is marked so the game never stores it for the host.

### Consent and taken items

Nothing proves a Settled answer, so the guest's game limits what it costs.

- `Sharing.Items` starts off. The multiplayer screen asks before the first join, and the Hub's co-op settings change
  it. It gates `HubLoans.Consider` and `Handovers.KeepsOwn`, both in the Hub only. Live grenades and rounds pushed into
  somebody's gun still go. In a run everything put down is shared. Found loot always goes back to the host.
- `Sharing.Gear` gates both ways of taking gear off a player (`Handovers.Robbable`), also in the Hub only.
- A Settled answer for an item that is in the hand and was never placed is ignored.
- `TakenItems`, a component in the guest's own profile, gets the packed item in the same save that removes it. Parts
  that come home are crossed off by seed. **Get back** puts a record in the inventory's queue and removes it in one save.
  Records made in a run are dropped when the owner dies there. A raid with another squad makes none (`RaidFoes`).

`Reclaims` (0.22.0, protocol 91) leaves one item after Get back. It uses the calls of type 97:

- Command 8, Claim: when a record is made, the owner's game tells everybody in the room the seeds of its parts. Each game saves
  them under the owner's proven friend code, except seeds that were in its own save when the room opened.
- Command 9, Fetch: after Get back, the owner's game asks each player in a Hub for these seeds until they are found. The list `Wanted`
  is in the save, so it lasts until both meet again. A game gives up only seeds that the same friend code claimed. It removes them from
  the scene, its stash pages and the queue. Its own parts on or in them go back to its inventory (`ItemParts`).
- The returned item gets new seeds, so an old copy cannot be mistaken for it.
- Nobody keeps a record of another player's claimed item, so putting it back or passing it on gives no second one.

Type 93 tells guests the host's rules once a second: bit 0 is friendly fire. The host applies it in
`RemoteTarget.RecordHit` and before its own `Player.Damage`, unless the two are in different raid squads.

## Protocol 78

### Guest melee

A guest's game gives each enemy it draws solid limbs, and worn armor its
colliders. It measures each contact of the guest's own fist or weapon with
them and sends it as type 75, 100 bytes: target, limb, kind (blunt, cut start,
cut, sever or cut end), weapon, position, normal, velocity, damage and push. A
strike is sent three times over 60 ms. The host accepts each number once and
applies the damage, cuts and shove to its enemy.

### Sounds

Type 76 is one sound that a player's game made and the others have no cause
for, at most 480 bytes. It carries the sound ID, position, the enemy or player
part it follows and its parameters or speech. The host relays a guest's sounds.
Gunshots are sent twice. A shot also flashes the muzzle and throws back the
slide on the shown gun. Menu sounds are not sent.

### Wounds

The host sends type 78, 52 bytes, for each hit on a player: the player, a point
relative to the head and the damage. Guests paint the mark on that player's
body with the game's own damage painter and spawn its damage effect. A wounded
guest also paints the figure in their wrist menu. Each PC keeps the last 40
wounds per player to paint again on a rebuilt body.

### Other changes

- A held gun's token field keeps the token in its low 12 bits. The upper four
  give how far back the slide or bolt is.
- A guest's type 73 with loadout and price both zero asks which loadout the
  host picked. Type 74 with status 2 answers with its hash. The guest rolls the
  items with its own seed and then pays as before.
- Each game pushes only its own player away from a standing teammate closer
  than 50 cm.
- Each game plays the respawner's burst and sound when another player appears
  near it, on joining and on each level.

### The guide in the Hub

`Guide` spawns a native friendly character from a copy of the Foremeat profile without outfit,
equipment or behaviors, then adds the stand behavior. Every PC has its own copy. The host's
`HubActors` moves it, under the key `co-op guide`. Without a session, each PC decides for itself.

Message 84 carries his line, a line count, whether he is down and the waking progress, on every
change and every half second. A guest sends message 85 with a choice. Without word from the host
for 4 seconds, a guest's copy acts alone. A blow counts as much as on a downed player. Harmony
prefixes keep wounds, breaks and native speech away from this one character.

His meshes follow a second `SosigSkeleton`, so `Chatter` can shake the shown head without moving
the real one. The skeleton must stand where the native one does, because bone matrices are
relative to it.

`GuideVoice` takes his recordings from `VoiceBank`, character `guide`. Without a recording only the
text shows.

`Guide.Acts` has his two stunts. The host only decides the state, and every PC moves its own copy.
After "Like this" he winds up and punches his head, and at that moment the host lets his body drop.
Message 84 also carries the shirt (worn, offered, gone) and the player it is offered to. The shirt's
mesh follows a third skeleton, so it can slide over his head. The player who asked gets the real
item on his hand, and the others see a picture of it. Taking it sends choice `Take`. After 15
seconds, or when he starts the lesson, he puts it back on. A new copy of him is dressed again.

`Guide.Hands` places the game's gloves beside his body and moves them by line and loudness.

### Recorded voices

`VoiceBank` reads `character/moment[-n].wav` and `character/lines.txt` from embedded zips, then from
the folder `BepInEx/config/RETUBED Co-op/Voices`, zips included. Up to 20 takes per moment. `BotVoice`
maps the native `SosigVoice.Line` and our own bot events to moments. The host picks the take and
sends its name as a `SoundCue`, and guests play their own copy. Without a recording the native voice
stays. `tools/voices/lines.json` is the one source for the script and the recorder page. After a
change run `tools/voices/make.py`, which also checks the names against the plugin.

### Your own body

`OwnFigure` shows this player's body with the same `PlayerView` as for others, after the game has
placed the gear. The head bone sits inside the chest, so its round top closes the neck. The game's
mirrors use bodies of their own and still show the head.

The question about the shirt is off. It needs a `shop.txt` in the build with an answer, an address and a
button text. The button then calls `Application.OpenURL` on the PC of the player who pressed it.

### The guide's shirt

`GuideShirt` registers one extra `ItemDef`, `extref://lionmanofgod.coop/Item/Outfit_Guide`, after
the game has loaded its items. It uses copies of the default outfit's prefabs with the game's
T-shirt, turns the default trousers into gray jeans, and draws `assets/guide` onto the cloth in UV space at startup. It has no
price or blueprint. Without the mod, a save skips the item.

### Custom clothes

`Clothes` watches the folder and joins the pictures into one 1536x1068 JPG: shirt front and back on
top, then rig and backpack, each as colors and as a transparency map. One byte before it says
which parts exist. The limit is 300 KB. A receiver checks the size in the JPG header before unpacking.

Message 86 tells everybody each second which picture an owner has, by hash. It stays silent for players who
never had one. Whoever misses it asks for up to 16 pieces of 1000 bytes with message 87, and gets
them in message 88. Guests only talk to the host, which passes on complete pictures.

`GuideShirt.Tailor` prints the shirt in UV space. `PlayerView.Tailor` swaps it for the parts of an
outfit above the waist. `GearPrint` works on any rig or backpack: the triangles that face the
viewer become a mesh of their own, whose textures, bumps included, are redrawn from that side with
the picture on top. `MirrorClothes` does the same on the game's mirror bodies.

The game has a fault there. Clothes put on a mirror body while its mirror is off keep listening to
the wearable slots after removal, and taking off a rig then throws. `MirrorClothes.Guard` skips them.

## What far and resting things cost (protocol 94)

- **Resting items** — The host repeats a resting item three times, 350 ms apart, then every 1.7 s (`SharedItems.Quiet.cs`). Guests
  forget it after 6 s. When an item goes into a pack, a gun or anything else, the host says so 250 ms later with message 38, how 2, four times.
  A new player resets the pace, so they see everything within half a second.
- **Enemies** — Each guest hears of an enemy 20 times a second, 10 times from 35 m away and 5 times from 70 m
  (`PoseSession.Enemies.cs`). Shots are still told at once.
