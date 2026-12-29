# H3VR2 RETUBED Multiplayer

Play [RETUBED](https://github.com/TimBuckrue/RETUBED) in VR with a friend.
Meet in the Hub, gear up together and follow the host into a facility.
Each player uses their own save and wallet. You can see each other's
equipment, share supported weapons and use proximity voice and pings.

**Unofficial.** Made by LionManOfGod. The launcher and the mod browser call it *Multiplayer by LionManOfGod*.
Before 0.14.0 it was LionMan Coop. Not part of RETUBED or endorsed by its author.

> **Only play with people you trust.** The host runs the shared game and
> decides what guests earn. Your own game [limits what a host can do to your
> save](#what-a-host-can-change) and backs it up before the first room of each launch.

**Network use.** In the Hub the multiplayer screen signs in to Epic Online Services, which finds rooms
and connects players over the internet. You need no Epic account. To play without Epic, choose **Network** and then LAN or
Tailscale. See [what the mod sends](#what-the-mod-sends).

**Experimental.** Two-player co-op is the current focus.
Local desktop tests cover joining, campaign travel and reconnects. Full
campaign progression, all weapon combinations and internet play on two
VR PCs still need testing. Keep backups of saves you care about.

## What you need to play online

- **Nothing extra to install, no account and no router settings.** The mod plays over the internet by default.
- **The same game version for everybody**, and a version of this mod that can play together. The newest one for everybody is safest.
- **Internet access to Epic.** The game has to reach Epic Online Services over HTTPS (port 443), as on most home networks.
  If Windows asks whether the game may use the network, allow it.

Two PCs connect to each other directly when they can. When they cannot, the game goes through Epic's relay, which can add
some delay. Public rooms always use the relay, so players there do not see each other's IP address.

School, work and hotel networks, some VPNs and strict firewalls can get in the way. Try without the VPN or on another network.
If Epic does not work for you, [Tailscale](#private-internet-rooms-with-tailscale) is the backup.

## Your own save

Start RETUBED with the launcher's normal **Play** button and pick any save
slot. Every player, host or guest, uses the save they picked. Money, meat,
metal, mustard, XP and items earned in co-op stay in that save. Your other
mods load as usual.

- **Backups** — Before the first room of each launch, the mod zips the
  chosen slot into `CoopBackups` beside `SaveData`. It keeps the latest five per
  slot. If the backup fails, the room does not open.
- **Items** — Extracted loot and item rewards move into your inventory while
  you are connected in the Hub. If you leave first, the host keeps them
  until you next join that host's save.
- **Hub inventory** — Use it as you do solo. A guest can also store a shared item,
  such as a purchase or something the host dropped: hold it to the open inventory
  and let go. There is no co-op stash or trading screen.
- **Sharing your own items in the Hub** — Put one down and the people you allow can pick it up. That is your friends, unless you change it.
  If nobody keeps it, it goes back to your inventory when you leave.
  Other loose items go to the host's inventory when the host leaves the Hub.
- **Tasks** — The host's tasks and shopkeepers drive the shared campaign.
  Progress on them is saved in the host's slot. Each guest's own tasks
  continue to pay that guest.
- **Locked-up shopkeepers** — The game puts them in by chance. With **Shopkeepers always in their levels** on (**Co-op** page of the options, off at first) they are in their own levels every time: Starter Meat in the Upper and Infected Reach, Fashion and
  Pocket Meat in the Offices, Canned Meat in the Warehouses, Hoarding Meat on the Stilts. If anybody in the room still needs
  one, it appears for everybody, and the rescue counts in each player's own save.
- **Better guns at the exits** (off at first) — Turn it on in the options, on the **Co-op** page. Then every exit room with shelves has a gun,
  one tier better than the game would put there. The host's setting counts.
- **Bosses** (off at first) — Turn them on in the options, on the **Bosses** page. Then the squads from the raids walk around in normal levels, also when you play without a room.
  Level 1: Timmies. Level 2: Magpies. Level 3: Wardens. Level 4: Breakers. Level 5: the Stalker. Each has a slider, 100% unless changed.
  **Additional squads** sets how often others come along: at 100, the usual, each has a chance of 10% on level 1 up to 30% on level 5. Wardens and the Stalker, then without his crew, start on level 3. The Breakers stay in the Habs.
  They are friends with each other and with the guards. They fight you and the infected, and leave shopkeepers alone.
  The host's setting counts. The daily run stays without them.
- **Hosting alone** — You can start a level with your room open and nobody in it.
  Friends can join in the Hub or partway through a level.
- **Server** — A PC without a player can keep a room open. See [Run a server](#run-a-server).
- **Rooms on the wrist menu** — Outside a room, the **Co-op** tab lists open rooms. Press one in the
  Hub to join it. LAN rooms still need their code, on the Hub's screen.
- **Leaving** — In a room, the same tab has **Leave room**. Press it twice. In the Hub you stay
  where you are. In the middle of a level you go to your own Hub and lose the run and what you carry,
  as with the game's own **Return to Hub**. If the host leaves, the room closes for everybody,
  except in a raid: there another player takes over.
- **Down in the Hub** — Hold either trigger for 3 seconds to come out of a spawner with full health.
  Nobody bleeds out in the Hub. Spawners behind locked doors or lasers are not used.
- **Joining partway** — Join from your Hub as usual, by room list or code. You arrive at the
  level's respawner with your Hub gear and a free starting kit. The host's wrist menu shows the
  room code on the Co-op tab. If the party moves on while you load, you return to your Hub
  with your gear and can join again. The shooting ranges cannot be joined partway.
- **When someone leaves** — The host can carry on. If a guest's game closes on
  a loading screen, the host waits up to 30 seconds after loading, then
  continues without them. If a guest leaves while the start handle is pulling
  you in, you return to the Hub station with your loadout money refunded and
  can start again straight away.
- **Solo** — Without a room open, the game plays solo as usual. Turn the
  mod off in the launcher's mod list to remove it completely.

The lab scripts below still use separate disposable or co-op profiles.

## What a host can change

Your game, not the host's, writes your save. As a guest:

- **Nothing is taken without you** — Money only leaves for something you started: a purchase,
  a withdrawal or a trade. Any other charge is refused. A host cannot remove materials or XP.
- **Items you put down can go** — Others can use and keep them. The host's game says when that happened, and
  nothing proves it, so a dishonest host can take what you put down. In the Hub this is only possible with a host you allow:
  a friend, unless you change **Use dropped items** beside your vendo. In a run, what you put down is always there for everybody. An item of yours stays while it is in your hand.
- **Get back** — Your save keeps a record of the last 60 items that went this way. Take them again from
  **Get back** in the Hub's co-op settings. The other player's game then removes theirs, from their hands, bags or stash.
  If they are not there, you get yours at once and theirs goes the next time you are both in a Hub. A changed game could
  refuse that and keep a copy.
- **What is lost for good** — What you put down in a run you die in, and everything you lose in a raid with enemy squads.
- **Your stash and vendo** — Whoever you allow can take from your stash and spend your resources on your upgrades or your
  spawner. Your game does each of these itself, checks your setting first, and lists stash items under **Get back**.
- **Large rewards ask first** — Above $5,000, 1,000 materials, 5,000 XP or 60 items in a
  visit, the Hub station asks you to add the reward or leave it with the host.
- **Damaged items are refused** — An item that would not load stays with the host.
- **Blueprints can be added** — Another player in the room can unlock blueprints in your save. Nobody
  can remove any.
- **Still up to the host** — Smaller rewards are added as reported, so a dishonest host can give you
  more or less than you earned. Purchase approvals last 15 seconds. Within that time, a host could
  charge up to the amount you agreed to and not deliver.

## What the mod sends

- **To other players** — Position, gear, game events, a random player ID, your money
  total, the pictures in your My clothes folder and, when voice is on, your microphone. Also your friend code, your resources, your upgrade
  levels and what is in your stash, which everybody in the room can look at. There are no accounts or telemetry of ours.
  Guests also send the names of mods that PvP online does not allow, and hosts the names and versions of all their mods. In PvP online the other players are strangers.
- **To Epic Online Services** — The mod signs in with a random device ID that Epic keeps for your Windows
  user. Epic sees your IP address. For a room it gets the host's chosen name, whether it is public, the first seven
  digits of the code, the mod build, the number of players and whether the party is in the Hub, a run or a raid.
  Game traffic between players goes straight from PC to PC, or through Epic's relay when that fails. It is encrypted by
  the mod either way. Epic's [privacy policy](https://www.epicgames.com/site/privacypolicy) applies to what Epic gets.
- **Your IP address and other players** — In a public room everything goes through the relay, so
  strangers do not see your address. PvP online works the same way. In a private room the players with the code can.
- **On your LAN** — Joining sends a broadcast on UDP port 28762. The game uses UDP 28761.
- **Tailscale** — With Tailscale installed, the multiplayer screen runs `tailscale status` to list your
  PCs and asks each one for an open room. **Open Tailscale** starts the app.
  **Get Tailscale** opens its download page. The mod does not download or run installers.
- **Mods that a server needs** — If a server turns you away because you lack its mods, the Co-op tab offers to look for them.
  It asks before it reads RETUBED's public [mod list](https://github.com/TimBuckrue/RETUBED-Mods) on GitHub, and again before it
  downloads anything. It then takes those mods from their authors' GitHub releases, and only if size and SHA-256 match the list. GitHub
  sees your IP address, as with any download. The server sends only the mods' names and versions, never a file or an address.

**Room codes are checked.** Both PCs prove they know the code without sending it,
so someone else on the network cannot answer in the host's place. Traffic is then
encrypted and checked for changes. A room stops accepting joins after 100 wrong
codes. A public room has no secret code: anybody can join it. With Tailscale, a PC in your device list can join from the room list
without typing the code. This protection has not had an outside security review.

**Updating from RETUBED Co-op 0.3.2 or older.** Remove the old mod in the
launcher first. The mod has a new name and ID, and it will not load beside the
old one. Your saves and co-op progress stay where they are.

**Automatic updates.** From 0.7.1, turn on **Check for updates automatically** in the launcher and it
offers new versions from this GitHub page. From 0.49.3, small updates still play together with the version before.
When two versions cannot, the room list says so, and both PCs need the newest one.
**On 0.29.0 to 0.30.1?** Those versions cannot update themselves. Download the newest zip and install it in the launcher
once. After that, updates work again.
Version 0.49.3 uses network protocol 108.

## Playing together

These came with versions 0.8.0 to 0.49.3. They still need checking on two headset PCs.

- **Echo and noise removal** — The mod takes what your headset plays, and steady noise, out of your microphone. This happens on
  your PC, and nothing is kept. The setting "Remove echo and noise" turns it off.
- **The best PC runs the room** — In the Hub the mod measures upload, delay and lost packets between the players in the room, and
  how fast each PC is. The test data goes only between those players, for a few seconds. If another PC is clearly better, a friends
  room, a code room or a LAN room moves there by itself. Whoever opened the room still leads it: their levers and room settings
  count. If the move fails, the room opens on the leader's PC again. The setting "Best PC runs the room" turns this off.
- **Pointing** — The mod's menus work like the game's: point at them, a ray comes out, and the trigger selects.
- **Co-op settings** — A second panel on the left of the Hub's multiplayer screen. The wrist menu does not have it.
  - *Friendly fire*: whether teammates can hurt each other. The host decides, and everybody sees a 10-second countdown first.
    Other squads in a raid always can, and blunt hits still wake a downed teammate.
  - In a run, items, holsters and backpacks are always shared.
- **Who may use your things** — A panel beside your vendo. Choose **No one**, **Friends** or **Anyone** for each of these in the Hub: your
  stash, items you drop, your upgrades, your spawner and your holsters. Everybody can read it, and only you can change it.
  **Friends** is the default, so [add each other](#friends) first.
- **A station for each player** — The landing in front of the facility machine reaches over the train tracks, with
  12 places for an inventory and a vendo side by side. They are dark until a player joins, then show the player's name. Everybody can
  look at the stash and the upgrades. If the owner allows it, take things out or put them in, buy upgrades or use the
  spawner. That uses the owner's resources. The stash by the mirror is always your own.
- **Vendos are the game's own** — A friend's vendo has the same screens, shelf and recycler as yours, with their resources,
  upgrades and items on it. What you recycle there goes to them. Only ChipR is left out: upload blueprints at your own.
- **Smoother over the internet** — Other players and enemies move evenly when the connection does not. When a guest
  shoots a moving enemy, the shot counts for where the guest saw it, up to half a second back.
- **Shared upgrades** — Everybody plays with the best level that anyone in the room has of each base upgrade. Each save
  keeps its own levels. In a raid the machines go by the best recycler upgrade in your own squad. When the others leave, items on stash pages you do not own can still be taken out.
- **Countdown** — When the host starts a level from the Hub, everybody sees 10 seconds count down first. Everybody starts with full health.
- **No pausing** — In a room, the menu opens while the game keeps running, and you keep
  what you hold. Free a hand to point at the menu.
- **Letting go** — A guest's gun, magazine, attachment or melee weapon falls and spins as
  in the normal game, and the guest can catch it again.
- **Fighting** — A guest's punches and melee weapons hit enemies, and leaning on an enemy
  pushes it.
- **Between levels** — Everybody stays at the scoreboard until the host presses **Continue**, which counts
  down from 5 for all of you. Walk around, talk and read everybody's scoreboard. Anyone can save and
  leave there while the others go on. If the host leaves, a guest can continue alone. The scoreboard at the end of a
  run or raid works the same way: **Continue** takes everybody to the Hub, **Save and quit** goes to the menu.
  Everybody has their own kills and damage on it.
- **Bodies** — Players bump into each other. A downed player sees their own body on the ground.
- **Carrying and waking** — Grab a downed teammate as you would an enemy, with one hand or both, to drag, lift or throw them. Blunt hits wake
  them: a few swings with a hammer or a gun, or more with your fists. Blades do not help.
  They have 60 seconds, and wake with 1 HP.
- **Dropping** — Going down makes you drop what is in your hands. An item strapped to a holster
  stays on the ground too, until you are back up.
- **The guide** — Someone in a black shirt stands beside the Hub's machine, across from the
  multiplayer screen. Wave at them and pick what to say. **How do I revive my friends?** is a lesson: they
  knock themselves out, and you beat them awake. Say **Nice shirt** and they take it off and offer it to you.
  Its back shows *Saint Michael* by Martin Schongauer (1400s), made from the Metropolitan Museum of Art's
  public domain scan. Everybody in the room sees the same lesson. He speaks with a recorded voice.
  Shoot, stab or beat him for no reason and he runs, jumps over a railing and hides for a while. Hits leave holes, dents and
  mustard on him that heal after a minute. Nothing can kill him. His hands are solid: slap them, push them aside,
  or close your hand on one to hold it and pull him along.
- **Wounds** — Everybody sees the same holes, dents, cuts and mustard on enemies, also who joins later.
- **Your own clothes** — Put `front.png` and `back.png` in `BepInEx/config/RETUBED Co-op/My clothes`
  and your shirt shows them to everybody, and to you in a mirror. The folder has templates to draw
  on and a short guide. A screen right of the Hub's mirror explains it, opens the folder and hands out
  your shirt. Changes show within seconds. The pictures also go on your chest rig and
  backpack. Optional `rig.png` and `backpack.png` replace them there.
- **Name tags** — Teammates have their name in green near the top of their head. Turn it off in the
  options or on the wrist menu's **Co-op** tab.
- **Going prone** — Get low and your body lies down. Roll on your side or back to reach your gear.
- **Other people's clothes** — Everybody's own clothes show from the start, also those of strangers in
  public rooms. On the wrist menu's **Co-op** tab, put one player in the default
  outfit, hide all custom clothes, or stop outfits from showing on rigs and backpacks. It
  only changes what you see.
- **Blueprints** — A blueprint that anybody uploads goes into everybody's save. **Share my blueprints**
  beside the upload button gives the others all the blueprints you have.
- **Wounds** — Hits leave damage marks on a teammate's body. A guest also sees them on the
  figure in their wrist menu. The marks fade as health comes back and are gone at full health.
- **Sounds** — A guest hears enemies talk and get hit, impacts and the host's handling sounds. The
  host hears the guest's shots, reloads, grabs and impacts. Menu sounds stay private.
- **Guns** — Your friend's gun shows the game's muzzle flash and its moving slide or bolt.
- **Arrivals** — The respawner squeezes the other player out feet first, with its burst and
  sound, when they join and at each new level.
- **Footsteps** — You hear other players and enemies move. Players' lower bodies hop along like the
  game's characters. Their heads stay where they really are.
- **Items** — Take items from your friend's hands, holsters and body. A held item is solid
  to the other player's items.
- **Shared guns** — You can both hold one gun and work its slide, magazine and grips. Both of
  you steer the aim. Grab the spot your friend holds, or pull hard, and they lose their grip.
- **Distant gunfire** — Shots, turrets and explosions fade and get dull behind walls, and carry much farther than in the game:
  rifles, shotguns and explosions to 700 m, pistols and submachine guns to 350 m, turrets to 250 m, pocket pistols and .22s
  to 150 m, silenced guns to 60 m. At the end they are only just there. What nobody can hear is not played or sent.
  It works alone too.
- **Voice** — Talk to other players. Voices carry far, down to 1% at 700 m, and are muffled behind walls
  and closed doors. The wrist menu's Co-op tab sets your microphone and each
  player's volume. Heads jerk around while people talk. See [Proximity voice](#proximity-voice).
- **Your own body** (off at first) — Turn it on in the options. Then you see yourself when you look down, in what you wear.
- **Recorded voices** — The guide and every member of the bot squads can have their own voice.
  Record lines in the [voice booth](https://lionmanofgod.github.io/RETUBED-Coop/voices/). The
  [list](docs/Voice-lines.md) has every moment. Recordings go in
  `BepInEx/config/RETUBED Co-op/Voices`.
- **Knockback** (off at first) — Turn it on in the options. Then punches and melee weapons knock you back, from other players and from
  enemies. A push with your hands moves another player who has it on. A comfort vignette can go with it.
- **Heavy punches on enemies** (off at first) — Turn it on in the options. Then hands and blunt weapons push enemies back and
  hurt them more the harder you hit, and a hard blow
  knocks them down. In a room the host's setting counts.
- **Melee between players** — Punches, blades and blows with a gun hurt the other player.
  The harder the blow, the more it hurts. A stab hurts most. Turn off **Melee hurts you** in the options to stop it.
- **Options** — ConfiguR, the game's options screen, has a **Co-op** page for melee damage,
  knockback, the comfort vignette, clothes, bot squads and the microphone. Each player sets their own.
- **Packs** — A guest can grab a dropped pack by any part of it. A guest can also pull a pack or
  hat off an enemy where the game allows that.
- **Base upgrades** — A guest gets the host's recycler efficiency and shop discount. If the host's
  stash upgrade is higher, the guest's own save is raised to that level and keeps it. A
  higher guest level stays as it is.
- **Buying** — Scan a box where it stands on the shelf, then pull its zip strip, as in solo.
- **Ammo terminal** — Everybody uses the same machine that fills magazines, and sees its levers move.
- **Pouches** — You see the other player's pouches and the loose rounds in them or in a hand.
- **Hands** — Empty hands stop at the other player's hands and body, so you can high-five.
- **Enemy melee weapons** — A guest sees the knives, bats and shields that enemies hold.
- **Health regeneration** — With [Hit Feedback & Regen](https://github.com/LionManOfGod/RETUBED-HitFeedback)
  1.2.0 on the host's PC, the host's rate heals everybody
  up to the host's limit, 20% of full health unless changed. In a raid it is always 20%, with or without that mod.
- **Hub characters** — They move as they do in the host's game, and a guest's punches reach
  them. Each player still talks and trades with them alone.

[Support LionManOfGod on Ko-fi](https://ko-fi.com/lionmanofgod) · [Test results](docs/Test-history.md) · [Known gaps](docs/Remaining-work.md) · [Facility Shuffle](https://github.com/LionManOfGod/RETUBED-FacilityShuffle)

## Quick start for two players

### 1. Install on both PCs

Download the zip from [Releases](https://github.com/LionManOfGod/RETUBED-Coop/releases)
and add it through the launcher's mod list on both PCs, press **Play**, pick a save and continue at step 2. The steps
below build the mod from source and start the separate lab profile.

Each player needs a working Windows installation of RETUBED with BepInEx 5
enabled, PowerShell 7 and the same revision of this mod. Close the game
before building or launching. This repository contains source code.
The game and its assets are separate.

Choose **Code → Download ZIP** on GitHub. Extract the folder containing
this README, `scripts` and `src` into your game's `ModDev` folder and name
it `RETUBED-Coop`. If you already use Git, you can clone the repository
into that location instead. Keep your existing `build/lab` folder when updating.

Open PowerShell 7. Adjust the path if you installed RETUBED elsewhere.

```powershell
Set-Location 'C:\RETUBED\ModDev\RETUBED-Coop'
.\scripts\Build.ps1
.\scripts\Start-Hub.ps1
```

The build downloads and verifies the voice codec on first use. Rebuild
on both PCs after updating. For later sessions, run just the first and
last commands. Keep the PowerShell window open while playing.

### 2. Choose a connection

At the multiplayer screen beside the central respawner, point with the
right controller tip and squeeze the trigger. Release between selections.

The station uses the internet by default. If Epic does not answer it uses Tailscale when that is installed
and connected, and LAN otherwise. **Network** changes it, and your choice is remembered.

- **Internet (recommended)** — Nothing to install or sign in to, and no router settings. **Host** asks who can join.
  **Public** puts the room in everybody's server browser under your name. **Friends** shows it only to people you added.
  **Private** gives a 12-digit code.
  **Join** opens the server browser, with the players and what they are doing. **Code** there joins a private room.
  In a public room the voices of others start off. Turn them on per player on the wrist menu's
  Co-op tab, where the host can also remove a player.

- **Same trusted LAN** — Select **Network → Use LAN** on both stations. The room code is six digits.
- **Tailscale (backup)** — Only for when Epic does not work. Both PCs need the Tailscale app. See
  [how to set it up](#private-internet-rooms-with-tailscale).

Only play with people you trust. Keep private codes private. Do not forward game ports on your router.

### 3. Host and join

1. **Host** — Select **Host** and send your friend the code privately.
2. **Guest** — Select **Join**, enter every digit including leading zeros
   and select **Join** again.
3. **Together** — Wait for the guest to emerge from the respawner. The
   host can then start the campaign. If the host disconnects, the room closes.

**Troubleshooting.** The screen shows which network it uses. If it says **LAN** or **TAILSCALE** and you want to play over
the internet, choose **Network → Use the internet**. For a
version mismatch, compare game versions and the version of this mod. A separate
[Facility Shuffle](#facility-shuffle) must be the version named there.

[Voice settings](#proximity-voice) · [Campaign accounts](#campaign-accounts) · [Two-PC test checklist](#two-pc-headset-check)

## Run a server

A second PC can keep a room open while nobody plays on it. It needs RETUBED and this mod, no headset, and a PC that can run
the game. Up to three players can join. Use another PC than the one you play on.

1. In the RETUBED launcher, set **Headset** to **Without a headset** and start the game.
2. The window at the top left has the room's name, who can join (anyone, friends on that PC's list, or whoever has the code) and
   **Start automatically next time**. Click **Start server**. The game goes to
   the Hub and opens the room.
3. Join from another PC like any other room. The list shows it as a server.

There is nothing to install beside the mod, and the server runs only while the game does. While it runs:

- **Network use** — The room stays open until you click **Stop server** or close the game, and opens again by itself after a lost
  connection. If anyone can join, strangers can too. It sends what any host sends, except a voice of its own. See [what the mod sends](#what-the-mod-sends).
- **Levels** — Anyone in the room can pick a level, range or raid and pull the lever. The countdown gives the others time to
  pull it again and call it off. At the scoreboard anyone can continue. After a minute the server does it.
- **Host settings** — A page of the window has friendly fire, the difficulty and how often bot squads appear. They also work while
  the server runs.
- **Mods** — Another page shows which mods are on and has switches for the ones inside this mod. Turn other mods on in the
  launcher. With **Players need the same mods** on, whoever lacks one of the server's mods, or has another version, is sent back to the Hub and
  told what to get. Get them with the launcher's **Mod browser**. Mods that
  only change things for their own player, such as Shoulder Tweaks, do not count. Internet rooms with mods say **modded** in the room list. The server sends the names and
  versions of its mods to the players in the room.
- **The server is no player** — Nobody sees it, enemies ignore it, it takes no squad and it counts for no wipe. It draws and plays nothing.
- **An empty level** — When the last player has left, the server is back in the Hub after about a minute.
- **The Hub's shops** come from the server PC's own save. Your money, gear and progress stay in your own save.
- **Not there yet** — Several rooms on one PC, bans and admin commands. **PvP online** raids do not work from a server.

## Host difficulty

Only the host can change player damage received, enemy damage received
and power-up duration in ConfiguR. Guests see the room values on disabled
sliders marked **(Host)**. Changes apply during play. Game modes with
fixed difficulty use the host's active mode rules. Disconnecting returns
guests to their own preferences. Other personal settings remain editable.

## Run the lab

Use PowerShell from the repository root. Standalone tests need the .NET 10 SDK.
The plugin build needs an installed Windows RETUBED port with BepInEx 5 enabled.
Set `RETUBED_ROOT` if this checkout is outside the installation's ModDev folder.

```powershell
./scripts/Get-Codec.ps1
dotnet run --project tests -c Release
./scripts/Build.ps1
./scripts/Start-Hub.ps1 -Smoke
./scripts/Start-Hub.ps1 -Pair
```

Get-Codec downloads the pinned Concentus 1.1.6 NuGet package on first use
and verifies its SHA-256 hash. Build also runs this step. The codec stays in
the ignored build directory. See the [Concentus project](https://github.com/lostromb/concentus)
for the source and license.

Room discovery checks the game and plugin module IDs. Run
`./tests/BuildCompatibility.ps1` to check that identical sources built in
different folders with LF and CRLF produce identical DLLs on this installation.

Close the game before each launch. Smoke runs one desktop game and a simulated
peer. Pair runs two desktop games with independent profiles, loader directories
and logs. Both tests interrupt tracking and check recovery. Plain Pair also
compares location and danger ping coordinates and waits for expiry. Look for
`pings.png` in each client's newest profile folder. Desktop probes
exercise native AI registration and team filtering on the host.
Inspect the BepInEx logs and game summaries under `build/lab` for exceptions.

## Player appearance

Teammates use the Hub mirror's body mesh. Each player sends their worn
outfit, headgear, face and ear items, chest rig, belt, backpack, gloves
and visible pocket contents. Mirror clothing details that hide beneath
other gear follow the wearer’s occupied slots. Both glove rigs follow the wearer's hand
and finger poses. Guests use the game’s grip poses for supported shared
pistols and magazines. Squeezing the trigger moves the index finger on
both the guest’s hand and the teammate’s view. If one glove slot is occupied, both hands use that
glove as they do in the game. An occupied native holster displays its
item until the owner draws it. Teammates also see rigid personal items such
as spare magazines in either hand. These visuals grant no access to another
player's pockets. Guests can stow shared items in equipped belt and chest rig
pockets. The host uses each pocket's current position, orientation, size
and occupancy. A personal item taking the same pocket drops the shared
item. Removing a rig releases its shared contents. These items remain
under host control and stay separate from personal inventory.
Local pocket guides stay hidden. The Rookie belt provides pocket locations
without a separate visible belt mesh on its worn model.

Each appearance update carries up to 24 visible pocket items plus 24
magazines and attachments combined. Large updates use two packets.
If one is lost, teammates keep seeing the previous loadout until the
next complete update.

The desktop appearance trial uses `$env:RETUBED_COOP_TRIAL_LOOK = '1'`
with `./scripts/Start-Hub.ps1 -Pair -Combat`. Each disposable profile
receives an `avatar.png` portrait of the other player. After both portraits,
the guest changes outfits, removes the hat and gloves, and draws the pistol.
The host checks the new outfit, default hands, retained belt, empty holster
and the magazine and suppressor on the gun. It also checks the spare
magazine in the guest’s left hand.

## Multiplayer station

On each PC, launch `./scripts/Start-Hub.ps1` with matching builds. The
isolated Hub starts offline. Find the multiplayer screen beside the
central respawner. Point at a button and pull the trigger. In a room it shows the code, the players and **Disconnect**. The game's own
levers start everything: the facility's for campaign and raids, the range machines' for ranges and sandboxes.

For a trusted LAN, leave the station in **LAN** mode.

1. Choose **Host** and share the six-digit code with friends.
2. Friends choose **Join**, enter that code, then select **Join** again.
   Back deletes a digit or closes the empty keypad. Once admitted, each
   guest emerges from the central respawner.
3. Choose **Disconnect** to leave the room. If the host disconnects,
   the room closes. The menu stays available for another session.

The station uses campaign mode, with a private stash beside the menu.
It needs IPv4 broadcast on the same LAN and UDP ports 28761 and 28762.
Room codes are plaintext and provide no authentication. Keep these
ports off the public internet. Explicit bind and host launch options
below still allow direct connections without discovery.

See the [work and test plan](docs/Test-plan.md) for grouped checks and the [remaining work](docs/Remaining-work.md) for release requirements.

### Extra mods

Five more mods by LionManOfGod are inside this one. All are **off** until you turn them on. Each has its own page in the
game's options with a switch: **Shuffle: Options**, **Sprint Bob**, **Health regen**, **Quiet Facility** and **Dispenser ammo**.
None needs a restart. Facility Shuffle applies to the next level, and its map order to the next run.

| Extra | What it does |
| --- | --- |
| [Facility Shuffle](https://github.com/LionManOfGod/RETUBED-FacilityShuffle) 1.17.1 | Shuffles the facility's maps and sets level sizes, enemies and loot |
| [Sprint Bob](https://github.com/LionManOfGod/RETUBED-SprintBob) 1.10.2 | Bob your head to run up to 7 m/s. The stick does not sprint while it is on |
| [Hit Feedback & Regen](https://github.com/LionManOfGod/RETUBED-HitFeedback) 1.3.1 | Hits sound as hard as they are, health comes back slowly |
| [Quiet Facility](https://github.com/LionManOfGod/RETUBED-QuietFacility) 1.3.0 | Music only plays when enemies are after you |
| [Conventional Dispenser Ammo](https://github.com/LionManOfGod/RETUBED-ConventionalDispenserAmmo) 1.2.0 | Ammo dispensers give conventional rounds: off, standard (.22s only) or everything |

- In a room the host's choice counts for Facility Shuffle and healing. The others are each player's own.
- If you already have one of them installed, the installed one is used, and it is on by default.
  If a separate Facility Shuffle is another version, the built-in one takes its place, so everybody can still join.
- They are the files of those mods' own releases. `scripts/Get-Mods.ps1` downloads them and checks their hashes.

### Facility Shuffle

[Facility Shuffle](https://github.com/LionManOfGod/RETUBED-FacilityShuffle) changes
the facility order each run and adds better loot chances. It is built in, and also a separate download.

The host turns it on or off for the whole room. Guests need nothing. If somebody has another version of the separate mod,
the built-in one is used instead.

The host's Facility Shuffle options, level sizes and enemy settings apply to
everyone. A resumed run keeps its map order even if the host has since changed
that option.

The host also supplies the starting blueprints on matching field vending
chips. A station with different occupied sockets, apps or player-installed
chips is outside this repair. XP and personal uploads stay separate.

To test a guest restart against an unlocked host variant, use
`./tests/ShuffledGuestRestart.ps1 -CompletedProfile <guid>` with the
profile ID from a successful six-stage desktop run. The test copies only
the host history and tasks into an isolated slot and starts a fresh guest.
Add `-SecondFacility` to test a fresh guest process in shuffled Habs.

### Rejoin a running campaign

If a guest's game closes, relaunch with the same build, profile and network
mode and choose **Rejoin level** at the central respawner. The host must
still be playing the same level. The station waits up to 15 seconds for
a response. If the host is unavailable, check the connection and retry.
During a campaign, a guest sees **Reconnecting to host** after three
seconds without host tracking. Leave the game open for automatic
recovery. Wait before moving gear. If contact has not resumed after
60 seconds, the guest returns to the Hub and keeps the rejoin ticket.
The host must still be running that level to accept the ticket.

The host keeps the disconnected avatar in place until the level changes.
After 30 seconds, supported gear drops into the shared level. Rejoining
restores the guest's position, health and supported gear still retained
by the host. Unfinished private grid transfers return to the level when
the guest restarts. Completed deposits remain private. Missing snapshots,
unsupported items and interrupted purchases may still lose state.

The latest facility ticket expires after 24 hours. It contains an
unencrypted session key. Keep `build/lab/coop/guest.ticket` private and
exclude it from backups, shared logs and support bundles. Delete it
while the game is closed to forget the previous level.

With the game closed, run these commands from the co-op project directory.
Save each export in a private folder outside the checkout. The examples use your home folder and a unique name for each run.

```powershell
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$backup = Join-Path $HOME "private-backup-$stamp.zip"
./scripts/Export-Coop.ps1 -Mode Backup -Destination $backup
(Get-FileHash -LiteralPath $backup -Algorithm SHA256).Hash
./scripts/Export-Coop.ps1 -Mode Support -Destination (Join-Path $HOME "support-$stamp.zip")
```

Keep the backup private. It includes accounts and campaign saves. The support
archive contains event counts from up to three recent logs. Both skip return
tickets. Configure any separate backup service to exclude `guest.ticket*`.

### Upgrade and rollback

Close the game on both PCs. Each player should export their own backup,
record its SHA-256 and keep their current checkout intact. Note which
build and campaign slot you used. A backup includes your private player
identity. Giving it to another player would copy that identity.

Build the new version in a fresh checkout on each PC. Before launching,
run this from the new checkout with the path and hash saved above.

```powershell
$backup = Read-Host 'Path to your private backup ZIP'
$hash = Read-Host 'SHA-256 recorded at export'
./scripts/Restore-Coop.ps1 -Backup $backup -ExpectedSha256 $hash
```

Use only your own trusted exports. The script stages up to 100,000 files
and 2 GiB of uncompressed data. It requires a nonempty 16-byte player ID
and refuses an existing `build/lab/coop` directory, even an empty one.
It restores all slots together. It excludes live rejoin access. Start a
new room with both PCs on the same build and verify your balances, gear,
stash and campaign progress before retiring the previous checkout.

To roll back, close both games and return to the previous checkouts
together. If those are unavailable, build the original revision in
fresh folders and restore the corresponding pre-upgrade backups.
This returns progress to the backup date. Keep newer saves separately.
Keep any `.account.deposit` and `.account.extract` files with their slot.
They can hold an unfinished guest extraction. Preserve `.account.new`
for pending cash deposits too. Back up the complete slot with both games
closed. Reopen it with the same build and reconnect affected guests to
finish recovery before moving progress. Older builds cannot read a pending DEP2 decision.
The restore script does not convert save formats or validate individual
game records. To play solo, close the lab and use the normal game launcher.

## Private internet rooms with Tailscale

**This is the backup.** The internet rooms through Epic need none of it. Use Tailscale only when Epic is down or blocked.

Each player needs the Windows [Tailscale client](https://tailscale.com/download/windows)
and a matching mod build. Use a private network for trusted friends.
Review [access rules](https://tailscale.com/docs/reference/examples/grants)
before inviting anyone. New networks can allow access beyond the game.
Limit access to the hosting PC on UDP 28761 and 28762. Do not forward
these ports on your router. With separate personal networks, use
[Tailscale machine sharing](https://tailscale.com/docs/features/sharing) to share each
gaming PC with the other player and accept both invitations. Sharing can allow
access to other services on that PC.

1. On **both PCs**, start `./scripts/Start-Hub.ps1` and choose **Network**
   at the respawner before hosting or joining.
2. Choose **Get Tailscale** to open its Windows download page. Choose **Open Tailscale** if installed. If the browser does not open, use
   the [Windows download page](https://tailscale.com/download/windows)
   directly. If the app does not start, open it from Windows. Finish
   installation and sign in outside the game.
3. Once both PCs can see each other in Tailscale, check that both stations
   show **TAILSCALE**. If one does not, select **Use Tailscale** there.
4. The host selects **Host**. Guests select **Join** and choose the host's
   PC from the list of open rooms.

### Open rooms

With Tailscale installed, **Join** lists rooms open on PCs already in your
Tailscale network or shared with you, even if your own station is in LAN mode.
Each row shows the host's Tailscale PC name and player count. A room
appears while its host is in the Hub on Tailscale and
a free place. **Other version** means the host has a different game or mod build.

The list shows three rooms. For any other, choose **Enter code** and type
the host's 12 digits, including leading zeros. Use a six-digit code in LAN
mode. LAN rooms and hosts older than 0.3.0 are not listed.

Anyone Tailscale lets reach your PC on these ports can see and join your
room without the code. While the list is open, the mod sends a small
request to each PC in your Tailscale list.

To refresh the device list after a friend connects, choose **Network**
then **Use Tailscale** again while offline. Choose **Back** to leave
setup without switching, or **Use LAN** for six-digit LAN rooms.
If already in a room, disconnect first. Players already connected to
Tailscale can still start with `./scripts/Start-Hub.ps1 -Tailscale`.

If no PCs appear, check both invitations and both Windows tray icons, then
choose **Use Tailscale** again.

The code includes the host's private address and a room selector.
If the station shows "Game or mod versions differ", check that everyone
uses the same game and co-op builds. This applies to LAN rooms too.
Older hosts may show up as unreachable instead.

Tailscale decides which PCs can reach yours. The mod does not ask the host to
approve each player. A direct connection is preferable for VR latency.
See [connection types](https://tailscale.com/docs/reference/connection-types)
to check whether traffic uses a relay. The normal LAN mode still uses
six digits and requires no Tailscale installation.

For a local check, run `./tests/Tailnet.ps1`. To simulate private rooms
on loopback, set `RETUBED_COOP_TRIAL_MENU=1` and
`RETUBED_COOP_TRIAL_PRIVATE=1` with `-Pair -Campaign`. This checks
the keypad and unicast join path without connecting to a real VPN.

## Sandbox ranges

The host picks a place on the Hub's challenge or sandbox machine and pulls its lever. The party travels
together. Any player can use **Return to Hub** on their wrist menu to
bring everyone back. There is no campaign scoreboard on this route.

Store campaign gear in your stash before leaving. Loose Hub items and
guest handoffs do not transfer to the range. Range pickups stay in
sandbox. Campaign wallets, stash access and extraction are disabled
during the visit. Host-spawned loose items use the shared grip system.
Guests can request items from the large range's gun and magazine
spawners. The host checks distance and the machine's item and limit.
Guest vending uses the local screen. The host dispenses shared items
even with its screen closed. The desktop test activates the guest
screen and presses the game's single-item and eight-round buttons.
It compares shared IDs on both clients and checks for local duplicates.
The host controls challenges on the current range. Guests follow the
host's native teleports to a firing bay, on restart and back to the
range lobby. Each guest looks for a clear spot beside the host and
uses the native spawn point if the area is too crowded. Guests receive
the host's clock, points and native result card. Each player dismisses
their own card. Co-op results skip solo leaderboards, medals, XP and
work orders.

Guests see up to 240 standard bullseyes, including moving and no-shoot
targets. The host simulates guest projectiles and scores impacts.
The two-client test moves a target, waits for it to settle, fires a
guest pistol and checks for 100 points on both screens. It also checks
standard and practical cards and failure handling with known inputs.
Practical courses share the host’s start panel, entrance barrier, paper hit zones,
steel movement and the host's result card. The host counts accepted
guest shots and checks each shooter's position for boundary penalties.
Players keep their range guns when a course resets. On a fixed-kit
course, the host and guest each get one chance to equip their local kit.
Occupied hands, noncosmetic slots, pockets or tethered gear skip the grant
for that player. The guest waits until arrival.
The large-range desktop test uses the first
onboarding course. The guest shoots a paper target moved into the
firing bay, waits for the A-zone glow, then teleports near the
original steel plate and shoots it. The host checks the native hit
and hinge response. Both peers check the fallen plate, two shots,
one A hit, one steel score and the result card. The guest then fires at
a three-gun spinner plate. Both peers check that the plate disappears,
the spinner rotates and the plate resets. The desktop test then runs
the native hold and release events on all 15 layouts. It checks the
barrier before and after release and compares visible target counts
between peers. Full VR runs and moving shots under network delay
still need verification.

To test the large range set `$env:RETUBED_COOP_TRIAL_SANDBOX = '1'`
and run `./scripts/Start-Hub.ps1 -Pair -Campaign`. Also set
`$env:RETUBED_COOP_RANGE = 'small'` to test the other range.
For the large range, also set `$env:RETUBED_COOP_TRIAL_KIT = '1'`
to check the first kit and subsequent gear preservation on both peers.
Clear the trial variables before running facility trials.

## Campaign entry

Run `./scripts/Start-Hub.ps1 -Pair -Campaign` to test two desktop clients.
For a trusted LAN test, add `-Campaign` to both launch commands below.
The host starts a campaign with the game's usual panel and grinder once
friends have joined. There is no ready check or late join. Anyone can use
an unlocked level handle to move the party together. The host checks the
specific grinder and door, then sends the chosen route to everyone. Where the
Hub exit is available, either player can use it to end the run and
return everyone through the extraction scoreboard. Finish sending
loot through your own extraction grid before leaving.

The host picks the kind of starting loadout on the campaign panel. Every guest
gets that kind, with their own roll of items. A paid loadout is charged to each
player from their own money. Pulling the lever reserves the price until the
party enters the facility. A guest who cannot pay gets the free starting
option. To test a paid start, have the host pick a paid loadout and use
`RETUBED_COOP_TRIAL_LOADOUT=1` with seed `-2000510018` in the paired
desktop campaign trial. It unlocks and funds an offer on both disposable profiles.

To extend the desktop trial through the next-level handle, set
`$env:RETUBED_COOP_TRIAL_NEXT = '1'` and
`$env:RETUBED_COOP_TRIAL_SEED = '-2000510018'` before launching the pair.
The trial checks locked-door rejection, then the guest pulls the unlocked
handle with a downed host. Both clients check the
host's recovery, a draw from the left hip and two loaded pistols with
suppressors, one in the right hand and one in the Operator Light chest rig.
To follow the main route for three facilities, keep the seed and
`RETUBED_COOP_TRIAL_NEXT=1` and add `RETUBED_COOP_TRIAL_CHAIN=1`.
The guest pulls the first handle, the host pulls the second, then the
guest returns the party to the Hub. The test compares saved and restored
item identities across both transitions and checks each player's stash
and health on return. Leave alternate routes off for this trial.

To test a shortcut, keep the seed and next-level settings above and set
`RETUBED_COOP_TRIAL_ALTERNATE=1`. Add `RETUBED_COOP_TRIAL_COIN_LOCK=1`
for two guest payments or `RETUBED_COOP_TRIAL_CARD=1` for a guest using
the shortcut's keycard reader. Both routes skip Offices and should take
the party straight from Upper Reach to Warehouses.

To test a guest taking the whole party back to the Hub, use the same seed
with `RETUBED_COOP_TRIAL_HUB_EXIT=1` and leave `RETUBED_COOP_TRIAL_NEXT` unset.

Both clients generate the first facility from the host's seed. Tracking
resumes after matching the campaign stages and generated map. This test
uses fresh disposable profiles. The host synchronizes door targets and locks.
Guests can use nearby unlocked open, close and toggle buttons by hand. The
desktop trial checks both animations, rejects an attempt while locked and
verifies the unlock. For a coin lock, hold a physical coin in the slot.
Players can contribute to the same balance. The host consumes each coin
and shares the balance and unlock state. The desktop campaign trial with
`RETUBED_COOP_TRIAL_COIN_LOCK=1` and seed `-2000510018` sets the first
lock to 100 for two guest deposits of 50. The host also checks that a
downed guest keeps the coin and leaves the lock balance unchanged.

Slide a keycard into a facility reader by hand, as in solo. It opens for
everybody. To exercise the older path where the card stays with the host, use `RETUBED_COOP_TRIAL_CARD=1` with seed `-2000510018`.
The test repeats the valid contact with the guest marked down before
allowing the standing guest to insert the card.
Objectives, extraction and later levels can diverge.

### Picking things up

This works in the Hub and in facilities. Everybody needs a version that can play together.

Everything you can carry works for a guest as it does solo: loot, guns,
magazines, accessories, packs, coins, capsules, grenades, bought boxes and
fuel cells. The real item moves to whoever picks it up, with everything inside
it. Use the game's own controls to fire, reload, attach parts, open a pack
or put things into holsters, pockets and bags. Point at an item up to 5 m
away to pull it to your hand. Let go of anything, including gear you brought
along, and everybody can pick it up.

If a player's game closes or loses the connection for good, the items in
their hands and bags go with them, as their own gear does. A keycard is put
back where they left, because the others may need it.

In the Hub, something the host owns stays theirs while you use it. Put it down
and it is in the room again. Store it, or take it into a run, and it is yours.
If you leave, it goes back to the host. A box you paid for is yours at once.

An unpaid shop box belongs to the shop until it is scanned. You can still pull
it off the shelf from a distance. Containers with lids cannot be picked up, as
in solo.

Crush a capsule as you do solo. A health capsule heals the holder over
time. A downed teammate still needs a revive. This also applies to
Ghost, Shield, Float, Quad Damage, Infinite Ammo, Muscle Meat, Slowmo and Cleanse. Ghost sets AI perception range for
the holder to zero. Shield reduces incoming co-op hitbox damage by 90%.
Float halves the holder's gravity. Cleanse clears the holder's active effects.
Infinite Ammo replaces the round fed after a shot from a supported
single-barrel self-loading firearm while the same player holds it.
Quad Damage follows the shooter at impact through the game’s ballistic damage checks.
Slowmo affects the whole facility, including movement, whether the host or
a guest consumes it. It ends on the game's own timer. Muscle Meat boosts the holder's
throws and melee attacks and changes their recoil. The host credits hits with a shared
melee weapon to the guest holding or throwing it. Pickup, storage, loss of
the thrower or the weapon coming to rest ends that credit.
For the desktop campaign trial use
`RETUBED_COOP_TRIAL_HEAL=1` for the trigger or
`RETUBED_COOP_TRIAL_HEAL=mouth` for eating, or `RETUBED_COOP_TRIAL_EFFECTS=1`
for Ghost, Shield, Float, Quad Damage, Muscle Meat, Infinite Ammo, Cleanse and Slowmo with seed `-2000510018`.

## Recyclers and extraction

The Hub inventory panel, resource balances and recycler stay local to
each player's isolated profile. In a facility, all recyclers draw from one
level pool of meat, metal and mustard. In a raid each squad has its own pool. The machine menus are local. Open
the recycler, drop shared objects into the chute and press recycle.
Dispensed packs appear on the shared shelf for anyone to take.

Each player controls their own pneumatic extraction grids and handles.
A guest places items in the grid by hand, as in solo. They go to that
guest's own inventory when the level ends and count toward the host's tasks.

An item that stays with the host while a guest holds it takes the older route:
hold it within 23 cm of an open grid's center for 0.55 seconds. Magazines preserve up to
200 rounds including their order and fired state. The item leaves
the shared world while stored. A full grid returns it to the level.

Pull an item out to make it visible and available to everyone again.
Keep gripping and move it clear of the grid before storing it again.
Use the local send lever to extract the contents for yourself.
The grid checks the size of the assembled weapon. Guest weapons need a
single barrel, at most one detachable magazine well and no internal
magazine. The host keeps the original while the grid displays a local
copy. Unsupported assemblies return to the level. The desktop weapon
trial uses RETUBED_COOP_TRIAL_GUN_GRID=1 and RETUBED_COOP_TRIAL_SEED=-2000510018
with the paired campaign test.
Set `RETUBED_COOP_TRIAL_GRID_GUARD=1` with the weapon trial to check
that local grid copies cannot fire or exchange magazines or attachments.
Use `./tests/OutfitLoss.ps1` separately to exercise lost equipment updates
during a guest disconnect.

Add `RETUBED_COOP_TRIAL_RECALL=1` to test recovery before the final draw.
Use `RETUBED_COOP_TRIAL_SAVE_RETRY=1` with the weapon test to lock the
guest's ordinary and alternate staging files for the first save attempt.

To test an exit during withdrawal, set
`RETUBED_COOP_TRIAL_GRID_LATE_DRAW=1` for a disposable
`./tests/FullCampaign.ps1 -AutoGrid` run. The guest draws its local preview
as the party leaves. The test checks that the preview is gone before
native travel and that the host credits the original only once.

The host confirms a guest extraction after saving it. If an I/O error
blocks the normal write, the host tries a separate recovery file. If
neither write commits, the host retries up to twice while the player
can still interact. If the player loses that right or all three attempts
fail, the original returns
to the shared level near the extractor. The guest log records the rejection.

The host keeps unextracted gear private for 30 seconds after the last
tracking update. After that, it returns to the level for anyone to pick
up. If the connection recovers, the guest's grid clears the stale copy.
Only extractions already accepted by the host stay in the guest's stash.

On a facility disconnect the avatar stays in place until the level changes.
After 30 seconds, supported equipment drops beside it. The host drops
backpack magazines, supported self-loading firearms and simple loot
such as small metal containers separately from the empty pack.
Each supported stack member drops separately. Pockets, backpack grids
and handheld stacks share a limit of 24 items. Untouched restored pickups
use any remaining slots. Only a current host-confirmed record can survive
another disconnect while the same host keeps the level open. Loose coins
stay physical until a player deposits them.
If a grid contains unsupported items, exceeds capacity or lacks a confirmed
snapshot, the pack stays private. The host can match early weapon data to
an outfit arriving up to half a second later. The host can recover up to two missing
personal item records from the same outfit update if the matching repair
packets arrive. The guest also sends a second copy of the outfit.
If both copies are lost but newer item records arrive, the host skips
the older loadout at the drop deadline and on restart. Three lost records
or two lost outfit copies can still leave items unconfirmed. A player who takes a
dropped weapon keeps it when its previous owner returns. On reconnect,
confirmed originals are
removed and any new contents of a dropped pack are released locally.

## Campaign accounts

The host can add `-CampaignSlot 2` to `-Campaign` to use a different set of
wallets, stashes, host work orders and campaign unlocks. Slots range from 1 to 99 and default to 1. Keep the
same host and slot to resume those accounts. Each PC keeps a local
`build/lab/coop/player.id` file. Use `./scripts/Export-Coop.ps1 -Mode Backup -Destination $backup`
before clearing build output so the private return ticket stays out of the archive. Smoke tests use disposable profiles instead.

Only use this prototype with trusted friends. Profile IDs travel directly
to the host in plaintext and do not authenticate players. The host saves
wallet changes and completed extractions separately for each player.
New runs start at the first facility. Solo saves stay separate.

**Interrupted travel.** If both games saved at the scoreboard before a
facility change, the host can launch with `-Campaign -ResumeCampaign` and
the same campaign slot. Invite the original players on their original
profiles. Guests join normally. Leave the stash and Hub gear alone and
start through the host's usual campaign lever. The saved run determines
the destination, equipment and health. Each PC restores its previous level
scores and route from its own checkpoint. Older checkpoints lack those
scores. The host pays no new loadout fee.

Recovery needs a matching local checkpoint on each PC. Starting a fresh
campaign retires the old host checkpoint. Once the new map is agreed,
the transition checkpoint is removed. This does not recover a game closed
mid-fight. Run `./tests/TravelRestart.ps1` after building to test the
scoreboard restart with two disposable desktop pairs. Add `-ThirdFacility`
to restart after two completed levels and extract to the Hub. Use
`-InterruptedPeer Guest` or `-InterruptedPeer Host` to test recovery when
one PC finished writing the checkpoint but did not finish renaming it.

For a shuffled desktop pair, run `./tests/FullCampaign.ps1 -FacilityShuffle`.
Use `./tests/TravelRestart.ps1 -FacilityShuffle -InterruptedPeer Host` to
check the first shuffled transition after a staged host save. Both require
the [optional local installation](#facility-shuffle). The unattended full campaign protects the stationary host from incoming damage after the first stage so it can reach each exit. Use combat trials to test damage.

To test automatic extraction without pulling the tube lever, run
`./tests/FullCampaign.ps1 -FacilityShuffle -Seed 313005737 -AutoGrid`.
Add `-VendoReplacement` to that command to check stock repair and simulated
chip replacement during the same shuffled campaign. The verifier checks
the first facility on both peers and uses the same logs for the full route.
To check private VendOS unlocks across a staged guest checkpoint, run
`./tests/TravelRestart.ps1 -FacilityShuffle -Uploads -InterruptedPeer Guest`.
Run each trial separately.

Run `./tests/FullCampaign.ps1` to follow the default exits from a fresh
Hub to the last facility. Add `-ResumeFixture <profile-guid>` to copy a
paired scoreboard checkpoint and test the remaining route. The script
compares both layouts at every stop, checks carried item IDs and verifies
the host reopened a single run history entry. Review exception warnings
separately. Scripted travel skips normal combat and story objectives.

**Campaign history.** The host's campaign panel reads completed runs from
`run-history.json` in the current co-op slot. Clearing the history there
affects that slot. Guest sessions do not write a second run history.
Individual level scores can differ between players. Task rewards still
pay the same amount to everyone eligible. Run `./tests/HistoryWipe.ps1` to
check that a wipe in slot 2 leaves slot 1's history untouched.

Use `./tests/RepeatCampaign.ps1 -CompletedProfile <profile-guid>` with
a six-facility desktop profile from `FullCampaign.ps1`. It copies both
co-op profiles, draws the previous extractions, then wipes in the first
facility. It checks both history entries, balances, stash contents, reward
ledgers, campaign flags and objective progress. The host selects the
facility variants even when the guest has different unlocks.

Use `-Extract` for a first-floor exit to the Hub. Add `-Reward` to any
second-run route to complete two scripted procedural assignments and one
story payout after returning. The test replays completions and compares
both accounts against the original profile. To check persistence, run
`./tests/ReopenRewards.ps1 -PaidProfile <second-campaign-guid>` with the
GUID printed by the reward test. It launches fresh processes on copies,
checks the remaining resources after spending and compares both accounts,
spending files, history and saved work-order progress.

Add `-Complete` to finish a second scripted campaign instead of wiping.
The test leaves each first-run extraction in place and adds a loaded
trial pistol in the second row. Both players draw from that row. The
test compares the original stash records byte for byte after Hub return.
Use `-Shortcut` for the second-run variant where the guest unlocks
the Warehouses exit with a keycard and skips Offices. Both modes use
copies of the same completed profile and seed `-2000510018`.

The host saves native work orders, objective counters and campaign flags to
`slot-N/WorkOrders.json.gz` every five seconds during active campaign play,
on departure and on disconnect. The previous snapshot uses the .bak suffix.
For a missing or detectably damaged work-order file the host validates
the backup before restoring it and preserves a damaged primary separately.
Older checkpoints start recording flags on the next save.
To verify unlock persistence on desktop,
run `./tests/CampaignProgress.ps1` after building. It launches two pairs
in sequence with fresh profiles, transferring only the host checkpoint.

Guests see the host's active work orders in their wrist menus in the Hub
and facilities. The list refreshes about once a second and includes
objectives, progress, help text and rewards in the host's language.
Reading these entries leaves the guest's saved history alone. Only the
host can abandon an order. Guest kills, pickup of shared items, capsule
use and confirmed pneumatic extractions count toward matching objectives.
For kills, guest pickups, capsule use, personal weapon shots and confirmed
pneumatic deposits, the host checks health, area and supported status
effects against the contributing player. Movement conditions use the
guest's reported controller state. Equipment conditions use their worn
items, and hand checks use their personal gear or a confirmed shared grip.
If a guest leaves, delayed actions from their old character cannot advance
tasks as the host. Worn-item checks wait for a complete current outfit.
Greeting a nearby NPC can advance the host's matching discovery task.
The host checks that the same NPC is available, close to the guest and
visible in front of them. Guests can accept eligible NPC assignments for
the party. Guests see the host's next available story when they open an
NPC conversation. An empty host list hides local story offers. The host
rechecks story progression at acceptance. The party sees the same
procedural offer for each NPC, including its objective targets and reward
description. The first acceptance starts the shared task. If a choice
expires or someone else accepts first, check the shared wrist list.
For item delivery tasks, face the NPC and extend a hand holding the
requested shared item. The host runs the NPC pickup and credits the
contributing guest. Full bags and personal-only gear are excluded.
Other dialogue choices remain local.

To test NPC discovery in the Hub, set `RETUBED_COOP_TRIAL_GREETING=1`
and `RETUBED_COOP_TRIAL_SEED=-2000510018` before running
`./scripts/Start-Hub.ps1 -Pair -Campaign`. Add
`RETUBED_COOP_TRIAL_ASSIGNMENT=1` for procedural acceptance or set it to
`story` to exercise Foremeat's first post-tutorial offer. The story trial
temporarily hides tutorial rows on the host only. The guest keeps the
fresh tutorial profile and must still see the host’s story.
Clear the trial variables afterward.

To test NPC deliveries, set `RETUBED_COOP_TRIAL_SEED=-2000510018` and
`RETUBED_COOP_TRIAL_GIVE=reward` before running
`./scripts/Start-Hub.ps1 -Pair -Campaign`. This Hub trial runs two
assignments with the same template, checks a guest handoff for each and
reopens both accounts to verify the rewards. Use `1` instead of `reward`
for the separate rejection and travel trial. Clear both variables afterward.

For the desktop attribution test, set `RETUBED_COOP_TRIAL_ACTOR=1`,
`RETUBED_COOP_TRIAL_HEAL=1` and `RETUBED_COOP_TRIAL_SEED=-2000510018`
before running `./scripts/Start-Hub.ps1 -Pair -Campaign`. Clear these
variables after the trial.

Each member gets the **full** task reward. In the Hub this includes the host
and connected guests with loaded profiles. In a facility it includes the
whole deployed party, even downed players and players who lose connection.
A disconnected guest keeps rewards earned until the party changes levels.
Joining later does not grant earlier rewards. The host rolls the loot once.
Every recipient gets the same saved items in their private stash, full cash
in their wallet, personal resources and XP. Resources beyond native storage
capacity wait for room. Keep each PC's `build/lab/coop/personal` folder
to preserve its spending history. Unsupported stash assemblies can still
be unavailable for withdrawal.

If an account is locked or its stash is full, that player's entire payment
waits for the next successful save. Make space in the stash if needed.
Other players still get paid. The host retries pending payments every five
seconds and when the slot reopens. Keep `work-order*.pending` files with
the host save, including those inside the slot's `host` folder.

If the Hub station reports a save failure, keep the host game open.
Check free disk space and write access to the campaign folder. If the
mod cannot save the reward in either location, it holds the original
items and recipients in memory. Nobody receives that reward until the
record is saved. Quitting while both locations are unavailable can lose
the unsaved reward.

Run `./tests/GuestRestart.ps1 -ParkedReward` to complete a generated task
while the guest is disconnected, then compare the reopened wallet and
reward totals against the host account.

Run `./tests/PayoutRestart.ps1` to block a guest save, restart both games
and verify recovery, duplicate suppression and a new assignment in desktop mode.
Add `-BlockJournal` to block the primary reward record as well.

To test equal rewards use `RETUBED_COOP_TRIAL_REWARD=1` with the paired
Hub exit trial (`RETUBED_COOP_TRIAL_HUB_EXIT=1`). It checks that the
procedural task ID, target counts and filters survive a checkpoint reload,
replays the assignment,
starts a fresh assignment from the same template and completes a story task
twice in the disposable host profile. It reloads both accounts and compares the exact item records and
the change in each player's money, XP and resources. On Hub return the
host also writes a separate test checkpoint containing a procedural
assignment, truncates the test primary and verifies backup recovery,
payout ID preservation and quarantine of the exact damaged bytes.
For a fresh campaign with the desktop attribution settings above, set
`RETUBED_COOP_TRIAL_HUB_EXIT=1` and `RETUBED_COOP_TRIAL_REWARD=1` too.
After clearing the trial variables, run
`./tests/ReopenRewards.ps1 -PaidProfile <campaign-guid> -CheckFacilityTasks`
to verify the two native facility tasks in the host checkpoint and both
players’ payment records after a fresh launch.

The lab scripts give each player a private stash panel in the Hub. Normal
**Play** does not show it. Hold a shared item
over Store for half a second to put it in your stash. Other players
see it disappear. Touch a row with your right controller tip and squeeze
the trigger to withdraw it beside your hand. Anyone can then grab it.
Use Previous and Next to browse. The panel accepts individual items
and shared firearms with an inserted magazine or mounted attachments.
The entire firearm takes one row. Loose multi-grabs and guest-only
native objects cannot be stored here.

**Party trading.** Touch Trade on the Hub stash, choose List item and
select your own stash row. Enter a price with the keypad or leave it
at zero to give the item away. Select List to publish one offer to
everyone in the room. Select your own offer and Remove to cancel it.
Select an offer to review its price, included parts, magazine counts and
chamber status. Use More to cycle through longer lists. Some saved
configurations have unavailable details. The review shows up to 28
entries and flags longer lists. Other stash rows stay private. Select Buy or Accept
to move the entire saved item into your private stash and pay the seller.
There is no loose pickup. The first accepted buyer gets the item.
Unsold listings expire on disconnect or level travel.

Run `./tests/Trade.ps1` for the desktop panel test or
`./tests/StoreRestart.ps1 -Trade` to stop the disposable host between
account writes and verify recovery in fresh processes. Keep the entire
co-op slot together when backing up or restoring a pending exchange.

Withdrawals remove the saved copy immediately. Put gear back before
leaving the Hub to keep it safe. Guests can bring shared gear by
holding it through the load. Keep gripping until the item reappears.
Shared gear in guest hip and rig pockets also travels between facilities.
Before loading, the host saves a recovery copy in each guest's private
stash. If a hand holds a tracked gun or shared item, a pocket stays occupied,
a rig pocket is missing or
the new pocket is too small, the host waits up to ten seconds before
leaving that item in the stash. If loading stops before an item is restored, reopen the same
campaign slot with the same profile to retrieve it. Each restored item
leaves the stash as soon as it enters the destination. Loose items stay
behind. The host uses the game's own equipment rules.
The desktop test uses disposable gear
and saves a panel image as `stash.png` in each test profile.

## Store checkout

When you connect through the Lobby, the host's co-op campaign determines
which rescued Hub merchants appear. Your own unlocks return on disconnect.
Put down shop items and close shop conversations before changing rooms.
If someone is holding a scanner during disconnect, the station waits for
release before accepting another connection.

In campaign co-op, the host supplies the stock and discounted prices.
Point the handheld reader at a box's barcode and pull the trigger, or hold
the box in front of the counter scanner. The reader sells a box where it
stands, as in solo. Whoever scans pays. Nobody else may be holding the
box. It stays closed after the sale. Pull its orange tag to open it, on
the shelf or in your other hand. The contents stay in the hand that held
the box, or drop where it stood, and other players can pick them up. If a sale fails, move the box away from the counter and
try again. Unpaid boxes cannot be stored or travel to another level. Lab
profiles still unbox at the counter.

Hub purchases save remaining stock in the host's co-op slot. Each shop
follows its native restock rule. Some refresh every visit, some after a
successful level or when sold out, and some never refresh. A wipe
preserves stock at shops that require a successful level. When the slot
has no stock record for a rescued merchant, the host generates that
shop's co-op inventory separately from the original shelves.
Disconnecting reveals the original solo boxes. If the host closes during
a Hub payment, reopening the slot refunds an unfinished debit. Completed
purchases stay charged. In lab profiles, uncollected Hub items return at their shop when
the slot reopens. Anyone can pick them up. Once picked up, stash them
before leaving to keep them across sessions. Collect outstanding items
before downgrading to a build without purchase recovery.

Use `RETUBED_COOP_TRIAL_STORE=1` for the fixed scanner or
`RETUBED_COOP_TRIAL_STORE=handheld` for the handheld scanner with
`./scripts/Start-Hub.ps1 -Pair -Campaign` and seed `-2000510018`.
The trial needs an open Hub store with paid stock. It uses a scripted
scanner pose, checks rejection with an empty wallet, then funds the
guest with the exact price. It simulates a fall and revival before debit,
checks the wallet and stock on a fresh scan, then completes the purchase.
It clears the spawned goods, reopens the slot,
restores the product once and compares the pickup on both clients.
It also reloads the host's saved stock and checks the original solo boxes.

`./tests/StoreRestart.ps1` starts two disposable pairs. It force-stops
the first lab host after a paid checkout and launches fresh processes
with copies of the co-op data. The guest checks the recovered public
pickup. The host attempts to grab it while the stock file is locked,
then retries after unlocking. The script compares the buyer's account
file before and after recovery. Use `-ResumeFixture <profile-guid>` with
a previous interrupted store fixture to repeat just the recovery phase.

For a shop that refreshes after a level, add `RETUBED_COOP_TRIAL_HUB_EXIT=1`
or `RETUBED_COOP_TRIAL_WIPE=1` to check stock on return.

## ATMs

Use `-Combat` on both clients or enter the campaign. Each player operates
the ATM menu locally. Keep holding the coin as it touches the slot. The
current holder gets the deposit, even if a teammate withdrew the coin.
Unheld coins receive no credit. Each withdrawal creates one shared physical
coin. Campaign wallets persist on the host. Uncollected Hub withdrawals
return at the same ATM when the host reopens the campaign slot. Anyone
can collect the coin. Pickup ends withdrawal recovery. A dropped coin is
ordinary loot. Losing it gives no refund and the ATM won't replace it.
Once the host records a deposit decision, a restart finishes crediting
the holder. A loose coin can still be lost if the host stops before that
decision. Back up the entire slot including pending files.
Standalone combat wallets start empty on each launch.

Run `./scripts/Start-Hub.ps1 -Bank` for a paired desktop test. Only the
trial funds a 50-unit host withdrawal. The guest takes that coin, deposits
it into their own account and withdraws it again.

`./tests/StoreRestart.ps1 -Cash` repeats the handoff in a disposable
campaign. It stops the test host after the guest withdrawal, starts
fresh processes and verifies recovery and pickup under a save lock.
Add `-Bundle` to leave one withdrawal from each wallet at the machine
and test the native two-coin grab. Run `./tests/StoreRestart.ps1 -Partial`
to test both deposits with a locked save between them. This uses a native
hand and scripted deposit timing. Run `./tests/StoreRestart.ps1 -Handoff`
to put a two-coin bundle against the physical slot, release the second
coin and let the guest deposit it. Each wallet should finish with 50.

For all three two-coin cases, run `./tests/CheckBundleRecovery.ps1` once.
It interrupts one disposable host and restores separate pairs for a locked
scoop, partial deposit and handoff. It compares solo saves before and after.
Skip the equivalent individual runs unless diagnosing a failure.

Run `./tests/StoreRestart.ps1 -Deposit` separately to lock a guest save
during a deposit and interrupt the disposable host after the retry saves
the credit, before coin removal. The fresh pair checks both wallets and
confirms that the deposited coin does not return. Use
`./tests/StoreRestart.ps1 -BeforeCredit` to interrupt the test after
the decision, before replacing the guest wallet. The test compares
the restored wallet with the exact staged file.

## Live enemy trial

```powershell
./scripts/Start-Hub.ps1 -Threat
./scripts/Start-Hub.ps1 -SwitchTargets
./scripts/Start-Hub.ps1 -Pair -Threat
./scripts/Start-Hub.ps1 -ReturnFire
./scripts/Start-Hub.ps1 -Revive
./scripts/Start-Hub.ps1 -Handoff
./scripts/Start-Hub.ps1 -Pistol
./scripts/Start-Hub.ps1 -Magazine
./scripts/Start-Hub.ps1 -Rifle
```

Threat mode spawns one hostile guard in a disposable desktop Hub. The guard
must visibly acquire the remote target and land multiple native projectile
hits. Pair mode offsets the guest's transmitted pose so the two desktop
players occupy distinct positions. It checks the guest's actual player health
against the host's final value after the burst. It also checks the guest's
rendered body, moving links, gun and flash. Look for `guest-view.png` and
`guest-view.side.png` under the latest `build/lab/PairGuest/profiles` directory.
Desktop tests run without sound. A single-process run uses a
simulated guest and checks its received health snapshot.

The single-process `-SwitchTargets` trial keeps the host alive through
crossfire, downs the simulated guest after two guard hits, then revives
and heals that guest and downs the host. It checks both visible target
changes and invalidation of the previous threat. The trial scripts life
changes and leaves the native guard's threat scores alone.

Set `$env:RETUBED_COOP_TRIAL_ARMOR = '1'` before `-ReturnFire` to equip
the guest with protective gear, compare coverage to native slots, and check
guard fire, melee contacts, a friendly-fire hand hit and live armor removal.
The same trial checks guest damage from a host blast and verifies that
cover, range and force-only explosions prevent overpressure damage.
Guests see and hear the game's own explosion. Only the host's copy hurts or
pushes anything. A plain burst stands in when a guest has not loaded that
explosion. Headset sound and appearance need playtesting.

ReturnFire launches two isolated desktop clients. After the guard lands two
hits, the test stops its attack. The guest sends a shot request with a gun
ID in the ammunition field. The host must acknowledge receipt without
creating a projectile or awarding credit. The pistol trial also sends an
incorrect suppressor claim before firing the genuine shot. It checks three
receipts for the pistol and two for buckshot.
The test compares the native and host projectile directions to within 0.00001
per axis and speeds to within 0.001 m/s. Set `$env:RETUBED_COOP_SUPPRESSED = '1'`
to attach the Magma45 suppressor for this test. Set `$env:RETUBED_COOP_BUCKSHOT = '1'`
to fire 00 buck from the Coach Gun’s second barrel instead. The test compares
all nine pellet directions and speeds. The host checks that one discharge
credited to the guest caused damage and advanced a disposable native
shooting objective exactly once, including for the nine-pellet shell.
The host tests a health condition unique to the guest on that event.
The host also checks the guest pistol appears in its AI targeting state and
clears when holstered. The guest checks its receipt and the guard's replicated
damage state. The scripted shot and guard are confined to desktop tests.

Revive runs a separate desktop pair with scripted head and hand poses. It checks
lethal damage to the host, a guest rescue, a guest crossing a temporary death plane,
a host rescue, both by dragging the body and hitting it with a hammer, and a squad wipe triggered by setting host health directly to zero.
Each client checks that going down releases a held magazine, blocks another
grab, clears movement and teleport input, and allows pickup after revival.
The guest checks landing selection on a moving test platform, including
a blocked spot and a missing floor.

## Shared items and firearms

With `-Combat` on both PCs, the host can pick up and drop a melee item
or a single-barrel self-loading firearm. A guest can hold grip within
25 cm of its center to lift it. Release grip to put it down or throw it.
The host simulates the physical object. Prepare the firearm on the host
before handing it over. Shared self-loading firearms use the game's
main grip for each hand. Loose magazines use their first defined grip.
If the game supplies an invalid palm pose, wrist grips use the controller
center. After the host confirms a grab, the guest renders it against the local
controller between updates. Release the trigger after pickup, then squeeze
to fire. The native chamber, magazine and selector remain on the host.

To brace a shared pistol with a native support grip, squeeze your empty
hand around the grip below the slide. Either hand can support the other.
To switch hands, keep the support hand closed around the grip and
release the main hand. The support hand takes over aiming. If its
trigger was squeezed, release and squeeze again to fire. Release the
support grip first to pull the slide, pick up another item or holster
the pistol with the original hand.

On a shared rifle, squeeze an empty hand within 12 cm of the built-in
foregrip. Move that hand to aim while keeping the rear grip closed.
The nearest eligible grip stays selected until you let go. Release the
front grip to return to one-handed aim or switch grips. On the M4A1,
you can hold the handguard, the magazine well or a compatible mounted
foregrip. To install a loose shared foregrip, hold the rifle in one hand
and the grip in the other. Release both triggers, align the accessory
with a compatible rail, then squeeze the accessory hand's trigger.
Release the support hand and grip the installed accessory to aim.
For a shared Magma45 suppressor, align it with the threaded muzzle
and use the same trigger gesture. Holding the suppressor leaves aim
under the gun hand's control.
To remove either accessory, keep both grips closed and release
both triggers. Hold the support-hand trigger for half a second while
keeping the gun trigger released. The accessory stays in your support
hand. Release that hand to drop it for anyone to pick up.

To reload, hold a compatible shared magazine in the opposite hand.
Keep the gun trigger released. Bring the magazine center within 18 cm
of the well, then release and squeeze the magazine hand's trigger while
holding grip. The old magazine drops into the shared world. Release the
offhand grip before grabbing again. A locked bolt can feed an empty
chamber on insertion. To cycle a closed slide, release the gun trigger,
grip the slide with an empty opposite hand, pull straight back along
the gun and release. Keep the trigger released until the slide closes.
Once the slide is grabbed, nearby loose items wait until the next grip.

A guest works shared revolvers, bolt-action and break-action guns with the
empty opposite hand. Keep the gun trigger released.

- **Bolt** — Grip near the handle and pull back, then push forward.
- **Revolver or break-action** — Grip near the cylinder or breech once to open
  it and once more to close it. Fired cases drop out as it opens.
- **Loading** — Hold a loose round, stripper clip or speedloader within 22 cm of
  the open chamber, then squeeze that hand's trigger.

The hand controls above apply to shared guns in the Hub. In a facility a guest
gets the real gun and uses the game's own controls.

For shared lever grenades, hold the grenade in one hand, grip the ring
with the other and pull away at least 10 cm. Let go of the ring before
gripping a second pin. Release the grenade to throw it. A pulled grenade
cannot go into a guest holster. Dropping it or losing the connection
also releases the lever.

For the No. 69, grip the cap with your free hand and twist. You can
release and regrip it between turns. The cap stays where you left it.
After removal, the game uses the throw's movement and spin to release
the ribbon. A short drop can leave the grenade unarmed. Guests can also hold a
face button on the hand gripping the cap. Use secondary on the left hand
or primary on the right to unscrew it. The other button tightens it.

Set `$env:RETUBED_COOP_TRIAL_PIN = '1'` before `-Handoff` to run the M67
test, `'M84'` for the two-pin stun grenade, `'No69'` for physical cap
rotation or `'Buttons'` and `'RightButtons'` for button-only turning
with the left and right hand respectively. The cap tests cover
regripping, reversal, ribbon release and impact. Clear that variable
before running the other handoff tests.

The desktop trials use a scripted guest hand. Handoff passes a hammer,
Pistol switches hands twice with a live chamber and the receiving trigger
held down. It checks that the round stays chambered through both transfers,
fires one round after a fresh press and checks storage and draws from the
Rookie belt’s right holster and the Operator Light chest rig. The host checks
the guest health filter and a single objective increment. The magazine
feeds a second round. After taking the pistol back, the host fires it with
a host-only health condition and verifies one more increment. An unknown
shooter and dry fire must add nothing. The trial translates the native mount into the scripted
hand's space. The host checks the pocket origin within 1.5 cm and 2 degrees
and checks grip alignment in the right hand and on a left-hand draw
rotated 60 degrees. The host checks the rendered fingers against the
guest's transmitted poses and saves a close-up as `grip.png` in its
disposable profile. It also checks both support wrists against the native
grip within 1.5 cm and 4 degrees and saves `support.png`. Magazine checks the opposite hand's grip on the
loose magazine. It starts with a
closed slide, empty chamber and two rounds in a seated magazine. The guest
racks the slide beside a loose magazine. The host checks that the offhand
uses a native slide pose at full pull, saves `slide.png` and checks that
the glove releases before firing. The guest fires twice, then swaps in the
spare and fires a third time. The guest checks that native cartridge meshes
appear in loose and inserted magazines and the chamber, then disappear
as the rounds are spent. The Magazine trial also checks a
Magma45 suppressor through pickup, guest removal, reinstallation on the
threaded muzzle and host recovery.
Rifle uses the M4A1. The guest moves the foregrip through a 25-degree
turn, fires, releases the handguard, then turns 35 degrees the other
way using the magazine well. The guest turns 40 degrees using a K vertical
grip on the bottom rail. The guest removes the grip, drops it and picks
it up again, reinstalls it and aims through another 30 degrees. Both
clients check that the loose item disappears and the grip works again. The host checks both
wrists and saves `rifle.png`, `magwell.png`, `vertical.png` and `reinstalled.png`. Desktop shared firearm tests
cover the M1911A1 and M4A1. Custom charging handles, native inventory
integration and installation and removal of other accessories still need work.

## Teammate pings

Point an empty controller at the environment and double-tap its trigger
within 350 ms. Keep the hand clear of grabbable objects. The right hand
places a mint diamond for a location. The left places an orange warning
triangle for danger. If the ray misses, the marker appears 12 metres ahead.
A new ping replaces your previous one. Pings last six seconds and work
while downed. These gestures still need a headset check.

## Raids (early test)

Pick **Raid** on the facility's own screen, next to Campaign, Free Play and Daily Run, choose a mode and pull the lever.
One map joins parts of three facilities, with better loot deeper in. Players in other squads are enemies. Get out through any of three exits: a hidden one, one
opened by the boss's card, or one that unlocks slowly behind a loud alarm. Each player leaves on their own.
Whoever is out goes back to a Hub that all of you share, and the host leads it. When the host gets out or loses the connection, a player who is
still inside takes over: after a loading screen everybody inside goes on at the same spot with their gear. Enemies and loot are new then.
(This is for your own room, not for raids against strangers.)

- **PvE** — Your room is one squad against bots. Without a room, the lever opens one.
- **PvP online** — The lever looks for other players over the internet for 30 to 180 seconds. Bots take the places that
  nobody fills. If you host an internet room, everybody in it stays one squad. Pull the lever again to cancel. Strangers
  start muted, and leave when the raid ends.
  When two rooms of friends find each other, the smaller one moves to the other for that raid as one squad, then goes back
  to a room of its own.
- **PvP in your room** — The players in your room fight each other, in pairs or each alone, with or without bots.
- **Mods in PvP online** — Only this author's mods may be on. The screen names the others, and you turn them off in the
  launcher. Sprint Bob's extra speed is off during such a raid.
- **Cheating** — The host keeps everybody's health, limits how fast guests shoot and puts out guests who cross the map in no
  time. This stops simple cheats. Nothing stops a host who cheats, or somebody who changed this mod or their save.
- **Rules** — Enemies are on Normal. Damage to players is 35%, with full damage for shots to the
  head by other players. Health comes back at 1% a second, up to 20%. Loot is a whole run in short, whichever maps come up: the first section is like
  levels 1 and 2, the second like level 3, the last like levels 4 and 5. Terminals give frangible rounds,
  except for small derringers.
- **Bots** — All five squads of bots are in every raid. The first ones start where no player does, the others deeper in the map. They all walk around, also far away from everybody. They carry real guns with that gun's own fire rate, bullet speed, magazine and sound, and drop them when they fall.
  Each one has his own stats, guns, gear and words. Learn who is who: Timmy 4 hears everything and panics, Warden 2 is slow to notice but
  aims well, and Breaker 3 is hard to stop.
  Breaker 1 drops a live grenade when he dies, Breaker 2 throws grenades and Breaker 3 has a big gun in each hand.
  Every enemy runs from a live grenade.
  - *Timmies*: three or four in yellow shirts. Full-auto, terrible aim, easily scared. They get lost, and run to a friend when hurt, shooting wildly behind them.
  - *Wardens*: three. Slow, quiet, short aimed bursts. They guard a place, and hunt whoever they spot.
  - *Breakers*: three. Straight through the door together. They run toward gunfire up to 85 m away. They shoot even when a guard is in the way, and hunt civilians.
  - *Magpies*: two. Nervous, and hard to pin down. They steal valuables and leave with them. Kill them and they drop it all.
  - *Berserker*, with the Stalker: brass knuckles, helmet, face shield and a vest that stops pistol rounds. Comes after you on foot and punches, 25 damage a blow, and throws you back. When nothing is between you in a straight line he plants his feet for a moment and charges at 10 m/s, for 40 damage. He can hardly turn, so step aside. The next charge is at least 6 seconds away. When one of his friends dies or he loses a third of his health, there is a 50% chance that he screams, waits a second and flies at you head first at 22 m/s, if there is a straight way through the air. He can hardly change his course, and whoever steps aside lets him fly into the wall. Where the air between you is open, he climbs and dives at you from above. That does 80 damage. Leg shots break the charge. Step aside at a wall and he runs into it, which dazes him for 2 seconds. Nothing dazes him longer than that.
  - *Sniper*, with the Stalker: an M24 from far away. A red laser warns about a second before each shot.
  - *Stalker*: Follows whoever is alone or badly hurt, out of sight, strikes from behind, and runs when you look at it, shooting back as it goes.
    Its steps and the doors it opens make no sound.
- **Shopkeepers** — Whoever a player in the raid still needs is locked up in the part that comes from their own facility.
  Which facilities a raid has is random. The Habs have none.
- **Name tags** — Only players have them. Bots have none.
- **Limits** — Up to twelve players. Bots do not loot or use exits yet. So far raids have only
  been tested on a desktop with two copies of the game.

## Friends

Open **Friends** on the multiplayer screen to see your friend code. Give it to your friend, type theirs with **Add friend**, and have
them add yours. You can also add someone on the wrist menu's Co-op tab while you play together. It only works when
you have **both** added each other. Friends can join your Friends rooms and use what you allow friends to use. The
list stays on your PC. Codes are checked with a signature, so nobody can pose as your friend with a copied code.

## Your name

Press **Set name** on the multiplayer screen in the Hub, type a name and press
**Save**. You can change it before or after joining a room. The other players see
it on the **Co-op** tab of their wrist menu. Names have up to 16 letters, numbers,
spaces and `- _ . '`. Without one you show as a player number. If two
players in a room pick the same or a look-alike name, one of them gets a number, such as `Jo (2)`. Your name is sent to
the players in your room.

## Proximity voice

Open the wrist menu and pick the **Co-op** tab.

- **My microphone:** hold the left stick to talk (default), always on, or off.
  Always on sends only while you speak. The left stick click also sprints, so
  always on may suit you better.
- **Which microphone:** press the button under it to step through the Windows
  default and each connected microphone. The mod remembers your choice, and uses
  the default while that microphone is not connected.
- **Each other player:** volume from 0 to 200% and a mute button. They change
  what you hear and nobody else's game. They last until you leave the room.

A player's head jerks around while they talk, even if you muted them. Voices
fade slowly with distance: about 40% at 25 m, 11% at 100 m and 1% at 700 m. They play in the
game's own mix, on the line of its characters' speech. Walls, closed doors
and other rooms muffle them, by the game's own rule for its characters. The mod keeps your
microphone open while you are in a room, because opening it stops the game for
up to a second. Changing microphones causes one such stop. It sends sound only while you talk. The host
receives all transmitted audio and relays it. Room traffic is unencrypted.

You can also mute a teammate by gesture: bring your empty right controller to
your right ear, look at their head and press the right primary button.

The lab scripts are listen-only. Add `-Voice PushToTalk` to talk, or
`-Voice Off` to disable playback and capture.

Plain Pair exchanges synthetic tones without microphone access or playback.
On two headsets check that speech follows the speaker's head, fades with
distance and sounds muffled behind a closed door. Check push-to-talk release and focus loss.
Actual microphone capture, audible output and button conflicts need live tests.

## Two-PC headset check

### Campaign and rejoin on a trusted LAN

1. Close both games. Keep separate co-op profiles and back up existing
   progress on each PC. Record solo progress for comparison afterward.
   Use disposable co-op profiles for the first test.
2. Run Get-Codec on each PC. Compare SHA-256 hashes for
   `build/RetubedCoop.dll`, `build/Concentus.dll` and the game's
   `RETUBED_Data/Managed/Footlong.dll`. Record the revision and host slot.
3. In fresh shells both players run `./scripts/Start-Hub.ps1 -Voice PushToTalk`.
   For Facility Shuffle, both add `-FacilityShuffle` and use the same
   1.16.0 DLL. Use the respawner station and six-digit code. Once the
   guest emerges, start a free campaign and check voice in both directions.
4. Keep the host in the same level. Relaunch the guest with the same
   options and select **Rejoin level**. Record the gap since last tracking,
   position, health, one item's identity and its final owner. Test once
   before and once after 30 seconds. The avatar stays in place while
   supported gear drops at the deadline. Compare both wallets and
   inventories after returning, then recheck solo progress.

### Separate direct-IP Hub check

Explicit bind or session arguments bypass the station and its rejoin
tickets. Choose each PC's own LAN address for BindAddress. Start the host
first and share its printed session GUID privately with the guest.

```powershell
# Host example
./scripts/Start-Hub.ps1 -BindAddress 192.168.1.10

# Guest example, replacing the GUID with the current host session
./scripts/Start-Hub.ps1 -BindAddress 192.168.1.11 -HostAddress 192.168.1.10 -Session '<GUID>'
```

Use a trusted private LAN only. This experimental transport uses plaintext
UDP port 28761 and an identifier for session separation. It provides no
authentication or encryption. Keep the port off the public internet.

Both players enter the Hub with fresh lab profiles. Check avatar positions
against the same fixed landmark, then turn, crouch, teleport and move each
hand independently. Check that closing a guest removes its avatar within
three seconds and rejoining restores them. Direct connections need a relaunch for a new room.
For projectile tests add `-Combat` on both PCs. The host applies projectile
and enemy melee hits to the head, torso and hands, then sends the resulting
health to the party. Hand hitboxes follow the tracked controllers. The game’s armor rules decide which piece protects each hit. Peers show
held firearm meshes and the host supplies each guest's aim to native AI. Host-side
enemies appear as visual proxies on guests, using the guest's local game assets.
The mod imposes no enemy count limit. In large fights each guest receives
nearby enemy updates first. More distant actors update in rotation and
gunfire goes out immediately. Large crowds still cost CPU and bandwidth.
To test 40 native actors, add `RETUBED_COOP_TRIAL_CROWD=1` to the
two-client Warehouses shortcut trial above.
Shared weapons display the host’s visible cartridges, including the difference
between live rounds and spent cases. Up to 31 cartridge models fit in each
update, or five with 24 attachments. Chamber contents take priority. The host
keeps the full physical load even when some models do not fit.

Guest-local fire sends one request per discharge, including the barrel index
and up to 92 projectiles from a single round. Host
ballistics follow the guest's actual projectile direction, including spread.
The host computes speed using the round's native velocity variation, barrel
length and up to four compatible muzzle devices in sequence. The host
checks fresh snapshots for contradictory device claims and omitted direct
muzzle devices on supported guns. Guest-local
ammo and attachment ownership reconciliation remain pending. The headset path
does not spawn a guard.

In combat, a downed teammate becomes the same kind of ragdoll as an enemy, with the
same shape, joints and weights. The hit that downs them throws the body, and it lands
with a thud. Six stars circle their head. Grab the body anywhere with an empty hand, or
with both, the way you grab an enemy: the glove closes on it, and you can drag it, lift
it or throw it. A fist that arrives closed is a punch. A body that gets stuck slips out
of the hand at 1 m, as an enemy does. Several players can carry one.
Blunt hits wake them, from anybody and in any order, once they add up to 40 points
of damage. One hit counts for 25 at most. Stabs and cuts do not count. The
stars disappear on the way. Waking up restores **1 HP**, and other players'
blows do nothing to them for the next 1.5 seconds.
The downed player's view follows their body when it is carried off.
Going down releases held equipment and
disables controller locomotion, jumping, teleporting and grabbing.
Only standing teammates can use facility exits, door buttons, recycler
controls and pneumatic levers. A standing guest can still advance the
party while the host is down.
Head and hand tracking, pings and proximity voice remain available
while downed. Scripted kills also go through the squad revive system.
After a lethal fall the mod attempts to return the downed player to
a recent grounded position with room to stand. After 60 seconds
the player is out. Gray means eliminated or wiped. If a survivor advances
to the next facility, downed and eliminated teammates return at 30% health.
Standing players keep their current health. Respawning does not recover
dropped gear. If nobody is standing in a facility,
the run ends for everyone. After the death scoreboard the party returns
to the Hub at full health. Saved wallets and completed extractions persist.
Unextracted guest hand and hip gear stays behind. The standalone Hub
combat trial still ends on a wipe.
Only share source or the plugin DLL. The ignored lab contains local runtime
libraries, test saves and logs.

## Next multiplayer milestone

Run `./tests/CheckHandReturn.ps1` to buy a loaded pistol, travel and
restart the buyer with it in the right hand. This desktop test shortens
startup waits. Use `./tests/CheckLostHost.ps1` separately to suppress
host replies and check the guest's wrist warning, ticket and Hub fallback.
Both use disposable lab profiles and compare solo saves.

Run `./tests/GuestRestart.ps1 -Stacks` to check the 30-second drop with
one pocket stack and one backpack stack. Add `-KeepEquipment` to simulate
declined drops and verify that the returning guest recovers both stacks.
The latter trial deliberately suppresses world spawns during the restart.
Add `-SecondFacility` to either stack trial to compare both players' belt,
backpack and coin identities across the first level change before restarting
the guest.

Use `./tests/GuestRestart.ps1 -ColdReturn -Stacks -PrivateGrid -ParkedReward`
to relaunch immediately after guest shutdown. The host must accept a fresh
pose before 30 seconds with normal equipment drops enabled. Add
`-ShortSlides` to shorten four presentation waits on the replacement
desktop guest only. Record that timing separately. Both modes wait for
platform initialization, game content and the correct facility. A slow
startup can miss the deadline and trigger ordinary world drops.
Use `-EarlyReturn` with the standard late restart to test a brief tracking
outage in the original process before it quits.

Run `./tests/CheckThreat.ps1` in an idle desktop lab to check a guest handoff
to Canned Meat and a fresh restart. It sets the disposable host's rescue flag and starts Threat Assessment 1
without the usual rescue and certification. The guest's local flag stays
locked. Both peers must see the NPC again on a fresh restore.
The NPC must take one pistol ammo cell from the guest. The host must retain
one delivery, zero kills and no assignment payout. The metal container is
checked for eligibility only. The guest uses a scripted grip.

Run `./tests/CheckThreat.ps1 -Second` on a fresh pair for Threat Assessment 2.
The guest holds a pistol cell and a shotgun cell. The NPC must take the
pistol cell alone, reject a second pistol cell, then take the shotgun cell.
Each account must receive 100 XP once for the assignment. The test allows
25 XP separately for the tutorial and checks both saved accounts after
reopening the slot in new processes. This trial also skips story prerequisites.

Run `./tests/CheckStarterMeat.ps1` to compare two shuffled Upper Reach
pairs with opposite merchant progress. The host decides which trapped
NPCs can appear before each stage. Native placement still uses the
level seed and available space. Guests keep their own local flags.
Use `./tests/CheckHoardingMeat.ps1` for Stilts and
`./tests/CheckOfficeRooms.ps1 -Seed 313008731` for the two independent
Offices merchants. Seed 313006320 also loads a base-game room that
references a missing Infected_Zombie profile on the tested install.

Run `./tests/CheckRescueRoom.ps1` with Facility Shuffle installed to compare
two pairs on the same Warehouses seed. Each pair starts with conflicting
rescue progress. Both players should see the room and its L1 lock only
when the host still needs the rescue on this seed. Add `-RescuedRole Release`
to test guest keycard use and host-only progress with two fresh players.
Use `./tests/GuestRestart.ps1 -RescueRelease -VerifyDrops` to check the
same release after a late guest restart. After the guest disconnects,
the test makes this door's host control hand-only to prevent AI from
opening it during the check. The guest must see the closed,
unlocked door with the original L1 card and no duplicate equipment.
The separate `-RescueRelease -ColdReturn -ShortSlides` case requires
the guest to reconnect in under 30 seconds with gear retained.

Use `./tests/CheckHiddenNpc.ps1` for the opposite rescue state. Only the
isolated guest starts with Canned Meat available. Joining the locked host
should hide that NPC until disconnect.

For the complete desktop recovery check, close the solo game and run
`./tests/CheckTradeRecovery.ps1 -CheckObjectives`, then
`./tests/CheckTradeRecovery.ps1 -InterruptExtract -ArmsOrder` for
the host interruption after the account was installed. Finally use
`./tests/CheckTradeRecovery.ps1 -PendingExtraction` to lock the ordinary
`.account.new` stage and interrupt the host after it publishes the recovery decision
but before it installs the replacement. Each run includes two successive restored
pairs. The first run checks guest tube and extraction progress on the host and after
both restores. These disposable objectives count the three weapon parts
without paying a reward. The `-PendingExtraction` cutoff occurs before
the events and cannot be combined with this check.

The second run uses the built-in Arms Procurement order. The script unlocks and starts the
order in the disposable host Hub. Only the pistol should count toward
the three required firearms. It checks the running order, saved progress
and both restored sessions. Use `-ArmsOrder` separately from
`-PendingExtraction` and `-CheckObjectives`.

Each run compares names, timestamps, lengths and file hashes under solo
`SaveData` and `Vault` directories before and after the run. It reports
aggregate counts only. It leaves settings and Unity logs out of the
comparison. If a save tree is unavailable because of a permissions error,
the check fails. Manual play and upgrade checks are still required.

Use `./tests/GuestRestart.ps1 -TradePark -ColdReturn -ShortSlides` to
buy a loaded pistol, retry a blocked withdrawal, travel with it and
recover the shared belt pocket before expiry. Add `-DelayConfirmation`
to test a delayed host reply while the returning guest can send only
head and hand tracking. In a separate early run add `-TradeExtract`
to the base command to draw the purchased pistol and send it through
the private grid. The script moves the released gun within reach,
locks the first save and checks the retry against both accounts. Use
the printed `./tests/ReopenTrade.ps1 -Profile <guid> -TradeSeed <seed>`
command with the original profile and signed pistol seed to launch two
consecutive restored pairs and compare both ledgers and stash records.

For a separate interruption test, add `-InterruptExtract` to the
`-TradePark -ColdReturn -ShortSlides -TradeExtract` run. A watcher stops
only the newly created lab host after the purchase is saved and before
the buyer gets confirmation. Expect that host to exit with a nonzero
code. Both guest processes must exit cleanly. Keep the two marker files
under `build/lab/interrupt-<guid>` with the logs for offline verification.
Run the printed reopen command on the original pair after this test too.
For the pending case, also pass `-PendingExtraction` to the interrupting
`GuestRestart.ps1` command and keep the same switch on `ReopenTrade.ps1`.
The first restored buyer account must match the staged bytes and the
second must contain the same item exactly once.

Run
`./tests/GuestRestart.ps1 -TradePark -VerifyDrops` separately for a
late return. Add `-HostPickup` to the late case to have the host take
the released pistol while the guest is absent. The host uses a scripted
native grab with the trigger blocked. The replacement guest must observe
that same weapon ID and ownership change. The verifier reads both accounts
afterward. These tests require an idle disposable desktop lab.

Run `./tests/GuestRestart.ps1 -HandStacks` to carry two coins in each hand
on both players through the first level change. This trial checks the
remote models and each hand's coin identities before the guest restarts.
With `-KeepEquipment`, held items return as nearby pickups on process restart.
Run `./tests/RepeatHands.ps1` to leave four pickups untouched and relaunch
the guest twice with shortened startup waits and normal drops. Add
`-CompletedProfile <guid>` to copy a completed disposable host run's
history and work orders into a new slot and check Facility Shuffle on
both restarts. Each guest starts without campaign history. Stow
restored gear promptly. Pickups share the 24 reported slots with worn
inventory and stacks. Items beyond that limit can be lost on another
disconnect.

Test a guest restart during a live facility with the host still playing. The avatar stays in place until the level changes. Before 30 seconds the guest should recover retained gear. At or after 30 seconds confirmed drops must stay with the world or their new owner. Check the returning player's position, health, stash and wallet against the host's records.

See the [work list](docs/Remaining-work.md) for test assignments and the [test history](docs/Test-history.md) for completed trials.

## Contributing

Keep game-specific integration separate from the transport and pose data. Include tests for invalid packets and version mismatches. Use your own local installation for game references. Please keep game assets, recovered source, third-party binaries, logs and player data out of commits.

## License

The original code in this repository is available under the [MIT License](LICENSE). This project does not distribute the game or the port.

Releases include the Concentus voice codec under [its own license](package/THIRD-PARTY-NOTICES.txt).
