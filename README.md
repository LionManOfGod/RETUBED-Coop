# H3VR2 RETUBED Multiplayer

Play the campaign or raids in VR with your friends, on your own saves. An unofficial co-op mod for
[RETUBED](https://github.com/TimBuckrue/RETUBED), made by LionManOfGod. Still experimental, so expect some bugs.

## What you need

- **RETUBED**, installed and working, on every player's PC. Everybody needs the same game version.
- **This mod** on every player's PC. Install 0.57.6 together. Each side of a double door now breaks separately. Run through the middle to knock down both sides. On a successful exit, the guest’s extraction tube empties automatically, including when the first stash page is full. The raid selector uses the same illustrated loadout cards as the campaign. Guest purchases reserve credits until entry.
- **A normal internet connection.** No account, no router settings and no other app.

## Install

1. In the RETUBED launcher, open the **Mod browser**, find **Multiplayer by LionManOfGod** and install it. Or download the zip from
   [Releases](https://github.com/LionManOfGod/RETUBED-Coop/releases/latest) and add it to the launcher's mod list.
2. Turn on **Check for updates automatically** in the launcher.

## Play with friends

1. Press **Play** and pick a save. In the Hub, go to the multiplayer screen beside the machine you came out of.
2. **One of you hosts:** press **Host** and choose who can join.
   - **Private**: you get a 12-digit code to send to your friends.
   - **Friends**: only people on your friend list.
   - **Public**: anyone.
3. **Everybody else joins:** press **Join** and pick the room, or press **Code** and type the 12 digits.
4. The host chooses Campaign or Raid, reviews the options and presses **Continue**. Choose a loadout to enable the lever. Guests can pick their own kits or leave **Scavenger** selected.
5. Pull the lever to bring everyone along.

In Campaign, **New blueprints only** keeps an item eligible if even one player needs it. **Keep taking blueprints** lets you take more than one chip from a machine. In raids, blueprint eligibility includes players in other squads.

Up to 12 people can play together. If you get lost, wave at the guide in the Hub.
Everything starts out like the normal game. Extras are in the options, on the **Co-op** page.

## If you can't join

| The screen says | Do this |
|---|---|
| **Other Multiplayer version** | Update this mod on every PC. |
| **Other RETUBED version** | Install the same game version on every PC. |
| **LAN** or **TAILSCALE**, but you want to play online | Choose **Network**, then **Use the internet**. |
| It cannot connect | Let the game through your firewall, turn off your VPN or try another network. School and work networks often block games. |

Epic not working for you? [Tailscale](docs/Player-guide.md#private-internet-rooms-with-tailscale) is the backup.
Still stuck? [Open an issue](https://github.com/LionManOfGod/RETUBED-Coop/issues) and say what the screen shows.

## Good to know

- **Your save:** everybody plays on their own and keeps what they earn. The mod backs it up before your first room each time you start the game.
- **Only play with people you trust.** The host's PC runs the game and decides what you earn.
  [What a host can change](docs/Player-guide.md#what-a-host-can-change)
- **Network use:** the mod uses Epic Online Services to connect you. The other players get your name, position, gear, stash and, when it is on,
  your microphone. The host receives blueprint unlock flags and shares which items everyone knows. Epic and players you connect to directly can see your IP address. Public rooms hide it from other players.
  [What the mod sends](docs/Player-guide.md#what-the-mod-sends)

## More

[Player reference](docs/Player-guide.md) · [Raids](docs/Player-guide.md#raids-early-test) · [Run a server](docs/Player-guide.md#run-a-server) · [Works with other mods?](COMPATIBILITY.md) · [Record voices](https://lionmanofgod.github.io/RETUBED-Coop/voices/) · [Building and testing](docs/Development.md) · [Support me on Ko-fi](https://ko-fi.com/lionmanofgod)

Not part of RETUBED or endorsed by its author. Before 0.14.0 this mod was called LionMan Coop.

Development and testing included assistance from OpenAI Codex.

## License

The original code in this repository is available under the [MIT License](LICENSE). This project does not distribute the game or the port.

Releases include the Concentus voice codec under [its own license](package/THIRD-PARTY-NOTICES.txt).
