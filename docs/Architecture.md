# Hub tracking prototype

The shared code uses value types and byte arrays. The .NET test runner builds
those same sources without game references. The plugin build uses RETUBED's
compiler and managed assemblies. The launcher copies only the loader core and
this plugin to an ignored lab directory. Every fresh session has a separate
userdata path. Pair mode also separates host and guest loaders, profiles and logs.

## Wire format

Each v2 pose datagram is exactly 244 bytes. All numbers are little endian.
Header offsets are in bytes.

| Offset | Field |
| --- | --- |
| 0 | ASCII RC |
| 2 | Version 2 |
| 3 | Pose type 1 |
| 4 | Session GUID in .NET ToByteArray order |
| 20 | 32-bit Hub and build fingerprint |
| 24 | 64-bit random stream ID |
| 32 | 32-bit sequence |
| 36 | 32-bit monotonic elapsed milliseconds at sender |
| 40, 68, 96 | Head, left grip and right grip |
| 124, 184 | Left and right firearm, each a uint32 content ID, root pose and muzzle pose |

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

## Test boundaries

Each guest gets one unarmed AI entity on the host. Its native writer follows
the remote head. Tracking expiry disposes that player's entity and markers.
Combat mode adds separate head and torso colliders, configured from native
PlayerHitbox layers, materials and multipliers. Native IGetHit callbacks use
the game's unarmored damage calculation. The desktop threat test requires
the hostile guard's visible MainThreat and the projectile source to match
the tracked target and guard respectively.

Health snapshots are 40 bytes. They share the first 32 header bytes with poses
except type 2 denotes health and the stream ID is the recipient. Offsets 32 and
36 hold a uint32 revision and binary32 absolute health. Only the host sends
these, on change and every 150 ms afterwards. A guest checks endpoint,
session, room, recipient, value and revision before calling Player.SetHealth.
Host health state persists across tracking stalls for the same stream ID.
There is no cross-session identity, armor, healing reconciliation or revive yet.

## Enemy replication

Combat mode sends up to 32 non-friendly Sosigs from the host's active AI
registry. The host publishes self-contained 268-byte snapshots at 20 Hz and
on native gunshots. Type 3 reuses the common header with an enemy ID in
place of a player ID. Offsets 32 through 52 contain six uint32 fields for
sequence, body ID, held weapon ID, cumulative shots, severed joints and hidden
links. Offset 56 holds eight uint32 outfit IDs. The four link poses begin
at 88, weapon pose at 200 and last muzzle pose at 228. Remaining mustard and
head integrity are floats at 256 and 260, followed by a uint32 death flag.
Body, weapon and outfit references are stable hashes of the installed content reference IDs.

The guest accepts enemy updates only from the host. A render-only skeleton
uses local bind poses, materials and meshes. Link motion is smoothed, with
an immediate weapon correction on firing. Each new shot count triggers a
short positional light and requests local spatial audio. Multiple missed
shots can coalesce into one visual event. Disappearing enemies expire after
three seconds. Local asset handles are released when views expire.

The trial offsets the desktop guest pose to avoid overlapping the host.
Headset play uses real tracked positions.
A scene transition stops tracking. There is no general reliable control channel yet.

## Guest fire

A native gunshot event from a single-barrel firearm with one projectile per
round submits a type 4 request. The 76-byte datagram includes the shooter
stream ID, sequence at 32, shooter clock at 36, weapon and ammunition content
IDs at 40 and 44, and muzzle pose at 48. A type 5 receipt echoes the stream
ID and sequence. It confirms delivery only. Clients retry every 75 ms for
up to 750 ms and keep at most 32 outstanding requests.

The host requires an active endpoint and a recent tracked pose. A 64-entry
sequence window permits reordering and prevents duplicate shots. The host
checks content, cartridge compatibility, muzzle reach and obstruction. It uses
the local round's base velocity and native projectile prefab and attributes
damage to the remote AI entity. The guest supplies no victim or damage.
Attachment modifiers, full inventory ownership, magazine reconciliation,
multiple-projectile rounds and latency compensation are pending.

## Remaining gates

1. Verify two headsets, hand alignment, shared origin and end-to-end latency.
2. Add explicit join negotiation, authenticated identities, reliable events,
   host admission, clock synchronization and buffered interpolation.
3. Validate alarms, pursuit, multiple weapon types and damage in facilities.
4. Prototype shared item ownership, ammunition and authoritative shots.
5. Compare generated rooms and mods before facility entry.
6. Add online rooms and relay after provider eligibility and SDK checks.
7. Complete voice, pings, revival, economy, isolated campaign saves and sandbox.
8. Measure four-player performance and test full campaigns before release.
