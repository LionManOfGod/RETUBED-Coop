# Player reference

Everything in detail. To start playing you only need the [front page](../README.md).

- [Your own save](#your-own-save)
- [What a host can change](#what-a-host-can-change)
- [What the mod sends](#what-the-mod-sends)
- [Playing together](#playing-together)
- [Connections in detail](#connections-in-detail)
- [Friends](#friends)
- [Your name](#your-name)
- [Raids (early test)](#raids-early-test)
- [Run a server](#run-a-server)
- [Host difficulty](#host-difficulty)
- [Proximity voice](#proximity-voice)
- [Private internet rooms with Tailscale](#private-internet-rooms-with-tailscale)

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
- **The same menu on your wrist** — In the Hub and outside a room, the **Co-op** tab of the wrist menu is a second screen of the
  Hub's multiplayer menu. It always shows the same page with the same buttons, so you can host, write a description, join, type
  a code, add friends, change your name and choose the network on either one.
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
  user. Epic sees your IP address. For a room it gets the host's chosen name and description, the mod's version, whether it is public, the first seven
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
When two versions cannot, the room list says so, and both PCs need the newest one. Your own version stands in the top right
corner of the multiplayer screen. Hosts before 0.49.4 do not send theirs.
**On 0.29.0 to 0.30.1?** Those versions cannot update themselves. Download the newest zip and install it in the launcher
once. After that, updates work again.
Version 0.55.0 uses network protocol 108.

## Playing together

These came with versions 0.8.0 to 0.55.0. They still need checking on two headset PCs.

- **Echo and noise removal** — The mod takes what your headset plays, and steady noise, out of your microphone. This happens on
  your PC, and nothing is kept. The setting "Remove echo and noise" turns it off.
- **The best PC runs the levels** — In the Hub the mod measures upload, delay and lost packets between the players in the room, and
  how fast each PC is. The test data goes only between those players, for a few seconds. If another PC is clearly better when you pull a
  lever, a friends room, a code room or a LAN room first moves there, which takes about 10 seconds, and the level starts on that PC.
  Nobody respawns or loads twice. Whoever opened the room still leads it: their levers and room settings count. If the move fails, the
  level starts on the leader's PC. The setting "Best PC runs levels" turns this off. A level never moves while you play it, unless
  the host leaves.
- **When the host leaves** — On LAN, the next host tries to keep the level loaded automatically. Wait up to 20 seconds for the switch. If it fails, recovery goes through the Hub and reloads the seeded map. Epic and Tailscale use the reload path. Gear on enemies and loose items can change during recovery.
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
  upgrades and items on it. What you recycle there goes to them.
  While one player uses a recycler, its basket opens for everybody and holds what anybody they allow throws in. Only ChipR is left out: upload blueprints at your own.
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
  There is no revive time limit. They wake with 1 HP at the ragdoll's feet, or on nearby clear ground if the spot is blocked. If the whole squad goes down, the run ends.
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
- **Your own clothes** — Put pictures in `BepInEx/config/RETUBED Co-op/My clothes` and everybody sees them on you, and you do
  in a mirror. `top-front.png` and `top-back.png` are your shirt, chest rig and backpack. `bottom-front.png` and
  `bottom-back.png` are your pants. `helmet.png` goes on every helmet and hat, `face.png` on goggles, face shields and gas masks.
  Make only the ones you want. The folder has a see-through template for each and a short guide. There are
  [a full sheep outfit as an example](clothes/sheep-examples) too. A screen right of the Hub's mirror explains it and opens the folder.
  Press **Create outfit** there: the shirt comes onto the table, and the outfit goes into your outfit stash. Change the pictures
  and press it again to add another. The same pictures are only added once. Optional `rig.png`, `backpack.png`, `gas-mask.png`
  and `face-shield.png` give those things their own picture.
- **Outfit stash** — Right of that screen stands a stash with the outfits you created or got from other players. Take one out and
  put it on. It stays in the stash too. You can have twelve out at a time. Take out one more, and the oldest one goes.
- **Name tags** — Teammates have their name in green near the top of their head. Turn it off in the
  options or on the wrist menu's **Co-op** tab.
- **Going prone** — Get low and your body lies down. Roll on your side or back to reach your gear.
- **Mix outfits at the mirror** — The boxes on the Hub's mirror, with your gloves and outfit, also have your helmet and
  face gear, the same slots as in the wrist menu. Beside them are boxes for pictures: helmet, face, and the front and back
  of the shirt and of the pants. Take an outfit out of your stash and put it in one of those boxes to wear only that part
  of it. Pull it out to go back. An empty box shows faintly what your worn outfit has there. The rig's picture goes with
  the shirt's front, and the backpack's with its back.
- **Other people's outfits** — Every outfit with its own pictures has an ID, such as `K7QF-2M9D`, made from the
  pictures. The same pictures give everybody the same ID, so you approve or hide an outfit once, whoever wears it.
  **Auto approve custom outfits** is on from the start and approves each new outfit when you see it. Turn it off, and new
  outfits stay hidden until you approve them. Outfits you approved earlier keep showing, and the guide's shirt always shows. The switch is on the
  wrist menu's **Co-op** tab, under **Settings** on the multiplayer screen in the Hub, beside the mirror and in the options.
- **The outfit list** — **Outfits** on the screen right of the Hub's mirror shows the outfits in your room and those you
  saved, approved or hid. You can approve, hide or delete each one. **Get** saves a copy of another player's outfit and
  **Wear** puts it on. **Take off** brings your own pictures back. The wrist menu's **Co-op** tab has the same for each player.
- **Field machines** — With **New blueprints only**, a blueprint can appear as long as one player still needs it. This counts XP rewards as well as uploads. Each player sends unlock flags to the host, who tells the room which blueprints everyone knows. This check grants no unlocks. The same rule covers every human squad in a matched raid. **Keep taking blueprints** leaves the other sockets unlocked after the first pickup.
- **Blueprints** — A blueprint that anybody uploads goes into everybody's save. **Share my blueprints**
  beside the upload button gives the others all the blueprints you have. Neither works in a raid.
- **Wounds** — Hits leave damage marks on a teammate's body. A guest also sees them on the
  figure in their wrist menu. The marks fade as health comes back and are gone at full health.
- **Sounds** — A guest hears enemies talk and get hit, impacts and the host's handling sounds. The
  host hears the guest's shots, reloads, grabs and impacts. Menu sounds stay private.
- **Guns** — Your friend's gun shows the game's muzzle flash and its moving slide or bolt.
- **Arrivals** — The respawner squeezes the other player out feet first, with its burst and
  sound, when they join and at each new level.
- **Footsteps** — You hear other players and enemies move. Players' lower bodies hop along like the
  game's characters. Their heads stay where they really are.
- **Put things in** — Let go of an item at a friend's empty holster, pouch or backpack and it goes in. In the Hub, **Use the holsters** on their sharing panel decides who may.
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
  [list](Voice-lines.md) has every moment. Recordings go in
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


## Connections in detail

At the multiplayer screen beside the central respawner, point with the
right controller tip and squeeze the trigger. Release between selections.

The station uses the internet by default. If Epic does not answer it uses Tailscale when that is installed
and connected, and LAN otherwise. **Network** changes it, and your choice is remembered.

- **Internet (recommended)** — Nothing to install or sign in to, and no router settings. **Host** asks who can join.
  **Public** puts the room in everybody's server browser under your name. **Friends** shows it only to people you added.
  **Private** gives a 12-digit code. Then you can write a description of up to 160 characters, or just press **Host**. It is kept for next time.
  **Join** opens the server browser, with the players, what they are doing, the host's version of this mod and the start of the description. Touch a room to
  read all of it, then **Join**, or **X** to go back. **Code** there joins a private room.
  In a public room everybody can talk from the start. Mute a player or change their volume on the wrist menu's
  Co-op tab, where the host can also remove a player.

  The game has to reach Epic Online Services over HTTPS (port 443). Two PCs connect to each other directly when they can. When
  they cannot, the game goes through Epic's relay, which can add some delay. Public rooms always use the relay.

- **Same trusted LAN** — Select **Network → Use LAN** on both stations. The room code is six digits.
- **Tailscale (backup)** — Only for when Epic does not work. Both PCs need the Tailscale app. See
  [how to set it up](#private-internet-rooms-with-tailscale).

Only play with people you trust. Keep private codes private. Do not forward game ports on your router.

**Troubleshooting.** The screen shows which network it uses. If it says **LAN** or **TAILSCALE** and you want to play over
the internet, choose **Network → Use the internet**. For a
version mismatch, compare game versions and the version of this mod. A separate
[Facility Shuffle](Development.md#facility-shuffle) must be the version named there.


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

## Raids (early test)

Pick **Raid** on the facility's own screen, next to Campaign, Free Play and Daily Run, choose a mode and press **Continue**. Pick a loadout before pulling the lever. Guests can choose independently and start with Scavenger if they leave it alone.
One map joins parts of three facilities, with better loot deeper in. Players in other squads are enemies. Get out through any of three exits: a hidden one, one
opened by the boss's card, or one that unlocks slowly behind a loud alarm. Each player leaves on their own.
Whoever is out goes back to a Hub that all of you share, and the host leads it. A host who dies or gets out stays until everyone else is out, and the raid
goes on without a break. Only if the host leaves the room or loses the connection, a player who is still inside takes over: after a loading
screen everybody inside goes on at the same spot with their gear. Enemies and loot are new then.
(This is for your own room, not for raids against strangers.)

- **PvE** — Your room is one squad against bots. Without a room, the lever opens one.
- **PvP online** — The lever looks for other players over the internet for 30 to 180 seconds. Bots take the places that
  nobody fills. If you host an internet room, everybody in it stays one squad. Pull the lever again to cancel. Strangers
  can talk to you from the start, and leave when the raid ends.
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
- **Bots** — All five squads of bots are in every raid. They start spread over the map, away from players and not where they were in the last raid. They all walk around, also far away from everybody. They carry real guns with that gun's own fire rate, bullet speed, magazine and sound, and drop them when they fall.
  Each one has his own stats, guns, gear and words. Learn who is who: Timmy 4 hears everything and panics, Warden 2 is slow to notice but
  aims well, and Breaker 3 is hard to stop.
  Breaker 1 drops a live grenade when he dies, Breaker 2 throws grenades and Breaker 3 has a big gun in each hand.
  Point a gun at one and he may jump aside. The Berserker does it now and then and never in a charge, and the Sniper stands still while his laser is on you.
  Up to two boss squads at a time investigate gunfire and alarms across the level. Loud shots carry up to 220 m, silenced shots less. An alarm redirects squads already investigating. Other squads can still fight you on sight. They see through the glass in a door but not through metal, and they never take a gun out of your hands, only out of holsters.
  Every enemy runs from a live grenade. All of them last like the Warehouse boss: 150 health, half damage from hits, and slow bleeding. A guard has 100.
  The Berserker has 300 health and no body armor, only his helmet and face shield.
  - *Timmies*: three or four in yellow shirts. They pull the trigger as fast as they can, with poor aim, and are easily scared. They get lost, and run to a friend when hurt, shooting wildly behind them.
  - *Wardens*: three. Slow, quiet, short aimed bursts. They guard a place, and hunt whoever they spot.
  - *Breakers*: three. Straight through the door together. They sprint toward gunfire. They shoot even when a guard is in the way, and hunt civilians.
  - *Magpies*: two. Nervous, and hard to pin down. They steal valuables and leave with them. Kill them and they drop it all.
  - *Berserker*, with the Stalker: brass knuckles, helmet and face shield, no shirt and no body armor. Looks for you on his own and comes when he, the Stalker or the Sniper sees you. Punches up to every 0.3 seconds, 20 damage a blow, and throws you back. When nothing is between you in a straight line he plants his feet for a moment and charges at 10 m/s, for 30 damage. He can hardly turn, so step aside. The next charge is at least 6 seconds away. When one of his friends dies or he loses a third of his health, there is a 50% chance that he screams, waits a second and flies at you head first at 22 m/s, if there is a straight way through the air. He can hardly change his course, and whoever steps aside lets him fly into the wall. Where the air between you is open, he climbs and dives at you from above. That does 50 damage. He only stops at something solid. At a railing he goes over it. Out of a pit he comes back up spinning, 20 damage, and slams down, which only throws you far. Step aside at a wall and he runs into it, which dazes him for 2 seconds. Nothing dazes him longer than that.
  - *Sniper*, with the Stalker: an M24 from far away. A red laser warns about a second before each shot.
  - *Stalker*: Searches the rooms until it sees somebody, and then knows for 30 seconds where they are. It tells the other two only while it sees them. Follows whoever is alone or badly hurt, out of sight, sneaking at 5 m/s, strikes from behind, and runs the moment you look at it, as fast as a player can (6.75 m/s), shooting back as it goes.
    Its steps and the doors it opens make no sound.
- **Doors** — Tinted glass breaks in triangles where you hit it. The metal on both sides takes damage together and falls in one piece. Breaking glass does no damage to the metal. Pistol rounds stay in the metal, rifle rounds go through and lose some force. Armored and locked doors take far more.
  Grab either inside edge where the door halves meet and slide it. Hold it to peek or to let somebody through. It pushes back shut after you let go unless somebody stands in the way. A door opened with its button stays open.
  Shooting the button disables both sides. Slide the door by hand or break it down. NPCs have to strike it repeatedly to get through.
  A door with a card or coin lock needs two players who pull at the same time, or enough bullets. Either way a siren goes off and the same two-squad limit applies. If two or fewer bosses are left, another squad can come if there is room.
  Sprint through an ordinary door at 6 m/s to knock the whole frame loose. The glass breaks away. The fallen frame stays solid and can be pushed or shot. In normal levels the host can switch all this on with *Doors can be shot down*.
- **Shopkeepers** — Whoever a player in the raid still needs is locked up in the part that comes from their own facility.
  Which facilities a raid has is random. The Habs have none.
- **Name tags** — Only players have them. Bots have none.
- **Leaving** — An exit's lever grinds you slowly for ten seconds, and nobody can hurt you meanwhile. What you wear and what is in your hands goes home with you.
- **Limits** — Up to twelve players. Bots do not loot or use exits yet. So far raids have only
  been tested on a desktop with two copies of the game.

## Run a server

A second PC can keep a room open while nobody plays on it. It needs RETUBED and this mod, no headset, and a PC that can run
the game. Up to eleven players can join. Use another PC than the one you play on.

1. In the RETUBED launcher, set **Headset** to **Without a headset** and start the game.
2. The window at the top left has the room's name, its description, who can join (anyone, friends on that PC's list, or whoever has the code) and
   **Start automatically next time**. Click **Start server**. The game goes to
   the Hub and opens the room.
3. Join from another PC like any other room. The list shows it as a server.

There is nothing to install beside the mod, and the server runs only while the game does. While it runs:

- **Network use** — The room stays open until you click **Stop server** or close the game, and opens again by itself after a lost
  connection. If anyone can join, strangers can too. It sends what any host sends, except a voice of its own. See [what the mod sends](#what-the-mod-sends).
- **The grinder takes everybody** — A new level, the way home and the start of a run grind all players at once, where they stand. You keep what you wear and hold, and nobody can hurt you or be hurt meanwhile. In the Hub it starts when the ten seconds are over.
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
receives all transmitted audio and relays it. Room traffic is encrypted.

You can also mute a teammate by gesture: bring your empty right controller to
your right ear, look at their head and press the right primary button.

The lab scripts are listen-only. Add `-Voice PushToTalk` to talk, or
`-Voice Off` to disable playback and capture.

Plain Pair exchanges synthetic tones without microphone access or playback.
On two headsets check that speech follows the speaker's head, fades with
distance and sounds muffled behind a closed door. Check push-to-talk release and focus loss.
Actual microphone capture, audible output and button conflicts need live tests.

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
