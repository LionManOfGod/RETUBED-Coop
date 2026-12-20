# Hub tracking prototype

The shared code uses value types and byte arrays. The .NET test runner builds
those same sources without game references. The plugin build uses RETUBED's
compiler and managed assemblies. The launcher copies only the loader core and
this plugin to an ignored lab directory. Every fresh session has a separate
userdata path. Pair mode also separates host and guest loaders, profiles and logs.

## Wire format

Each v1 pose datagram is exactly 124 bytes. All numbers are little endian.
Header offsets are in bytes.

| Offset | Field |
| --- | --- |
| 0 | ASCII RC |
| 2 | Version 1 |
| 3 | Pose type 1 |
| 4 | Session GUID in .NET ToByteArray order |
| 20 | 32-bit Hub and build fingerprint |
| 24 | 64-bit random stream ID |
| 32 | 32-bit sequence |
| 36 | 32-bit monotonic elapsed milliseconds at sender |
| 40, 68, 96 | Head, left grip and right grip |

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

Smoke and Pair create an unarmed remote AI entity and check the native
writer and team filter. The real headset path is visual only. Markers are
non-colliding and follow the latest accepted pose with exponential smoothing.
A scene transition stops tracking. There is no reliable control channel yet.

## Remaining gates

1. Verify two headsets, hand alignment, shared origin and end-to-end latency.
2. Add explicit join negotiation, authenticated identities, reliable events,
   host admission, clock synchronization and buffered interpolation.
3. Validate enemy sight, threat selection, alarm, firing and damage on host.
4. Prototype shared item ownership, ammunition and authoritative shots.
5. Compare generated rooms and mods before facility entry.
6. Add online rooms and relay after provider eligibility and SDK checks.
7. Complete voice, pings, revival, economy, isolated campaign saves and sandbox.
8. Measure four-player performance and test full campaigns before release.
