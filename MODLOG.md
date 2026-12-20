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
