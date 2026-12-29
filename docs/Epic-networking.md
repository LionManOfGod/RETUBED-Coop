# Internet play through Epic Online Services

Status, 2026-12-25: built (`EpicNet`, `PresencePlugin.Internet`), and played by two desktop games on one PC
over Epic's real servers. Not yet tried on two PCs or in headsets. Public rooms, code rooms, the server
browser and removing a player work. Since 0.17.0 friends-only rooms and friend codes work too. A block list and a name filter do not exist yet.

- `Build.ps1` adds Epic's SDK and the product's keys from `<repo>-private` when both are there. Without them
  the build has Tailscale and LAN only. The keys end up in the plugin, as Epic expects for a player's client.
  The client policy must stay `Peer2Peer`. Never use a trusted server client.
- Players get stand-in addresses, 240.x.x.x, since sessions know peers by endpoint. They mean nothing
  after a restart, so internet rooms save no return tickets.
- Each packet starts with a two-byte port, so the host can tell a guest's new link from its old one.
- Listed rooms force Epic's relay to hide addresses. Rooms with a code try a direct connection first.
- Test: `./tests/CheckOwnSaves.ps1 -Epic`, also with `-Travel`, `-Late` or `-Lever GrinderTerminal_Challenges`.

## Goal

Friends join over the internet with a room code. Nobody installs another app,
signs in or changes a router. Tailscale and LAN stay available. If Epic is
unreachable or withdraws access, the station falls back to them and says why.

Players can also browse public servers, as in BONELAB Fusion (requested
2026-12-24). A server is still one player's PC. It closes when that host leaves.

## What Epic provides

| Need | Epic feature |
| --- | --- |
| Sign-in without an account | Connect interface, Device ID |
| Find a host from a code | Lobby search on one attribute |
| Reach a PC behind a router | P2P interface, direct first, Epic relay second |

Device ID works on PC and needs no Epic account. Epic's `Peer2Peer` client
policy is made for untrusted player-hosted clients.

## Changes in the mod

1. **`DatagramLink`**: one interface with send, receive and dispose. `UdpLink`
   holds today's socket code. `PoseSession` has one send and one receive call,
   `HubDiscovery` the same, so no gameplay packet changes.
2. **`EpicLink`**: maps each Epic player ID to a made-up `IPEndPoint`, because
   sessions already identify peers by endpoint. Everything is sent unreliable.
   The mod has its own retries and must not wait behind lost packets.
3. **Splitting**: sealed datagrams reach 1232 bytes. Epic's packet limit is
   believed to be 1170, to be confirmed in the SDK. Larger ones go as two parts and are
   dropped if either is lost.
4. **`EpicRoom`**: creates the lobby, publishes the lookup part of the code and
   the build fingerprint, and removes the lobby when the host leaves.
5. **Station**: Epic, Tailscale and LAN as network choices. A server page lists
   name, players, level and version, with a refresh button and pages.
6. **Hosting choices**: Public (listed, anyone joins), Friends (only the host's
   friends see and join it), Code (not listed, the default) and Closed (nobody new). Public rooms skip the secret half of the code.
   Their traffic is encrypted, but the key is available to anyone who joins.

The 12-digit code keeps its shape: 7 digits find the lobby and are public,
5 digits are the secret. The existing key exchange proves the secret without
sending it, and the host still locks after 100 wrong codes. `SecureLink` keeps
encrypting game traffic, so Epic's relay cannot read it.

The P2P socket name comes from the lobby and is new for every room. Only accept
players who are in that lobby.

## Friends (requested 2026-12-24)

Epic's own friend list needs Epic accounts, so the mod keeps its own.

- **Identity**: the first start makes an RSA key pair in the mod's local data. The
  private half never leaves the PC. RSA, because Unity's Mono may lack elliptic
  curve signing. A new PC or lost file means a new code unless the file is moved.
- **Friend code**: 12 letters and numbers (60 bits) from a hash of the public key,
  without look-alikes such as O and 0. Safe to share. It cannot be used to pose as
  its owner, because joining needs a signature from the private key.
- **Adding**: type a code on the station keyboard, or press Add friend on a player in
  the room. Both have to add each other. With no server of ours, a request cannot
  wait for someone who is offline. In a room, the other player is asked to accept.
- **List**: name, online room if any, Join and Remove. The name is the last one seen.
- **Finding rooms**: a Friends room is a lobby carrying a hash of the host's friend
  code. The guest searches for each friend. Check the search rate limit and space
  the searches out. Someone who has the host's code could see that a room exists,
  but cannot join.
- **Joining**: the guest signs the handshake values and the host's identity. The host
  checks the signature, that the key matches the code, and that the code is on its
  list. The host proves itself the same way, so nobody can pose as a friend. Only
  then does the host send the room key. Removing a friend does not remove them
  from a room they are already in. Kick does.
- **Tests**: wrong key for a code, replayed signature, one-sided friend, removed
  friend, and a friend's name changed to match another friend's.

The same identity serves bans and block.

## Names

Names are not unique across the game. That would need a server of ours that hands them
out. In a room, matching and look-alike names get a number. Outside a room, show the
first four characters of the friend code beside the name, such as `Jo #7K2M`.

## Needed before public servers

- Kick and ban for the host. Bans use the friend code and Epic player ID and are
  remembered. A new identity gets around a ban, so this only slows people down.
- Mute and hide clothes already exist per player. Add "block", which does both and
  is remembered.
- Voice and other players' pictures start on in public rooms (the owner, 2026-12-25 and 2026-12-29), and can all be hidden on the wrist menu.
- A word filter for player and server names.
- The host decides much of what guests earn. Review every host message that writes
  to a guest's save, because a stranger may send it. `SaveGuard` asks only about
  very large rewards today.
- `SecureLink` shares one key per room and guests are told apart by address. Check
  that one guest cannot speak for another.
- Public rooms force Epic's relay by default, so strangers do not see each other's
  IP address.
- Rooms hold 4 players (`PoseSession.MaxPeers` = 3 others). Raising that is separate
  work: the wrist menu, traffic and rewards all assume 4.

## Privacy

- Direct connections show players each other's IP address. Epic can force its
  relay to hide it, at the cost of delay. Offer that as an option.
- Epic sees IP addresses, a random device identity, a display name and lobby
  data. Send the name the player typed or a generic one, never the Windows user name.
- README, manifest and mod-list description must name Epic before release.

## Keys

Product, sandbox, deployment, client ID and client secret live in the private
folder and are embedded at build time. They are never committed. Anyone can
extract them from a released DLL. Epic expects that for a `Peer2Peer` client,
but forbids it for a `TrustedServer` client.

## Open risks

- Epic's agreement covers a "Video Game", defined as game software "and related
  applications developed by you". A mod for another developer's game is not
  clearly included. The owner chose to go ahead on 2026-12-24 because other mods
  do this. Epic can end access at any time.
- The SDK may only be distributed as an inseparable part of the product, to
  users under terms that disclaim liability for Epic's materials. Add that text
  to the package.
- The SDK is a native DLL. Check that BepInEx ignores it, the launcher installs
  it and it loads from the plugin folder.
- Epic needs a PC clock that is right to within a few hours.
- Lobby search limits have not been checked.

## Order of work

1. Owner creates the Epic product and supplies the SDK and keys.
2. Load the SDK in the game and sign in with a Device ID.
3. Done: `DatagramLink`, with all existing tests still passing on `UdpLink`.
4. Add `EpicLink` and `EpicRoom`.
5. Add the station choice.
6. Test codes on two PCs on different networks, both direct and with forced relay.
7. Done: the friends screen, the friend check on joining and Friends rooms.
8. Add kick, ban, block and the public defaults, then the server list.
