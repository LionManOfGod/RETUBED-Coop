# RETUBED Co-op test history

Use the [current work list](Remaining-work.md) for open issues. Each entry describes one build and scenario. Later tests can supersede older limitations. Log names refer to local disposable lab profiles.

## Friends rooms in 0.57.7

N1.13 reopened after the two logs on [issue #5](https://github.com/LionManOfGod/RETUBED-Coop/issues/5) showed a Friends removal on the host and a kick on the guest in 0.57.4. Earlier ordinary campaign tests did not check friendship. Both players had already agreed on the next level. The change of stage cleared peer tracks and their proofs. The scoreboard still enforced membership but rejected the messages needed to verify it again.

The new three-peer loopback test failed at the scoreboard against the original 0.57.6 networking code. With 0.57.7, `dotnet run --project tests -c Release -- rest` passed. The host and guest verified each other on level one, at the board before the ten-second cutoff, through a long pause and on level two. An unverified guest stayed unknown and left separately. The ordinary sender, room, identity and friend-list checks still apply.

`./tests/CheckOwnSaves.ps1 -Raid levelhost -Seconds 490` passed in 219 seconds on two disposable desktop profiles (234557 and 234607). Both loaded 0.57.7 at 1.83 m, verified the original peer at the scoreboard, countdown and level two, and loaded the same 22-room Offices layout. After a deliberate host departure the guest continued to level three. Both games exited normally and the solo guard verified 78 entries. The guest logged one known base-game FacilitySpawnRoom.WaitAndGiveEquipment exception during the accelerated exit. No missing method, disabled feature or crash was observed.

A fresh pair with `-Raid levelhost -Disconnects -Seconds 420` passed in 181 seconds (235311 and 235321). Each player fired 90 rounds on level one and 30 on level two. The host received all 120 guest requests and the guest saw 120 acknowledgments. Both verified the same peer through Continue, matched both layouts and exited with zero exceptions or crashes. The solo guard again found 78 unchanged entries. Both desktop pairs used the DLL in the release archive. The full offline suite passed with 223 PASS lines.

These tests use the real friend exchange on loopback. Live Epic Friends rooms on Linux/Proton and physical VR remain unverified.

## Co-op 0.57.6

On 2027-01-01 the candidate passed two isolated desktop pairs. All four logs loaded Multiplayer 0.57.6 at 1.83 m with seven mods, no missing methods, exceptions, crashes or unexpected feature shutdowns. The solo guard verified both roots and 78 entries after each run. The final offline suite passed with 222 PASS lines.

- `./tests/CheckOwnSaves.ps1 -Raid doors -RaidSeed 5 -Seconds 420` passed in 197 seconds (173814 / 173824). Each panel took 80,000 J independently. The guest missed a break deliberately, recovered the detached panel and the other panel's damage, and saw the second break. The remaining panel could slide. Left and right sprints preserved the opposite panel's 123 J. Center sprints on both peers detached both panels as separate bodies. The test closes the door again if it opened during the walking approach. A sleeping frame woke on a pistol hit. The disabled button, repeated NPC strikes against one panel, two-person pull, alarm and responder cap passed.
- A real pistol broke one section and passed 393 J through. Behind metal the catcher measured 26 J for 9 mm and 597 J for the rifle. Twenty 30 J contacts did not accumulate damage. A fresh section broke at 150 J. Projectiles and thrown magazines from opposite sides launched fragments in the direction of impact. The player motor mask was checked using sphere casts across individual sections, including the fallen and emptied pane. A physics probe on the NPC and ragdoll layer stayed against the intact pane. Reviewed host and guest images of the tinted pane, opaque recess and missing sections. This does not establish headset comfort or full-body behavior in every pose.
- `./tests/CheckOwnSaves.ps1 -Raid runs -TubeOverflow -Seconds 260` passed in 139 seconds (174159 / 174209). The guest inventory file contained 96 items on page one and the only matching magazine on page two. The campaign alarm brought one new squad.

## After 0.57.5 — campaign tube and alarm

2027-01-01, local development build based on 0.57.5. Ran `./tests/CheckOwnSaves.ps1 -Raid runs -TubeOverflow -Seconds 260` with disposable host and guest profiles, seed -2000510018, simulated headsets at 1.83 m. Logs 170156 and 170206 loaded seven plugins each, with no exceptions or crashes. Both solo roots were unchanged. The offline suite also exited successfully with 222 PASS lines.

- Left a real guest magazine in the extraction tube without pulling the lever. On advancing from Upper Reach to Offices the guest received one copy and the host none. The guest save on disk had 96 items on the first page and the single matching seed on page two. The guest extraction hook now survives scene cleanup until native extraction finishes. This checks successful travel, not a wipe, an interrupted transfer, or the contents of any live player's save.
- The original alarm search found no free entrance. After searching enemy machines and checking routes to both sides of the door, the campaign request still reached the inactive raid controller and was declined. With campaign dispatch corrected, the host cleared the original squad and called the forced-door handler twice for the same locked Door Warp. One Timmy squad responded from 14 m away. The guest logged the new bots. This test starts at the alarm handler and does not exercise the physical breach.
- Earlier attempts with a disconnected display failed during Vulkan initialization. Headless and Direct3D trials lacked required shaders. The successful run used the regular Vulkan launcher with a connected display.

## Co-op 0.57.5 candidate

C4.11 remains open for headset controls and live matchmaking. On 2027-01-01 the original grid replaced the text-only raid buttons. An early screenshot showed two sets of cards. The corrected layout was reviewed after the grid settled. PvE with Back and a fresh selection passed in 139 seconds (141651 and 141701) on the development build.

The v200609 release DLL 2A7D531D2924798176834F9CBD53144AE02221669CD6A7C3050E7CAC3920E695 passed the 294-second compatibility suite. Campaign 142002 and 142014 tested door dependency, Back, Continue, separate paid selections and matching sockets. The host had 750 XP and the guest 3,750. Both excluded 14 shared XP rewards and kept 14 guest-only rewards eligible. Lobby PvP 142134 and 142144 passed in 139 seconds with the native cards. Both pairs ran at 1.83 m with one Multiplayer plugin, no top-level exceptions and all 78 protected solo entries unchanged. The 23 installed files matched the package after backup and a disposable rollback rehearsal.

For the XP trial use the party blueprint procedure with RETUBED_COOP_TRIAL_PARTY_CHIPS set to xp and RETUBED_COOP_TRIAL_LOADOUT set to 1. The verifier checks the different XP amounts separately before comparing stock.

## PvE raid screen and Back

C4.11 remains open. On 2027-01-01 CheckOwnSaves -SharePvE passed in 135 seconds with disposable desktop profiles 140724 and 140734. Both loaded one trial build at 1.83 m, exited without exceptions and passed isolation for 78 entries. DLL 581B1B335D298163C5203300632FBB942086A3A9D3FD10624B94FE420ABC1E9A.

The host chose a room kit, pressed Back and switched to PvE. Back cleared the kit and the lever stayed blocked until a fresh selection. The captured screen showed Mode, Bots on and Continue at the bottom. No campaign loot settings appeared. The guest entered through the kit screen with Scavenger preselected. Both entered squad 1 with Scavenger and exchanged a found pistol. The host and guest screenshots were reviewed.

## Disconnect reports on 0.57.4

N1.12 and N1.13 passed on desktop on 2027-01-01. Neither #5 nor #6 reproduced in two local desktop processes using the published 0.57.4 DLL. These results do not identify a fixing commit.

- 134201 and 134213 used a fresh paired campaign with the next-level trial. Both reached the next facility, verified the chest rig, pistol, magazine, suppressor and hand carry, and agreed on 30 actors.
- 140054 and 140104 used another pair with the lab-only DisconnectTest driver. A fixed desktop rifle used native full-auto trigger input. Each player fired 30 rounds alone, then both fired two 30-round strings together. Both moved at intermission, used the Continue countdown and entered the same 22-room Offices layout AA748995. Both fired 30 more rounds there. The host received all 120 guest requests and the guest received all 120 acknowledgments. The guest logged 45 to 46 ms waits during sustained fire and 353 ms near level loading. No disconnect, timeout, crash or top-level exception occurred. Both logged 1.83 m and the solo checks preserved all 78 entries.

The driver counts accepted messages. It does not measure every remote animation or hit. No physical headset or internet session was run. Further reproduction work stopped at the user's request.

## Co-op 0.57.4 candidate

On 2027-01-01 the compatibility and regression suite passed in 285 seconds. The v200609 package contained the same DLL 92C06EB7659499FAA2AEB050EA296FC5CFCFBFF58B032347550FF2536D5D6EBA. A paid guest restart kept eight private items with one debit (132515, 132527 and 132639). The faster host trial kept Hunter and Scavenger separate and continued the same facility on the leader after departure (132723 and 132733). Each desktop process loaded Multiplayer once at 1.83 m with no top-level exceptions. Both trials passed isolation across 78 entries. The install, rollback and reinstall rehearsal and local installation matched all 23 files.

## Loadout cancellation and guest restart

On 2027-01-01 the offline kits suite checked reservation, timeout, denial, disconnect, disposal, rejected layout and missing entry. A UDP test interrupted the panel before dispatch and retried a paid choice.

Three isolated desktop runs used two profiles. All seven processes loaded Multiplayer once at 1.83 m without top-level errors. The solo guard passed each time.

- 125304 and 125317 selected Maintenance for 1,000 and Noisemaker for 2,000. The guest received ten items and the host recorded one guest charge with zero remaining on disk.
- 125514 and 125527 lost all 72 approval replies. The guest received Scavenger with 20 rolled items and kept all 2,000 credits.
- 125751, 125803 and 125914 ran GuestRestart with KeepEquipment and PaidKit. The first guest entered with ten Noisemaker items. The replacement process retained equipment and received no second kit. One charge left 2,000 of 4,000 credits on disk.

On 2027-01-01 the transfer trials used separate desktop processes on one machine. Both loaded Multiplayer at 1.83 m with no top-level errors. Both passed the 78-entry solo check.

- 131040 and 131050 simulated failure to open on the faster PC. The original room returned in 39 to 40 seconds. The leader entered with Hunter and the other player with Scavenger.
- 131235 and 131245 transferred the room at the lever. The leader entered as a guest with Hunter and the new host kept Scavenger. After the new host left, the original leader retained the same facility run and seed. The test now checks automatic LAN recovery directly.

Physical headsets, live matchmaking and paid kits across a host transfer need separate checks.

## Co-op 0.57.3 candidate

On 2027-01-01 the compatibility and regression suite passed in 284 seconds before the version bump. On v200609 the packaged DLL ECE19F8D033AF37BD8F385070B48E67325BB718BCAD6DBAE831749286C792A65 passed a paired campaign with different paid loadouts and both blueprint options (123833 / 123846). The lobby PvP run passed CheckOwnSaves -Share in 141 seconds (124004 / 124014). Both pairs loaded 0.57.3 with simulated height 1.83 m, checked all 78 solo entries and exited without exceptions. Installation, rollback and reinstallation on a disposable copy reproduced all 23 files. The release uses a new room fingerprint with Facility Shuffle, so update everyone together. Physical headsets and live matchmaking remain unverified.

## Party blueprint eligibility

On 2027-01-01, paired desktop build 053197DF027529E4CFFB83BF3E681542C2037F608206B1A8D2B20BED70D2F407 used Facility Shuffle and Upper Reach seed -2000510018. The guest used opposite local settings. The host and guest agreed on all generated stock and socket states. The trial used distinct disposable profiles and left 78 solo entries unchanged. Earlier trials using the superseded rule that any unlock should exclude a blueprint do not count.

| New blueprints only | Keep taking blueprints | Host / guest log | Observed results |
| --- | --- | --- | --- |
| On | On | 122319 / 122331 | Rifle known only to guest, ammunition known only to host. Both appeared. Both naturally generated chips came out. |
| On | Off | 122458 / 122510 | Both knew the rifle. Only ammunition appeared. The test added a second chip to exercise locking. The first removal locked every socket and the second removal failed. |
| Off | On | 122627 / 122640 | Known rifle and ammunition appeared. Both chips came out. |
| Off | Off | 122753 / 122805 | Known rifle and ammunition appeared. First removal locked the machine and blocked the second. |

The checks use the game's socket removal method on each PC and compare the generated stock before removal. They do not demonstrate a single physical pickup replicated to another headset. Run Start-Hub with Pair, Campaign, FacilityShuffle and a fresh session under SoloGuard. Set RETUBED_COOP_TRIAL_SEED to -2000510018 and RETUBED_COOP_TRIAL_PARTY_CHIPS to both, new, repeat or off. Each run checks the filter, real socket behavior and matching stock. An offline four-player matched raid exercise also checked that each player could be the only one missing an item across squad boundaries. Live matchmaking and physical controllers still require separate evidence.

## Individual starting kits

C4.11 remains open. On 2027-01-01 two disposable desktop instances ran a seeded campaign with solo save isolation. Build 791087E6A927C0E1EC9C4A2E0A84E5DC0CC346336A15DDF4B5E3B16A8E99E88C with Facility Shuffle showed all twelve options and Continue at the bottom. The lever stayed unavailable both before Continue and on entering the grid. After a native click the host bought Maintenance for 1,000 and the guest made no selection and received Scavenger (20 items). PairHost 120110 and PairGuest 120123. Screenshots campaign-options.png, host-kit.png and guest-kit.png are in the respective lab profiles for fd587f74-f24c-4e7b-ac24-49e4bfed1299.

Earlier guest build 4B94D61144ECD5D201A5A1097483C735610A9F7BA70AE5E7C2E7356DD3825F56 without Shuffle tested a different paid choice and insufficient funds. The host bought Maintenance for 1,000 in both runs. The guest selected Noisemaker, paid 2,000 and received 10 items (115412 / 115424). With an empty wallet the same selection fell back to Scavenger with 8 items (115811 / 115823). All three runs passed solo isolation across 78 entries. Repeat on separate PCs with headsets and check the remaining cases in [the facility plan](Remaining-work.md#facility-screen-and-individual-loadouts).

On 2027-01-01 the lobby PvP run with build E1979F96704F101E529537A64EDB36D796EAF7FD6284AB6CC4398D3DC42F534C passed CheckOwnSaves -Share in 137 seconds (host 121240 and guest 121250, both 1.83 m). The host chose pairs without bots. Continue alone left the lever locked. Selecting Scavenger enabled launch. The guest approached an inactive panel and saw Scavenger selected without a click. Both entered the raid and shared a found pistol. Both exited without exceptions, with 78 solo entries unchanged. The raid page has no campaign loot controls. Online matching, live headsets, raid paid kits and default isolation across mode switches still need verification.

The earlier host 120621 log showed a delayed-shot failure even though the original script reported success. The probe now excludes lanes with an intervening enemy before measuring the selected runner. Live hit detection is unchanged. The script requires an explicit delayed-shot pass. Host 120936 and 121240 both measured a target at 3 m and a corrected miss below 0.01 m.

## Loose enemy melee weapons on LAN takeover

On January 1, 2027, `./tests/CheckOwnSaves.ps1 -Raid takeover -Seconds 540` passed on disposable desktop host 114202 and guest 114212 with both headsets simulated at 1.83 m, no exceptions and build SHA256 5599093F1EC64438D446045F62497217B5F27C906C7F840A91A384E34AD06DD1. The new host kept the map and pistol and resumed in two seconds at the same position. All five squads were represented.

Of 73 observed loose records, 69 matched generated loot and four were Nanite clubs without generated copies. All four prior drop IDs 230–233 registered as four physical shared items with positional error 0.000 m and angular error 0.00 degrees at registration. The old host created IDs 234–235 only after reporting its departure. They were outside the observed snapshot. The 160 unobserved rolls stayed local. This covers observed loose melee drops, not arbitrary equipment or enemies. Internet, separate PCs and controller pickup remain unverified.

## Checkout before stock replacement

C4.03 passed on January 1, 2027 on a disposable desktop pair (post-0.57.2 SHA256 EF01D436ABE9AD94CFBCB63CC482207CBE62B0F0A9C77293944BE22D32068C7E). Fresh persistent shops now save their initial shelves before the first paid sale. In `./tests/StoreRestart.ps1 -DuringCheckout` the watcher stopped host 112847 after the game flushed the new stock file but before it replaced the payment intent. Guest 112859 had a 250 to 0 debit. The pending file still held all four original boxes and identified the buyer. The staged replacement had three boxes and one delivery of product 101261473. Reopens 112929/112941 and 113006/113018 restored the exact funded account and original stock bytes, the same four visible shelf entries and no free delivery. The account backup stayed at the debited amount, with no second refund.

After commitment, `CheckShopRestore.ps1 -ReplayCheckout` on 113055/113108 preserved the 420-unit Starter payment and source profiles. Pickup failed under a lock and succeeded once on retry. `StoreRestart.ps1 -SplitPurchase` on 113143/113156 and 113224/113237 recovered only the uncollected unit after guest pickup of its twin. All twelve processes loaded the mod at 1.83 m with no exceptions. Solo guards matched 78 entries. The interruption checks intentionally terminate only the disposable game host. Normal-play boxed inventory and physical unboxing remain under C4.07.

## Task storage outage during extraction

C2.11 passed on January 1, 2027 with `./tests/CheckTaskOutage.ps1` on a post-0.57.2 desktop build (SHA256 E0B5E9E30496BF7A903022AE22FAB2EE64EF099B8C7D8CE3EA113DF4C136C1BE). Host 111107 kept the prior readable WorkOrders file byte-identical while a read handle denied replacement from the first facility through the Hub return. Guest 111119 closed its socket after the first blocked Hub save and stayed disconnected for two more failures. The pending native save held exactly one completion of wo_017. After the handle closed the host installed one completion before the guest reconnected. Both players received the 100 XP payment once.

Reopens 111246/111258 and 111327/111340 each found a single receipt per account for wo_014 and wo_017. Both account files, spending records and run history stayed byte-identical. All six processes loaded the mod at 1.83 m with no exceptions. All 78 solo save entries were unchanged. The host stayed running until storage recovered. This does not establish recovery after a simultaneous loss of power.

The independent `./tests/PayoutRestart.ps1 -BlockJournal` control passed on the same build. Host/guest 111438/111450 left one payment record. Fresh processes 111519/111532 recovered it once, retained the assignment ID and filters, advanced the guest contribution from 1/4 to 2/4 and paid the next assignment once. All four logs showed 1.83 m and no exceptions. Both solo roots matched.

## Repeat campaign rewards

C5.03 passed. Desktop checks on January 1, 2027 use independent copies of the same default victory as C3.90 and N1.09. Each second reopen starts from the first reopen.

- Early extraction passed on 104741/104754. Reopens 104916/104929 and 104958/105011 preserved both accounts, payout receipts, spending and progress without replay. Both participants loaded at 1.83 m in each pair with clean logs. All 78 solo entries were unchanged.
- Wipe passed on 105059/105112. Reopens 105239/105252 and 105321/105334 preserved the earlier extraction and new wipe, private stashes, reward records, spending and progress. Both participants loaded at 1.83 m with clean logs and all 78 solo entries were unchanged.
- Full victory passed on 105417/105429. Reopens 105754/105806 and 105836/105848 preserved two extractions, both account histories and spending without another payout. Both participants loaded at 1.83 m with clean logs and all 78 solo entries were unchanged.

## Campaign shortcut after a victory

C3.90 passed on January 1, 2027 with RepeatCampaign -Shortcut on an isolated copy of a completed default campaign. In 103845 the test tried to discard the rejected card twice after Unity removed the accepted card. The local trial now tracks the valid card by ID and checks its content and reader. This is a test-only change after 0.57.2.

Host 104342 and guest 104355 at 1.83 m matched reader 2 and its socket. The guest retained L0 on rejection. A downed guest could not insert L2. Once standing, the guest used card 51 and the reader accepted it once. Both peers took exit 0/2 to Warehouses, then reached Habs, Stilts and Bridge together. Both extracted. Reopening showed two runs with the prior history, private stash entries, wallets, ledgers and order progress preserved. Both logs were clean and all 78 solo save entries were unchanged. Desktop only.

## Co-op 0.57.2 candidate

On 2027-01-01 the compatibility and regression suite passed in 285 seconds. The release DLL SHA256 was FFEDB0D6A2D7620B5044F94CF8E9E34C328EC751363057B21672AE965BBB5BE8. The package matched that DLL. An isolated installation, rollback to 0.57.1 and repeat installation reproduced all 23 files each time. Only the plugin and versioned manifest changed. The network packet layout is unchanged.

- The [N1.05 desktop run](#downed-return-after-layout-refusal) repeated with 102534, 102546, 102658 and 102803. The reader refused 3598A405 and rejoined with 3598A404. Both sides matched 17 enemies, two objectives and eight gear tokens with input disabled.
- N1.11 passed the candidate control with `./tests/CheckHandReturn.ps1`, host 102848, buyer 102900 and new process 102943. With shortened startup waits the buyer returned after 24,979 ms. The same right-hand purchase, item 47 at epoch 1, rebound 733 ms after signed return. Opening the hand released it once at epoch 2. Balances were 10 and 20 and the private pistol and spares were retained. The separate L6 controller comparison remains open.

All seven processes loaded one plugin at 1.83 m. Both solo guards verified 78 entries across two roots. These were desktop checks with disposable saves.

## Downed return after layout refusal

N1.05 passed on desktop on 2027-01-01 with `./tests/ShuffledGuestRestart.ps1 -CompletedProfile 7f63a018-e803-4696-9377-e9df3474be62 -SecondFacility -InfectedStarter Host -Downed -Mismatch`. Host 101525, original guest 101538, rejected guest 101650 and successful retry 101754 all loaded one plugin at 1.83 m. SHA256 70AF9AC4D2D87A8BC6BCBB18A4649FD1F1EBCD856D98F27FD41A3E458B4D0C8A. Solo guard preserved 78 entries across two roots. The previous run on host 101029 ended before the reader verified its board. The host now waits for a readiness marker from the isolated reader.

All guests followed seed -2000510018 to Habs, stage 1, level seed 386793928. The first replacement deliberately reported fingerprint 3598A405 instead of 3598A404 after loading. It never entered play or applied health or gear. Both ticket copies stayed unchanged. The next process on the same host recovered 3598A404 with 23 rooms. Before any input, the downed reader and host agreed on the exact eight transferred tokens, 17 enemy IDs with body, weapon, secondary, death and dismemberment state, and two active objectives including progression. The wrist rows matched the transmitted board and the host compared its copy with native running orders. Co-op health stayed zero and enemies excluded the guest. See also the separate [absent party](#travel-recovery-on-both-peers) and [different guest](#replacement-guest-refused-at-warehouses) checks. This does not cover physical station use on two headsets.

## Replacement guest refused at Warehouses

N1.05 desktop checkpoint refusal passed on 2027-01-01. The prior build passed CheckLocal with compatibility in 283 seconds. `./tests/ReplacementGuest.ps1 -SourceProfile b58ac6b4-563b-44ff-b354-5e23aed51e95` ran host 100141 and guest 100154 on build CB747BC357AA4D51228B79CE9EF17CCD9D639694B11B94AFF4DF87E5C41D469C. Both loaded one plugin at 1.83 m, with clean summaries. Solo guard confirmed 78 entries across two roots.

The host used a separate copy of the stage 2 checkpoint. A fresh guest joined the Hub with a different authenticated identity. Travel preparation refused the replacement, preserved the staged file (SHA256 1A7E2E7B598587E2513908192370B488545174140D96650A71CA958897C17D62), and left the guest in the Hub without loading a level. Both players' original checkpoints and both restored copies retained their hashes. This tests the preparation path directly. The two-headset station pulls in C4.01 remain open.

## Incomplete travel files during write and recovery

C1.05 partial on 2027-01-01 with `./tests/TravelRestart.ps1 -DelayedArrival -InterruptedPeer Host -MissingGuest -Torn` inside solo guard. Writers 095245 and 095257, readers 095430 and 095442. Co-op SHA256 `B7F96A84D6E398A155AFAF7B502BBF5D49253FE43D3185D3C02AE4F9C25E3374`. One plugin per client, 1.83 m, solo guard unchanged for 78 entries across two roots.

Each peer separately attempted to load a disposable half-write before saving its complete checkpoint. The original host copy was staged and the guest copy was final. During recovery both also tried to promote separate verified copies truncated after validation. Host 3894/7789 and guest 1760/3520 bytes were rejected without publishing the destination, deferred health or carried items. Both source hashes survived. The host now publishes prepared health and leases only after successful promotion.

After the absent guest refusal, the original party recovered Warehouses, seed 999918198, layout 89AEA9AF, scores 1100 and 1000. Health applied once per player and the three instances -589187453, 399238798 and -1838513615 matched. This is a later stage in biome 0. The standard shuffled route requires a single biome with six stages. A later biome remains unverified.

## Travel recovery on both peers

N1.05 and C1.05 partial on 2027-01-01 with the same build as the downed Habs test. Both `./tests/TravelRestart.ps1` runs used solo guard across two roots with 78 entries. Each process loaded one plugin at 1.83 m. Host 094157 and guest 094210 first exposed an outdated test decoder. A stage value of 32095 combines room flags, size and six Shuffle options. The verifier now extracts size separately and rejects raid bits on this campaign fixture. TransitDecisionEvidence passed including packed values and out-of-range cases.

- `-DelayedArrival -InterruptedPeer Host -MissingGuest` used writers 094436 and 094448 and readers 094621 and 094633. The host refused an absent guest with staged SHA256 `C8DA2DFFC17208ADC59AB65C1AE85335EE6B970639D60C772C987EEF71BEDC22` unchanged. With the original guest the pair resumed Warehouses at stage 2, level seed 999918198. Scores 1100 and 1000 and carried instances 202190434, -1057206509 and -1445391693 matched.
- `-FacilityShuffle -Uploads -InterruptedPeer Guest` used writers 094752 and 094805 and readers 094912 and 094925. The guest refused 175 instead of 191 without changing SHA256 `EB23C25958EC3792FE4C768EAD47BDB6194D4408EBE98B6BEC802691163DFED1`. Habs resumed at step 1 with level seed 386793928, layout AA1B66E7 and scores 550 and 500. The host recovered the M1911A1 upload and the guest the M4A1.

Both tests compared all three carried instances, applied deferred health once on fresh streams and retired the checkpoints after layout agreement. Both simulated interruption by staging a complete file. A conflicting merchant decision does not prove rejection of an incorrect generated layout.

## Downed return in Habs

N1.05 partial on 2027-01-01. The wounded control used `./tests/ShuffledGuestRestart.ps1 -CompletedProfile 7f63a018-e803-4696-9377-e9df3474be62 -SecondFacility -InfectedStarter Host` on host 093449, original guest 093501 and replacement 093644. The build from the repeated hand test also passed CheckLocal with compatibility in 283 seconds. The separate `-Downed` run used host 093759, original 093812 and reader 093954 on co-op SHA256 `17072AFCA643A8D7F67730662108D5EF29699C4B6D336085A593A991424DB97C`. All six processes loaded one plugin at 1.83 m. Solo guard confirmed 78 entries across two roots on each run.

Both pairs matched Infected Reach 5E04F858 and Habs 3598A404. The host injected lethal damage on detecting lost tracking, immediately before parking the wounded guest. The host and reader both formed bodies. The reader confirmed its original identity, verified layout and disabled actions at arrival. Its only applied health revision was 2, zero health and Down. After one second the native health guard remained at one, the co-op state remained down, actions were blocked and eight distinct drops were acknowledged. The host rejected both stale and new enemy sightings. The wounded control was rejected as downed evidence.

This exercises desktop reconnection to a continuing host. Separate checkpoint refusal, party changes and full enemy and objective comparison before input remain open.

## Two fresh returns on shuffled Infected Reach

N1.09 passed on 2027-01-01 with `./tests/RepeatHands.ps1 -CompletedProfile 7f63a018-e803-4696-9377-e9df3474be62 -InfectedStarter Guest`. The source is a disposable depth-five victory with one small metal container per account and balances 40 and 0. Only history and orders were copied. Host 092705, original guest 092717 and replacements 092758 and 092824 each loaded one plugin at 1.83 m with clean summaries. Solo guard checked 78 entries in two roots. Co-op SHA256 `7B71112526A44EDA050AC54126EEA983A1650242DFE19143448CCD1D52C0B940`.

The first launch refused the bundled Shuffle 1.18.3 because the smoke gate required 1.17.1. After correcting that gate, the log check still required 1.16.0. The updated verifier passed on the same four logs with the exact bundled 1.18.3 requirement. Both lab and bundled Shuffle DLLs had SHA256 `E6657A12272541E51E34DE7F8B77205D29B4BBA345A600CAEA6E1BA50A3515F9`.

Route changes 1 and 2 occurred at 25,624 and 24,871 ms with shortened presentation waits. Both readers used layout 790D770A, 18 rooms and the host's single locked Starter Meat room at 0,13,0,2. Both recovered 12 items including pistol token 6 (seed 1326589733, live chamber, three live magazine rounds, mount seed 1130320565). Both returned the same loose coin tokens and seeds, 7 (-130002198), 8 (-2052203783), 9 (1089262879), 10 (1588499827). No host drops occurred. The second reader retired one loose coin after the same-frame pickup.

## Payment during four missing equipment records

N1.07 passed on 2027-01-01 with `./tests/OutfitLoss.ps1 -ThirdObserver -BurstPayment`. Host 092220, guest 092233 and observer 092245 each loaded one 0.57.1 plugin at 1.83 m with zero exceptions or crashes. DLL SHA256 `198D1E644C5445BEF5EA39392F2EFCCC016C8114D0AA0E9F9C80710C555B6C68`. The first run at 091951 failed the host storage check because the funding fixture reused its deposit ID. The rerun used independent IDs.

Both outfit copies were missing at 141 and 142. Three personal records were omitted at 143 and four at 144 and 145. At 144 only tokens 5 and 8 were current. The host dropped withdrawal 1 before recording the sequence. The ordinary retry debited the guest from 100 to 50 once. The saved account reopened at 50 immediately and again after reconnect. The test uses a synthetic outlet with the campaign wallet and real network request. Physical cash delivery is separate.

The receipt at 152 covered tokens 5 through 10 including the loaded pistol, spare magazine and hand pair. The guest kept only the offline coin. The observer saw removal of six personal items and four worn slots at 152 and a fresh return at 156. The belt released at 30 seconds. Replaying the same logs and both observer evidence scripts passed.

## Fresh process at native startup speed

N1.10 passed on 2027-01-01 with `./tests/GuestRestart.ps1 -ColdReturn -Stacks -PrivateGrid -ParkedReward`. Native startup host 091022, original guest 091034 and replacement 091116 measured 21,695 ms. The original guest closed before the new process started. The reader used the game's native frame limit (-1, vSync 0), with all presentation waits unchanged. The separate `-ShortSlides` control, host 091150, original 091202 and reader 091244, took 24,686 ms with the lab's 45 FPS cap and shortened waits. Those timings have different frame limits and cannot isolate the effect of the waits.

Both runs loaded DLL SHA256 `14E6793BEB79EB64C51808FD4E4F5C66B014B6EFA32EDC8B30EF4B2FECF5B9CF` at simulated height 1.83 m. Each retained twelve private items with both original stacks, loaded pistol and both spare magazines, returned the private extractor pistol, and paid the parked reward exactly once. No host drops or solo changes. The earlier normal runs 090613 and 090808 under the artificial 45 FPS cap took 31,343 and 31,011 ms. Both missed the deadline. Only the replacement lab process in the normal variant now leaves the native frame rate alone. No change to grace or network time.

## Delayed traffic after reconnect

N1.03 passed on 2027-01-01. Run `dotnet run --project tests -c Release -- rejoin` to delay actual client messages on loopback. A changed host, wrong local profile, occupied seat and altered tickets kept the original player and counters. The test rejected the previous floor while the current floor confirmed pose 7 with one account binding. On the old and current endpoints the host rejected each delayed message without changing the pose, clothing, voice, shot, ping, checkout, withdrawal, wallet or route counters.

| Delayed message | First fresh result |
| --- | --- |
| Join while active | New return accepted after parking again at pose 38 |
| Pose 100 with old time | Pose 37 accepted |
| Unseen shot | Shot 2 delivered once |
| Outfit | Revision 2 at 1.75 m |
| Voice | Frame 2 accepted |
| Location or danger marker | Ping 2 accepted |
| ATM withdrawal | Request 1 paid once across retry, balance 50 to 30 |
| Checkout scan | Scan 1 delivered once across retry |

Before the fixes, the delayed withdrawal and scan consumed the returning player's next request number and the delayed ping consumed the returning player's next ping number. Each handler now checks the restart timestamp before advancing its counter.

The companion desktop run used DLL SHA256 `C1FBF77C6E61826B0B2532BB1179D1569208D6C629E423EEB423950E627725D8` with `./tests/GuestRestart.ps1 -Stacks -VerifyDrops -PrivateGrid -ParkedReward -OfflineHost -EarlyReturn`. Host 090226, guest 090238, replacement 090401 and offline guest 090434 all logged 1.83 m. The original guest kept the loaded weapon across 8,067 ms of tracking loss. The late restart returned the private gun, delivered the parked reward once, included all four stack members in twelve drops and restored no duplicates. The offline guest returned safely. Solo hashes were unchanged across 78 entries.

## Active host exit comparison

N1.04 desktop control and forced shutdown passed on 2027-01-01 with DLL SHA256 `548A5D1E5C5A481C34D1C70AABAFBD7883E880FFD026109C5524BECB77D87F86`. Run `./tests/CheckLostHost.ps1` and then `./tests/CheckLostHost.ps1 -Abrupt` separately. All peers loaded the mod and reported simulated height 1.83 m.

| Host and guest logs | Outage | Guest warning | Guest timeout |
| --- | --- | --- | --- |
| 084922 and 084935 | Host sends suppressed for 70 seconds. Guest route retry observed and rejected. | 3,021 ms | 60,000 ms |
| 085305 and 085317 | The watcher confirmed the new profile, executable and creation time before terminating the active facility host. | 3,022 ms | 60,000 ms |

Both guests returned alive to the Hub with the original ticket and Rejoin level offer. Neither received a reward, death, extraction or account change. The solo guard matched 78 entries across both roots. Each host archive failed verification in the opposite mode. The initial abrupt run 085137 timed out before termination because the watcher compared different path separators. The two-PC repeat is open.

## Blocked guest extraction

C4.10 passed on 2027-01-01 with `./tests/CheckTradeRecovery.ps1 -BlockedTube` and DLL SHA256 `7397D9A6CF1DF97F5FEB92BB3D45159AC8D4CA0A7FF075634FFB78272A9F5A6A`. Disposable host 084019, buyer 084032 and replacement 084116 locked both the ordinary account and extraction stages. The host saved an independent copy in the slot folder. The watcher stopped the host before acknowledgement. Neither guest credit nor a deposit decision was issued. The buyer still had only the original container. The first restored pair 084147 and 084159 recovered the exact held account, retained the previous account as backup and reported a single recovery. The next pair 084228 and 084241 had identical account bytes and no repeat recovery. Both showed the original three-part pistol, unchanged container, receipts and balances of 10 and 20. The original blocked profile still matched after the two reopens. All seven processes loaded the mod at 1.83 m simulated height. The solo guard verified 78 entries in two roots.

This requires a writable slot folder. A total storage outage still requires keeping the host running until the retry or physical return. Earlier runs exposed a long filename in Unity and an unsupported backup character. The final encoding preserves both complete hashes inside the existing restore rules.

## Arms Procurement before credit

C2.10 passed on 2027-01-01 with `./tests/CheckTradeRecovery.ps1 -ArmsOrder -InterruptExtract -BeforeCredit` on DLL SHA256 `DA1F1C33E08258EAE39D12CF5F029E9F37AC591FDA8B14DF6B2A1FF502BC4172`. Host 082329, buyer 082341 and replacement 082425 used the disposable scripted Arms Procurement unlock. The failed write stayed at 0/3 when the recovery reader examined the unchanged account. The retry installed the original loaded pistol before the watcher stopped the host. The saved objective still read 0/3 with the expected append pending. The first restored pair 082457 and 082509 applied one credit and cleared the pending record. The next pair 082538 and 082551 retained 1/3 without another recovery. Both reopens preserved the exact account bytes, one loaded firearm, original container and balances 10 and 20. All seven logs showed the mod loaded and simulated height 1.83 m. The solo guard matched 78 entries across two roots.

The later interruption after mission credit also passed on the same DLL with host 082746, guest 082759 and replacement 082843. Restored pairs 082914/082927 and 082956/083008 retained the loaded purchase and 1/3.

Attempts 081458 and 081746 exposed early credit from a shared preview mistaken for personal loot. The guest now identifies the stored wrapper and checks all spawned parts. The first reopen after 081946 restored credit but the test host waited for tutorial XP that was never paid. The final run checked the observed recipients against both ledgers. Recovery here covers intermediate Arms Procurement progress in the co-op checkpoint. Native completion payouts and other objectives require separate checks.

## Shared hand return on a local development build

N1.11 remains open for a release candidate. The 2027-01-01 desktop pair ran CheckHandReturn on build E05939F37E229AB5023DAE9E15E0B0E19E66AB76E1E179CEA7B4A7B3F7DD70E9. Host 080905, original buyer 080917 and returning buyer 081001 all logged 1.83 m. With shortened startup waits, the new process returned after 25,023 ms. The driver took two open-hand samples and waited at least 75 ms from the first snapshot before squeezing. Pistol 47 returned to the buyer’s right hand at epoch 1 with unchanged fingerprint. Confirmation took 733 ms after the host accepted the signed restart pose and 844 ms from route authentication. Opening the hand produced one release and epoch 2. Both accounts matched the single facility payout, seller balance 10 and buyer balance 20. The verifier initially rejected the new release event. Replay of the same logs passed after requiring it in order, as did synthetic failure checks.

The earlier driver waited 220 ms. Host 080712 measured 776 ms after the signed restart, missing the 750 ms requirement. The guest timed out and logged a spawn-room exception during cleanup. Earlier attempts 080312 and 080503 timed from route authentication. Repeat the slower grip and the prompt control on the candidate. L6 still needs real controllers and normal startup.

## 0.57.1 desktop tests

- cap571-impact passed on host and guest in 235 seconds. With five squads present, the Magpies and Breakers investigated gunfire. Both moved closer after the security alarm. Repeating the call and adding another shot did not recruit a third squad.
- cap571-doors passed on host and guest in 151 seconds. Forcing a locked door with 14 bosses alive dispatched two squads. Both scenarios used disposable profiles at 1.83 m.

## 0.57.0, protocol 108.1

- The offline suite passed all 204 checks. The automatic LAN handoff and reload tests used disposable desktop profiles on v200609. The three-player campaign and two-player fallback logs included the known base-game scene error during travel.
- Three players (release57-levelthree) kept the loaded level on host change in 2 seconds. The third stayed down for 65 seconds and revived at 1 HP, 0.35 m from the feet on clear ground. An earlier reload trial stood at the exact footprint. Forced failure (release57-levelhost) recovered through the Hub in 19 seconds and progressed to level 3.
- The raid (release57-takeover) continued in 2 seconds with all five squads represented. The survivor kept their pistol and position. The game restored 69 of 73 loose records and kept 160 unseen rolls. Four dropped clubs had no match.
- Two-player doors (release57b-doors, seed 5, both simulated headsets at 1.83 m) passed in 151 seconds. Both players slid and ran through doors. The test covered late join, glass, penetration, 8,000 J across both halves, sleeping frame struck by a bullet, button shot, three NPC strikes, two-player lock and alarm. An earlier run caught a stale NPC reference when restarting the test bot. The rerun removed destroyed entries in the trial setup before resuming combat.
- Physical headset poses, audible zap quality, independent PC connections and exact enemy equipment after migration remain unverified.

### Earlier 0.57.0 development trials

- The earlier opt-in trials used CheckOwnSaves.ps1 for levelhost, levellost, levelthree and takeover. LAN handoff now runs automatically. Set RETUBED_COOP_TRIAL_INPLACE=fallback only for the forced reload test. The tests compare the actual Facility instance before and after migration. Use RETUBED_COOP_TRIAL_INPLACE=fallback with levelhost to force and verify a reload.
- The two-player campaign, sudden host loss, three-player campaign and raid tests passed on disposable profiles during development. Campaign transfers resumed in about two seconds after detection. The three-player test waited over 65 seconds, transferred a downed teammate, revived them at 1 HP, advanced to level 3 and returned to the Hub. Sudden loss recovered 38 guard records and 72 loose records. Forced fallback took 19 seconds and continued through level 3.
- In the final raid test the survivor kept the facility, position, squad, 60 HP and one pistol. All five squads were represented. The host matched 69 of 73 loose records, kept 160 unobserved rolls, and omitted four unmatched enemy clubs. No claim of exact item or enemy parity. Door damage retention, card readers, the alarm timer, multi-PC and headset behavior still need dedicated checks.
- Two independent tests of echo removal passed locally, one with synthetic speech and one with packaged speech. The released 0.56.0 and 0.55.0 tags both failed the synthetic earphone check on GitHub. The fix is included in 0.57.0.

## 0.56.0, protocol 108.1 (2026-12-31)

Desktop tests on v200609 with disposable profiles and a simulated headset height of 1.83 m. These checks do not cover actual headsets, separate PCs or internet latency.

- Offline suite passed with 204 PASS lines, including revival after two simulated hours, reconnects, squad wipes and the raid blueprint option.
- Doors on seed 5 passed with 126 wings. Shooting one glass triangle passed 393 J onward. The 9 mm and rifle tests measured 26 J and 597 J behind the metal. The frame fell whole at 8,000 J. Late updates, collision, handles, locks, alarms and debris passed.
- Best host and failed switch passed. The faster PC started the level after nine seconds. After a failed move the two players recovered in 39 and 40 seconds.
- Campaign host departure and connection loss both passed. The guest returned to the same position in level 2 and continued to level 3. A separate three-player run kept a teammate down for over 65 seconds, transferred them and revived them with 1 HP. The level still reloads. Early runs exposed a stack cleanup error during return to the Hub. The final three-player run passed in 324 seconds without the stack error. The game can also log a spawn-room equipment error when the trial leaves before equipment arrives.
- Raid takeover and spectator tests passed. A host who is out can keep running the raid. Blueprint sharing, simultaneous voices, reopening a room with a dead seller, dropping and wearing outfits, and carrying a large item passed.
- The two-player grip test passed, including magazine removal and insertion, both terminal levers and shared metal. The drone laser and hit feedback passed. The campaign fixture had no standalone alarm reader, so that interaction still needs a live check.

## 0.55.0, protocol 108.1 (2026-12-31)

- `-Raid doors`, two desktop games, headset at 1.83 m: all passed. 126 wings break in pieces and have handles. A 9 mm round stays in the metal and four break a piece, a 5.56 round comes out with about 600 J. Both PCs miss the same pieces. A guest who heard nothing at first catches up. A door slid by hand stays ajar on both PCs, one player alone cannot pull a locked door open, two can, and the alarm calls the bosses. Both players ran through a door at 7 m/s, and at 5.5 m/s it held.
- That trial found that a handle copied from a ladder brings the ladder's 3.6 m solid rail along. The button rubbed on it and the door did not close.
- `-Raid impact -Squad Stalker`, headset at 1.83 m: passed. Thrown bodies flew 13 to 23 m and lay inside the rooms, in the same place on both PCs. The wall guard was never needed in these runs, so nobody has seen it catch a body.
- The trials run at a capped frame rate, so they do not show what the clear glass costs. Not tried: real headsets, two houses, a guest with an older version, how the siren sounds.

## 0.54.3, protocol 108.1 (2026-12-31)

- `-Raid impact -Squad Stalker`, two desktop games, headset at 1.83 m: all passed. The Berserker's slam showed the game's own small explosion, enlarged, on both PCs. It has nothing in it that hurts or alarms anybody.
- In the run before, the test measured the host's body while it still flew. It then fell into a pit and was put back at the edge on both PCs. The test now waits until a body lies still.
- The Bosses mod alone, headset at 1.83 m: the same slam and explosion, and the walking player was not hit.
- Nobody has listened to the new thud in the game yet. Not tried: real headsets, two houses, a guest with an older version.

## 0.54.2, protocol 108.1 (2026-12-31)

- The Bosses mod alone, headset at 1.83 m, three runs: out of the abyss the Berserker spun at the top for two seconds, came down where the player had stood, lay 0.4 m from there and was up again after the stun. A player who walked on at 2.5 m/s was not hit.
- `-Raid impact -Squad Stalker`, two desktop games, headset at 1.83 m: all passed. The spin took 20 health from the guest and threw them. In two earlier runs the test stopped because a killed player's body flew 47 and 66 m, more than the test allowed. That limit is now 100 m.
- Not tried: real headsets and two houses.

## 0.54.1, protocol 108.1 (2026-12-30)

- Pictures of the Berserker coming out of the abyss showed his helmet, pack and body apart from each other. Each part was moved by itself, though several share one rigidbody. Now each rigidbody moves as a whole. New pictures, headset at 1.83 m, show him in one piece from the rise to the slam.
- `-Raid impact -Squad Stalker`, two desktop games, headset at 1.83 m: the widest gap between his parts and gear was 0.49 m in the air on the host, 0.40 m standing, and the guest saw 0.40 m between his parts. The spin took 20 health and threw the guest. The rest of the run passed too.
- Not tried: real headsets and two houses.

## 0.54.0, protocol 108.1 (2026-12-30)

- `-Raid impact -Squad Stalker`, two desktop games, headset at 1.83 m: both squads that were awake, idle and could walk there went to gunshots, in earlier runs three of three. Four of five squads were measurably nearer to an alarm after 25 seconds, and the fifth had walked 32 m but stood where no way could be measured. In the run before it was five of five.
- The same run: the Stalker's crew knew of nobody until he saw the host. After 22 seconds out of sight he still knew, his friends did not, and after 32 he had forgotten too. The Sniper alone gave the host away to the Berserker, and not to the Stalker.
- The same run: the Sniper left the guest's gun in the guest's hand. The Berserker's killing blow threw the guest's body 32 m and the host's 27 m. Both games had the bodies within 0.3 m of each other, and each player could wake the other. He came back out of the abyss, seen by the guest, hit once for 20 and threw both.
- `-Raid death`: everybody died, and an emptied shop was full again in the Hub. Before, only a raid that somebody got out of restocked the shops.
- `-Raid bots -Squad Stalker`: the Berserker hit both players, the Sniper shot twice, the Stalker struck from behind and fled. The guest saw it and did not hear his steps and doors.
- The Bosses mod alone, headset at 1.83 m: all three dodged, the Berserker jumped at a player on a block of 1.1 m, went over an edge and two railings and came back once each time. There was no place for the block of 2.2 m in this level. An earlier run passed it.
- `-Raid exit`, `-Raid doors` and the code tests passed.
- Not tried: real headsets, two houses, and a mixed room with an older version.

## 0.53.1, protocol 108.1 (2026-12-30)

- The Bosses mod alone, headset at 1.83 m, a real pistol in the hand: with the gun on them for 35 seconds the Stalker stepped aside 11 times, the Berserker 5 and the Sniper 11. With the gun pointing away nobody did. No step came in a charge or while the Sniper aimed.
- The same run: the Stalker ran 0.02 seconds after a look, at 6.8 m/s, and fired 61 times while he fled. Behind a player who looked away he sneaked at 5.2 m/s and fired 22 times on the way.
- Three Timmies fired every 0.15 (Glock), 0.50 (shotgun) and 0.18 seconds (.380), up to 14 m away. The fourth, with the .32, was not in that level.
- `-Raid bots -Squad Stalker`, two desktop games, headset at 1.83 m: the Berserker beat both players, the Sniper shot three times with his laser from 19 m, the Stalker came up from behind, fired from 13 m, fled and fired three more times. The guest saw all three and heard none of his steps and doors. Three earlier runs stopped before that: twice other enemies ended the test player, once the Sniper left before his third shot. The trial now clears guards and robots away.
- Sprint Bob 1.10.3 is inside: 6.75 m/s at most. Its offline checks passed.
- Not tried: real headsets, and whether a guest's gun makes them step aside. How well they aim now was only worked out from the game's own numbers.

## 0.53.0, protocol 108.1 (2026-12-30)

- `-Raid homeschute`, two desktop games, headset at 1.83 m: a guest opened its recycler and the host's game opened it too. A knife that the host had, and a magazine nobody else had seen, both stayed in the basket and were counted. Pressing Recycle twice paid once and left nothing in either game. At the host's machine the guest recycled the host's knife and the host was paid. After the host chose No one, the basket stayed shut and the button refused.
- `-Raid homesgrind`, two desktop games, headset at 1.83 m: each put things into the other's pocket, and the guest put a knife into the host's backpack. Both held a knife and were ground at the start of the run after the full countdown, on the way to level 2, home, into a raid and at the raid's exit (ten seconds). A blow in the machine did nothing. Knife, belt, backpack and their contents were still there after each trip.
- The same run: every squad had 150 health and took half of a hit, the Berserker 300. Their new aim was only built.
- `-Stations`, `-Raid besthost` and `-Raid server` (three games) passed again. Blades, guns and shots against a player in the grinder were only read, a punch was tried.
- The code tests passed.
- Not tried: real headsets, two PCs, a third player, and a host with an older version.

## 0.52.0, protocol 108.1 (2026-12-29)

- The mirror's clothes panel has a helmet and a face slot, which are the player's own, and six slots for pieces of outfits. Two desktop games, headset at 1.83 m (223 s): a hand put an outfit into a slot and took it out, a slot refused an outfit without that piece, helmet and goggles went on, pieces of two outfits were mixed, the picture data had each piece where it belongs, a second outfit pushed the first one out, the slots were full again after the panel was rebuilt, and the guest got each mix with the same ID.
- The hand was the game's own, moved by the test, with its grip simulated.
- The code tests passed.
- Not tried: a real headset, two PCs, and how a mixed outfit that needs smaller pictures looks.

## 0.51.0, protocol 108.1 (2026-12-29)

- The wrist menu's Co-op tab outside a room draws the Hub's multiplayer screen and presses its buttons. Two desktop games, headset at 1.83 m: every page was compared button by button and text by text after each press, on the front page, room list, room details, name, network, code, friends, hosting, description and settings (177 s).
- Over Epic with only the wrist menu's buttons: hosted a private room, joined it with the code, left, hosted a public room, joined it from the list, and was removed by the host (88 s).
- Outfits with pants, helmet and face pictures arrived at the other player and got the same ID on both games on one PC. They showed on the player, in the mirror and in the outfit stash (175 s). All five hats and helmets and all face gear were photographed. Glasses without lenses keep their look.
- A host with 0.50.1 accepted an outfit with the new pieces from a guest with this version and showed the shirt and the backpack.
- The room list and settings on the Hub's screen (94 s) and the code tests passed.
- Pants without a shirt picture, and separate gas-mask.png and face-shield.png pictures, showed as they should.
- `-Raid servermods`, three games: a guest got the missing mod from the wrist menu (195 s). The full `-Raid server` run was not repeated: its check for the number of seats was from before twelve players and is corrected.
- Not tried: a real headset and two PCs.

## 0.50.1, protocol 108.1 (2026-12-29)

- Two desktop games, headset at 1.83 m. The host opened "Host a room" on the wrist menu, saw the three ways to host, went back with the X, and hosted a LAN room from there (167 s). Hosting over Epic from the wrist menu was not run; it sends the same action as the Hub's screen.
- The guide's shirt showed on the guest with auto approve off and the guest's pictures not approved (185 s).
- All ten backpacks were photographed. The picture moves only when a step of more than 2.5 cm runs across it: food bag, work pack and Russo. On the Russo it still crosses a small fold. The Tesr is uneven and keeps its picture where it was. After these runs the search for the place became stricter and parts behind it lost their picture; only the backpack pictures were taken again.
- Not tried: a real headset.

## 0.50.0, protocol 108.1 (2026-12-29)

- Outfits have an ID: the SHA-256 of the pictures as they are sent. They are drawn with whole numbers on the processor, so the same files should give the same ID on every PC. Only tried on one PC.
- Two desktop games, headset at 1.83 m. The guest created an outfit from two pictures: the shirt came onto the table and the outfit into the stash, and creating it again added nothing. The host kept an approved outfit with auto approve off, saw a new one hidden, approved it, got it, took it out of the stash 14 times (12 stayed out), put it on, and the guest saw it with the same ID. The script reported a missing line because that line had been renamed; every check in the game passed.
- The Hub's settings page (94 s) and the wrist menu (157 s) passed.
- Not tried: how a shirt that lies on the floor looks to other players, a real headset, and two PCs with different graphics cards.

## 0.49.6, protocol 108.1 (2026-12-29)

- "Show custom clothes" became "Auto allow custom clothes" (the same setting). Off hides other players' pictures until this player allows them one by one. It never hides one's own.
- Two desktop games, headset at 1.83 m. The Hub's new settings page switches it and back (94 s), and so does the wrist menu without a room (157 s). In the guide's lesson the host saw the guest's shirt, hid it with auto allow off, and saw it again after allowing that one player (167 s).
- The wrist menu's button for more than three players was only looked at in a picture, with one other player.

## 0.49.5, protocol 108.1 (2026-12-29)

- The note on the hosting page said that voices start off in public rooms. They start on, since 0.30.0. Only the text changed. Not run in the game.

## 0.49.4, protocol 108.1 (2026-12-29)

- Room descriptions, the versions in the room list, and a page for each room. The answer to a room list query grew from 20 bytes to 24 and the text, only for PCs that ask for it.
- Two desktop games over the room list, headset at 1.83 m: the host types a description, the guest reads it, a room of another version cannot be joined, the X goes back, and the guest joins twice. The wrist menu's list passed the same steps (157 s).
- A guest on the released 0.49.3 joined a host on 0.49.4. That build showed versions but had no descriptions yet.
- After the release, `-Epic -Raid trioraid` passed in 257 s, headset at 1.83 m: three games on one PC over Epic's relay. Both guests found the public room in the list, read its description and version and joined. In the raid one died and opened the Hub after 25 s, one got out early, the host left last, and all three met again in about 9 s. Rooms of a trial are hidden from players. No change for players.
- Not run: three separate PCs, and the server window's new line.

## 0.49.3, protocol 108.1 (2026-12-29)

- Rooms compare the protocol and `RoomBrowser.Together`, not the build of this mod.
- Two desktop games over the room list, headset at 1.83 m, the host on 0.49.3 and the guest on another build that calls itself 0.49.99. The guest joined, left and joined again, and all rewards were right (93 s). The builds differed only in their version number.
- After the release, headset at 1.83 m: a raid between 0.49.3 and another build (same layout, no loot missing, 167 s), and a normal level that a player on 0.49.3 joined late (191 s). Both passed. The published zip, the installed file and the tested file are the same.
- A raid with three, one of them on another build: the first one out opens the Hub, the second finds it in 2.8 s and the host in 2.7 s, and all three are together again. Every step passed. The run counted as failed only for the game's own error in `FacilitySpawnRoom.WaitAndGiveEquipment`, which the other raid trials already leave out. Now this one does too.
- The trial was out of date and needed four changes: it presses Continue at the last scoreboard, leaves the Hub's screen alone, and the Hub to meet in uses 127.0.0.2, because the raid's host holds the ports on the same PC. No change for players.
- Not run: two builds over Epic, and three separate PCs.

## 0.49.2, protocol 108 (2026-12-29)

- Players reported "Other RETUBED version" between equal versions (issues 1 to 4). The mod compared the module ID of `Footlong.dll`. RETUBED compiles that file on each PC. Compiling the same sources again on this PC gave the same code and another ID, because the debug file records the .NET that ran the compiler.
- Two desktop games over the room list, headset at 1.83 m, the guest with a second copy of the game whose `Footlong.dll` has another module ID. Before the fix the guest never got a room it could join. With it the guest joined, left and joined again, and all rewards were right (86 s).
- Not run: two PCs that each built RETUBED themselves, RETUBED 0.3.3 or 0.3.4, and joining over Epic. All of them use the same number.

## 0.49.1, protocol 108 (2026-12-28)

- The Berserker has 200 health instead of 180. One number, built and not run in the game.

## 0.49.0, protocol 108 (2026-12-28)

- Run in the Bosses mod, which shares this code. One desktop game, headset at 1.83 m.
- Breakers with a guard between them and a civilian: 12 shots with the guard in the way, the civilian dead after 7 seconds, the guard alive. A guard put right in front of the gun: a Breaker shoots, a Warden holds his fire. Before the last fix a Breaker held his fire too.
- The Berserker charged through a guard: thrown 4.2 m, health 100 to 60. In two runs he flew into one: thrown 8.4 and 9.9 m, health 100 to 20. In two others he dived from about 4 m and passed over the guard.
- Every kind of line the Berserker has played right after a yell. The mixer took 6.0 for his voice and 9.0 for his launch.
- 58 heavy steps at volume 4. One run before that had none, for a reason that was not found; the next two had 58 each.
- Not run: the steps on a guest's side, how it all sounds in a headset.

## 0.48.0, protocol 108 (2026-12-28)

- Two desktop games on one PC over LAN, headset at 1.83 m. The host left a raid, waited 15 seconds and went. The guest had the raid running again after 50 seconds, on the same spot (0.0 m off), with the same map, squad, number of starts, 60 health and the pistol in the holster, and 36 new enemies. The guest left later and met the host in the host's Hub.
- At first the guest was put back to the start: the machine there holds a new player for some seconds. The move now waits for it.
- A raid with Timmies: a guard who was awake stood 2.5 m beside them for 19 seconds. Neither went for the other and both lived, while the squad fired 40 shots at the player. The run then stopped at a later step that counts new fear, because they had been scared just before.
- Code tests: the quick set.
- Not run: a host who crashes or loses the connection, squads meeting each other as friends, three or more players in a takeover, Epic between two PCs, a takeover with a gun in the hand (a desktop game cannot give one back after loading).

## 0.47.0, protocol 107 (2026-12-28)

- Two desktop games, headset at 1.83 m. The microphone cleaner knew 40 of 40 pieces of what the speakers played. An enemy 76 m from the host and near the guest fell over when its head was gone.
- A raid: 17 rounds of 9 mm broke a door. The host broke five more, and the guest saw all six open. At first no bullet counted, because the game tells only `SurfaceMaterial` of a hit on a door.
- A raid left through the last exit by both, with its item destroyer standing open. What they carried was not counted.
- A raid of 200 seconds with all five squads: none of them died, and each walked away from its start. In the user's own raid before this, four squads had wiped each other out after 3.5 minutes.
- The Hub with two players: machines 4.2 m apart, stash, upgrades and spawner used by the other player.
- The Bosses mod alone: the Sniper was never more than 28 m from the Stalker, and a Berserker frozen on purpose ran on.
- Code tests: the voice cleaner, and a downed player who is being woken keeps 10 seconds.
- Not run: a headset, echo in a real room, melee strength, the Berserker's new speeds, more than two machines, a guest's bullets on a door, grenades on a door, Epic between two PCs.

## 0.46.0, protocol 106 (2026-12-27)

- Two desktop games on one PC over LAN, headset at 1.83 m, the guest's PC reported as three times as fast. The room moved in about 3 seconds and nobody was moved in the Hub. The leader started a level on the other PC with the leader's friendly fire and exit gun settings. That PC's own lever did nothing. It left the level, got its own settings back, and the leader's PC opened the room again.
- The same, with a new host that cannot open the room: both were back in the leader's room after 40 seconds, and it did not move again.
- A raid with two games: the host broke six doors of three kinds. The guest saw the same six broken, could walk through, and could not close them.
- Code tests: three sessions with a slow host line, equal PCs, and a fast PC on a slow line. The right one was chosen each time, only the leader's levers counted, and everybody knew the leader.
- Not run: a move over the internet, more than two real games, a PC that is really faster, online raids started by a leader who is not the host.

## 0.45.0, protocol 105 (2026-12-27)

- Two desktop games, headset at 1.83 m, one raid with 12 starts, the guest as squad 12. Both PCs placed the same nine extra start rooms, 53 to 316 m from the next one. The guest entered 110 m from the host, died, and both met at the last scoreboard and in the Hub. The host sent this one guest 50 to 79 kB a second.
- The squads alone, headset at 1.83 m: all 14 packs with a keycard and loot, and the Stalker and Breakers 1 and 2 cut a player. Vests over shirts seen in pictures. Chest armor: Sniper HG1, Stalker, Wardens and Berserker HG2. Teamwork: Timmies and Wardens called out, split up, went around or searched. Breakers and Magpies did not see the player in that run; Breakers, Magpies and Timmies searched in the run before.
- The Berserker on Stilts reached a player at 5 of 5 far places and broke doors on a charge and in flight. Two of six side-step rounds failed, with a crate or ceiling right beside the player.
- Code tests: twelve sessions in one room and one raid as twelve squads, a thirteenth kept out. Movement of twelve players at 25 a second is 289 kB a second for the host.
- Not run: more than two real games at once, twelve voices, broken doors, blades and packs on a guest's screen.

## 0.44.0, protocol 104 (2026-12-27)

- Two desktop games, headset at 1.83 m, one raid. Host at 60 and guest at 50 health in the Hub, both full at the start. The guest got a kill and died, waited at the last scoreboard, and the host got out and joined them there. Each saw the other and the other's board, with the guest's kill on it, counted down from 5, and they met in the Hub.
- The Berserker alone on Stilts: a charge over 12 m hit a player who stood still, one over 17 m missed a player who stepped 1.8 m aside and ended at a wall. The same for flights over 11 m and 16 m. A climb of 5.5 m and a dive.
- Code tests: the last scoreboard with three players, one of them leaving, scores, the countdown and voice levels.
- Not run: Save and quit from the last scoreboard in the game, the end of a normal run, a dedicated server at the last scoreboard, how loud the voices are to the ear, the guide's hurt lines, the loot fix with something really picked up.

## 0.43.0, protocol 103 (2026-12-27)

- In the Bosses mod alone, headset at 1.83 m. With stand-in recordings: the charge-up and the flight lines played, a 26 second line stopped at the hit after 8.8 seconds, one impact sound a hit.
- On Stilts: a 3 m climb and a dive over 21 m, 100 to 20 health, and he was back on the floor and went on fighting.
- Not run: with a guest (the guest's scream stops by a message from the host), a higher climb, how the impact sounds.

## 0.42.0, protocol 103 (2026-12-27)

- The Berserker's torpedo, in the Bosses mod alone with the headset at 1.83 m: launched when his friends died, 8 m, 100 to 20 health, thrown at 11.7 m/s. Then about 112 m of way through halls and doors in 9.7 seconds, 22 m/s, flat in the air, 100 to 20 health. Not run: with a guest, the launch after lost health, the scream (no recording yet).
- Every test now keeps the headset 1.83 m above the floor. Not run in a co-op trial yet.

## 0.41.3, protocol 103 (2026-12-27)

- The Berserker's lean. Before: 60 to 95 degrees at 7 to 9 m/s, chest flat. Now the chest stays within 20 degrees of upright at 10 m/s. The lower body still trails behind, up to 63 degrees from head to foot. Measured in the Bosses mod alone, not at 6 ft head height and not as a guest.

## 0.41.2, protocol 103 (2026-12-27)

- The first blow of a charge does 40 damage. Only built, not run in the game.

## 0.41.1, protocol 103 (2026-12-27)

- Bosses mod by itself: the Berserker spawned in his vest (chest Sosig_WithKevlarHG2), hit for 25, and an 8 second daze ended after 2.0 seconds. Running into a wall and the vest on a guest's screen were only built.

## 0.41.0, protocol 103 (2026-12-27)

- The Berserker charges at 10 m/s. Only built, not run in the game.

## 0.40.9, protocol 103 (2026-12-27)

- A setting has another name. Only built, not run in the game.

## 0.40.8, protocol 103 (2026-12-27)

- Only built, not run in the game.

## 0.40.7, protocol 102 (2026-12-27)

- Only built, not run in the game. `[Raid] Loot worth` in the log shows what each raid section got.

## 0.40.6, protocol 101 (2026-12-27)

- Facility Shuffle 1.18.1 in normal levels: a run was stopped after three of five levels. Loose magazines that fit a gun of the level: 4 of 7, 1 of 2 and 6 of 16. Exits of levels 1 and 2 were one tier better.
- The new raid loot was only built, not run in the game. An error there falls back to the game's own loot for that shelf.

## 0.40.5, protocol 100 (2026-12-27)

Two players on desktop on one PC, no headset.

- Raid, seed 6, Stalker squad: the Berserker ran 7.5 m/s, threw host and guest at 8.3 m/s and took 25 health a blow from each. He dropped both brass knuckles.
- The Sniper fired three times with a laser each time, 20 to 32 m away. The guest saw the laser. A hit took 10 health from the desktop player, whose body is very low; a standing player should lose about 40 in the chest. Not checked in a headset.
- The Stalker ambushed and fled in one full pass. In the last run he waited 4 m from a player on a lower floor and did not strike. His code did not change.
- Five normal levels with Facility Shuffle 1.18.0: a gun in every gun room and every exit room, the game's own number of enemies on levels 1 to 4 and 150 percent on level 5, and the level's own squad in each.
- Extra squads by chance, and the Stalker alone, were not run.

## 0.40.4, protocol 99 (2026-12-27)

Two players on desktop on one PC, no headset, 45 pictures a second. Raid with seed 6; the map fingerprint was the same before and after.

| Host | Before | After |
|---|---|---|
| Building the map | 6.2 s | 5.1 s |
| Waiting for loot | 4.8 s | 0.6 s |
| Longest freeze while squads arrive | 0.64 s | 0.06 s |

- Closed boxes hold their loot back until they are opened. The wait counted them as missing and always ran out its 4 seconds.
- One freeze of about 0.4 s is left at the moment the level opens.
- Squads in a raid, in a normal level and alone: passed. The time for the Breakers to walk to distant shots is now 170 instead of 90 seconds, since a detour can be 130 m. The check that keeps a squad member off a shelf was not seen in action; a run before it had one stuck there.

## 0.40.3, protocol 99 (2026-12-27)

On desktop, no headset.

- **Folds.** 14 guns and 6 sights, folded, in a holster and on the ground, compared with the real one, also after a hand-over: 38 right, none wrong, 2 without a result (the USAS-12's stock did not move). Four small rear sights were too small for the comparison.
- **Pouched magazines.** Their rounds showed for both players.
- **F45-Redux 4.3.1.** Two players on the Friendly 45 Range: a pot and a can broken by one broke for the other, both ways. The 23 things on the tables were the same for both, and the guest had no second set.
- **DoomTubed 1.0.1.** Only read. There was no Doom WAD to try it with, so the message in a room is untested.
- **Squads.** In a raid with seed 6, all 10 unreachable places that squad members were sent to were corrected. The game's own enemies are unchanged. Median time for one picture as played: 2.8 ms.

## 0.40.2, protocol 99 (2026-12-27)

On desktop, no headset.

- **Sights.** All ten reflex sights showed their dot, the real one and the copy in another player's hand. The EXPS3 kept it on a SCAR-L CQC and an M4A1 through two hand-overs, and arrived whole when taken off the gun and handed over in the same moment. The missing dot from a play session was not reproduced.
- **Sight check.** It found and mended a dot that was made to fail in four ways: no picture, dark, far off and glass off.
- **Name tags.** Pictures from five sides, bare head and three helmets: whole name, higher on the head.
- **Hand-overs.** The two-player gun, magazine, keycard and loot tube trial passed. The new retry after a failed hand-over was not forced in a test.

## 0.40.1, protocol 99 (2026-12-27)

Two players on desktop on one PC, `-Raid squadcost`, seed 6, the host's pictures not held back. Median time for one picture, before and after:

| | 0.40.0 | 0.40.1 |
|---|---|---|
| No squads | 2.4 ms | 2.4 ms |
| Squads as they are in play | 3.4 ms | 2.6 ms |
| All squads awake | 6.0 ms | 3.2 ms |
| All squads fighting around the host | 7.2 ms | 5.1 ms |

- The guest's multiplayer work with all squads awake went from about 2.3 ms to 0.5 ms for each picture.
- The game's mixer took volume 2 for every squad's voice and 1 for the Stalker's.
- Names looked at in pictures. After that they were set to turn along a little sooner, which was only built and not measured again.
- Not tried: a headset, and how loud the voices sound by ear. The trial ends without the guest leaving, so it reports the guest as timed out.

## 0.40.0, protocol 99 (2026-12-27)

All on desktop on one PC, two or three players.

- **Raid maps**: 30 seeds checked piece by piece, all follow the rules in [Raid mode](Raid-mode.md). In play: five seeds, the same loot count for every player.
- **Bot squads walk around**: `-Raid walk`, seeds 6 and 8, 200 seconds with no player near. Every squad got 14 to 86 m from its start. `-Raid bots` for Timmies,
  Breakers and the Stalker; the Magpies and Wardens in `-Raid goals`, with five squads in one normal level.
- **Raids with three players** in two squads, shopkeepers freed in a raid, and a Gun Game and a Survival match on Nuketown with two players: passed.
- **A guest's hit counts** when the host's own bullet misses (`-Raid modes`).
- **Melee**: hammer, fist, stab and leaning on somebody, host and guest, on players and on enemies.
- **The guide** gives way with his hand and can be held by it.
- **A server that needs a mod**: guests are sent off, told why, and get the mod from a list in the test. Not tried with the real list on GitHub.
- **An old separate Facility Shuffle** (1.16.0) on the guest in a raid, and on the host through five shuffled levels: same maps and loot for both.
- Not tried: how voices, marks and shoves feel in a headset, folding guns and rounds in held magazines by eye,
  and grabbing a downed player again after a journey.

## 0.39.0, protocol 99 (2026-12-26)

- **Everything that changes the normal game starts off, and each part has a switch.** `-Extras off -Real`: 11 switches on the Co-op page and one for each of the
  five mods inside work without a restart. Dispenser ammo goes through its three settings. Two players, on desktop.
- `-Extras off -Solo`: two levels and the way home with all five loaded but off. Facility Shuffle reports its features off and enemies at 100%.
- `-Solo` beside GameModes 0.2.8, Nuketown 0.1.0, Configurable Wrist Menus 0.1.0, ShoulderTweaks 1.0.0 and TubeKit 1.4.0: all load, no errors. Nuketown and matches were not played.
- 201 offline checks. Not tried: the sounds, music and dispensers by ear and hand with the switches off, and the exit guns and shopkeepers after they got switches.

## 0.38.0, protocol 99 (2026-12-26)

- **Host settings and mods in the server's window passed on desktop.** `-Raid server`, three games: the pages, the difficulty reaching both guests and the
  list of mods, then two levels, a wipe and a range. The lab stopped this run on the way into the raid because the PC ran out of memory. The raid had passed with 0.37.0.
- `-Raid servermods`: a guest without the server's mod was sent off in the Hub, one who lost it in a level went to their own Hub, and both were told its name and version.
- Knockback, your own body, distant gunfire and bot squads in normal levels start off now. Built after these runs, not run again.
- ShoulderTweaks 1.0.0 and TubeKit 1.4.0 were loaded in all three games.

- **The server window works from the game's opening screen.** A short `-Raid server` run, three games. One click started the server, it went to
  the Hub, opened its room, both guests joined and level 1 ran. A second short run started it by itself with that setting on.
- In the first run the lab's check of a late shot at a running enemy missed (0.46 m). It hit in both runs of 0.37.0, and that code did not change.

## 0.37.0, protocol 99 (2026-12-26)

- **Server passed on desktop with two players.** `-Raid server`, three games on one PC over LAN. The server was started with a mouse click
  in its window. Both guests joined and saw only each other. One pulled the lever, the other called it off, then the level ran. A guest
  pressed Continue, level 2 came, both went down and all were back in the Hub. A range and a raid with one squad each followed. After both
  left a level the server was back in the Hub with an open room after 73 seconds. It opened a new room after the old one was lost, and stayed closed once stopped.
- One error on the server, in the game's own clean-up of a held stack of items (`MultiGrabInstance.Dissolve`). Nothing after it failed.
- Unit tests: the server's flag, lever requests, player counts and squads.
- Not tested: internet rooms, a start by itself, a third player on a server, a headset, and hours of running.

## 0.36.0, protocol 99 (2026-12-26)

- **Hub respawn, leaving and the wrist menu's room list passed on desktop.** `-Raid homes`, two games. Both players were down in the
  Hub at once: a trigger held since the fall and one held for 2 seconds did nothing, 3 seconds brought each out of a usable spawner
  with full health, and each saw the other come out. The guest left in the Hub, joined again from the list, left in a level (gone for
  the host after about 3 seconds), joined the running level from the list, and was in the Hub 8 seconds after the host left it.
- The list was filled with made-up rooms that led to the lab's host. Real rooms over Epic and Tailscale were not tried from the wrist menu.
- Unit tests: nobody bleeds out in the Hub, two downed players are no defeat, a spawner works only there.
- Not tested: a headset, and the large tutorial room's spawner with a finished save.

## 0.35.0, protocol 99 (2026-12-26)

- **Squads do not share machine resources or the recycler upgrade in a raid**, a dead squad's resources go to living enemies' backpacks, and
  guests pay for what they buy at a level machine. Before, a guest's purchase there cost nothing, also outside raids.
- `-Raid againsthost`, three games, 35 ms and 1 % loss: both guests as a squad against the host. Separate pools and recycler levels (0 and 2), a
  guest buys, takes out and recycles for the own squad, no enemy can wake a guest and the partner can, the host dies, two packs go to two
  enemies, one enemy is killed and the pack lies there with its contents, the raid goes on 40 s for the two, all meet in the Hub.
- **Doors that hung half open.** `-Raid goals` stopped with two Magpies at one door for 150 s. Two causes: waiting enemies press the button every
  two seconds and it toggles, and a sliding door that a body holds never counts as open. Now nobody presses for a door on its way, and a
  door that hangs for 6 s opens. A squad also notices when it stands still, and its leader waits 12 s at most. Passed after that.
- Four copies do not fit into 31 GB. Not tried: a raid with four, whether a guest sees the packs in the dead enemy's backpack, a headset.

## 0.34.1, protocol 99 (2026-12-26)

- **Whoever is out of a raid early waits in the Hub until it ends.** Before, the shops gave up on the host after 20 seconds and closed the
  connection with "Lost the host shop board". Two-player trials missed it, because their host leaves within seconds.
- `-Raid trioraid`, three games, 35 ms and 1 % loss: host and one guest as a pair, the other guest 98 m away as their enemy. Name colors, no
  harm inside a squad, red after a hit, the enemy dies and waits 35 s and more in the Hub, the friend leaves, then the host, all three meet again.
- Not tried: a raid with four.

## 0.34.0, protocol 99 (2026-12-26)

Three desktop games on one PC with 35 ms, 10 ms jitter and 1 % loss. No headset.

- `-Raid trio`, two guests 16 m from the host: clothes, movement (125 to 210 ms late), voices and muting one, own hits at once (2 of 2, once
  2 of 3 confirmed), gun handed over with its rounds, shots at a running guest (10 of 15 over five runs, the misses to both sides, on a PC too
  slow for three games), shot back, friendly fire off, punch, waking, grenade, and one leaving with a gun: it is there again after 30 s.
- `-Raid triohub`: each guest uses the other's stash. Both take one item of the host at once: one gets it. Both buy one upgrade at once: sold once.
- `-Raid timmys`: each fires, reloads, drops, picks up again with the same rounds, and leaves the gun with them.
- `[Exit]` lines: the exit of the first level has its gun, the same in all three games. `RETUBED_LISTS=1` rolled 6000 more: none without.
- Found on the way: a dropped pump gun had an empty tube, and exits kept asking for guns after they had one in a case.

## 0.33.0, protocol 99 (2026-12-26)

- **Each squad has a goal, and three squads can be in a normal level.** `-Raid goals`, two copies, passed: Timmies without good rifles stray,
  Magpies steal, drop it when killed and leave through an exit, Wardens guard a door, spot the player and hunt over 60 m, Breakers run to a
  guard's shots 26 m away, and the guest sees the squads go. Not tried: a goal in a raid, the Stalker's new choice, Timmies running to a friend.
- **Shots, turrets and explosions fade by one rule** (`GunSound.cs`). `-Raid sounds`, two copies, passed. Behind a wall, on the weapons' own
  line: a player's rifle -17 dB at 20 m, -35 at 100, -42 at 200, -57 at 690. A guard's rifle -20, -37, -42, -56. A grenade -15, -26, -33, -46.
  Pistols end between 200 and 340 m there, pocket pistols between 100 and 140, silenced rifles between 20 and 50. No turret fired in the test.
- **A shot nobody can hear is not played**: 3 microseconds instead of 29. Forty a second from 300 m, heard, cost 0.9% of one core against 0.2% for none.
- **Players' voices play on the game's own line for speech** and fade to 1% at 700 m, before walls. At most one skip in 12 seconds of speech.
- **Enemies far from the host speak again.** The game only let them within 40 m of the host. The guest was sent one line in 45 seconds of walking.
- Not in a headset, not with three players.

## 0.32.0, protocol 99 (2026-12-26)

- **Trapped shopkeepers are certain in their own levels** (before: Fashion 20%, Pocket 10%, Canned 25%, Hoarding 1%), appear when any
  player still needs them, and count in each player's own save.
- **They also appear in raids**, in a part from their own facility, behind that room's own card lock.
- **The bot squads visit normal levels**, one per facility, half of the time.
- `-Raid runs`, two copies: all five levels with everybody rescued on the host and nobody on the guest. Every shopkeeper was there on both,
  all five ended up in the guest's save, and both saw each squad. Its last check failed: the bots knocked out the test's host after every level had passed.
- `-Raid rescue`, seeds 4 and 5: same rooms and locks on both. Seed 5 passed in full. In seed 4 only the host's half ran, a mistake in the test.
  Cards for each lock lay in the seed 5 map. Nobody walked from a card to its room.
- `-Raid solo`: a level without a room, with its shopkeeper and three Timmies who fought the player.
- Not in a headset. Not tried: the Stalker or thrown grenades in a normal level.

## 0.31.5, protocol 99 (2026-12-26)

- **Guests can pick up hats and packs that lie on the floor.** The host looked from the guest's head to the item's origin, which lies
  below the floor for some of them, and refused. In two real sessions that was 27 refused pulls from about a meter. Now the middle or
  top of the item's body counts too. In the trial a hard hat and a sling pack failed the old check, depending on how they fell, and passed the new one.
- **A shopkeeper who dies in the Hub no longer ends the room.** The shops stay shut until the Hub loads again. This ended a real session on 0.29.1.
- One error from something that just vanished no longer ends the session. Lasting errors and the mod's own checks still do. Not provoked in the game.
- `-Real` with two copies passed. It now also drops three things on the floor and loses a shopkeeper before the run. Not tried in a headset,
  and not checked: the shops opening again after the run, and a shopkeeper who dies only in the guest's game.

## 0.31.4, protocol 99 (2026-12-26)

- **Raids load in less than half the time, with the same maps.** The totals given before left out the filling step that follows
  "Completed generation". At 72 frames a second it took 20 s alone, since the game waits a frame after each piece of loot.
- `RaidLoad.cs`: 16 pieces of loot per frame (20 s before, 3.5 s after), doorway light read at once (rooms 5.6 s before, 1.1 s after),
  the game's small hallway rooms with plain numbers (3.2 s before, 1.6 s after on average). `RaidMap.Route` without dictionaries and no
  repeated try (map plan 3.3 s before, 1.7 s after on average).
- `RAID_PLANS=30` with `CheckRaidMap.ps1`: 30 maps, each equal before and after the small rooms, down to every cell and patrol.
  One full map: all 1,119 loot spots hold the same, 1,011 items in both.
- `-Raid exit` with two copies passed. Same exits and hot rooms on host and guest. Built in 14 s, filled in 5 to 6 s. Not in a headset.

## 0.31.3, protocol 99 (2026-12-26)

- Sprint Bob 1.10.1 is inside: its fixed sensitivity is 50% instead of 100%. Its offline checks and `-Extras all -Real` passed.

## 0.31.2, protocol 99 (2026-12-26)

- Sprint Bob 1.10.0 is inside: 7 m/s at most, no settings except its switch. Older saved values are ignored.
- In the game, a boost far beyond what bobbing gives still moved the player at 7.0 m/s, and the page has one row. Its offline checks passed.

## 0.31.1, protocol 99 (2026-12-26)

- Sprint Bob 1.9.0 is inside. Its page is always in the options, with a switch that works right away. It is off for new players.
- While it is on, clicking the stick does not sprint. Checked in the game with a pressed stick, hold and toggle: 2.5 m/s with it on, also when
  a sprint was already running, and 4.5 m/s with it off. In a raid against strangers, where co-op takes its boost away, the stick sprints.
- `-Extras all -Real` passed. Not tried in a headset.

## 0.31.0, protocol 99 (2026-12-26)

- **Automatic updates were broken from 0.29.0 to 0.30.1.** The recordings made the plugin 76 MB, and the launcher reads none over
  64 MB, so it did not know the mod and refused the update. They are now in a `Voices` folder beside the plugin, which is 6 MB.
  With the launcher's own code: 0.28.0 to 0.30.1 refused, 0.28.0 to 0.31.0 accepted, 0.30.1 to 0.31.0 refused but installs by hand.
  All 666 recordings load, and both players heard the same ones in a raid. `Package.ps1` now stops at 60 MB.
- Five other mods travel inside the plugin (`Extras.cs`), off by default. New lab option `-Extras all|off` installs only this mod.
- **All on**: the five started in both games and the pair connected. In a run, both built the same shuffled order and level sizes over three levels.
- **All off**: none started, and the switches on the options page worked.
- The launcher still sees one plugin ID in the file, which its automatic updates need.
- Errors seen in these runs: one to two on the guest, inside the game's own code, when a level unloads while a hand holds something.
  They were there before this version. The late join trial counts them and reports a failure, although each of its own checks passed.
- Not tested: a real update from GitHub through the launcher, or a player with a separate mod joining one with the built-in one. Both are the same file, so they should match.

## 0.30.1, protocol 99 (2026-12-26)

- For RETUBED 0.3.2 and game build v200609. **0.30.0 froze the host there** when a melee hit landed: a rewritten game method lost
  its way out of a try block. `Jumps` keeps it.
- **0.30.0 made enemies forget whoever they saw clearly.** `LostTargets` patched a method of a struct that returns a struct, and the
  answer was written over the enemy's memory. The new `sight` trial stands the host in front of enemies and sends the guest
  past them. Before, nearly none noticed. After, nearly all with a clear look did, mostly within about a second. 11 went for the guest.
- **Long frames in a raid.** The host had one of 45 to 50 ms every second from searching the level for order givers. Now 22 to 26 ms at worst,
  where the trial's own limit is 22 ms. A guest had up to 160 ms when a squad came near, 24 ms for each hit it took and 40 ms for
  the first. No part of the mod took longer than 35 ms in the last run. All on one desktop PC, not in a headset.
- **Loading a raid**: 39 s in the owner's headset raid on 0.30.0, 23 s for the same map in the lab.
- Recordings go through the game's own voice sound, at one loudness. Voice chat follows the game's volume. Nobody has listened yet.
- Loot that a guest wears or carries counts for the host's orders after a level. Tested up to the credit, not with a real walk out.
- Internet play was not tried on the new game build.

## 0.30.0, protocol 99 (2026-12-25)

- **The raid's card opened the campaign page as well** in 0.29.x, so the lever started a campaign level. The copied card kept
  click entries of the original. The trial only pressed its button and missed it; it now presses the card as a ray does.
- **Things popped in and out on the longer landing.** The Hub's baked hiding still knows the old wall. 20 of 48 views lost
  something. All cameras in the Hub go without it now, for no measurable cost.
- Stations stand across from each other. Other players' gunshots end at 20 m; whether that sounds right is for ears.
- Clothes and voices of strangers start on. A choice about somebody's clothes outlives the way into a level.
- The clothes station, the guide pointing at it, and his new line. He gets up after 20 s without a blow.
- **An enemy whose target had just been removed stood still** and failed every frame. 62 errors in one raid trial, and also in
  the owner's logs of 2026-12-23. It is the game's own code; `LostTargets` answers with where the target was last seen.
- 197 unit tests passed, with hand positions that arrive in bunches played out evenly.
- Open: how clothes choices were reset on the way into a level was not caught in a log. Both possible causes are gone.

## 0.29.1, protocol 98 (2026-12-25)

- **The mod's menus did not bring the game's ray from 0.20.0 to 0.29.0.** The game shows it only to who looks at a screen that
  asks for it, from less than 2.5 m. The trials clicked buttons without the ray's own switch and missed it. The trial with
  inventories now checks that the ray comes for a screen of this mod and goes again. The owner pressed Host in the headset.
- Open: in one run of `-Inventory` the host lost a knife that the guest had put down. The next run was stopped before that step.

## 0.29.0, protocol 98 (2026-12-25)

- **Joining a running level was broken from 0.20.0 to 0.28.0.** Messages travel in bundles since 0.20.0. The host refused a
  bundle from anybody still in the Hub's room, so it never saw the question to join. The unit test did not bundle and missed it.
  It bundles now, fails on the old code and passes on the new.
- `-Late` passes: the guest came into level 2 with his own gear, saw wounds from before, and went on to level 3 with the host.
  Only 1 of 5 wounds survived the first sending. The second one now follows after 5 s instead of 15 s; not run in the game since.
- A raid against each of the five squads passed in 227 to 237 s, every bot with his own stats, guns and gear. The Timmies,
  Magpie 2, Breaker 2 and the Stalker spoke with recorded lines.
- The silent Stalker passed in 241 s. He opened two doors on his own, and the guest skipped 52 of his steps and 10 door sounds.
  A door that somebody else used afterwards sounded again.
- A Breaker raid passed in 231 s: Breaker 1's grenade went off, Breaker 2 threw two up to 13 m, Breaker 3's second gun fired 16
  shots, enemies ran from grenades 6 times and the guest saw 3 blasts. Before that, two grenades at once kept enemies from
  running at all. The double reload has not happened in a trial yet, and enemies in the facility mode were not tried with grenades.
- Unit tests: 196 passed.
- Not tested: a headset, two PCs, how the silence is to the ear, the voices of Warden 2, Warden 3 and Breaker 1 in a raid.

## 0.28.0, protocol 97 (2026-12-25)

- `-Guide` passed in 149 s. The trial shot him through the game's own damage code and cut him as a guest's blade does. Both
  games counted 16 wounds on him, with the same marks in the same places. He lost no part and no mustard.
- A raid against Breakers passed in 229 s. The host shot one twice, and the guest saw both holes and the mustard. Breaker 2 spoke
  with recorded lines. In a raid against Timmys, Timmy 1 did.
- With the connection cut for 8 s in every 45 s, sharing passed in 233 s. A raid went on without anybody losing the room.
  That raid's trial stopped on a check of the bots' fear, which later passed without cuts.
- Not tested: a headset, two PCs, real shots or blades from a guest.

## 0.27.0, protocol 96 (2026-12-25)

- `-Guide` passed in 151 s with two games and the owner's recordings. After the lesson the host's trial shot him. In both games he
  ran at 7.5 m/s, jumped 3.6 m up over the railing, fell 4 m into the sand pit, hid and walked back. An earlier run took the other railing.
- A raid against Wardens passed in 235 s. Warden 1 spoke with the first bot recordings, and both games played the same ones.
- He still had all his mustard afterwards. Unit tests pass, with the longer guide message.
- Not tested: a headset, a real shot, stab or punch, two PCs, slow connections.

## 0.26.0, protocol 95 (2026-12-25)

- `-Epic -Match group` passed in 308 s with three games on one PC over Epic's servers: two friends in a private room pulled the
  lever, moved together to a player who waited alone, fought as one squad with one squad of bots besides, and met in a room of
  their own again. The third player was alone in the Hub afterwards.
- `-Epic -Match open` passed in 211 s, and `-Epic -Match room` passed too. Unit tests pass, with new ones for groups.
- Not tested: a headset, four players, two pairs, a group that breaks up on the way, separate houses.

## 0.25.0, protocol 94 (2026-12-25)

- Over 50 ms delay, 40 ms jitter and 5 % loss: a raid with bots passed in 249 s and sharing in 227 s. Lent guns and unit tests passed too.
- In that raid the host sent about 58 kB/s, where 0.23.0 sent about 80. Item messages fell from about 216 to 70 a second, enemies
  from about 280 to 210. The last 30 s, with the gunfight, were about 71 kB/s.
- Not tested: a headset, two PCs, a third player.

## 0.24.0, protocol 93 (2026-12-25)

- `-Epic -Match open`: two games pulled the lever, found each other through Epic's servers and played one raid as enemies, with one
  squad of bots. The guest then jumped 90 m three times, and the host put it out. Both were alone in the Hub afterwards. Its only
  errors were three from the game, which lists an enemy it does not have.
- `-Epic -Match room` passed in 241 s: the same with a host who already had a private room, which was private again afterwards.
- `-Solo -Epic -Match open` passed in 197 s: refused with a made-up unknown mod, cancelled, then nobody came and two squads of bots
  did. Then PvE without a room.
- Sharing passed in 215 s and started a raid with the new buttons. Unit tests pass, with new ones for squads and impossible movement.
- Not tested: a headset, strangers in other houses, more than two players, two friends against a stranger, a real unknown mod.

## 0.23.0, protocol 92 (2026-12-25)

- Unit tests pass, with random and broken packed messages. Sharing passed.
- A raid with bots passed in 249 s with 50 ms delay, 40 ms jitter and 5 % loss. The host sent about 80 kB/s, where 0.21.0 sent about 140.
  The guest sent about 12 kB/s.
- Not tested: a headset, two PCs and three or more players.

## 0.22.0, protocol 91 (2026-12-25)

- Unit tests pass. New ones take parts out of guns, packs and stash pages, and check which raids keep no records.
- Stations passed in 97 s: the host took back a knife from the guest's hand and a magazine from the guest's stash. Sharing passed too.
- Not tested: a headset, two PCs, taking an item back after a player left and returned, and a raid with two real squads.

## 0.21.0, protocol 90 (2026-12-25)

- Unit tests pass, with packed turns in enemy and drone messages.
- Sharing, lent guns and a raid with bots passed over a simulated network with 50 ms delay, 40 ms jitter and 5 % loss.
- In that raid the host sent about 140 kB/s in 157 packets/s. With 0.20.0 it sent about 173 kB/s in 194 packets/s.
- Not tested: a headset, two PCs, three or more players, and a host that lies about an item in a guest's hand in a run.

## 0.20.0, protocol 89 (2026-12-25)

- Unit tests pass, with new checks of bundled messages and packed finger poses.
- Stations passed in 87 s and the friends room over Epic in 91 s. Both click the menus through the game's raycaster.
- Sharing (185 s), lent guns (89 s) and a raid with bots (256 s) passed over a simulated network with 50 ms delay, 40 ms jitter and 5 % loss.
- A guest sends 21 to 22 kB/s and 34 to 39 packets/s. It sent 37 kB/s before. A host in a level sends 120 to 235 packets/s for 600 to 1,140 messages/s.
- Not tested: a headset, real controllers, two PCs and three or more players.

## Protocol 88 sharing panel (0.19.0)

On December 25, 2026, two desktop games on one PC with scripted players: `-Stations` and `-Share`.

- **Panel** — The guest read the host's choices beside the host's vendo, and they followed when the host changed them.
- **Own panel** — A press there changed what the guest shares. A scripted press, not a hand in a headset.

## Protocol 87 even movement, shot correction and vendos (0.18.0)

On December 25, 2026, two desktop games on one PC with scripted players. The connection was made bad on purpose: 50 ms each way,
up to 40 ms uneven and 5 % lost.

- **Trials** — `-Real`, `-LentGuns`, `-Stations`, `-Share` and `-Raid bots -RaidSeed 6 -Squad Timmy` passed. The first `-Share` and raid runs failed. The
  test pulled a pistol 77 m away, and a bot fired while the raid was being closed. Both are fixed.
- **Vendo** — The guest used the game's own screens at the host's vendo: an upgrade, a magazine, resources added and taken, and
  look-only buttons. The host's numbers matched. Recycling a real item and filling a magazine there were not tried.
- **Late shots** — A shot aimed at where a running enemy was 200 ms before went from 0.25 m beside it to 0.00 m, in four runs.
- **Movement** — Simulated, for a walk at 2 m/s: on the bad connection the shown speed varies by 9 % instead of 30 %, 11 ms later.
- **Traffic** — A guest sends 37 kB/s. The host sends 57 kB/s in the Hub and 110–240 kB/s in a level, for one guest.

## Protocol 86 stations, permissions and countdowns (0.17.0)

On December 25, 2026, two desktop games on one PC with scripted players.

- **Stations** — `CheckOwnSaves.ps1 -Stations`: with **Friends** and nobody on the list, the guest could read the host's stash and
  the host refused its change. With **Anyone**, the guest took an item, put it back, bought an upgrade and spawned a
  magazine. The host paid for both and nothing was in two saves.
- **Friendly fire** — The guest saw the countdown, and the setting changed at its end. Calling it off is a unit test.
- **Levels** — `-Share` started a raid, and `-Epic -Lever` a sandbox, each after the countdown.
- **Friends** — Two Epic identities: a Friends room was closed to a guest the host had not added, and open once both had.

## Protocol 85 sharing, friendly fire and the raid screen (0.16.0)

On December 25, 2026, two desktop games on one PC with scripted players: `CheckOwnSaves.ps1 -Share`.

- **Asked first** — The guest was asked before joining and said no. A knife put down in the Hub stayed theirs.
- **Dishonest host** — With sharing on, the host claimed a knife nobody took. The guest got it back from the list, once.
  The host then claimed one that was back in the guest's hand. It stayed there.
- **Friendly fire** — Off, neither could hurt the other. On, both could. The guest's panel showed the host's setting.
- **Raid** — Started from the facility's own screen. With both switches off, the guest's knife and gear were still
  shared, and a found pistol went back to the room after the guest dropped it.

## Protocol 84 own body, guide and voices (0.15.0)

On December 24, 2026, two desktop games on one PC with scripted players.

- **Guide** — `CheckOwnSaves.ps1 -Guide`: he took his shirt off and put it back on when nobody took it. The
  second time the guest took it, and he answered "Huh?" to the next compliment. He punched himself down and
  was beaten awake. The first tries showed that a very quick grab was missed, and that the host heard no punch.
- **Own body** — Pictures in the Hub and in a raid, from the eyes and from outside.
- **Recorded voices** — `-Raid bots -RaidSeed 6 -Squad Timmy` and `Stalker` with tones as recordings: both
  games played the same takes.
- **Voice booth** — At phone size with a tone as the microphone: record, reload the page, and unpack the zip.

## Protocol 83 intermission, raids and bots (0.14.0)

On December 24, 2026, two desktop games on one PC with scripted players. Nothing here was checked on two PCs,
over the internet or with a headset.

- **Intermission** — `CheckOwnSaves.ps1 -Late`: a guest joined while the host was at the scoreboard. After the
  next level both stood apart, read each other's scoreboard, walked and went on after the countdown.
- **Leaving at the scoreboard** — `-Late -RestLeaves guest` and `host`: either one saved and left. The other
  went on alone to the next level. The first try showed that Continue did nothing for a guest right after
  the host left. Fixed, and the guest kept the knife in their hand.
- **Bot squads** — `-Raid bots -RaidSeed 6 -Squad <name>`: Timmies, Wardens, Breakers and Magpies went through
  a door, shot at the host and dropped a real gun with the rounds that were left. The Stalker came up from
  behind, shot from 8 m and ran when looked at. The first Stalker run failed. He followed the guest instead
  and gave up his attack too early.
- **Fire rates** — `-Raid rates`: every bot gun was measured at 90 frames per second.

## Protocol 77 real items everywhere

On December 23, 2026, build
`FFB39698C008F32B54D297797EC7F43E345B8DDBDE1E5B526086E5E5E3424C39`
ran with two desktop games on one PC and scripted hands. 23 of the 24 parts of
the set passed. The travel trial did every step but its checker stopped at a
base-game error from closing the game with a full hand. The checker now knows
that exact trace there, and the repeat on the same build passed. Nothing here
was checked on two PCs, over the internet or with a headset.

- **Items that act on the level (G1.09, G1.12)** — With
  `RETUBED_COOP_TRIAL_GUNS=things`, a guest pulled each item from a distance.
  They gathered three coins in one hand, paid a 1,000 coin into a lock, crushed
  a health capsule, threw a grenade with its pin out, set off a tech grenade and
  broke a fuel cell. The host did each once, and nothing was left over.
- **Shop boxes** — `CheckOwnSaves.ps1 -RealBoxes`: the guest pulled an unpaid
  box off the shelf, scanned it, got the real box and tore its own zipper.
- **NPCs and cash machines** — `-RealGive`: an NPC ignored a knife it did not
  want, then took the guest's real one once and counted it. The guest paid a
  host's coin into their own account.
- **The host's items in the Hub** — `-Real` and `-RealLeave`: a guest used the
  host's pistol, gave it back in parts, kept it, and carried a knife into the
  run. When the guest quit instead, the host had the knife back.
- **Not tried** — M84, No69 and ribbon grenades handed over half open, gathering
  loose rounds, a coin refused by a lock that has just opened, and capsules,
  grenades and fuel cells in the Hub.

## Protocol 76 original mechanics

On December 23, 2026, build
`1396E9BFE17783E1CE45F823BADBDB540B560DCB9C0F7E27D23535290AD00CD9`
ran with two desktop games on one PC and scripted hands. All 19 parts
of the set passed. Capsule effects and the Hub-to-facility trip passed on a
second build, `FBF47CFA10CA7989F3F403F301A3A55D2FF5A5BAAB2AAB75B85516D848BEEC99`,
which corrected only those two trials. The effects trial now uses a seed
without a gravity storm. Nothing here was
checked on two PCs, over the internet or with a headset, so the checklist
tasks stay open.

- **Guns, magazines and reach (G1.09, G1.12, G3.09, E1.08)** — With
  `RETUBED_COOP_TRIAL_GUNS=handover`, a guest took a loaded, suppressed
  M1911A1, fired it natively, dropped the magazine and let go. The host got one
  gun and one magazine back. The guest then pulled the gun from a distance with
  the game's own grab. An item the guest sent up the tube stayed theirs.
- **Packs (G1.08)** — `RETUBED_COOP_TRIAL_GUNS=packs` moved a real pack with
  its contents to the guest and back.
- **Keycards (E1.09)** — In the hand-over trial the guest slid a real keycard
  into a reader. It opened once for both players and the card was used up. In an
  earlier failed run the guest left while holding it, and the host put another
  one down.
- **Explosions (A1.08)** — The host set off all 11 grenade types. Ten explode,
  and the guest showed the game's own effect and sound for each with the damage
  scripts removed. The incendiary M111 raises no explosion event.
- **Loadouts (C4.11)** — With `RETUBED_COOP_TRIAL_LOADOUT=1`, the guest paid
  1,000 of 1,000 and started with that loadout's 22 items. The host charged
  once. Protocol tests cover lost answers and a second purchase. Payment from a
  guest's own save has no desktop trial.
- **Door buttons (E1.10)** — The regular door trials cover presses by hand. The
  click, spark and guest shots at buttons have no trial.
- **Not covered** — Holsters (G1.11), accessories (G3.10) and own gear put down
  in a facility (G1.10) use the same hand-over but have no trial of their own.

## Protocol 75 sync gaps

On December 23, 2026, build
`25FACFAF59372544B7ED205F9549C970B243156E19150A5B43D06223E6B82A97`
passed every trial below with two desktop games on one PC. Scripted hands
stood in for headsets. Nothing here was checked on two PCs, over the
internet or by a person playing, so the checklist tasks stay open.

- **Facility hardware (A1.03, A1.06, A1.07, C3.04, C3.05)** — With
  `RETUBED_COOP_TRIAL_WORLD=1`, host 021614 and guest 021626 agreed on a
  pulled fuse, a broken prop, 15 pieces of nanite growth, an alarm, disabled
  lasers, a disabled turret, the turret's heading and shots, and both storm
  types. They also opened 11 lids and broke 2 wall machines. The trial places
  one real turret because the seed's first level has none. It did not cover
  shots at a guest, an infected turret, a rejoin or three full bursts.
- **Manual guns (G3.03, G3.08)** — With `RETUBED_COOP_TRIAL_GUNS=1`, host
  021740 and guest 021752 used nine models: a revolver, two bolt-actions, a
  double-barrel shotgun and five other breech-loaders. The guest took, fired,
  opened, loaded, closed and fired each one, and the host counted every round.
  A broken can showed its pieces to the guest.
- **Packs and containers (G1.07)** — With `RETUBED_COOP_TRIAL_GUNS=packs`,
  pair 021954/022006 shared a dropped pack. The guest emptied it once.
- **Hub items (G1.06)** — `CheckOwnSaves.ps1 -Inventory` moved a guest's item
  to the host, back to the guest and home unused, one copy each time.
  `-Travel` started a run with one item on the floor and one in hand.
  `-LentGuns` lent two loaded pistols and a magazine. The host swapped
  magazines and the run began. The untouched pistol went home at once. The
  changed one and its first magazine were saved for the guest.
  `-LentGunsLeave` had the guest quit instead. The guest kept all three as
  they were and the host kept its own magazine. The last delivery to the
  guest's inventory after such a run was not repeated here. It uses the same
  path as extracted loot.
- **Fixes from these trials** — Loading a lent magazine into a lent gun used to
  cost the guest that magazine. A fired gun used to come back full. The
  effects trial stalled at the hammer because the scripted guest never opened
  its hand after using a capsule. Only that trial changed.
- **Regression** — The default campaign, ATM and effects trials passed, as did
  `CheckOwnSaves.ps1` plain and with `-Rooms`, `-Solo`, `-Boxes` and
  `-GuestLeaves`. `CheckLocal.ps1` and all 173 network and storage checks passed.

## Protocol 73 own saves and loose rounds

On December 22, 2026, build
`CDCA486FD1B55EE92B4D6C2A092F21BD004F1BF95F82575D60D7FBFE960161D9`
ran two desktop games started like the launcher's Play button, with the
five other installed plugins and disposable save copies. Host 153700 and
guest 153710 each received money, meat, metal, mustard, XP and one item
once. The guest also paid a 5-unit purchase. Leaving kept every reward and
rejoining repeated nothing. This was the third launch on the same copies,
and the saved files matched the totals from all three. Runs 152523/152533
and 153446/153456 used earlier builds. Their rewards passed, but the host
trial timed out because the trial guest moved too quickly.

On the final build, pair 153820 recovered one loose live round after an
interrupted reconnect. Pairs 153952/154004 (ordinary) and 154149 (indexed
spare with a cartridge retry) also passed. The [checklist](Work-checklist.md)
lists loose-round cases that can still leave a duplicate.

These runs were desktop only, on one PC. They did not enter a facility with
own saves, and did not cover headsets, two PCs or internet play. Hit Feedback's
health regeneration has no effect in a room, because the host owns health.
## Protocol 72 transferred cartridge retry

On December 22, 2026, desktop pairs 052350/052403 (interruption)
and 052546/052558 (ordinary) on build
`39014C76850978BF1A90D78FC1ACE4DB50FAC8823EB0585C3221F2B4CAB310B1`
moved a live round from a detached magazine into a replacement with the
same seed before the host's drop. The host recovered live/live/spent.
The guest retained the original three replacement references in order,
spent/live/live, after the transferred round was removed.

On `E1A41CE394E269FF1FC65D97C3447D467DFF6512C925BC97858FFA696C32C602`
host 053047 and guest 053059 repeated the interruption with the spare
indexed locally but absent from the transfer. The native callback threw
after the pop. Anchor 564, sequence 147 and token 6 stayed fixed on retry.
A separate disposable pistol ejected a spent casing, fed the exact live
top through breech and chamber and ejected it without firing. Both loose
objects were inactive after cleanup. All three pairs preserved 18 solo
entries. The disposable copy does not prove loose or chambered ownership
across reconnect. The indexed spare was not published in an earlier outfit.

## Protocol 72 delayed ATM recovery

Host 052900 and guest 052912 on build
`6B0E77291AE5B6EE82D5C54C23BD1A8062D39CAE605D9CC0733D04C23EED584D`
restored a disposable copy of the earlier moved-outlet withdrawal
`6eb63f62-8f45-44f1-ad89-5aa842377c47`. The original 50-unit receipt
for product 2947660260 survived an inactive second ATM, then a missing
50-unit option. The third scan placed one coin at the only eligible ATM.
The save lock blocked pickup until writable. Two reopens found no remaining
receipt after pickup, both account files stayed identical and all 18 solo
entries matched. The reader changed the scene and options temporarily.
A migration between game content releases remains unverified.

## Protocol 72 station network setup

December 22, 2026. ActiveQuit host 051605 and guest 051618 on
`EF1FB0D387B6DB969C29DF3F7D69EA6C9A0E5E0186067359289B97E2356D9127`
read synthetic status in Unity, opened Network twice, used Back and Use LAN,
then selected the private loopback fixture and joined via the station.
One final checkpoint, clean guest exit and 18 unchanged solo entries.
No app or installer was launched by the trial.

The installed Windows client returned a null Peer field with no peers.
After handling null address and peer lists, build
`5B99189FBA1569F79303B556F836BBE7F3F77F7A1FB5C721CF753FE97AAB4BB5`
returned the no-peers message via the compiled read-only check.
CheckLocal -Compatibility -TwoWorkers passed in 148 seconds.
W1 still needs Windows UI launch, two actual peers and direct and relay checks.

## Protocol 72 third client equipment removal

G1.01 passed on December 22, 2026 with three native desktop clients
on build `24F94ACA08F8ABD5AFB5E4F35A2308E8E84815B0F0A6A0BDB53F32B5828DCC86`.
Host 050527, guest 050539 and observer 050551 loaded Upper Reach layout
6B28D79E. The observer rendered the guest's two-item hand stack at
outfit 151. After expiry, the host's six personal transfers matched the
guest's six cleared tokens and the observer's four worn-slot removals.
Headwear, rig, pack and the holstered pistol were visible. The Rookie belt
itself has a meshless mount. Its identity and attached pistol were checked
separately. The observer verified destruction and fresh outfit 156 after
reconnect. All 18 solo entries were unchanged. This establishes the
desktop case only. Physical pickup under contention still needs F2.

## Protocol 72 repeated disconnection and observer repair

Loopback tests first reproduced stale equipment returning after a second
loss and a delayed page accepted at the exact restart timestamp. A host
notice now records the newest outfit sequence and accumulates removals
for that sequence. A pose cancels permission to repair an inactive player
but keeps the sequence until a complete newer outfit arrives. Hand updates
retain their own counters.

Three-peer checks covered two 30-second deadlines, an older synthetic
notice paired with a genuine delayed layout, replay of a smaller original
notice, a completely missed first outfit and reversed page order across
sequence wrap. At 29,999 ms the original owner retained the weapon.
At 30,000 and 30,001 ms the weapon released once. Delayed full-trigger
grips failed before and after a second guest took ownership.

On December 22, 2026, desktop logs 044616 and 044629 used build
`87C4E247E71C575516E29FDF4D8132CF905FB2D165532F324936A722431F606E`.
The host missed outfits 147 and 148 and recovered the hand pair at 153.
The guest recovered a pistol and magazine after three missing records.
The host dropped the belt at 30 seconds and accepted a new endpoint.
All 18 solo entries matched. This was a two-player desktop run. The
observer-specific cases above still need a third live game client.

## Protocol 72 protected campaign recovery

On December 22, host interruption logs 042904, 042917, 043028 and
043040 used `53D077E06649E5C7C66160127C6B3795FEC924A8DDB1871CCC34E0DF35E5D1CB`.
While recovery was pending the host rejected withdrawal, listing and sale
from the guest stash. Both peers restored Offices (22 rooms, 5925E381),
three pieces of carried gear and scores of 1705 and 1550. The host
respawned at 30 percent health.

Guest interruption logs 043147, 043200, 043307 and 043319 used
`C02FEC58C9089B721B1E70723C1A4C842B099C8F29C128A46F1524E9494EFBD9`.
Facility Shuffle chose route 0,3,4,2,1,5. Both peers recovered Habs
(32 rooms, 7618A7FB) and their individual uploads. The guest rejected
a conflicting merchant mask before accepting its unchanged staged file.
Both streams changed, all three guest items rebound and each player's saved
health applied once after approval. Both trials preserved 18 solo entries.

Logs 043550, 043602, 043736 and 043749 used
`1C769B7F4A94C2AA9C911E0215DF684CEA7A4059AB166C6906A1680FF0C25191`.
The delayed guest retired its old checkpoint on the next Load. The host
rejected preparation before the guest joined, preserving the exact staged
file, health and revision. This called the recovery method below the
station controls. The original guest joined on a fresh stream. The pair
recovered Warehouses (28 rooms, CE2D2C0A), scores of 2255 and 2050
and all three carried items. Each health revision advanced once. After
extraction the host reopened a score of 2805. All 18 solo entries matched.
Repeat in VR with a different guest trying to replace the original one.

## Protocol 72 spent chamber

On December 22, 2026 host 042625 and guest 042637 used build
`CD96EE7FF7362531781D4BFA311C5CC20ADC60F3101EA2C1ACD9DE243D09D73D`.
The guest restored a temporary private M1911A1 from a serialized copy
with a spent chamber. Recapture matched every byte including the locked
magazine, mount and primer order. No shot occurred during restoration
or cleanup. The original chamber stayed live. At 30 seconds the host
dropped the original with live/live/spent magazine order and the guest
retained the spent/live/live replacement. All 18 solo entries survived.
The trial did not actuate a trigger or eject the casing.

## Protocol 72 paid interruption and held item

On December 22, logs 042356 and 042408 used the same co-op build as
the free run below with test companion
`AC3808A317B43A6E29BAE92AB4126B1C5CAF2DEDA9C55251A417CD6F08E6304B`.
One temporary unlock and one 1000-credit deposit funded both attempts.
The first reservation left 1000 on disk. Cancellation made all 1000
available again. After two releases and a re-grab of the same magazine,
the same guest rejoined. The second reservation committed once on arrival.
The account held zero with a 1000-credit backup before rewards. Both
players extracted to new shops and all 18 solo entries stayed unchanged.
Use this combined run by default. Earned funds, physical input and loss
after dispatch remain separate checks.

## Protocol 72 interrupted campaign launch

On December 22, 2026, desktop host and guest logs 041404 and 041416
used co-op build `042C9A246221847C1BCD4AD6E44EC986F3D581544072B3FDEBC9083B11AB106D`.
The guest pressed Disconnect after the host began the native grinder.
The host observed departure before dispatch, stayed in the same room,
returned through the station extruder and regained both hands without a
debit or level start. The same profile rejoined on a fresh stream. One
free retry loaded Upper Reach (seed -2000510018), extracted via exit 2
and restored the Starter shop. Each profile recorded 100 XP once and
the returned shop had 22 offers.

Logs 041936 and 041948 repeated this with test companion
`BC24D23F4E72369365B6D5E04850472C4BD8FB95C74071956835285B0DB56533`.
The host held an empty test magazine. The grinder disabled collisions,
then recovery restored them on the same held body. Native hand timers
expired, two player releases and a controlled re-grab passed, and the
companion removed the loose probe before retry. Both fresh shops retired
cleanly. Both pairs preserved all 18 solo entries across four roots.
The combined case replaces the plain travel command in the regression
plan. Omit the held item or both interruption flags to isolate failures.

Loopback checks covered a paid reservation, changed party membership,
timeout, replacement streams and exactly one debit on retry. Separate
host log 041547 passed an uninterrupted 1000-credit Maintenance start
using temporary test funds and unlock. These runs leave native paid
interruption, silent loss still inside the timeout at dispatch, loss
after dispatch and physical VR input open.

## Protocol 72 merchant role reversal

On December 22, 2026, three fresh station pairs reused separate archived
release checkpoints after checking both source logs and saved flags. Co-op
build `4B38601D4699530ECABCAF6B4C3F7F1A017EE0189BB26971812ADACC54D7963D`
and companion `0700E9085515320FD7AD13FF9D6312F210F6B69A6BD0C3C499EB8A6D37AC1265`
passed Hoarding at 040748/040800, Pocket at 040831/040843 and Fashion at
040914/040926. Each party saw just the rescued seller, switched roles,
then saw all four stores locked on the empty host slot. Both clients
restored the original spawner registration and tills. Source checks and
all solo guards passed (`menuSellers72a.log`). Local compatibility checks
passed in 132 seconds (`merchantLocal72.log`). These runs did not purchase
stock or test ongoing dialogue.

## Protocol 72 host shops in the Lobby

On December 22, 2026, build
`4B38601D4699530ECABCAF6B4C3F7F1A017EE0189BB26971812ADACC54D7963D`
used normal station shop activation with smoke mode off. The companion
plugin drove desktop inputs on private loopback in two isolated installs
of the loader. Each pair preserved the source checkpoint and 18 solo
entries across four roots. Local checks with `-Compatibility -TwoWorkers`
passed in 124 seconds on that build (`lobbyParallel72.log`). The two
processes took 34 and 58 seconds for 30 synthetic suites. Launch checks,
solo guards, builds and network tests remained serial.

- At 040141/040153 the host entered the campaign panel's proximity area,
  chose a free loadout and launched Upper Reach with seed -2000510018.
  Both clients omitted the already rescued Starter room. Host exit 2
  returned both to fresh Hub scenes with the same profiles, campaign and
  Starter visibility. Both disconnected cleanly (`liveTravel72d.log`).
- At 040335/040347 the host quit with the guest still connected. The
  application quit callback wrote one forced checkpoint. Destruction did
  not write again. The backup matched the previous primary and both clients
  exited cleanly (`liveQuit72a.log`). The two snapshots had identical
  contents. The write count comes from callback observation. Earlier
  cancelled travel exposed a duplicate shutdown save after native flag
  disposal. A failed initial save remains a separate case.

Earlier build `B1D1C2D639B79E7C0CEB86896855FE16375E888570010A1BADABE1DBB2E9F942`
passed the same trip at 035741/035753 (`travel72c.log`). At 035922/035934
both disposable profiles started with a native Starter unlock. The empty
second host slot hid both sellers. The original actors and inventory
returned on disconnect, with 21 original boxes on the first host and 15
on the other peer (`nativeSwap72a.log`). The tests use scripted movement,
panel selection and exit activation. Physical VR controls and separate
PCs remain unverified.

## Protocol 72 Lobby shop lifecycle

On December 22, 2026, the isolated station pair at 033841/033853
(`station72c.log`, build `249C3B7364EB39DC40B2F9D1D47E16758184863833C96AAC44E6210728C0CFE5`)
connected twice through the same respawner. A separate test plugin drove
station buttons on loopback with smoke mode off. Both clients started
with locked native shops. Only the host co-op slot had rescued Starter.
Both clients saw the same shop, then restored their original visibility
and removed the temporary actors on both disconnects.

At 034205/034217, `held72a.log` on
`B929E581B95AAFC6DF4D9DEF5E0F264DDC161581DC7BF773CFEA23924884443B`
added a scripted left-hand scanner grab before the first disconnect.
Both stations remained unavailable for 23 frames while held (host 507 ms,
guest 508 ms). Native player release allowed cleanup and rejoin. Both
runs passed the source and solo guards. Controller reach, dialogue,
merchant death and real network conditions remain open.

The loopback regression in `menuTailRed72.log` reproduced a blocked
guest when only the front quarter of every order list burst arrived.
After rotating the initial page, seven-page and 64-page lists recovered
without rebuilding an unchanged display. Late completion at 20 seconds
still failed closed (`menuTailGreen72.log`).

At 034324/034337, a separate handheld smoke pair on
`6369B92A235B227BBBE90519012C454921FB774D1D16B43F908BE16B464578EF`
used host receipt time for the initial scan check. Three scripted scans
covered refusal, interruption and one purchase of item 9 for 250.
Both peers agreed and the reopened shelf retained three of four boxes.
One uncollected item returned. Solo checks passed (`receipt72a.log`).
This run did not force same-frame packet arrival.

On the same co-op build at 034547/034559, both station players held and
released scanners before switching roles (`swap72a.log`). Both kept their
local profile in the same scene. The new host started a separate campaign.
Both peers saw a known empty merchant list, no Starter actor and no
active Starter tills. Both personal balances and stashes started empty.
The old host retained its rescued merchant in its own slot. This does
not establish isolation for nonzero balances. The solo guard passed.
The same build passed local checks with compatibility in 330 seconds,
including same-frame receipt timing, retry refusal and the 200/201 ms
hand age boundary (`menuLocal72.log`).

## Protocol 72 repeat shop connection

On December 22, 2026, desktop pair 032557/032609 ran `-HostCheckpoint <starter> -Repeat`
on `9DD66D4A71412F093AD9AB96A5DC7BDC6714A49EFD3CE8F8A8D40411B888795C`.
Both processes kept the same Hub, store, spawner and two tills through
two joins with fresh peer identities and shopkeepers. Each disconnect
retired the projected actor and restored local visibility before reuse.
The source checkpoint and 18 solo entries across four roots stayed intact.
See `repeat72a.log`. Local compatibility checks passed in 147 seconds.
The stricter stock and stash checks passed on both archived logs. This test reconnects automatically with the same
roles and excludes checkout, travel and ordinary Lobby controls.

## Protocol 72 blocked ATM handoff

On December 22, 2026, two isolated desktop pairs cloned the same two-coin
withdrawal on build `F861BB12CFEB403AEDA01765D3C4018C095454D19C2E9F45E1BAC5946454AA9F`.
At 032022/032034 the host deposited 50. The fixture set the guest account
to the blocked state reproduced separately by the failed refund test.
Two contacts left coin 2 in the guest's right hand and the guest balance
at zero. At 032118/032130 ordinary accounts received 50 each, once.
Source and solo guards passed. Local checks with compatibility passed in
164 seconds. See `blockedAtm72a.log`, `positiveAtm72a.log` and `blockedLocal72.log`.

The earlier role-neutral observer build `AD175B4E9C6DA39160EAC6AE0A65F88A2EC5FA38ABED6A0E372887D7AC7129E7`
passed a cold Starter checkout replay at 031910/031922. Item 17 survived
retry, right-hand pickup and release at epoch 2 (`roleSale72a.log`).
This exercised the disposable fixture only.

## Protocol 72 interrupted debit and public pickup

On 2026-12-22 four disposable test processes exited inside the paid
checkout callback. The parent inspected files before opening each slot.
Exit after debit but before shelf replacement left the original shelves
and a payment intent. Two opens refunded the buyer once. Exit just after
replacement kept the debit and allowed one pickup. Both outcomes also
passed with a previous uncollected receipt. The game build omits these
callbacks. Power failure during a write remains untested.

A separate regression reproduced an equal-value deposit masking a
missing refund. For host and guest buyers the test locked the next
stock and wallet writes, preventing both the sale and refund. After
the fix, deposit, withdrawal, reservation, trade, extraction, reward
and direct save could not alter the affected account. A locked buyer
prevented recovery without clearing the payment. Two opens after
unlocking restored one refund. The fresh wallet took the coin once.

Build `1F2AA7779EB59F3C0154DB8B3605348304672A7788A4BB5A97D0FCB5E8AAD33A`
extended the paid Starter replay (031432/031445) on one desktop. Both
processes saw knife 17 in the host's right hand at epoch 1 and loose at
epoch 2 after a locked attempt and retry. One receipt cleared, both
accounts matched the writer, the source profiles stayed unchanged and
18 solo entries matched across four roots. Physical pickup and a real
host shutdown during checkout remain open. The compatibility suite
passed in 140 seconds. The game DLL had no test process exit callbacks.

## Protocol 72 cold checkout recovery

On 2026-12-22, build
`42BFF7BAAC5247609F1C008C600FF4324D02F7C28D702E1E39125CB53248E174`
passed a two-process restart (030527/030539). The reader cloned the
025151/025203 sale and used its actual paid, uncollected backup as the
new slot's primary shelf record. Both clients saw one M3 knife. The host
could not collect with the next save locked. After unlocking, the same
public knife was collected once. Two checks of the reopened ledger
showed 16 unsold boxes and zero receipts. Both accounts matched the source
byte for byte, the original files were unchanged and the solo guard
matched 18 entries across four roots. This reconstructs a durable payment.
A process kill during the write remains untested.

## Protocol 72 host shop progress

These 2026-12-22 tests used disposable profiles. Normal Lobby shop
projection remains disabled. All successful pairs also exercised hidden
Canned Meat and checked 18 solo entries across four roots.

- Guest ahead (023319/023331) hid and restored an unlocked Starter shop.
  The reverse direction failed during cleanup (023411/023423). Diagnostic
  runs found a late native particle effect and a clothing joint on a
  compound body. The first compound check rejected ordinary child transforms
  at spawn (024204). The correction verifies the effect, original clothing,
  children and joint endpoints. The host-ahead repeat (024514/024526)
  passed and refused simulated unrelated and held parts.
- Native flag redirection initially failed to install (024617). Matching
  the actual base-class save call preserved both native dictionary reads.
  Build `2846E37BC7CC086F8BC8D767A6491066EBF0966A6979088419753C83831AA1EB`
  used a copy of the earlier Starter rescue. Two locked profiles saw the
  shop while connected (024947/024959). Two unlocked profiles saw it
  hidden with an empty host slot (025040/025052). All four returned to
  local visibility without changing the original merchant flag.
- Build `67BEECA07167DE81C10BB83275E3B47DB1540D271557C404F71CF5F93A433644`
  repeated the saved slot with a guest purchase (025151/025203). The till
  refused insufficient funds and a duplicate pending scan. A fresh scan
  after interruption sold one M3 knife for 420. The uncollected item was
  restored once, both peers matched item 25, and two ledger reopens after
  pickup showed 16 of 17 boxes and no pending receipt. These were ledger
  reopens within one pair. Test a fresh process and physical checkout.
  `CheckLocal.ps1 -Compatibility` passed in 138 seconds on the checkout build.

## Protocol 71 same-count magazine swap

On 2026-12-22 `CheckPrimerSwap.ps1` passed on
`B6C23AE7347A72ECEE7266D742583B84C7789230224E6618651B0A276C6A463B`
(022904/022916). After an offline same-model, same-seed magazine swap the
host dropped the original with live/live/spent rounds and a live chamber
at 30 seconds. The guest lost the original assembly and kept all three
replacement cartridge objects in spent/live/live order. Offline loot
survived. Both summaries passed and the solo guard matched 18 entries.
The verifier rejected 65 malformed cases. Transfers of individual rounds
remain untested.

Loopback covered a missed host update. A fresh shared gun sample after
151 ms required a trigger release before firing. At 150 ms the prior
release still counted. A held trigger after a matching restart could
not fire. Verify with controllers.

## Protocol 71 range reset and handback

On 2026-12-22 `SmallRange.ps1 -Moving -ResetScore -Handback` passed on
`A191E7E4625B1941C63F2782EF99E445841EF65FD2E11EE31EC6646C8BB7CC12`
(022532/022544). Both desktop clients restarted bay 1 and saw a 100-point
moving hit. Guest motion was 10 mm in 44 ms at fire and host motion 9 mm
in 50 ms at completion. Both logged 37 points, idle zero, running zero
and 11 new points across revisions 4/5/6. Pistol 1 advanced from guest
epoch 1 to loose then native host right hand at epoch 2, then loose at
epoch 3 with three rounds and no shots. Both returned to the Hub with
unchanged accounts and the guard matched 18 solo entries. The host grab
was scripted. Physical grips, interleaved host and guest shots and WAN remain open.

## Protocol 71 shared hand return

On 2026-12-22 the initial desktop controller lost the pistol before disconnect
(021056/021109). Diagnostics caught a floor crossing at 0.13 to −0.04 m
(021439/021451). A raised hand survived until rejoin, then jumped 2.31 m
(021552/021605/021648). Both movements should release the grip. The scripted
hand now stays at chest level within reach in this Upper Reach fixture.
No production reach, motion or obstruction limits changed.

Build `8973EFE0AFC8CD435AB2B19D919AE4DEAFE2A6A84FF1E0D2825961050557078A`
passed the scripted hand return in 25,374 ms (021742/021754/021838).
The verifier first rejected ordinary reconstruction of private gear. Replay
passed after requiring a separate private pistol, both magazines and the
small container on the reader. A synthetic second copy of the purchase fails.

Build `7592465ACACE8282BAFE172F60DAEB717B22E4FA780CC2AAF3947FF4C789BDFA`
added rejection of late and conflicting input before physics updates.
The repeat (022051/022104/022150) took 26,722 ms. The same buyer held
facility item 36 at epoch 1 before disconnect and after two empty samples
and eight fresh grip samples. The native loaded assembly matched throughout.
Both accounts matched the sale, the host dropped nothing and the solo guard
matched 18 entries. Loopback accepted 29,999 ms and released at 30,000 ms.
A matching grip at 749 ms after live input succeeded. At 750 ms neither
a matching grip, automatic storage nor a hand swap could reclaim it.
`CheckLocal.ps1 -Compatibility` passed in 132 seconds on the repeat build.
Both desktop returns shortened startup waits and used a scripted grip.
Physical controller recovery and ordinary cold startup remain open.

## Protocol 71 active host silence

The first two desktop runs (020217/020229 and 020542/020555) failed the
host assertion. The test expected accepted tracking after 55 seconds.
The second host last accepted a pose at 5,978 ms. Route renewal had
changed the guest endpoint, and the host could not confirm it while
outbound traffic was suppressed. The revised trial checks late attempts
and rejects acceptance of the unconfirmed endpoint.

On 2026-12-22 build
`63031E2F748A5BFD0560D6351B411EF08FDB37D4070B258ED155EF415F679C06`
passed one-way host silence in Upper Reach (020828/020840). Both players
started alive in layout `6B28D79E`. The guest displayed the wrist warning
at 3,000 ms and timed out at 60,005 ms. The host saw a late retry without
accepting the endpoint and checked the parked guest at 70,007 ms.
The guest reached the Hub with its original ticket, no death, reward or
extraction. Its saved account hash and all 18 solo entries matched.
This scenario did not include in-flight payments or a real host shutdown.

## Protocol 71 captive departure

On 2026-12-22, protocol 70 build
`90A2C02A8CC2592B49FA7635AE9B3989E20FAFDF1099466766E92104899A005F`
reproduced divergent departure in Warehouses (013816/013828). The guest
with existing rescue progress stayed blocked for 1,662 ms across 15
snapshots. After release its native conversation completion callback
started departure immediately. The host still saw no departure after
12,622 ms. Both actors remained alive. The earlier test only warned
about the difference. Protocol 71 makes the host decision a requirement.

Protocol 71 build
`E6E22F5D305BD4CF8096CDE9E1AEDBFD2DE2AFE7763E5BFC9F6B7DDEC73F204E`
(014059/014111) held the guest for 1,733 ms and both peers waited for
the host to start departure. The run failed cleanup. Both peers logged
two attempts to add a component during destruction after extraction.
The launcher rejected the run despite zero reported exceptions.

The host callback build
`B51D4B95E481F3E46A124C070AFC765866B3CED749D2E6EC49C9A40C140D9C39`
(014507/014519) reproduced the cleanup failure. Diagnostic build
`7A677D9CD83328EA872B17BE0748214B081EE3E29BE55C828EAA0FF54DC1D5EE`
(014715/014727) identified the call on both peers. During live play
`VirtualRigidbody.OnDestroy` removed a child and rebuilt inherited
components on an inactive auto-destroy compound with a dying root.
The scene was still loaded. Neither quitting nor scene exit was active.

Build `0D344B300CCE05A2C8938A15275D0DE72A5DFDF3415777BA8327F0593FC77065`
passed both shuffled Warehouses pairs on seed 313005738. With a guest
already rescued (015042/015055), the host supplied the locked room
at `9,-4,-2,0`, layout `4B9F09C3`, 30 rooms and 37 actors. The guest
held confirmation for 1,666 ms and 15 snapshots. Both saw one L1
release on door 34 with card 69 after L0 refusal. The guest completion
callback did not start departure. The host invoked the native callback
after five seconds and both observed the behavior. This checks movement
intent, not full UI dialogue or arrival at the grinder. With the host
ahead (015233/015245), neither process generated the encounter. Layout
was `CA4819B4`, 30 rooms and 42 actors. Both pairs passed cleanup and
all 18 solo entries matched.

The same build passed the paired Magazine trial (015407/015420). The
guest replaced the magazine, removed and reinstalled the threaded
Magma45 and fired the third shot. The shared item returned with ID 1,
epoch 3. In the late rescue replay (015516/015528/015705) the fresh
guest returned after 78,220 ms to the closed entrance at door 34,
reader 4 and card 69. It replayed departure once despite repeated host
updates. All eight transfers were distinct and included the original
loaded pistol. The two solo roots retained all 18 entries in both trials.

The same build passed `./tests/CheckLocal.ps1 -Compatibility` in
123 seconds, including all combinations of captive masks, maximum door
and coin counts, rejection of delayed pre-rejoin door packets and the
sequence wrap boundary. These are local and single-PC desktop checks.

## Protocol 70 Infected Reach restarts

On 2026-12-22 build
`F24245DFE5B53E8F325265159E782A06050A6429046BCE3DA58800C0FA8E8BDA`
passed the six-stage default campaign with late draw and automatic
extraction (012410/012423). It reopened at depth 5, score 4505 with one
victory. The restart tests copied only the completed host's orders and
history from this profile. Each guest had no prior victory.

With Facility Shuffle 1.12.0 and seed -2000510018, the host still needed
Starter Meat while the original guest and two fresh processes started
with that merchant rescued (012811/012823/012903/012930). All four
generated Infected Reach, 18 rooms and layout `1C39998C`, with one
locked room at `0,13,0,2`. The loaded pistol and four loose coins survived
returns after 25,546 and 24,970 ms. Both the default and repeated-hand
trials left 18 solo entries unchanged. The fixture sets the guest flag
in each new process. It tests the host's layout decision and does not
establish independent persistence of that guest flag.

With the host ahead (013003/013015/013205) both players omitted
Starter Meat, with 18 Infected Reach rooms and layout `349CACD7`.
The fresh guest rejoined in Habs after eight drops with the same
32 rooms and layout `6AFF596A`. The solo guard reported all 18 entries
unchanged. Bounded replay matched both guest profile identities,
separate process lifetimes and clean shutdown reports.

## Protocol 70 shuffled victory and vending stock

On 2026-12-22 build
`825244ECE57625EECA450508EB4AAD2AAFB7123062FEB80359D4677407E86294`
passed one full desktop pair (011907/011919). Facility Shuffle 1.12.0
seed 313005737 led both players through Warehouses, Upper Reach, Offices,
Stilts, Habs and Bridge. The guest suppressed repair on station
`67202207` after simulated insertion and restored the cleared item on
`10D64F85`. Both checks occurred before Upper Reach. The pair passed
drone retirement and reactivation, late preview draw and cleanup,
six layout and actor comparisons, gear continuity, one exit credit and
joint extraction. Reopening showed one victory at depth 5, score 4555.
All 18 solo entries were unchanged. Physical chip handling remains open.

The same two filenames passed the strict fresh-log verifier. Separate
copies lacking draw, cleanup or both failed. With the new combined
selection the 12 core, 9 multiplayer and 6 release first checks become
19 sessions together, or 27 including follow-up coverage. Focused E1
keeps the short standalone stock trial.

## Protocol 70 merchant releases

On 2026-12-22, build
`7C5688CE31FA667BE565AAE90E0EE2C040115A60922EF297AF54D7EBB0C4BFB1`
passed the paired Starter Meat L0 rescue with Facility Shuffle 1.12.0
(010712/010724). Both peers generated 14 rooms, layout `A494C8EC`,
18 actors and one Starter Meat entrance at `-2,5,0,0`. The host refused
the downed guest's held card 31 and accepted it once after recovery.
Door 3 opened once. The host saved 2 and the guest retained 1. Both
solo roots retained all 18 entries.

The same build passed the combined Warehouses L1 release and late
return (010842/010855/011030). All three processes agreed on layout
`4B9F09C3`, 30 rooms and the rescue room at `9,-4,-2,0`. Door 34,
reader 4 and card 69 matched after the host closed the entrance.
The guest returned after 78,378 ms. Eight distinct transfers included
the original loaded pistol. All 18 solo entries were unchanged.

The optional Hub inspection on this pair found four inactive gated
stores and one active Festive Meat store before the trial began.
The Festive store had four boxes on the host and three on the guest.
This observation does not establish matching stock or post-rescue
Hub visibility.

Build `ABD5425B8605C775B4EEB8721EFC8A0F67AFCD6FD7B7F591A3B271F5CF5E2A7E`
passed both selective Offices releases on seed 313008731. Both pairs
generated 24 rooms, layout `1E36539E` and 48 actors. Fashion opened
door 32 through reader 5 (011137/011149). Pocket opened door 31
through reader 4 (011307/011319). In each case card 54 was refused
while down and accepted once standing. The other merchant remained
trapped with the entrance locked. Only the selected host flag changed.
All 18 solo entries were unchanged after each pair.

Build `825244ECE57625EECA450508EB4AAD2AAFB7123062FEB80359D4677407E86294`
passed the Stilts L3 trial (011446/011458). Seed 313011249 placed
Hoarding Meat at `48,33,-10,0` on both peers with 31 rooms, layout
`F3684208` and 26 actors. Reader 10 rejected L0 card 64 and blocked
L3 card 65 while down. It accepted 65 once standing. Door 22 opened
once. The host saved 2, the guest kept 1 and all 18 solo entries matched.

The final Stilts build passed `./tests/CheckLocal.ps1 -Compatibility`
in 130 seconds. The planner selected 12, 9 and 6 first-pass sessions
for P0, P1 and P2 individually, 20 together and 28 with related checks.
These counts describe session selection, not the number of game launches.
The native trials above used different builds and one desktop.
Repeat on a single candidate before release.

## Protocol 69 merchant rooms

On 2026-12-22, build
`46D2ACC6893D21F869A5883893553A1D240E965EE25A2F8F30FE77077E00BAF4`
passed both Upper Reach cases with Facility Shuffle 1.12.0. Seed
-2000510018 generated 14 rooms on each side. With the guest ahead
(004642/004654) both saw Starter Meat at `-2,5,0,0` with an L0 lock,
layout `A494C8EC` and 18 actors. With the host ahead (004758/004811)
both omitted the room and lock, layout `044D4C5D` and 12 actors.
The two solo roots retained all 18 entries.

Build `8465654AAFBD124B8C6A2B06E46E5263A21BC0E66BFF4ABC0115393D433DAF4E`
generated both Offices merchants on seed 313006320 (004954/005006).
Both peers agreed on all 22 rooms, layout `1691E433`, Fashion at
`-11,3,0,2` and Pocket at `-7,-2,0,0`. The run failed. Both logs
recorded three native SosigSpawner exceptions for the missing
`extref://footlong.base/SosigProfile/Infected_Zombie` profile. The installed Room_Office_212_F requests that profile from
three spawners on startup. It is absent from the shipped profile list
and remap table. The exception checks remain enabled.

The same build passed both Stilts cases on seed 313011249. When the
guest was ahead (005134/005146), both processes found one L3 entrance
at `48,33,-10,0`, 31 rooms, 26 actors and layout `F3684208`. With the
host ahead (005301/005314), both omitted the entrance and merchant
room and saw 28 rooms, 23 actors and layout `1CEE9542`. All 18 solo
entries remained unchanged.

With the alternate Offices seed 313008731, all four cases use the
same level seed 2063655034. Each guest starts with both flags opposite
the host. Coordinates include the room orientation.

| Eligible on host | Host and guest logs | Layout | Fashion | Pocket | Actors |
| --- | --- | --- | --- | --- | --- |
| Both | 005430 and 005442 | `1E36539E` | `3,10,0,1` | `3,7,0,1` | 48 |
| Fashion only | 005552 and 005604 | `EB80A0E0` | `3,10,0,1` | Absent | 48 |
| Pocket only | 005714 and 005726 | `4C1955BB` | Absent | `3,7,0,1` | 48 |
| Neither | 005835 and 005848 | `EDBFEBAE` | Absent | Absent | 38 |

Both peers matched on every layout. The first three generated 24 rooms
and the last generated 23. Each merchant had one L0 entrance when present.
All four cases passed with the original 18 solo entries intact. These
tests prove placement. They do not prove store access, merchant departure
or live release after a cold return.

## Protocol 69 interrupted travel

On 2026-12-22 build
`BC775A72173FAA13FF4281F6DE2033765500F7B54D72E4D2BE9C9D1D23FC500F`
passed TravelRestart with Facility Shuffle, uploads and an interrupted
guest. Both writers (010013/010025) recorded mask 31 in version 4.
The replacement guest (010144) rejected mask 15 before promoting
anything. Its original staged filename and bytes were unchanged.
With mask 31 the same reader promoted the file and retired the checkpoint
after layout agreement. Both readers (010132/010144) resumed shuffled
Habs at 32 rooms, layout `7618A7FB`, keeping scores 1705/1550 and
their respective M1911A1/M4A1 uploads. Both solo roots retained all
18 entries. This tests a mismatch in the Hoarding Meat bit while
the Canned Meat boolean stays valid. CheckLocal with compatibility passed
in 123 seconds, including legacy v1–v3 recovery, all v4 mask comparisons,
retransmission and initial rejoin decisions.

## Protocol 68 closed rescue room

The first restart with shortened startup waits (003218/003230/003336,
build `6D6E53C2289F96B20D97850C6C3D3D8F1B886CDAF5906DB533B9B59ECDDA3A54`)
missed the 30-second grace period at 42,991 ms. The host closed door 34
while the guest was away. A separate review of these logs verified
eight distinct transfers, including the original loaded pistol, and the
new guest saw the correct unlocked reader and card. Two closed snapshots
produced one release without opening the door. The run does not count
as early retention or a visual check of the transferred equipment.

Two dedicated late runs (003609/003621 and 003859/003912) lost the
fully closed state on the host while parked. Delaying the close did
not solve it. The native AI can retry door controls every two seconds.
The logs do not identify which actor moved the door. The next fixture
temporarily restricts that one host control to hands after the guest
leaves. The real L0 and L1 attempts, initial opening, release, unlocked
state and closing animation still run normally. This isolates replay
of a closed entrance from subsequent AI interactions.

On 2026-12-22 build
`E8F9E94B8B2F276F524943A0D1B3FF5C26AB278466642E08C0C5CA47E5193078`
passed `./tests/GuestRestart.ps1 -RescueRelease -VerifyDrops` on
004136/004148/004323 with the isolated hand-only control. This combined
run covers the L0 rejection, downed refusal and L1 release from the
standalone case. The host closed door 34 after the guest disconnected.
The guest returned after 77,709 ms, with one route change and the same
30-room layout `4B9F09C3`. Reader 4 retained card 69. Two closed,
unlocked snapshots triggered one release and no door opening. The guest
kept health 73 and local flag 1, while the host saved flag 2. Eight
distinct transfers included the loaded pistol. The host removed eight
avatar objects and verified the slots remained clear across two
appearance passes. Both roots retained all 18 solo entries. CheckLocal
with compatibility passed in 86 seconds, including the grace boundary,
late transfer and missing or contradictory replay evidence.

## Protocol 68 guest rescue

On 2026-12-22 build `3CC1E16C911691CDBA58C0C0DA6FBDB8F932137AC577362BE252D465BD545243`
passed `./tests/CheckRescueRoom.ps1 -RescuedRole Release` with Shuffle
1.12.0 (002800/002812). Both fresh players entered Warehouses with the
rescue flag at 1. Seed 313005738 produced 30 rooms, layout `4B9F09C3`,
and the same rescue entrance at `9,-4,-2,0` on both peers.

After testing ordinary door 0, the guest kept the rejected L0 card.
Reader 4 refused a downed guest with the valid L1 card and accepted
card 69 once when standing. Control 0 opened door 34 once. Both peers
confirmed native release. The host's saved work orders recorded 2 while
the guest's live flag stayed at 1. Both logs matched 37 actors, loot 1
and recycler 70. All 18 solo entries were unchanged. A guest returning
after the door closes still needs a live trial. CheckLocal with compatibility
passed in 104 seconds, including malformed snapshots, maximum capacity
and a loopback cold return.

## Protocol 67 Warehouses rescue room

On 2026-12-22 build `8405B50B56EA4D8E0DB78DF56B29EE7DA7F691A60827E82F1640B19447EFB306`
ran two isolated desktop pairs with Facility Shuffle 1.12.0. Campaign
313005738 put Warehouses first (order 2,0,4,3,1,5 and level seed
1630029881). Each pair matched all 30 rooms by layout hash.

| Host and guest logs | Local flags | Layout | Canned Meat room | Facility actors |
| --- | --- | --- | --- | --- |
| 001305 and 001318 | 1 and 2 | `4B9F09C3` | One at `9,-4,-2,0` with an L1 lock | 37 |
| 001556 and 001609 | 2 and 1 | `CA4819B4` | Absent on both peers | 42 |

Both pairs passed Hub smoke and preserved 18 solo entries across two
roots. The first ran through Start-Hub and its logs also passed the
CheckRescueRoom reader offline. The second used the Host case directly.
This checks generation on a seed that passes the native placement roll.
It leaves the captive's release and a subsequent cold return unverified.

After rejecting mixed sandbox and campaign route bits, build
`7412EEE6AC86EBDB90B2B7195BF0EDB051C6A5239C36CD3311586BF400826428`
passed CheckLocal with compatibility checks in 102 seconds. Loopback
covered retries, a missed Play, stage advance and a fresh guest. Separate
synthetic checkpoint tests exercised both boolean values and rejected
missing, mistyped and contradictory decisions before staging.

Two attempts to stage a guest interruption (001935/001947 and
002121/002133) stopped before travel. The guest trial picked the restored
pistol, ID 31, ahead of the 30 generated items. The host correctly
refused that evidence. The guest trial now considers only unowned,
nonzero IDs up to its local generated count, in ascending order. The host
still checks its own generated range and the pair must agree on the receipt.

Build `89021CAC406E6BE8C66A29171AD84E2FAA2A9E43167BE59903633C2EAC3E0E64`
passed CheckLocal with compatibility in 102 seconds and the shuffled
TravelRestart guest interruption with uploads. The new shortcut evidence
fixture also passed separately.
Both peers picked ID 1, content 1068002454, epoch 4 (002304/002316).
The v3 checkpoints agreed on eligibility true. The staged guest file
survived backup and restore. The fresh pair (002422/002434) resumed
Habs at seed 386793928 with 32 rooms and layout `7618A7FB`. Host and
guest kept scores 1705 and 1550, their gear and their respective M1911A1
and M4A1 uploads. Both solo roots retained all 18 entries.

The planner now schedules the default victory before four consumers.
The repeat script rejected a previously paid fixture before launch.
Replaying the old 140534/140546 shortcut verified floors 0/2/3/4/5 and
both keycard sequences. The recording predates downed checks. A fresh
shortcut must prove both refusals on the host.

## Protocol 66 Hub visibility regression

On 2026-12-22 build `DF7B926190B4AB25DE7352807E49791054955B04CF235D9780BC960198237A5D`
passed `CheckLocal.ps1 -Compatibility` in 101 seconds, including partial
and stale board updates, both visibility changes, version 65 rejection and
travel reset. `CheckHiddenNpc.ps1` (000834/000846) passed with the guest
ahead. `CheckThreat.ps1` (000920/000932 then 001007/001019) passed with
the host ahead, including the saved integer rescue flag and original
one-of-three delivery on restore. Both commands preserved all 18 solo
entries. No conversation was in progress at disconnect.

## Protocol 66 hidden Hub NPC

On 2026-12-22 DLL SHA256 `70F56334AEB6FE0BEFF409E979A3D20D2289134F12D960ECBD62CD7E8C685999`
passed `./tests/CheckHiddenNpc.ps1` with locked host 000343 and rescued
guest 000355. The guest kept the local flag, hid the actor for the session
and recovered the same actor with the original renderer, collision and
rigidbody settings on exit. This used an idle NPC without a player grip.

The same build passed `./tests/CheckThreat.ps1 -Second` with rescued host
000429 and locked guest 000441. The host counted pistol cell 8 and shotgun
cell 9 separately, leaving spare 10 intact. The primary checkpoint kept
rescue value 2. Restored peers 000532 and 000544 saw the NPC even with
both objectives completed. Both accounts matched their pre-restart files.
Each command checked 18 unchanged solo entries.

## Protocol 66 rescued host

On 2026-12-21 and 2026-12-22, `./tests/CheckThreat.ps1` passed on DLL
SHA256 `ABF4602C6BB25EBF567BC02BDAFF774374A3307B1B6C2E90D30B8AA17EF9A2D4`.
Host 235931 set the disposable rescue flag to 2 before starting Threat
Assessment 1. Guest 235943 saw the live NPC with its own rescue locked.
Host 000018 restored the saved flag and spawner before attaching the
running order. Guest 000030 again saw the NPC without local rescue.
Both checkpoints and the active order showed one delivery and no kills.
All 18 solo entries matched. The host flag was set by script on the first
run. This does not verify the rescue encounter during facility generation.

## Protocol 65 Threat Assessment 2

On 2026-12-21 the initial two-hand trial (235140/235152) passed with
pistol cell 7, shotgun cell 8 and spare pistol cell 9. The saved host
had 125 XP including the tutorial, and the guest had 100. The trial now
sends a right-hand release before selecting the spare even when the first
retirement and replacement arrive in the same network update.

`./tests/CheckThreat.ps1 -Second` passed on DLL SHA256
`674A5A122CAB115F0ACD69F02E8C1318DEA235B00BDEA46142E340A1453E4597`.
Host 235348 and guest 235401 recorded the same three cell IDs. The first
handoff advanced only the pistol goal and left the shotgun cell in the
guest's other hand. The repeated pistol offer produced negative priority.
The next handoff retired the shotgun cell while the guest retained the
spare. Both players earned 100 XP for this order. The account reader
allowed the separate tutorial receipt and found no pending payout.

Fresh processes 235450/235502 restored the completed objectives without
another handoff. Both account files matched byte for byte. All 18 solo
entries matched across both locations. After this run the reader's
shutdown timer stopped requiring peer presence once both profiles were
ready. The XP and inventory checks still run during shutdown.

This uses scripted grips, Hub activation and order start. It does not
exercise natural acceptance, two competing players or physical controllers.

## Protocol 65 Threat Assessment 1

On 2026-12-21 fresh Hub trials 233806 and 233950 exposed the inactive
Canned Meat spawner. Starting a native order before spawner registration
caused a native AddNPCBehavior exception. The disposable trial activates
the scene controller on both peers and waits for a registered, live NPC.
It leaves the saved rescue flag alone. With this setup, the unmodified
guest eligibility check in host 234142 refused a pistol ammo cell that the
native script accepted. Both checks rejected a small metal container.

`./tests/CheckThreat.ps1` passed on DLL SHA256
`84E4E51A7EDBEE64513027BE4C8B9E375F198FFE67864CF3219AF0C983FFC4E1`.
Host 234315 and guest 234328 saw the same shared cell 8. A tucked grip
produced negative NPC priority, then the actual take from the extended
guest hand retired that cell. The partial order paid nothing. Host 234419
and guest 234432 reopened a fresh copy. The native running order and both
primary checkpoints showed one of three deliveries and zero of three
kills. All 18 solo entries matched.

The same build passed `GIVE=reward` (234541/234555) with two separate
payments per player for shared offers 6 and 4. `GIVE=1` (234716/234729)
rejected a tucked hand, locked goal and wrong item before accepting offer
7 and completing facility travel and private extraction. Both solo checks
matched all 18 entries. Follow-up guards skip absent filters and require
a live recipient and registered order for direct story delivery.

The trial starts the order without rescue or certification. It checks the
wrong item by definition alone. The tucked sample cannot isolate reach
from NPC readiness or line of sight. Natural NPC availability across
different saves, simultaneous deliveries and headset gestures remain open.

## Protocol 65 two-coin recovery branches

On 2026-12-21 one interrupted desktop pair (233040/233052) created two outstanding ATM receipts for product 2947660260. Three independent restores used the original writer's profile on DLL SHA256 `70083F7F077AEDC479DDB0D0A7871E2F4F93728F02FF078C5720943AF1454A46`. The solo guard matched all 18 entries across both locations.

| Reader pair | Case | Host / guest wallet |
| --- | --- | --- |
| 233116/233128 | Locked scoop, drop and successful retry | 0 / 0 |
| 233151/233204 | Scripted partial deposit, second coin retained during lock | 100 / 0 |
| 233228/233240 | Two slot contacts with one coin handed to guest | 50 / 50 |

The three readers started from the same two receipt IDs and each saw and collected the same product. This used four pairs instead of six. It covers one interrupted writer. Independent player races and real controller handling still require live tests.

`./tests/CheckBundleRecovery.ps1` repeated all three cases on a fresh writer (233343/233355) and readers 233421/233434, 233459/233511 and 233536/233548. All account, marker and solo comparisons passed. Subsequent script checks accept the same two distinct receipts in either disk order and remove previously absent environment variables on exit.

## Protocol 65 acknowledged extraction

On 2026-12-21 the first acknowledged trial (232200/232213/232257) failed the fixture's 500 ms belt check while production still protected the pocket. The trial now checks the protected lease during belt reconstruction and starts its draw delay after seeing the purchase mounted. It still requires eight mounted poses and the original 30-second deadline.

`./tests/CheckTradeRecovery.ps1 -CheckObjectives` passed on pinned host and guest DLL SHA256 `70083F7F077AEDC479DDB0D0A7871E2F4F93728F02FF078C5720943AF1454A46`. Host 232409 recorded a 25,994 ms gap between guests 232421 and 232506. The locked save and retry produced one loaded purchase (seed -1746741143). Both reopens (232540/232552 and 232619/232631) preserved both counters at 3/100 and the original accounts. All 18 solo entries matched.

The same build passed `./tests/GuestRestart.ps1 -TradePark -ColdReturn -ShortSlides -DelayConfirmation` under the solo guard. Host 232707 measured 25,954 ms between guests 232720 and 232804, then 1,667 ms of protected pocket waiting. Pistol 36 (seed -1364508451) stayed at epoch 2 with its original owner. The private pistol and both spare magazines returned without drops, balances remained 10 and 20, and all 18 solo entries matched.

## Protocol 65 Arms Procurement recovery

On 2026-12-21 `./tests/CheckTradeRecovery.ps1 -InterruptExtract -ArmsOrder` passed using DLL SHA256 `911AFC05AE60E3D6C6EFCD178430C62DD4A50354D47A78787C990DCC0B2DD5D3`. Host 231901 used the native unlock and start methods to arm Arms Procurement at 0/3 in the disposable Hub. Guest 231914 bought the loaded pistol, seed -398619116. Replacement 231959 returned in 25,958 ms. After a failed save and retry, the native order counted one firearm while both isolated counters counted all three parts. The host verified the live script, running list and primary checkpoint before being stopped without replying to the guest.

Fresh pairs 232031/232043 and 232111/232123 each restored the running order at 1/3 and the same settled accounts. The two solo locations matched across 18 entries. This exercises the game's firearm filter and partial story objective. The scripted unlock bypasses the normal offer prerequisites. Natural acceptance, completion, payment and a crash between the account decision and objective dispatch remain open.

## Protocol 65 guest extraction objectives

On 2026-12-21 `./tests/CheckTradeRecovery.ps1 -InterruptExtract -CheckObjectives` passed on desktop loopback using DLL SHA256 `F11FE906312AB16B01DF39EE4891E85529031F1F7BAB82A1C0CF899C82BA6072`. Host 231532 recorded a 27,461 ms gap between original guest 231544 and replacement 231629. After the blocked save and successful retry, the native handler credited the pistol, magazine and suppressor to each of the two disposable objectives. The host saved 3 of 100 for both and stopped before acknowledging the extraction. The watcher confirmed host exit and the guest still had a pending transfer. Both restored pairs (231705/231718 and 231749/231801) read the primary checkpoint, retained those counters without completion and preserved one loaded purchase. All 18 solo entries matched. The fixture temporarily includes the test handler's order during native saving. This checks scripted progress without a quest payout.

## Protocol 65 recovery before account replacement

On 2026-12-21 `./tests/CheckTradeRecovery.ps1 -PendingExtraction` passed on DLL SHA256 `9FBAB69634000871D21720874BF44AB136EB6F14C7882094F2C987AF4829E990`. Host 230418 sold a loaded pistol to guest 230430. Replacement 230515 returned after 25,918 ms. The host kept the normal account stage locked, wrote the alternate stage and published DEP2 for pistol 36, seed -735964965. The watcher stopped that host before primary replacement or the success response. The reader still awaited that exact transfer. The original buyer file held just the container. The staged file held the container and the loaded pistol.

The first restored pair 230547/230559 installed the exact staged bytes, retained the original primary as backup and cleared both recovery files. The second restored pair 230626/230639 reopened the same account without replay. Balances remained 10 and 20 and both account ledgers matched. The original pending profile remained untouched. Both solo locations matched across 18 entries. The test covers an interrupted process after the alternate decision is on disk. It does not establish safety under power loss, complete disk failure or shutdown before either write can commit. Native extraction objectives have not fired at this cutoff.

On the same build `./tests/CheckTradeRecovery.ps1` blocked both staging files on the first attempt. Logs 230725, 230737 and 230822 recorded a 25,804 ms return and pistol seed -232090250. The first save left the original uncommitted. The retry saved it, fired the tube and extraction objectives and delivered the reply. Restored pairs 230855/230907 and 230934/230947 retained one purchase and identical accounts. All 18 solo entries matched.

For backward compatibility the read-only `Invoke-SoloGuard` wrapper ran `./tests/StoreRestart.ps1 -BeforeCredit -ResumeFixture c51fbf88-c7f2-4ac4-bb76-e7a2f32ddff7` to reopen an archived DEP1 cash decision in a fresh pair, 231025/231037. The holder alone received 50. The installed account matched the original stage hash, the marker cleared and all 18 solo entries matched.

## Protocol 65 host loss after extraction save

On 2026-12-21 `./tests/GuestRestart.ps1 -TradePark -ColdReturn -ShortSlides -TradeExtract -InterruptExtract` ran with DLL SHA256 `45DF5F2F021793480BBBE2DDF90BBCD85463AD81719139BF2A508C97D6A77342`. Original guest 225243 shut down and replacement 225330 returned in 26,740 ms. Host 225231 reopened the committed deposit for pistol 36, seed 898513341, after the first save was blocked. The host stopped inside the release callback, before consumption or a success reply. The watcher checked the newly launched host executable, creation time and original profile before stopping it. The buyer still had that exact extraction request pending after host exit. Both guest processes closed cleanly. The first script caller also inherited the expected negative process exit code despite the verifier passing. The wrapper now returns success only after confirming the watcher and expected shutdown.

`./tests/ReopenTrade.ps1 -Profile 554f8f0b-5674-426c-87e0-4cdf0a2ee1f8 -TradeSeed 898513341` passed on two successive restored pairs, 225420/225432 and 225500/225512. The seller held 10 and no stash items. The buyer held 20, the original container and one loaded purchase. Both primary accounts remained byte-identical to the committed originals. These were fresh Hub sessions. Rejoining the terminated room, a cut before commit and power failure remain distinct cases.

The combined `./tests/CheckTradeRecovery.ps1 -InterruptExtract` passed on SHA256 `51565B63A088A812457F7A506A885C72C18DA270D6D5A9694F01D91FCA3CB0A0`. Logs 225600, 225612 and 225656 recorded a 25,489 ms return and pistol seed -1164880365. Pairs 225728/225740 and 225807/225819 verified the committed account across two restored launches. The command returned zero after checking the host interruption. The initial and final manifests matched across two documented solo locations and 18 entries under SaveData and Vault. This checks the desktop lab on one PC, excluding settings and logs. A real solo launch after disabling or rolling back the mod remains open.

Earlier attempts 224822 and 225059 stopped in the Hub. The first buyer saw two withdrawal acknowledgments while the pistol was still listed. The second seller received a tutorial payout during price entry. The scripted controls now retry an unchanged withdrawal page a bounded number of times and reselect an unchanged listing after the price view expires. The host must prove one blocked withdrawal and one debit.

## Protocol 65 buyer extraction

On 2026-12-21 `./tests/GuestRestart.ps1 -TradePark -ColdReturn -ShortSlides -TradeExtract` ran on a disposable desktop pair. The test uses a scripted right grip, shortened replacement presentation waits and a scripted move of the loose gun to the extraction station. A real share lock blocks the first withdrawal and a second lock blocks the first extraction save. Neither operation terminates the host. The account check removes the single purchase record in memory and requires the remaining buyer file to match the pre-save backup byte for byte.

- Host 223651, original guest 223703 and replacement 223747 passed on DLL SHA256 `D62BCA4592D367BD546EDF4E51352CFA10D03524C6B9C54876297B74EF718A25`. The host logged a 25,693 ms gap. Purchased pistol 1933366301 moved from Hub ID 6 to facility ID 36, returned in the first pocket at epoch 2, was drawn, then released at epoch 3 with the same assembly fingerprint. The grid credited it once after retry. Seller and buyer held 10 and 20, with zero and two stash entries respectively. The buyer kept the original container, a distinct private pistol 589236481 and both spare magazines.
- Host 224035, original guest 224047 and replacement 224133 passed on DLL SHA256 `AEFEDF001C7931A89FD04461DBAD3342271BE6AAF51995390D173972F419E120`. The guest returned in 27,092 ms with private pistol -2087478492. Purchased pistol 316769486 moved from Hub ID 6 to facility ID 37. The host and guest recorded zero and one local extraction respectively.
- Earlier attempts 223126 and 223427 reached release but timed out before storage. The second pair measured the gun 88.714 m from the grid. The trial now updates the free body's transform as well as its Rigidbody so placement works without a physics step. Host 223829 measured 31,756 ms on the next repeat. This failed the early deadline before extraction. The 30-second limit is unchanged.

The second successful pair supplied the source for `./tests/ReopenTrade.ps1 -Profile 9110faf8-34c8-4199-942f-7467941115b7 -TradeSeed 316769486`. Host 224213 and guest 224225 opened a restored copy. Host 224253 and guest 224305 opened a copy of that first reopen. Both launches loaded the same ledger IDs, balances 10/20, XP 50/25 and stash counts 0/2. The guest saw both expected catalog entries. The script compared both complete primary account files with the originals before and after each launch. The initial extraction checked native reconstruction on the host. These reopens leave the gun in storage. A crash between save and acknowledgment, solo-save comparison and live controller use remain open.

## Protocol 65 delayed confirmation

A controlled loopback test reproduced an early loss of a shared belt item when the first health confirmation was delayed for 1,600 ms. While waiting, a guest can send only head and hand data. A missing pocket in those poses previously looked like a removed belt. The extended hold applies to a previously available pocket during the authenticated restart, expires at the original 15-second confirmation limit and cannot restore an expired lease. The local tests include reordered outfits, another crash before a mounted pose, ordinary movement, occupied slots and a fresh draw.

On 2026-12-21 `./tests/GuestRestart.ps1 -TradePark -ColdReturn -ShortSlides -DelayConfirmation` withheld the host's confirmation while tracking continued on desktop loopback. The replacement used shortened presentation waits. The host measured the wait before allowing its next regular health send. The normal 30-second disconnect deadline was enabled.

- Host 222412, guest 222424 and replacement 222509 passed on plugin SHA256 `ECC9C629D3742EEA63507CF70917C34903F5533858CF86174F3F70A3B79677DA`. The host accepted the guest after 25,641 ms and confirmed the original shared pistol still occupied its pocket 1,667 ms later. Facility item 36 remained at epoch 2. The guest recovered eight private items without world drops.
- Host 222604, guest 222616 and replacement 222700 repeated the test on plugin SHA256 `5A74D2ECE9EA3355A5E866CD014087ED7DA454CF74ACDC526AE304096442DA36`. The gap was 26,097 ms and the additional wait was 1,667 ms. Shared item 36 retained its owner, epoch 2 and full fingerprint. The separate private pistol and both spare magazines also returned. This tests the host's stored lease. A physical draw after reconnect still needs live verification.

## Protocol 65 host pickup

`./tests/GuestRestart.ps1 -TradePark -VerifyDrops -HostPickup` on 2026-12-21 used a disposable desktop pair with normal startup. After the buyer quit, the host waited for the shared pistol to become a free physical item. A scripted native right-hand grab took the pistol before the replacement guest joined. The trigger was blocked on that instance. The host checked the original fingerprint, ownership and zero shots. The replacement used its own ticket and two advancing shared item states to check the host's hand, live chamber, magazine, three rounds and suppressor. It received no private copy. The host logged a SHA256 fingerprint of the serialized assembly, including seeds that are absent from guest item packets.

- Host 221631, buyer 221643 and replacement 221800 passed with a 62,663 ms gap. Purchased seed 1406050756 moved from Hub ID 5 to facility ID 36. Pocket epoch 2 became epoch 3 at release. The host held ID 36 at epoch 3 across the return. The eight private drops included the buyer's other loaded pistol, seed -1474775774.
- A repeat with host 221847, buyer 221859 and replacement 222014 passed at 62,112 ms. Purchased seed -1715210638 moved from Hub ID 6 to facility ID 36. Both peers confirmed the host's right-hand lease at epoch 3, with no shots or second copy.

In an earlier attempt (221450 and 221502) the host lost the restored item reference before the guest could holster it. No takeover ran in that attempt. The revised trial starts the hand in front of the player and logs driven items lost during scene updates. The cause remains unconfirmed. This is a scripted two-player pickup. Natural headset reach, a third peer, live fire after pickup and persistence after host shutdown remain unverified.

Plugin SHA256 `EB0224B75A92CA2838A0A19306EDBB752CFB088E51B3462D9265A06815F6CFEF`.

## Protocol 65 parked trade

On 2026-12-21 a disposable desktop pair used Upper Reach, seed -2000510018, layout 6B28D79E. The guest reviewed the host's loaded M1911A1, bought it for 10 and attempted withdrawal while the buyer's account was locked. The failed attempt left both accounts and shared objects unchanged. The retry debited the purchased record once. The host compared the root, magazine and suppressor seeds with the sale record. A fingerprint over the captured assembly, including its live chamber and three live magazine rounds, followed the gun across travel. Each trial also carried a separate private M1911A1.

- `./tests/GuestRestart.ps1 -TradePark -VerifyDrops` passed with host 220701, guest 220714 and replacement 220840. The host tracked purchased seed 717734182 from Hub ID 5 to facility ID 36. Holstering advanced the epoch to 2. At 30 seconds the host released it once at epoch 3. It remained available with the same fingerprint after the guest returned at 64,864 ms. The eight distinct private drops included the other pistol, seed 137331913. The guest recovered health 73 and zero retained private items.
- `./tests/GuestRestart.ps1 -TradePark -ColdReturn -ShortSlides` passed with host 220927, guest 220940 and replacement 221025. Purchased seed -1392486610 moved from Hub ID 6 to facility ID 36. After a 26,777 ms absence, eight advancing poses reported a usable first belt pocket. The owner, epoch 2 and fingerprint matched. Private pistol -136447510 and both spare magazines returned with no drops. Only the replacement guest's four startup presentation timers were shortened.

The same build passed `./tests/RepeatHands.ps1 -CompletedProfile <completed>` with Facility Shuffle on host 221217 and guests 221229, 221311 and 221338. Infected Reach had 18 rooms and layout 1C39998C. Both replacements used shortened presentation waits. The host measured 26,429 and 26,327 ms. Four loose coins and the private loaded pistol survived both restarts.

The initial trial expected a fallback hip but the actual belt accepted the gun in its first pocket. That exposed a production bug where the replacement's bare anchor pose could release a shared item before its native pocket list arrived. Two shortened startup attempts took 34,997 and 33,680 ms and correctly missed the early deadline. Startup time remains machine dependent.

The offline verifier checks both active accounts, seller balance 10 and empty stash, buyer balance 20 and one small metal container, the facility and tutorial XP receipts and absence of unsettled trades. A live host remained throughout. The [scripted host pickup](#protocol-65-host-pickup) ran separately. Competing live pickups, extraction after reconnect, menu departure and live headset testing remain open.

Plugin SHA256 `CD05EFF898F13E41D97B5C0AAD8ED48F3B5D93823CFE225329C2EC1EB8AA822D`.

## Protocol 65 shared hip deadline

The controlled loopback test in `tests/SharedGrace.cs` used an empty private inventory and a teleport acknowledgment before expiry. The returning guest drew the original hip item at 29,999 ms. At 30,000 and 30,001 ms the old grip failed and a fresh pickup succeeded. An earlier release by the scene did not advance the epoch twice.

On 2026-12-21, `./tests/OutfitLoss.ps1` passed on desktop loopback with host 214946 and guest 214958. The host missed outfits 142 and 143, received the hand pair at 149, released the physical belt item at 30 seconds and restored the standing avatar on a new endpoint. Eight successive outfit publications covered the missing records and recovery. This trial used a shared container and a tracking interruption in the same guest process. The exact boundary and the traded pistol restart require separate evidence.

Plugin SHA256 `9F75FD927CFE9D0B2D8AD565DB995873366E981A7D17864AB4A5BD18AABF97EC`.

## Protocol 65 repeated guest recovery

A desktop host and three successive guest processes used loopback on Upper Reach, seed -2000510018, on 2026-12-21. Each replacement started after the preceding process had exited. Only replacement startup presentation waits were shortened. World drops and the host's equipment deadline stayed enabled.

In the first run host 213512 measured gaps of 26,840 and 27,034 ms. Guest 213524 left with two native hand stacks. Guest 213607 restored those four coins on the floor and published a fresh outfit. The host confirmed all four as loose pickups before guest 213635 returned. All four retained their original seeds and tokens 7–10. The pistol retained token 6, seed -2115278798, loaded magazine, live chamber and suppressor. All twelve items returned without a host drop.

A second verified run on build `B18C745B847C7F7F9829D18FCE22F0CF1FC9828B37B1458C4623049CB2CC5D1B` used host 214003 and guests 214016, 214057 and 214125. The host measured 26,414 and 25,877 ms. Both readers restored the same four coin identities and loaded pistol. The final guest grabbed and released a coin within one frame. The native callback removed exactly that coin from local recovery tracking. This run ended before a further restart could verify that removal on the host.

The corrected build `E3ADFBE73C92D7FD963C3068C3F73B72F09101423E4F6EF3E6541A8EA791870B` ran `./tests/RepeatHands.ps1 -CompletedProfile <guid>` with Facility Shuffle 1.12.0. Host 214401 used a copy of a completed six-stage campaign. Guests 214414, 214455 and 214522 had no local history. Each applied host route 1073741827 before generation. All four processes matched the Infected Reach layout 1C39998C with 18 rooms. Both replacements recovered twelve items after 25,948 and 27,210 ms. The final guest also passed the same-frame grab. All four processes exited without exceptions.

Loopback tests separately exercise a loaded loose pistol through a second restart, transfer at exactly 30 seconds, exclusion on the next return, a queued first shot on re-grab, a full outfit followed by a free slot and rejection of changed item models, tokens or primers. A delayed hand claim previously retired a pickup even when a direct update for the same slot had already won. The regression failed before the ordering fix and passed after it. Recovery requires a current confirmed record. A crash while the pickup is omitted at capacity is still a risk.

## Protocol 64 immediate guest restart

Two desktop peers used Upper Reach seed -2000510018 on loopback on 2026-12-21. Both trials closed the original guest before launching a fresh guest on a new endpoint. Both left normal world drops enabled. The host measured elapsed time from the last tracked pose to resumed tracking.

- `./tests/GuestRestart.ps1 -ColdReturn -Stacks -PrivateGrid -ParkedReward` missed the early deadline on build `F7769F2128349783D5B887FF5D60D5D119C81C9C71DA0D5B926A2C9E77E3A643`. Host 212245 measured 32,299 ms. Guest 212258's pistol seed 1915358182 dropped once. Replacement 212340 acknowledged twelve drops and restored no duplicate gear.
- Adding `-ShortSlides` shortened four presentation timers only on replacement guest 212548. The platform, content and Hub checks ran in order. Host 212453 measured 25,992 ms. Original guest 212505 and replacement 212548 matched pistol token 8, seed -1173703585, magazine seed -1052176698, three live rounds, live chamber and suppressor seed -919198743. The two spare magazines held five and two live rounds. All twelve private items returned with no host drops. Grid pistol 36 returned separately. Reward totals matched at five cash, 27 XP, three meat, four metal and one mustard. Build `2B96936856CA1A7B4D4D33304CCFC9621EEDD175F5CA326D0BA84ACADDBDA410`.

A separate loopback test withheld the private hat record during recovery. At expiry the belt transferred while the hat stayed private. The guest rejected a stale page, recovered the hat on retry despite the missing repeat header, and resumed with one teleport and one belt transfer. The cold restart verifier also checks synthetic logs for mismatched identities, overlapping processes, startup order, ammunition changes and both sides of the deadline.

The early result proves fresh-process ownership recovery with shortened startup waits. Normal headset loading time, WAN loss, an additional live player and changes of stage require separate evidence.

## Protocol 64 locked withdrawal

On 2026-12-21 `./tests/InternalMagazine.ps1 -Stash` passed on desktop build `4DF387AC72DF0C64052AFF82B326E0B07379F0AC74A7767F3EC33FA507AA166C`. Host 211808 and guest 211821 agreed on 14 actors and private grid item 37. An exclusive lock on the host account staging file forced the Model37 debit to fail. The original stash, balance and set of shared roots survived. The retry produced one new root with seed 150735874, a spent chamber, live buckshot and spent slug in order. A duplicate draw failed. Two separate account reads confirmed the debit. This exercise used the host's extracted shotgun and two in-process reads. The combined guest trade and two full process restarts remain open.

## Protocol 64 combined restart

On 2026-12-21 the [ownership restart command](Test-plan.md) with `-EarlyReturn` passed on desktop build `55AD0B9722D8577A5E8790AA3A6A4232C6B281FC3DF6F9EFC2949A827B4D3F47`. Host 211503 measured 8,089 ms between tracked poses. Guest 211515 restored the anchor, retained 73 health and kept the same native holstered pistol (token 8, seed 444638211), magazine, chamber, three live rounds and suppressor. The host excluded the parked avatar from threat memory twice and required fresh sightings. The second absence produced twelve distinct drops including that pistol once. Fresh guest 211639 returned to Upper Reach layout 6B28D79E with twelve receipts, no restored copies and the matching reward. Private pistol 36 returned separately. Guest 211714 verified the offline fallback. The initial interruption paused tracking in a running process. Only the late return used a new process.

Loopback tests separately covered a live return at 29,999 ms, authenticated restart before expiry, a third peer taking the loaded weapon one millisecond after the deadline, and rejection of stale ownership. Private grid draws succeeded at 29,999 ms and expired at 30,000 and 30,001 ms. These timings used a controlled clock.

An earlier run without `-EarlyReturn` passed on 2026-12-21. Host 210451 and guest 210504 parked a loaded private grid pistol. Fresh guest 210617 recovered the same Upper Reach layout, health and twelve unique drop receipts including four coins. The grid pistol returned without extraction. The host and guest both reported five cash, 27 XP, three meat, four metal and one mustard. With the host closed, guest 210650 stayed in the Hub with retry available. All four processes exited cleanly. This run did not cover early return, a second concurrent guest, payment interruption or travel while parked.

## Protocol 64 shuffled trade

The startup guard checks that the requested Shuffle version loaded and registered its campaign hook. `Trade.ps1 -FacilityShuffle` passed on host 210400 and guest 210412. Both loaded Shuffle 1.12.0. The guest previewed a chambered pistol with a three-round magazine and suppressor. The host reopened both accounts with the complete purchased assembly and no pending trade. This was a Hub transaction. Host 210004 and guest 210016 separately passed the guarded extraction trial in shuffled Upper Reach with pistol 33.

## Protocol 64 private preview isolation

Host 205325 and guest 205337 passed the gun grid guard fixture. Guest preview 38 could neither fire nor exchange a magazine or attachment with a separate working pistol. Its chamber stayed live and no Shoot event fired. The guest withdrew the pistol, stored it again unchanged and extracted it. The host reopened all three parts under the guest account. The controls used disposable native objects and scripted calls.

## Protocol 64 omitted suppressor

Host 205155 and guest 205207 ran `-Pair -ReturnFire` with `RETUBED_COOP_SUPPRESSED=1`. A synthetic Hub token paired with a native Magma45 snapshot established the contradiction. The omitted device claim expired without a projectile or Shoot credit. The genuine shot earned one credit, hit the host guard and matched velocity and final health. The test used a controlled fixture for equipment evidence. Real rapid mounting and removal over WAN remain unverified.

## Protocol 64 native outfit loss

The first run stopped when the guest tried removing a local preview from an already destroyed pneumatic grid. The cleanup now leaves completed sends to native destruction and checks for destroyed storage before removing a live preview. In the repeat run host 204939 and guest 204951 passed eight consecutive outfit updates with both copies omitted twice, followed by three missing personal records and recovery at sequence 148. The host restored a loaded pistol with three rounds and a suppressor, a two-round magazine and two distinct held coins. The guest removed the four transferred items and retained only the separate offline coin in that hand. In a second run, host 205502 directly recorded the received outfits from guest 205514. The host missed sequences 142 and 143, then confirmed the hand pair at 148. The guest cleared the four matching tokens at that sequence.

## Protocol 64 late grid withdrawal

Host 204319 and guest 204332 passed the default six-floor route using `FullCampaign.ps1 -AutoGrid` with `RETUBED_COOP_TRIAL_GRID_LATE_DRAW=1`. The host credited guest item 38 once. The guest removed the local preview from its grid during departure and purged it before native travel. This simulates the last frame of a withdrawal without a physical grip. The same three shared item seeds crossed five transitions. The actor counts were 14, 30, 32, 39, 22 and 5. The party extracted from Bridge and reopened a completed run with score 4505.

## Protocol 64 reconnect and shared controls

139 automated groups passed. A host and observer suppressed a previously transferred belt and pack while accepting new instances of the same models. Single-packet and paged recovery passed. A burst-loss test withheld both outfit copies, then three personal records, then two. Only confirmed items dropped at the deadline and the repaired weapon could no longer fire under its prior token. Two same-model guns with different tokens left the same hand across two restarts. Neither transferred token could fire or register again. The host and an observer rejected old outfit pages, hid the transferred pistol and displayed the fresh replacement with movement and sparse pocket poses intact. Shared trigger, slide, attachment and reload inputs now require a confirmed grip within 150 ms, even while a lease remains reserved during reconnect. Appearance records without individual tokens still cannot prove ownership.

After a failed floor ray on host 203834, the desktop driver now retries for up to three seconds. Rifle host 204218 and guest 204231 passed foregrip removal, reinstallation, aim and release. Host 203228 and guest 203240 passed `-Pair -Magazine` with three credited shots, manual slide operation, a replacement magazine and Magma45 removal and reinstallation. Host 203321 and guest 203334 passed `-Pair -Pistol` with one credited shot, support from either hand and native belt and chest rig draws.

## Protocol 64 interrupted purchases

On 2026-12-21, `StoreRestart.ps1 -MovedOutlet` wrote on 202933 and 202945 and recovered on 203010 and 203023. A sole relocated ATM matched the outstanding 50-unit receipt. Pickup under a save lock failed and retry collected it once. A separate `-SplitPurchase` wrote on 203046 and 203059 and recovered on 203125 and 203137. The guest collected one product before interruption. The host recovered only the other one. Both trials preserved account hashes across pickup and all eight processes reported zero exceptions.

## Protocol 64 moving range

Host 202706 and guest 202718 passed `SmallRange.ps1 -Moving`. The guest fired on a 6 mm movement sample over 46 ms. The host measured 10 mm over 56 ms at completion. Both recorded 100 points, restarted bay 1, shared pistol 1 and returned to the Hub with unchanged accounts. The test used local desktop processes, with no simulated WAN delay.

## Protocol 64 shuffled guest restart

On 2026-12-21, `ShuffledGuestRestart.ps1` copied only a successful host run history and work orders into a disposable slot with empty accounts. The guest had no completed campaign. Host 203600, first guest 203612 and replacement guest 203734 all generated Infected Reach with native seed 1662047190, 19 doors, 17 controls, 18 rooms and layout 1C39998C. Both guests applied route 1073741827. Host targeting resumed, damage persisted and eight distinct transfers were acknowledged with no duplicated gear.

With `-SecondFacility`, host 205647 and guest 205700 advanced from Infected Reach to Habs. Guest 205852 restarted with no local history, used the updated ticket and matched Habs seed 386793928, weather, doors, 32 rooms and layout 6AFF596A. Position, damage and eight drop receipts were recovered with no duplicate gear. All three processes exited cleanly. Native asset handle warnings appeared during shutdown.

## Protocol 64 repeat campaign with Shuffle

Host 202204 and guest 202216 reused a copy of the completed shuffled slot with `RepeatCampaign.ps1 -FacilityShuffle -Extract`. The guest applied route 1073741827 before generation and both loaded Infected Reach with seed -2000510018, 18 rooms and layout 1C39998C. Each account received only its own new extraction, the earlier history stayed intact and previous native objective progress survived. The earlier check on 201656 and 201708 also matched maps, but compared two synthetic guest counters against a legacy fixture that counted both extractors. The verifier now allows only that specific 2-to-1 migration.

## Protocol 64 field stock

On 2026-12-21, Warehouses host 201957 and guest 202009 ran `VendoStock.ps1 -FacilityShuffle -Seed 313005737`. The guest deliberately cleared the first chip at 10D64F85 before subscription. The host restored its original blueprint and the pair extracted. Host 202334 and guest 202346 repeated the repair with checks for the original chip, grip and ownership. Guest 203425 then ran `-Replacement`, receiving valid host stock for both machines. 10D64F85 recovered its missing entry. The simulated insertion event on a neighboring socket of 67202207 prevented the original chip from being overwritten. This tests matching occupied ports. Picking up chips, changing socket occupancy and security effects need separate coverage.

## Protocol 64 Model 37

Host 201852 and guest 201904 passed `InternalMagazine.ps1` on 2026-12-21. The host restored a native JSON copy with a spent chamber, live buckshot and spent slug, then handed a separate loaded fixture to the guest and recovered the original weapon at epoch 3. The guest saw the spent chamber through pickup and release. The ordered tube was checked on the host only. The action remained closed. The host logged two muzzle asset warnings. After the cleanup change, host 202814 and guest 202826 passed the same trial again without those host warnings.

Host 202534 and guest 202546 ran `InternalMagazine.ps1 -Stash`. The host extracted seed 192474404, reopened one saved record, withdrew it once with shell order and primer states intact, rejected a duplicate draw and reopened the empty stash. The verifier originally counted a separate Hub withdrawal. Scoping to the generated facility passed replay. This does not exercise guest shotgun extraction.

## Protocol 63 round boundaries and personal state

130 automated groups passed, including same-course shot retries, partial target snapshots, muzzle device chains, private VendOS upload records, profile and campaign separation, and drone movement, retirement and stage changes. The host acknowledges requests sent before a sandbox reset without firing them in the new round. Device checks use timely personal equipment snapshots. A rapid attachment and removal between snapshots can still lose a valid shot. Synthetic exports and restores preserved campaign scope and personal uploads in private backups only.

On 2026-12-21, host 200910 and guest 200924 passed `-Pair -ReturnFire`. The host rejected mismatched ammunition and an unmounted suppressor without spawning a projectile or granting credit. The next valid shot spawned one host projectile, damaged the guard and earned one Shoot credit. Both clients exited cleanly with native asset handle warnings.

## Protocol 63 hostile drones and weather

Host 200649 and guest 200704 passed a [controlled drone hit](Drone-trials.md) in a desktop campaign pair. The guest removed the native AI and displayed a mesh-only copy, expired and restored the same actor ID across temporary disablement, then hit the host drone with a native pistol. The host attributed the damage to the guest and retired the drone. Host 195017 also exercised the weather cleanup fallback when the AI manager disappeared before the Grill weather object. The stationary route driver was subsequently downed in Habs on that run. Full-route smoke tests now preserve its scripted health between stages. Combat and ordinary play retain native damage.

## Protocol 63 personal VendOS uploads

`TravelRestart.ps1 -FacilityShuffle -Uploads -InterruptedPeer Guest` passed with two isolated desktop clients on 2026-12-21. Host 195814 recorded an M1911A1 and guest 195826 recorded an M4A1. The test inserted the references in the native upload set and forced a save. A separate component loaded the actual native file with its original Hammer entry intact and without either co-op addition. The guest checkpoint was staged before rename. Both private backups were restored to fresh profiles. Host 195936 and guest 195948 recovered only their own upload before Habs, and retained their scores of 1705 and 1550. The test did not operate a physical chip reader or verify a shared security alert.

## Protocol 63 automatic grid extraction

Loopback tests cover both handles and both destinations. A failed second write leaves the party in place and removes only the first paid preview. An old pull and an extra send for the first item do not repeat that payment. A fresh pull saves the remaining item. A wipe, offline owner and unconfirmed grip reservation receive no automatic credit. An early desktop attempt counted the host's earlier extraction against the guest's test objective. Each account actually held one distinct item. The revised trial measures guest events separately. A pending manual send blocks settlement until the existing retry process commits or returns the original. Fresh exit attempts cannot shorten the retry interval.

## Protocol 63 shuffled exit and crowd replication

On 2026-12-21, host 201230 and guest 201243 passed `FullCampaign.ps1 -FacilityShuffle -Seed 313005737 -AutoGrid` with the drone fixture. Both generated Warehouses, Upper Reach, Offices, Stilts, Habs and Bridge with 51, 22, 46, 28, 46 and 6 actors respectively. Host and guest left item 86 in the guest grid and the host credited it once at travel. The party extracted and reopened a completed run at 4505. A previous check sampled 35 of 46 Offices actors before the remaining 11 arrived. The full campaign trial now waits for a stable count on later floors. The loopback fixture checks 32 actors after one publication and all 46 after two.

## Protocol 63 Facility Shuffle

On 2026-12-21, a first run with Shuffle 1.12.0 failed before loading because Habs was not a native second-stage variant. After correcting route encoding, `FullCampaign.ps1 -FacilityShuffle` on two desktop processes with seed `-2000510018` passed on host `player_20261221_193829.log` and guest `player_20261221_193841.log`. Both followed Upper Reach, Habs, Stilts, Warehouses, Offices and Bridge. Layout hashes matched in order at A494C8EC, 7618A7FB, 64351C06, DE351404, 0F9C8632 and 792EEA1C. The host reopened one completed run at 4505. Guest-local population may differ before cleanup. In Habs the guest removed 30 local actors and displayed the host's 29. These counts exclude drones.

`TravelRestart.ps1 -FacilityShuffle -InterruptedPeer Host` saved at the first scoreboard on host 194224 and guest 194236. The test staged the host file before rename, then backed up and restored both profiles. Fresh processes 194343 and 194355 reproduced Habs in slot two with level seed 386793928 and layout 7618A7FB, original gear and scores of 1705 and 1550. Neither run verifies headsets, WAN, different versions or arbitrary mod combinations.

## Protocol 62 checked door controls, Visit and blocked gear

Host 193249 and guest 193302 passed the combined desktop trial on 2026-12-21. The host rejected a locked button, activated its neighboring control once, and credited the test Visit only on fresh area changes after establishing a baseline. A forced final-slot refusal kept eight guest gear originals in place through two attempts. Recovery then cleared each once and hid the wrist message. The scripted wrist pose does not establish headset visibility. The host and guest also passed the Habs to Bridge checkpoint replay on 192925 and 192937 after fixing unstable door layout keys.

## Protocol 62 blocked gear and extraction retries

The 122 automated groups include delayed empty and older position replies during gear cleanup. A simulated busy item blocked the whole batch before teleport. A later native refusal stopped cleanup before removing the carrier. Retrying removed only the remaining items and waited for a new pose. The in-game wrist message still needs headset verification. See [gear recovery](Gear-trials.md).

A separate extraction case revoked interaction rights after a failed save. The original returned to the world once without another write. Duplicate requests and a restarted guest did not create a stash copy. An already committed extraction stayed committed.

## Protocol 62 abandoned loot

Two desktop clients on loopback repeated a completed campaign with `RepeatCampaign.ps1 -Extract -Reward` and seed `-2000510018`. Host `player_20261221_191606.log` and guest `player_20261221_191618.log` matched Infected Reach. The host left a second container of the same model loose. Each account recorded only its own extraction seed once. Neither contained the abandoned seed or the earlier withdrawn item. Early extraction scored 1705. Story and generated payouts matched. `ReopenRewards.ps1` restored verified backups to fresh profiles. Host `player_20261221_191808.log` and guest `player_20261221_191820.log` confirmed earlier progress, spending and both rewards without replay.

## Protocol 62 staged guest checkpoint

`./tests/TravelRestart.ps1 -InterruptedPeer Guest` passed in the desktop lab with seed `-2000510018`. Write logs `player_20261221_191345.log` and `player_20261221_191357.log` reached the scoreboard. The test put the guest's complete checkpoint back into its staged filename before backup. Restore preserved eight host files and two guest files without room tickets. Only the guest promoted the staged checkpoint. Fresh host `player_20261221_191503.log` and guest `player_20261221_191515.log` recovered scores of 1705 and 1550 and returned to the Hub. A PC that quits before writing the player state still cannot reconstruct it from the other PC.

The host-side variant passed with `-InterruptedPeer Host`. Write logs `player_20261221_192118.log` and `player_20261221_192131.log` reached the scoreboard. The staged host file survived backup and restore. Recovery logs `player_20261221_192238.log` and `player_20261221_192250.log` confirmed the same 1705 and 1550 scores.

## Protocol 62 avatar cleanup

`./tests/GuestRestart.ps1 -Stacks -VerifyDrops` passed on desktop loopback with seed `-2000510018`. Host `player_20261221_191134.log` saw ten avatar objects destroyed and verified that a second appearance update left transferred slots and fittings empty. Guest `player_20261221_191146.log` quit and `player_20261221_191257.log` returned to Upper Reach with position, health and twelve drop receipts. All four stack members transferred. No private copies were restored. The host excluded the parked player from enemy memory until a fresh sighting.

## Protocol 62 shared pistol and range penalties

The [combined range run](Sandbox-trials.md) on loopback passed with `player_20261221_190911.log` and `player_20261221_190923.log`. Both clients counted one no-shoot penalty and one boundary violation. The host then fired the shared pistol under guest ownership, with the host and guest on opposite sides of the boundary. Two live shots counted and the spent chamber added nothing. Both accounts stayed unchanged after return. Manual trigger input remains open. The [reverse restart](Sandbox-trials.md) also passed with `player_20261221_191902.log` and `player_20261221_191914.log`. The guest kept kit 1, the empty host received kit 2, and both returned with unchanged accounts.

## Protocol 62 delayed facility arrival

`./tests/TravelRestart.ps1 -DelayedArrival` passed in the two-process desktop lab with seed `-2000510018`. Guest `player_20261221_185645.log` deferred checkpoint retirement. The next validated load cleared the prior checkpoint before the stage 2 save. Host `player_20261221_185633.log` and the guest both stopped at the scoreboard. Fresh host `player_20261221_185818.log` restored 2255 points and guest `player_20261221_185831.log` restored 2050. Warehouses matched, including 32 actors and three carried items. The host reopened one run with score 2805. The test delays a callback and does not simulate WAN packet loss.

## Protocol 62 interrupted pickups and voice

Two desktop clients used disposable profiles on loopback. Both restart tests interrupted the host process after the guest had joined and verified the recovered slot in fresh profiles.

- `./tests/StoreRestart.ps1 -SplitPurchase` passed. Write logs ended in `185321` and `185333`, recovery logs in `185359` and `185411` on 2026-12-21. The guest took one of two identical products. Only the other receipt recovered. A locked save blocked collection and the retry cleared the remaining receipt without changing the payment.
- `./tests/StoreRestart.ps1 -Scoop` passed. Write logs ended in `185505` and `185518`, recovery logs in `185542` and `185554`. Adding a coin to an already held bundle during a save lock dropped the bundle. Retry cleared both 50-unit receipts exactly once and preserved both accounts.
- The 119 automated groups through d3db9bf include trade capacity rejection before staging, a second buyer winning, recovery after the seller write, and repeated recovery. Voice tests exercise 499, 500 and 501 ms tracking ages, a held button across tracking loss, release and repress, and old audio after reconnect. Physical microphones remain untested.

## Protocol 62 held weapons and sandbox restart

Two isolated desktop clients on loopback ran the personal weapon changes in 932f8a1. Host `player_20261221_184538.log` and guest `player_20261221_184550.log` passed ReturnFire. Invalid ammunition gave zero credit. The live volley advanced Shoot once, matched speed 252.3658 and damaged the guard. Both clients reported final guest health 38.23172. The later reconnect receipt extension requires both peers to rebuild.

The [sandbox restart trial](Sandbox-trials.md) passed on the same machine. Host `player_20261221_184709.log` and guest `player_20261221_184722.log` completed the same-course restart after simulated snapshot loss and returned with unchanged accounts. This run used normal scoring.

## Protocol 62 accessory and stack swaps

The [magazine trial](#protocol-62-offline-magazine-swap) also ran with `RETUBED_COOP_TRIAL_MAG_SWAP` unset and `RETUBED_COOP_TRIAL_ATTACHMENT_SWAP` and `RETUBED_COOP_TRIAL_STACK_REMAINDER` set to 1. Guest `player_20261221_190331.log` detached a suppressor, mounted a replacement with the same seed and added two coins to a two-coin stack while disconnected. Host `player_20261221_190318.log` recovered the loaded pistol with one attachment and exactly the two original coin seeds. The guest kept the replacement suppressor and both offline coins together. This covers one detachable accessory. Changed nested mounts, semi-permanent mounts and loose rounds remain open.

## Protocol 62 offline magazine swap

Run the disconnect trial with seed `-2000510018` and `RETUBED_COOP_TRIAL_DISCONNECT`, `RETUBED_COOP_TRIAL_GUN_GRID`, `RETUBED_COOP_TRIAL_HARNESS`, `RETUBED_COOP_TRIAL_DRAW_TETHER` and `RETUBED_COOP_TRIAL_MAG_SWAP` set to 1. Use `./scripts/Start-Hub.ps1 -Pair -Campaign`.

On two desktop clients over loopback the guest drew the tethered pistol, lost contact and changed magazines. The original and replacement had the same seed. Host `player_20261221_185121.log` recovered the loaded M1911A1 with three rounds and one attachment at 30 seconds. Guest `player_20261221_185133.log` removed the original and kept the one-round replacement and unrelated offline loot. Both clients exited successfully. This trial did not change individual cartridges or attachments during the outage.

## Protocol 53 delayed controls

`DelayedControls` queues an exit pull, door press, ATM withdrawal, handheld scan and recycle request on loopback. The host announces down and revival before reading the first copies. The guest processes both health updates in one pump. No old input executes. A new pose and fresh presses invoke each handler once and advance the party. The test also covers a guest clock rollover. The first run exposed cooldowns starting at time zero on denied requests. The corrected build passed all 99 automated groups. Packets stamped ahead of the last pose observed at revival still require separate network testing.

## Protocol 61 sequential steps and recovery

- **Sequential tasks.** The Hub return and reward trial in [saved conditions](#protocol-61-saved-conditions) now prepends two temporary Grab objectives to a native template in the disposable host process. Host `player_20261221_183732.log` and guest `player_20261221_183744.log` passed with zero exceptions. One scripted Grab completed only the first step. The second reached 1/3, reloaded from disk, advanced to 2/3 and then 3/3, unlocking the original objective. The script and running list matched. A new assignment started cleanly and both players received the expected payouts. Natural multi-step NPC selection and headset interactions remain unverified.
- **ATM.** `CashPayout` interrupts a deposit immediately after the holder decision commits. The original wallet and account reflect the credit and neither that player nor another holder can reuse the coin. Reopening the account preserves the balance and existing rewards. Live simultaneous deposits under loss remain open.
- **Rejoin.** `ReorderedGear` injects an unseen shot from before the resumed pose on the valid endpoint while another player holds the transferred gun. Both gear encodings reject the shot without consuming its sequence. A fresh shot succeeds with that number. This does not validate item ownership on newly issued shots.
- **Voice.** `VoiceMute` replaces audio in one room during pause and focus loss, checks that old callbacks cannot unpause it, requires a fresh press, and verifies local mute and continued relay. A new room creates new player IDs and mute state.
- **Integration.** All 113 automated groups and build compatibility passed. The three helper regressions above use local tests. The desktop reward pair tests the sequential task changes.

## Protocol 61 partial task progress

- **Process restart.** `./tests/PayoutRestart.ps1` recorded a native progress increment on Knife in the Dark, assignment 6662, before interrupting the guest payment. The first host/guest logs were `player_20261221_182858.log` and `player_20261221_182910.log`. After a fresh launch with the copied co-op profiles, guest `player_20261221_182950.log` reported 1/6 on the same wrist row. Host `player_20261221_182938.log` advanced both native copies from 1/6 to 2/6. Payment recovery and duplicate suppression passed with no exceptions. The test calls the native increment directly and forces completion to exercise payout recovery. It does not simulate six qualifying kills.
- **Native delivery regression.** The first test counted a simultaneous 25 XP tutorial payout as delivery XP. The test now checks that separate receipt before adding the 25 XP to the expected total. On rerun the tutorial finished before the first delivery. Host `player_20261221_183245.log` and guest `player_20261221_183258.log` passed both guest deliveries, matching completion and count on the script and listed objective, replay checks and equal payouts. Both logs had zero exceptions. All 113 automated groups and build compatibility passed.

## Protocol 61 saved conditions

- **Hub return.** Host `player_20261221_181918.log` and guest `player_20261221_181930.log` ran `./scripts/Start-Hub.ps1 -Pair -Campaign` with seed −2000510018 and both `RETUBED_COOP_TRIAL_HUB_EXIT=1` and `RETUBED_COOP_TRIAL_REWARD=1`. The host reloaded the pre-payment checkpoint and compared the task ID, counts and native constraint and reset lists. Replaying completion did not pay again. A new assignment from the same template paid both players.
- **Process restart.** `./tests/PayoutRestart.ps1` interrupted the guest account write in host/guest logs `player_20261221_182546.log` and `player_20261221_182559.log`. A second pair (`player_20261221_182628.log` and `player_20261221_182640.log`) loaded only the copied co-op profiles. CannedMeat’s WOT_KnifeInTheDark retained ID 8769, target 6 and group indexes 0 and 0. Both wrist lists had two tasks. The pending reward recovered once, then a fresh assignment paid once. Both runs had zero exceptions. All 113 automated groups and build compatibility passed.
- **Limits.** This covers a single objective with one group of each kind. Multiple alternatives, partial progress on sequential objectives and simultaneous guest selections still need live tests. Old saves cannot recover choices that were never stored.

## Protocol 61 procedural previews

- **Desktop pairs.** Run `./scripts/Start-Hub.ps1 -Pair -Campaign` with `RETUBED_COOP_TRIAL_SEED=-2000510018`, `RETUBED_COOP_TRIAL_GREETING=1` and `RETUBED_COOP_TRIAL_ASSIGNMENT=1`. Clear the variables afterward. The trial simulates host level 10000 for eligibility and scripts the poses and dialogue selection.
- **Foremeat.** Host/guest log pairs `player_20261221_180932.log` / `player_20261221_180944.log` and `player_20261221_181128.log` / `player_20261221_181140.log` offered Doin’ Inventory: Junk. The guest’s native dialogue preview matched the shared assignment and reward. Both wrist lists had two tasks after travel. The second pair also checked that the host preview matched and that unknown and already used tokens failed.
- **Story regression.** With assignment set to `story`, host `player_20261221_181255.log` and guest `player_20261221_181308.log` passed assignment acceptance and facility travel without exceptions. All 113 automated test groups passed. Physical VR interaction, simultaneous choices by multiple guests and retention of randomized conditions after reload still need testing.

- **Host difficulty regression.** Host `player_20261221_181423.log` and guest `player_20261221_181435.log` passed live changes, three rejected guest edits, facility travel and restoration of solo preferences with no exceptions. Build compatibility passed.

## Protocol 60 delivery payouts

- **Desktop pair.** Host `player_20261221_180501.log` and guest `player_20261221_180513.log` ran the paired campaign Hub with `RETUBED_COOP_TRIAL_GIVE=reward` and seed −2000510018. The guest offered shared containers 6 and 4 to Foremeat in succession. The game scheduled each pickup, registered one Give event per assignment and completed the corresponding task. Both logs were free of exceptions.
- **Persistence and replay.** The trial reopened both accounts before and after replaying the script and running-list callbacks. For each delivery each account gained 13 cash, 7 XP, 3 meat, 4 metal, 5 mustard and one identical serialized item. Both personal pages reflected the two payouts. The second assignment reused the template with a fresh receipt. Replaying the first assignment while the second was active preserved the new task and receipt.
- **Limits.** This uses a generated task with a controlled delivery objective and reward, staged items and scripted poses. An unmodified campaign assignment, simultaneous donors, headset input and a disconnect during delivery remain unverified.

## Protocol 60 guest item handoff

- **Desktop pair.** Run `./scripts/Start-Hub.ps1 -Pair -Campaign` with `RETUBED_COOP_TRIAL_GIVE=1` and `RETUBED_COOP_TRIAL_SEED=-2000510018`. Clear both afterward. The host stages the loose redrawn container beside Foremeat. The guest grips it, keeps it close, then extends it. A disposable generic Give objective uses the native item chooser, priority probe and take tick on Foremeat's brain.
- **Evidence.** Host `player_20261221_175729.log` rejected a tucked hand, locked objective and wrong item. A priority probe preserved the item. The actual take passed guest health and held-item checks, incremented the objective once and destroyed item 7. Guest `player_20261221_175743.log` retired item 7. An earlier fixture moved the hand directly from the stash to Foremeat before the item could follow. The added hand-to-item limit rejected that jump.
- **Limits.** The trial calls AI ticks directly. It stops at one of two required deliveries to avoid paying a test reward. Natural AI selection, reward completion, simultaneous donors, compound items and physical headset input still need testing.

## Protocol 60 host difficulty

- **Desktop pair.** Run `./scripts/Start-Hub.ps1 -Pair -Campaign` with `RETUBED_COOP_TRIAL_DIFFICULTY=1` and `RETUBED_COOP_TRIAL_SEED=-2000510018`. Clear both variables afterward. The trial writes only disposable host settings in memory. It switches from Full/Reduced/Longer to Reduced/Full/Shorter after a peer connects. The guest checks native player damage scaling from 1.0 to 0.1, all three effective values, disabled ConfiguR sliders and rejected changes through the native slider handler. It checks the values after travel and verifies solo difficulty after the hooks are removed.
- **Final run.** Host `player_20261221_174637.log` and guest `player_20261221_174650.log` passed all difficulty checks with no exceptions. Build compatibility passed.
- **Loopback.** All 112 groups passed. Coverage includes the 27 valid combinations at the setter, invalid settings, unauthorized guest writes, the largest equipment pose, stale updates, three guests, late join, reconnect and travel to campaign and sandbox.
- **Limits.** The host trial changed native fields programmatically. Physical controller input, daily-run overrides and live sandbox sessions remain unverified.

## Protocol 59 host story offers

- **Desktop pair.** Host `player_20261221_173714.log` and guest `player_20261221_173727.log` ran the story trial with seed −2000510018. Only the host temporarily omitted Foremeat's tutorial rows. The guest confirmed an empty native offer list, selected a detached `wo_gatherSomeResources1` through the native dialogue assignment node and saw that offer disappear after acceptance. The guest had no local running copy. The host rejected `wo_sandboxsurvey` in the eligibility check and saved one matching resource assignment. Both wrist lists advanced from one to two tasks after travel. Both processes exited cleanly.
- **Loopback.** Reordered pages delivered all 64 story offers together. Tests checked stable ordering, 192-byte references, invalid UTF-8, duplicate NPCs, controls, truncation and extra bytes. All 111 automated groups and build compatibility passed.
- **Limits.** The pair used a scripted pose and a simulated host unlock. Natural progression, a guest ahead of the host, simultaneous choices by multiple guests, other NPCs and live headset input remain unverified.

## Protocol 58 guest assignments

- **Desktop pair.** Host `player_20261221_171742.log` and guest `player_20261221_171755.log` ran the greeting trial with `RETUBED_COOP_TRIAL_ASSIGNMENT=1` and seed −2000510018. The guest selected Foremeat's `WOT_Augmeatations_Tech`. The host saved one matching entry and the guest created no local copy. Both wrist lists showed two orders after facility travel. Both logs were free of exceptions. The added save assertion also passed against this checkpoint.
- **Loopback.** Reordering, lost approvals and denials, wrong routes, mismatched replies, duplicate requests, cooldowns, expiry, travel, revival and reconnect passed. All 110 automated groups and build compatibility passed.
- **Story pair.** Host `player_20261221_173334.log` and guest `player_20261221_173348.log` used the same seed and `RETUBED_COOP_TRIAL_ASSIGNMENT=story`. The disposable trial temporarily omitted tutorial rows in a cloned Foremeat matrix during native offer discovery. The guest evaluated the game's own dialogue assignment node for `wo_gatherSomeResources1`. The host ran and saved one matching story. The guest had no local copy. Both wrist lists showed two tasks after travel and neither process logged exceptions. The host's eligibility predicate rejected the later group’s `wo_sandboxsurvey` reference and it was absent from the saved running list. This was a direct predicate check, not a second network request.
- **Timing.** The fresh profile initially had no available story. Starting interaction also rebuilt the list, so the simulation must cover that call. One attempt during Hub initialization lost confirmation. The script now waits three seconds after receiving the first board before greeting. Live retry limits remain unchanged.
- **Limits.** Both trials used scripted poses. The procedural trial also used level 10000 for template eligibility and a scripted assignment node. Physical dialogue selection, natural progression with divergent saves, normal level gating, preview agreement and guest turn-in remain unverified.

## Protocol 57 guest greetings

- **Desktop Hub.** Host `player_20261221_171025.log` and guest `player_20261221_171039.log` passed `Start-Hub.ps1 -Pair -Campaign` with `RETUBED_COOP_TRIAL_GREETING=1` and seed −2000510018. The guest used a scripted pose and entered the native StartInteracting routine after the wave recognition step. The host received the Foremeat identity once and resolved its own NPC. A disposable generic discovery objective advanced once with the matching identity and stayed unchanged with the identity filter cleared. Both processes completed the facility trial with zero exceptions.
- **Loopback.** The greeting tests covered a lost first request, invalid text and route, duplicate sends, life changes, a denied interaction, stale input after reconnect, a fresh greeting after reconnect, and sandbox exclusion. All 109 automated groups and build compatibility passed.
- **Limits.** Physical gesture recognition, live facility NPC availability, obstructed views and dialogue choices were not tested. Discovery does not synchronize quest acceptance or turn-in.

## Protocol 56 task contributors

- **Paired campaign.** Host `player_20261221_170354.log` and guest `player_20261221_170406.log` passed `Start-Hub.ps1 -Pair -Campaign` with seed −2000510018 and the ACTOR, HEAL, HUB_EXIT and REWARD trials enabled. Guest grabs, capsule use and both pneumatic events reached the native objective handler with the correct contributor. Removing the guest from the actor registry blocked missing-ID and stale-reference dispatch for those four event types and shooting. A newer incomplete outfit blocked both positive and negative hard hat conditions.
- **Shared tasks.** Both accounts had one receipt for `wo_014_enterthefacility` and one for `wo_017_fixmachinesextractloot`. The guest pulled the Hub exit. The host recorded two-player payouts of 25 and 100 XP during the run. The subsequent scripted rewards added 11 XP per account. The guest finished with 136 XP and the host with 161 XP, including a separate 25 XP host-only payout before the party formed.
- **Restart.** `ReopenRewards.ps1 -PaidProfile 24a5fdff-4137-4c5b-91e2-8a5a670a9b60 -CheckFacilityTasks` passed on host `player_20261221_170635.log` and guest `player_20261221_170647.log`. Both tasks appeared once in the host completion list and once per account. Account, spending and history files stayed byte-identical. All four processes exited with zero exceptions. All 108 automated groups and build compatibility passed.
- **Limits.** The trial used desktop controls and scripted checks. Guest NPC conversations, delayed kill attribution and a live four-player campaign remain open.

## Protocol 56 outfit backup

- **Desktop campaign.** Host `player_20261221_165911.log` and guest `player_20261221_165923.log` passed `Start-Hub.ps1 -Pair -Campaign` with `RETUBED_COOP_TRIAL_SEED=-2000510018`, `RETUBED_COOP_TRIAL_DISCONNECT=1`, `RETUBED_COOP_TRIAL_POCKET_STACK=1` and `RETUBED_COOP_TRIAL_REPAIR=3`. The guest withheld the primary outfit and both direct item records. The host dropped M1911A1 seed 645079147 with a live chamber, three magazine rounds and one attachment, plus the two-round backpack magazine seed 1595839624. Both originals cleared on reconnect. The offline addition remained private. Both clients exited with zero exceptions.
- **Loopback.** `OutfitBackup` replaced equipment with identical catalog IDs but different seeds and tokens. It exercised one-page and two-page layouts, with and without the backup. At 30 seconds only a complete replacement layout produced drops and receipts. A fresh guest session inside the grace period also recovered only the complete replacement. Both restart paths resumed after the newest observed sequence. All 108 automated groups and build compatibility passed.
- **Limits.** When both outfit copies were lost, the host withheld the older gear. This does not recover the missing contents on a fresh process. No live WAN bandwidth measurement or headset restart was performed.

## Protocol 56 equipment repair

- **Paired campaign.** `Start-Hub.ps1 -Pair -Campaign` with `RETUBED_COOP_TRIAL_SEED=-2000510018`, `RETUBED_COOP_TRIAL_DISCONNECT=1`, `RETUBED_COOP_TRIAL_POCKET_STACK=1` and `RETUBED_COOP_TRIAL_REPAIR=2` passed in host `player_20261221_165541.log` and guest `player_20261221_165553.log`. The guest withheld both direct records throughout the trial. After 30 seconds the host dropped one M1911A1 with seed −31344880, a chambered round, three magazine rounds and one attachment. The separate backpack magazine matched seed 1112577117 and held two rounds. The guest returned to the standing avatar, removed both originals and retained the offline addition. Zero exceptions on either client.
- **Automated checks.** All 106 groups and build compatibility passed. Byte-level checks exercised 325 pairs of pocket and hand weights. Loopback checks lost each pair among three items with both delivery orders, then exercised individual rows, duplicates, stale rows, three losses and near-limit payloads. Two losses with only one repair row and three losses with both rows left the missing slots unconfirmed.
- **Remaining checks.** Neither trial covers a missing final outfit, a guest process restart during double loss or a live WAN connection.

## Protocol 55 equipment repair

- **Desktop campaign.** Host `player_20261221_165138.log` and guest `player_20261221_165150.log` passed `Start-Hub.ps1 -Pair -Campaign` with `RETUBED_COOP_TRIAL_SEED=-2000510018`, `RETUBED_COOP_TRIAL_DISCONNECT=1`, `RETUBED_COOP_TRIAL_POCKET_STACK=1` and `RETUBED_COOP_TRIAL_REPAIR=1`. The guest suppressed the direct pistol record on every update. At the 30-second drop the host restored exactly one M1911A1 with seed −1644167152, a chambered round, three magazine rounds and one attachment. The guest reconnected to the standing avatar, removed the pistol assembly and retained the offline addition. Both clients exited with zero exceptions.
- **Loopback.** `PersonalRepair` intercepted real datagrams, dropped each of three item records in turn and replayed the repair before or after the survivors. Checks covered exact transfer tokens, deadline, ammunition order, fired flags, attachment state, repeated repair, no loss, two losses and an older outfit with the same timestamp. A 1196-byte record used 200 rounds, six attachments and token 1024. All 105 automated groups and build compatibility passed.
- **Limits.** Recovery requires the outfit, matching visual evidence and enough packets from the same update. Two lost item records remained unconfirmed. This trial did not restart the guest process or simulate WAN conditions.

## Protocol 54 delayed hand updates

`PackRecovery` reproduced a missing magazine when the guest sent its personal record before the hand visual and disconnected immediately afterward. The corrected host dropped the magazine once alongside the pistol after 30 seconds and removed the originals on reconnect. `DelayedHandRecovery` delivered both magazine records before the outfit. The matching left hand arrived at 500 ms and the right at 501 ms. Both hand visuals arrived, but only the left magazine dropped. All 104 automated groups and build compatibility passed. These are loopback tests. An item whose final record never reaches the host still needs recovery work.

## Protocol 54 fixed kits

With `RETUBED_COOP_TRIAL_SANDBOX=1` and `RETUBED_COOP_TRIAL_KIT=1`, `Start-Hub.ps1 -Pair -Campaign` passed on host `player_20261221_164140.log` and guest `player_20261221_164154.log`. Both began empty, applied the first course kit, and retained the same eight native objects through 14 subsequent grants. Both returned to the Hub with unchanged accounts and zero exceptions. This checks successive layouts on desktop. A same-course restart and a party with only one empty loadout still need verification.

`RangeKitPackets` passed on loopback with 240 regular entries, an optional grant on page 11, rejection of an ordinary extra target and removal of the trailer. The 103 automated groups also include push-to-talk checks for receive-side focus loss, pause, and input gaps immediately below and at 500 ms. Live headset capture remains unverified.

## Protocol 54 loaded handback

- **Personal pistol.** `Start-Hub.ps1 -Pair -ReturnFire` passed on host `player_20261221_163538.log` and guest `player_20261221_163550.log`. The first request used the gun's catalog ID in place of its ammunition ID. The host acknowledged receipt, spawned no projectile and recorded no task progress. The guest then fired a valid native shot. One projectile damaged the guard and the disposable shooting objective advanced once. Both peers agreed on the trajectory and final health. Zero exceptions.
- **Shared pistol.** The initial trial passed in `player_20261221_163342.log` and `player_20261221_163354.log`. Both peers observed a live chamber after one guest shot. The host fired the same weapon using the native fire method with a health condition matching only the host. The objective advanced from one to two. Dry fire and a missing guest ID produced no progress. This exercises the native discharge and objective handler using scripted hands. Controller input, NPC turn-in and shared campaign UI remain separate checks.

The final build explicitly disengaged the safety before the host shot. `-Pair -Pistol` passed with `player_20261221_163634.log` and `player_20261221_163646.log`. The native objective logged one increment per shooter. `-Pair -Magazine` passed with `player_20261221_163725.log` and `player_20261221_163737.log`, including the second shot, magazine swap, third shot and suppressor removal and reinstallation. All four logs reported zero exceptions.

## Protocol 54 parked outfit recovery

`ReorderedGear` ran twice with three loopback peers. The observer lost the final outfit packet in one run and the first page of a two-page outfit with 24 fittings in the other. At the second disconnect deadline the observer cleared the dropped hand weapon without touching pocket zero of the older outfit. After the replay the observer had sequence 4, a removed magazine in pocket zero and the surviving item in pocket one. The host created the gun and magazine once each. Further receipts and a second replay left the player disconnected and the original gun with its new owner. The first test skipped five seconds of observer traffic, unintentionally expiring its connection. Keeping the observer active fixed the fixture. Both scenarios passed in the full automated suite. This checks network state. A headset check of the repaired meshes remains open.

The paired desktop regression with `RETUBED_COOP_TRIAL_DISCONNECT=1`, `RETUBED_COOP_TRIAL_POCKET_STACK=1` and seed `-2000510018` passed on host `player_20261221_163036.log` and guest `player_20261221_163048.log`. The avatar remained in the facility, the two confirmed coins dropped once each at the deadline and the unconfirmed addition remained with the guest on reconnect. Both clients exited with zero exceptions. This pair had no third observer.

## Protocol 54 shooter credit

`Start-Hub.ps1 -Pair -Pistol` passed in host `player_20261221_162455.log` and guest `player_20261221_162507.log`. The exact shared pistol contributed one guest shot. On handback, an unknown shooter and a native fire call on the empty chamber produced no Shoot event or extra progress. Host health filters applied again. Belt, chest rig and hand transfers passed. Both peers reported zero exceptions. A loaded return shot from the host still needs testing.

The personal pistol regression `Start-Hub.ps1 -Pair -ReturnFire` passed with host `player_20261221_162552.log` and guest `player_20261221_162604.log`. The live shot damaged the host's guard and contributed one guest objective increment. Both peers agreed on direction, projectile speed 251.4376 and final health 38.2713165. Zero exceptions.

## Protocol 54 delayed controls

The loopback test queues a newer pose along with five inputs before the host sees any of them. It publishes Down and Standing before reading the socket. The requests have plausible timestamps but lack the new standing health revision. All five were denied. Fresh actions succeeded after the guest received the revival. Coverage includes a second revival, ordinary health changes, an unpublished revision and rollover of the pose clock and health revision.

The paired desktop campaign with `RETUBED_COOP_TRIAL_NEXT=1` and seed `-2000510018` passed in host `player_20261221_162306.log` and guest `player_20261221_162318.log`. A locked exit blocked both players. The downed host could not use the unlocked exit. The standing guest carried the party and equipment to Offices. Both peers agreed on the recycler, private extraction and 30 facility actors. Zero exceptions.

## Protocol 54 equipment drops

The three-peer loopback trial `ReorderedGear` discarded the final outfit packet to the observer before an interrupted second restart. The host dropped one gun and one magazine. Repeated receipts cleared the observer's hand without changing an unrelated pocket in the previous outfit. The other player retained the original gun. Physical wear and pocket reconciliation still need live testing under loss.

## Protocol 53 interrupted checkout

Paired desktop campaign trials use seed `-2000510018` and a funded guest. After the native scan delay and before debit, the host applies fatal damage and immediately revives the guest in the callback. It restores the original health and keeps the box in hand so the grip and offer checks still pass. A fresh scan must find the entire price in the wallet, the same unsold box and no outstanding delivery. This test skips the physical fall and the three-second rescue. The automated squad test separately exercises the timed revival, disconnect and rejoin, and nonlethal damage.

- **Fixed scanner.** `RETUBED_COOP_TRIAL_STORE=1` passed in host `player_20261221_161353.log` and guest `player_20261221_161405.log`. The fresh scan charged 250 for box 1. Both peers reported item 8. Reload found two of three co-op boxes left and the solo stock intact. Both logs reported zero exceptions.

- **Handheld scanner.** `RETUBED_COOP_TRIAL_STORE=handheld` passed in host `player_20261221_161517.log` and guest `player_20261221_161529.log`. Three scan requests covered insufficient funds, interruption and a successful fresh purchase of box 1 for 250. Both peers reported item 9. Reload found three of four co-op boxes left and the solo stock intact. Both logs reported zero exceptions.

## Protocol 53 downed slot contacts

Paired desktop campaign trials use seed `-2000510018`. At the physical slot the host temporarily sets the guest's phase to Down for a second call to the same handler, preserving the live grip and health so that the phase check alone must reject it. The host restores the original phase in the same callback. This isolates the contact before hand release. It does not exercise ragdoll physics or revival timing.

- **Keycard.** `RETUBED_COOP_TRIAL_CARD=1` passed on host `player_20261221_160943.log` and guest `player_20261221_160955.log`. The low-clearance card stayed in hand. The downed contact with the valid card left the reader locked, with no insertion or acceptance event. The standing guest then inserted it successfully and only the host raised the event. Both peers exited with zero exceptions.

- **Coin lock.** `RETUBED_COOP_TRIAL_COIN_LOCK=1` passed on host `player_20261221_161108.log` and guest `player_20261221_161120.log`. The downed contact preserved the held coin, balance and cooldown. Both clients then recorded 0, 50 and 100 in order. The host fired one unlock event and the guest fired none. Both exited with zero exceptions.

## Protocol 53 competing grips

The `CompetingCashGrips` test uses two simulated guest tracks, the host item lease and disk-backed campaign wallets. Equal reach with the higher player ID processed first selected the lower player ID. A 201 ms gap, a matching grip outside arm reach and a released grip each failed to pay. A locked wallet left the coin available. An older pose arriving after release could not reclaim it and the second guest needed the new grip epoch. After the retry delay the second guest received 50 once. Reopening both accounts confirmed balances of zero and 50. This test injects sequence gaps and reordered input directly. It does not model a physical slot or real network loss.

The desktop handoff regression with these checks passed in `player_20261221_160710.log` and `player_20261221_160722.log`. Each wallet received 50 once and both peers exited with zero exceptions.

## Protocol 53 ATM handoff

`StoreRestart.ps1 -Handoff -ResumeFixture 6ccd5272-9d69-4c93-84e7-3ed5b7221ba6` used a copy of the two outstanding 50-unit withdrawals. Host `player_20261221_160351.log` and guest `player_20261221_160403.log` passed with zero exceptions. The host could not pick up the bundle while the receipt file was locked. The retry retired both receipts. The desktop fixture positioned the held bundle at the slot during physics ticks because a single move let the simulated hand pull it back to spawn. The real slot trigger paid the host 50 and left the second coin in hand. The test released that coin at the outlet. The guest grabbed it over the network and deposited it at the slot. Both account files held 50, both backups held zero and no pending decision or shared coin remained. This covers sequential pickup on one PC. Simultaneous grabs, packet loss and headset handling remain open.

The `-Partial` regression on the same fixture passed with host `player_20261221_160434.log` and guest `player_20261221_160446.log`. The locked second deposit left the host at 50. Retry raised the host to 100 once and left the guest at zero. Both logs reported zero exceptions.

## Protocol 53 second campaign payouts

The starting fixture is a copy of the same completed six-facility profile for each route. Work orders are scripted after returning to the Hub. Each account should receive two generated assignment payments and one story payment, totaling 23 cash, 11 XP, 3 meat, 4 metal, 5 mustard and one matching serialized container. Spending 1 meat, 2 metal and 3 mustard should leave 2 of each on reopening. The restart check compares the saved accounts, spending records and history byte for byte, compares the work-order fields and checks each live player's ledger, XP, balance, stash count and applied resources.

- **Wipe.** `RepeatCampaign.ps1 -Reward` passed with host `player_20261221_154753.log` and guest `player_20261221_154805.log`. The host reopened its previous success and the 1,155-point wipe. `ReopenRewards.ps1` passed with host `player_20261221_155059.log` and guest `player_20261221_155111.log`. The first verifier used a list comparison that failed on empty procedural receipts. The rerun compared each serialized work-order field.
- **Early extraction.** `RepeatCampaign.ps1 -Extract -Reward` passed with host `player_20261221_155144.log` and guest `player_20261221_155156.log`. The new first-floor extraction scored 1,705. The fresh audit passed with `player_20261221_155322.log` and `player_20261221_155334.log`.
- **Full route.** `RepeatCampaign.ps1 -Complete -Reward` passed with host `player_20261221_155406.log` and guest `player_20261221_155418.log`. Both reached all six facilities and extracted. The original history and first stash records were unchanged. The second success scored 4,505. Fresh audit logs `player_20261221_155750.log` and `player_20261221_155802.log` confirmed both accounts, including three stash items per player.
- All three reported pairs and their fresh audits exited with zero exceptions. These runs used scripted payouts in the Hub. They did not test a natural NPC turn-in, an ATM transfer during travel or deliberately abandoned world loot.

## Protocol 53 handheld travel

- The initial desktop setup released the simulated grips before the scene save. Moving cleanup after the save exposed a native drop and re-grab during restoration, before desktop motion samples existed. Co-op now supplies the bundle's grip point during hand restoration. The trial initializes motion samples on the new player. Host item registration also missed all but the primary member of each stack.
- `./tests/GuestRestart.ps1 -HandStacks` carried two coins per hand on both players from Upper Reach to Offices. Both peers checked all four remote models in both levels. All eight local coin seeds matched the original hands. The host dropped twelve guest items once, including the four guest coins. The restarted guest acknowledged twelve receipts and restored no private duplicates. Host `player_20261221_154051.log`, guests `player_20261221_154104.log` and `player_20261221_154247.log` exited with zero exceptions. This checks model presence and hand assignment. Physical controller alignment remains open.
- `./tests/GuestRestart.ps1 -HandStacks -KeepEquipment` repeated both levels with host drops suppressed. All four original handheld coins returned once as active pickups within three metres of the guest. Host `player_20261221_154332.log`, guests `player_20261221_154344.log` and `player_20261221_154527.log` exited with zero exceptions.

## Protocol 53 cross-level stacks

- Initial desktop run `player_20261221_152250.log` and `player_20261221_152303.log` reported one backpack coin per player after loading Offices. Native grid restoration can index a stack by one child. Reading its parent recovered both members.
- `./tests/GuestRestart.ps1 -Stacks -SecondFacility -KeepEquipment` preserved all eight coins and the four carrier identities across Upper Reach to Offices. With drops declined, the returning guest restored twelve items including the two native stacks. Host `player_20261221_152507.log`, guests `player_20261221_152519.log` and `player_20261221_152703.log`. All three exited with zero exceptions.
- `./tests/GuestRestart.ps1 -Stacks -SecondFacility` repeated the travel checks. A simulated single transfer on the host left its other coin in the backpack. After the actual guest quit, the host dropped all twelve guest items once, including all four coins. The returning guest restored zero private items. Host `player_20261221_152753.log`, guests `player_20261221_152805.log` and `player_20261221_152949.log`. All three exited with zero exceptions. Handheld stacks across levels and headset placement remain unverified.

## Protocol 53 guest restart with stacks

- With the test host declining drops, the returning guest restored twelve private items including two coins in one belt pocket and two in a backpack grid. All four seeds matched and the game rebuilt both native stacks. Host `player_20261221_151732.log`, original guest `player_20261221_151744.log`, returning guest `player_20261221_151854.log`. Reproduce with `./tests/GuestRestart.ps1 -Stacks -KeepEquipment`.
- With the ordinary grace period, `./tests/GuestRestart.ps1 -Stacks` produced twelve distinct host drops including all four original coins. The returning guest acknowledged twelve tokens, restored zero private items and kept the original damage. Host `player_20261221_151937.log`, original guest `player_20261221_151949.log`, returning guest `player_20261221_152059.log`. Both runs exited with zero exceptions.
- A separate timed UDP test resumed before the deadline with four identical seeds and one repeated message. The correct four tokens and carriers survived. The desktop tests covered guest restart in the same level. Moving across levels with stacks still needs verification.

## Protocol 53 handheld stacks

- The first handheld test transferred the coins but raised two desktop exceptions on the guest. The native split now skips resetting an uninitialized hand collider and the trial releases the remaining coin after checking the grip.
- `RETUBED_COOP_TRIAL_HAND_STACK=1` passed with host `player_20261221_151351.log` and guest `player_20261221_151403.log`. The host dropped right-hand coins 983288268 and 1343557467 once each at grace expiry. On reconnect only the offline coin −1490923675 remained in the guest's right hand. Both processes exited with zero exceptions.
- All 95 automated groups and build compatibility passed. Three-peer UDP checked both hand positions, duplicate records, conflicting carrier claims and a superseding shared grip. Headset alignment and scene changes remain open.

## Protocol 52 stacked pocket loot

- `RETUBED_COOP_TRIAL_POCKET_STACK=1` passed on desktop (host `player_20261221_150732.log`, guest `player_20261221_150744.log`). The guest stacked two coins in belt pocket `Pocket_Medium_L2` and added a third during the outage. After 30 seconds the host restored seeds −435775581 and −819878210 once each and dropped the belt. The guest kept only the offline coin 1796939518 on reconnect. Both processes exited with zero exceptions.
- Three-peer UDP delivered a repeated member of a visible chest pocket stack with matching seeds. Both distinct items dropped before the rig and cleared once. VR alignment, handheld stacks and scene changes remain open.

## Protocol 52 stacked backpack loot

- The initial guest lost a loose coin after splitting a three-item stack. After separating loose items and clearing inherited motion, `RETUBED_COOP_TRIAL_STACK=1` passed on desktop (host `player_20261221_150105.log`, guest `player_20261221_150117.log`).
- A repeat combined the stack and offline hand swap (host `player_20261221_150315.log`, guest `player_20261221_150327.log`). The host dropped coins 515158096 and 944988084 once each. The guest retained the offline addition −1915359156 and the new right-hand pickup. The confirmed pistol transferred once. Both processes exited with zero exceptions.
- All 93 automated groups and build compatibility passed. Three-peer UDP delivered reordered and duplicate records with two identical seeds and one rejected spawn. Only the successful tokens cleared and the pack stayed private. Handheld and pocket stacks still need work.

## Protocol 52 tethered equipment

- `RETUBED_COOP_TRIAL_DRAW_TETHER=Swap` used host `player_20261221_145211.log` and guest `player_20261221_145224.log`. With traffic paused, the guest transferred the pistol from right to left and picked up a metal container (seed `2001318720`) in the original hand. The host dropped the loaded pistol (seed `1523537778`) once. The guest released only the left grip on reconnect. The right-hand pickup remained held and absent from the host's drops. Both processes reported zero exceptions.
- A separate three-peer UDP regression delayed the guest receive pump until two copies of the same drop receipt had arrived. It reproduced repeated removal callbacks before the fix. After the fix the guest cleared the held item and belt once in order and resumed movement.

- `RETUBED_COOP_TRIAL_DRAW_TETHER=Both` used host `player_20261221_144521.log` and guest `player_20261221_144533.log`. The guest held a single pistol with the right main grip and left support grip. Both grips cleared after the host dropped one loaded pistol (seed `326196146`) and one belt. Neither process reported an exception.
- `Left` used host `player_20261221_144932.log` and guest `player_20261221_144944.log`. The guest kept the offline right-hand pickup (seed `790295621`) during left pistol cleanup. Only the confirmed pistol (seed `-1427936996`) dropped with the belt. The pickup was absent from the host's drops. The initial desktop trial had uninitialized velocity buffers during melee collisions. The fixture now supplies empty sample buffers when absent, and both peers reported zero exceptions on rerun. These trials exercise scripted native grips. Physical controller checks remain open.

- The drawn variant added `RETUBED_COOP_TRIAL_DRAW_TETHER=1` to the tethered disconnect trial. Guest `player_20261221_144236.log` drew the loaded pistol from its belt using the native main grip. Host `player_20261221_144224.log` dropped the same pistol (seed `-46742662`, chamber occupied, three magazine rounds and one mount) once before the belt at 30 seconds. The guest released its tether, emptied the hand and retired the original assembly. Both processes reported zero exceptions. An earlier fixture grabbed the magazine and hit an uninitialized desktop hand collider during native grip transfer.
- All 91 automated groups and build compatibility passed. The UDP trial covered a right-hand drop, missing left-hand record, two carriers claiming one hand, out-of-range bits and receipt order. Left-hand and two-handed physical draws still need headset checks.

- The paired campaign disconnect trial with `RETUBED_COOP_TRIAL_HARNESS=1` used host `player_20261221_143646.log` and guest `player_20261221_143659.log`. The guest tethered a hard hat, chest rig, belt and loaded pistol in addition to the native pack tether. At 30 seconds the host retained the avatar and released four wearables, two magazines (five and two rounds), one metal container and one pistol (seed `-965963096`, chamber occupied, three rounds and one mount). After changing endpoint the guest returned to the parked position, cleared the confirmed originals and kept the offline addition. Both processes exited with zero exceptions. The three extra harness assertions were checked against the completed guest log.
- A separate review of 60 recent paired logs found content handle warnings at native call sites, including projectile effects, Sosig effects and mirror storage. This does not isolate the cause. Compare repeated scene transitions with and without co-op before attributing the warnings.

## Protocol 52 enemy target switching

- `tests/GuestRestart.ps1` used host `player_20261221_143025.log` and guest logs `player_20261221_143039.log` and `player_20261221_143320.log`. The guest restarted in Upper Reach with 73 health and eight distinct drop receipts. The host checked the native threat filter and a scripted native sighting on the real guest entity. The sighting was valid before parking and invalid both while parked and after return. A new sighting succeeded. This tests eligibility independently of guard movement and line of sight. All three exited with zero exceptions. Content handle warnings also appeared in prior desktop trials and need separate investigation.
- `-SwitchTargets` in `player_20261221_143405.log` verified that the guard's original guest sighting stayed invalid after revival, then observed the guard acquiring the revived guest again. No exceptions.

- `-SwitchTargets` in `player_20261221_142624.log` passed with one native guard and a simulated guest. After two projectile hits the script downed the guest, then revived and healed the guest and downed the host. The guard visibly selected each survivor and the previous threat failed the native validity check both times. The test protected the host against incidental crossfire after an earlier run ended in a wipe.
- `-Pair -Threat` used normal damage in two desktop processes. Host `player_20261221_142737.log` and guest `player_20261221_142750.log` agreed on 38.2632561 guest health. Both exited without exceptions. All 90 automated groups and build compatibility passed. The paired run did not exercise the scripted switches.

## Protocol 52 downed controls

- UDP checkout and ATM tests denied requests arriving after damage, ignored retries after revival and accepted fresh guest actions while the host was down. All 90 groups and build compatibility passed. The desktop `-Pair -Bank` regression (host `player_20261221_142137.log`, guest `player_20261221_142150.log`) transferred the host's 50 to the guest, credited the guest on deposit and produced one guest withdrawal. Both exited with zero exceptions. OpenXR was unavailable. This trial used standing players. Damage during the native scan delay and physical coin lock contact still need in-game checks.

- Desktop campaign pair, seed `-2000510018`, host log `player_20261221_141354.log` and guest log `player_20261221_141406.log`. The downed host pulled the unlocked exit without advancing. The standing guest advanced both players to Offices. Both peers reported 30 actors. Neither log showed exceptions.
- Desktop revive pair, host log `player_20261221_141549.log` and guest log `player_20261221_141602.log`. Both players had movement and pickup blocked while down, regained grab on revival and returned to standing at 1 HP. Neither log showed exceptions.
- UDP tests covered rejected downed actions, delayed retries, returning an extractor item once and guest-led travel. All 90 groups and the build compatibility check passed. Physical VR controls and downed guest machine interactions still need live testing.

## Protocol 52 second campaign

Both completion trials used independent copies of the same completed six-facility profile with seed `-2000510018`. Each preserved the original 4,505-point entry. The host reopened two successful runs and the guest wrote no separate history. Both players drew a loaded pistol from row two, leaving row one untouched. After extraction, each account contained its original serialized container byte for byte and one newly extracted container. Host and guest balances remained 40 and 0 respectively. The reward ledger bytes matched, completed orders remained present and recorded flags and objective counters did not regress.

- **Default route.** `RepeatCampaign.ps1 -Complete` passed with host `player_20261221_135808.log` and guest `player_20261221_135820.log`. Both visited six matching facilities from Infected Reach through Bridge. The second score was 4,505.
- **Keycard shortcut.** `RepeatCampaign.ps1 -Shortcut` passed with host `player_20261221_140534.log` and guest `player_20261221_140546.log`. Both saw the low-level card rejected and the correct card unlock the reader once. The guest took the Warehouses exit. Both followed floors 0, 2, 3, 4 and 5. The second score was 3,955.
- **Wipe regression.** The original repeat test passed with host `player_20261221_140924.log` and guest `player_20261221_140936.log`. It drew the original items, made new deposits and wiped on the first floor. The host reopened the earlier success and the 1,155-point wipe with both wallets, one private extraction per player and prior order progress intact.
- **Scope.** All six logs reported zero exceptions. Both completion routes compared generated layouts, travel checkpoints and three carried item identities after the first exit. These are scripted desktop trials with fixture equipment. They do not verify natural story completion or new reward payouts. The plugin build, compatibility check and all 89 automated groups passed.

## Protocol 52 repeated restart

- **Two guests in succession.** The new `RetainedDeadline` case first failed because a second restart lost a hat the host could not spawn. It now preserves the private hat and excludes the belt already dropped in the world. A new empty outfit prevents later drops from the previous loadout.
- **Three-player UDP.** `ReorderedGear` kept the original gun with a third player while its previous owner disconnected with a different gun. The returning process exited after the host accepted its neutral pose and before it received confirmation. The second gun stayed private through 29,999 ms, dropped once at 30,000 ms and stayed cleared on the repeated notice. Two forwarded outfits arrived in one receive pass. The observer originally kept the older outfit and missed the removal. It now uses the newer sequence. These are simulated poses and spawn callbacks.
- **Desktop regression.** `./tests/GuestRestart.ps1 -PrivateGrid` passed with host `player_20261221_134945.log`, guest `player_20261221_134958.log` and restarted guest `player_20261221_135112.log`. The live host restored the original loaded pistol from the private grid and recorded eight distinct drops. All three logs had zero exceptions. This trial covers one restart.
- **Verification.** All 89 automated groups passed, as did the plugin build and compatibility check.

## Protocol 52 partial ATM deposit

- **Two coins.** `./tests/StoreRestart.ps1 -Partial` resumed a copy of a saved two-withdrawal fixture. Host `player_20261221_133519.log` and guest `player_20261221_133531.log` reported zero exceptions. The host picked up both coins in one native multi-grab. The test passed its rigidbody to the multiplayer deposit handler directly because the desktop fixture had no matching child collider at grab time. It does not prove VR slot contact.
- **Retry.** The first payment dissolved the bundle and returned the remaining coin to the hand. At 199 ms the host still had 50. At 200 ms a locked wallet delayed the second credit. The same coin survived until 700 ms, when the holder reached 100. A repeated contact left it at 100. The backup contained 50, the guest account was byte-identical and the guest observed the coins disappear. This test uses scripted time and a live host.
- **Guest slot contact.** `-Pair -Bank` passed on host `player_20261221_133610.log` and guest `player_20261221_133622.log`. The guest deposited one host payout through the slot and withdrew the same amount. Both peers saw a single shared payout and logged zero exceptions.

## Protocol 52 deposit recovery

- **Decision before account replacement.** `./tests/StoreRestart.ps1 -BeforeCredit` ran host `player_20261221_132616.log` and guest `player_20261221_132628.log`. A locked guest wallet delayed the first attempt. The watcher stopped the disposable host after the retry published the decision but before the credited account replaced the primary. Fresh host `player_20261221_132652.log` and guest `player_20261221_132705.log` recovered the exact staged account. Guest balance 50, host balance zero, no duplicate coin or outstanding delivery. This leaves a gap between taking loose cash and recording the decision.
- **Host pickup.** Copied single-coin and two-coin fixtures passed with a locked journal followed by a retry. The new post-grab check released the item on failure. Host and guest logs were `player_20261221_132852.log` and `player_20261221_132904.log` for one coin, `player_20261221_132932.log` and `player_20261221_132944.log` for two. Account files were unchanged. The bundle trial covers pickup only.
- **Automated checks.** All 87 groups and build compatibility passed. Both account roles covered interrupted replacement, failed promotion, damaged staging data, reward and stash preservation and replay after replacement.

## Protocol 52 shooter credit

- **Shared pistol.** The first host log `player_20261221_131934.log` passed guest Shoot attribution but failed support alignment. The supporting hand has no second lease. After aligning its hitbox near the owned pistol’s support grip, `-Pair -Pistol` passed on host `player_20261221_132135.log` and guest `player_20261221_132147.log`. Both support wrists and palms matched. One native discharge passed a guest-only health condition and advanced a disposable objective once. After the host regained the pistol the trial invoked the objective handler with a host health condition. It did not fire a second live round.
- **Personal pistol.** `-Pair -ReturnFire` passed on host `player_20261221_132240.log` and guest `player_20261221_132253.log`. The host saw the guest contributor, one objective increment, matching projectile direction and speed and damage to the guard. Both successful pairs reported zero exceptions. These trials use disposable desktop Hub profiles with facility order hooks enabled for the test.

## Protocol 52 ownership and cash review

- **Three-peer UDP.** Extended `tests/ReorderedGear.cs` after the 30-second drop and third-player pickup. The returning guest could neither displace the holder nor register the transferred token with a fresh outfit. The old grip failed after release. A new grip succeeded.
- **Storage.** Extended `tests/CashPayout.cs` with four withdrawal receipts. After a locked journal blocked one pair, a competing pair collected an overlapping coin. Reopening and retrying stale claims preserved both remaining receipts. Each could be collected once. This exercises persistence only. Native grabs and deposits still need separate tests.
- **Result.** All 86 automated groups and build compatibility passed. No new headset or WAN trial in this review.

## Protocol 52 movement and equipment

- **Desktop conditions.** Host `player_20261221_131200.log` and guest `player_20261221_131212.log` passed `RETUBED_COOP_TRIAL_ACTOR=1` with trigger healing and seed `-2000510018`. After checking that a guest movement sample and outfit arrived, the host supplied opposite movement flags for six conditions to the native kill objective. It also tested missing movement, hard hat addition and removal, stale outfit rejection and a personal item appearing and disappearing from a guest hand. Both logs reported zero exceptions. These scripted cases do not establish physical VR input accuracy.
- **Combined filters.** Host `player_20261221_131357.log` and guest `player_20261221_131409.log` repeated the trial with a live shared pickup. The held catalog item, reported grounded state and controlled guest health matched simultaneously. Changing health alone rejected the event without altering the native filter list. Both logs reported zero exceptions.
- **Wire checks.** All 86 groups passed. The pose test cycles all movement flag combinations, rejects malformed values and checks that a revive target remains distinct from the movement byte.

## Protocol 51 work-order contributors

- **Kill filters.** Host `player_20261221_130513.log` and guest `player_20261221_130525.log` passed the paired campaign trial with `RETUBED_COOP_TRIAL_ACTOR=1` and seed `-2000510018`. The native generic work-order handler used a test damage source and distinct health values, a guest-only Ghost effect and a temporary guest head position in BunkerMiscRoom while the host was in Bunker. Positive and negative filters followed the shooter. An unidentified shooter received no kill credit.
- **Guest actions.** With `RETUBED_COOP_TRIAL_HEAL=1` added, host `player_20261221_130726.log` and guest `player_20261221_130738.log` passed the same filters plus shared pickup, guest healing and both extraction events for a committed private deposit. A distinct payload with identical contents did not inherit guest health. All four logs had zero exceptions. Guest personal shooting uses the same dispatch but was not exercised by these two runs.

## Protocol 51 disconnect and reordered gear

- **Three-player loopback.** `tests/ReorderedGear.cs` sent the gun before the matching appearance, followed by a conflicting duplicate and a mismatched pocket. The host created no drop at 29,999 ms and exactly one at 30,000 ms. The third player saw the emptied holster and obtained the lease at the drop location. The returning session had no retained copy and received the new owner. This uses simulated hands and UDP sessions. All 86 groups and build compatibility passed. The tightened pickup position check also passed separately.
- **Desktop private grid.** `./tests/GuestRestart.ps1 -PrivateGrid` used host `player_20261221_125938.log`, initial guest `player_20261221_125951.log` and fresh guest `player_20261221_130102.log`. The host returned the original loaded extractor pistol (36), recorded eight distinct equipment drops and retained the same layout. The restarted guest restored zero private copies. All three logs had zero exceptions. The desktop trial did not inject reordered traffic.

## Protocol 51 trade review

- **Desktop sale.** Host `player_20261221_125210.log` listed a loaded M1911A1 for 10. Guest `player_20261221_125222.log` checked a live chamber, the seven-round magazine with three live rounds and the Magma45 suppressor before confirming. The captured panel showed the correct wallet, price and parts. The host reopened both accounts and matched the exact three-object record. Both logs had zero exceptions.
- **Interrupted sale.** `./tests/StoreRestart.ps1 -Trade` interrupted host `player_20261221_125347.log` after guest `player_20261221_125400.log` reviewed the loaded weapon. Fresh host `player_20261221_125426.log` and guest `player_20261221_125439.log` completed the buyer write exactly once without changing the seller payment. All four logs reported zero exceptions.
- **Automated checks.** All 85 groups and build compatibility passed. Four local UDP peers checked the listing preview, cancellation, a changed assembly and competing buyers. Truncated payloads, extra bytes and invalid detail kinds left the displayed offer unchanged.

## Protocol 50 campaign variants and history

- **Reproduction.** With seed `-2000510018`, a copied six-facility campaign generated Infected Reach on host `player_20261221_124155.log` and Upper Reach on guest `player_20261221_124207.log`. The layout check stopped play.
- **Second run.** `./tests/RepeatCampaign.ps1` on another copy of the same profiles used host `player_20261221_124411.log` and guest `player_20261221_124423.log`. Both generated Infected Reach with 18 rooms and layout `80F9637B`. Each withdrew the previous MetalContainer and extracted one item. The host retained 40 and the guest 0. The original floor 5 extraction scored 4505 and the new floor 0 wipe scored 1155. Both records survived Hub return, with no guest history file. Account reward ledgers were unchanged. Completed orders, objective counters and flags did not regress. Both logs had zero exceptions.

- **Checkpoint restart.** `./tests/TravelRestart.ps1 -ThirdFacility` saved route 1 in both version 2 checkpoints using `player_20261221_124638.log` and `player_20261221_124650.log`. Fresh peers in `player_20261221_124823.log` and `player_20261221_124835.log` applied the saved choices during validation and launch. They reached Warehouses with the original gear IDs and scores of 2255 and 2050. The guest pulled the Hub exit, the host recorded 2805 and both checkpoints cleared. All four logs had zero exceptions. This recovery used the default route. A checkpoint with an unlocked variation still needs testing.
- **Automated checks.** All 85 groups passed, including 144 combinations of campaign, weather and variants, invalid options, overflow and a repeated recovery message. Build compatibility passed.

## Protocol 49 ATM deposit restart

`./tests/StoreRestart.ps1 -Deposit` used host `player_20261221_123815.log` and guest `player_20261221_123828.log`. The guest grabbed the host’s 50-unit withdrawal. A locked guest account blocked deposit. The next attempt saved 50 to the guest and the watcher interrupted the disposable host before coin removal. The copied slot had no outstanding delivery. Fresh host `player_20261221_123852.log` and guest `player_20261221_123904.log` saw no shared replacement coin. The guest saw 50. Reopening the files confirmed guest 50 and host 0. All four logs reported zero exceptions. No packet loss or simultaneous pickup was injected.

## Protocol 49 recovery review

The plugin built, all 84 automated groups passed in Release, and `tests/BuildCompatibility.ps1` passed. These checks used local files and loopback sockets. No new game or headset trial was run for this review.

- **N1b** • `RouteRecovery.cs` parked the same account in the second facility. Only the current ticket confirmed the latest pose. Neither probe took over the route.
- **C4/E1** • `CashPayout.cs` locked the deposit staging file twice, then transferred the coin to a second holder. Reopened accounts showed one credit with both stashes intact. This tests wallet writes independently of the native ATM pickup receipt.
- **C2** • `RewardJournalTests.cs` interrupted a payout after the host and one guest were paid. A fresh journal paid only the two missing guests. Replay left all four accounts with identical items, money, experience and resources.
- **C4/G2** • `Trading.cs` replaced the offered assembly while keeping its catalog ID, row and price. The stale purchase failed with balances intact. Relisting produced a fresh token.

## Desktop and automated checks • protocol 49

- **Campaign regression.** Host `player_20261221_123126.log` and guest `player_20261221_123138.log` passed the default paired campaign trial with no exceptions. Both saw matching public withdrawals, private deposit and redraw, pneumatic extraction, the shared recycler and dispenser, and 14 replicated facility actors.
- **Party trading.** `./tests/Trade.ps1` used host `player_20261221_122804.log` and guest `player_20261221_122816.log`. The host used the keypad to list a loaded pistol for 10. The guest reviewed and bought it. Reopening both accounts showed balances 10 and 20, an empty seller stash, and two rows in the buyer stash including the exact three-part weapon. The seller keypad, party board and buyer review screen were inspected from the desktop captures. Both games exited with zero exceptions.
- **Interrupted sale.** `./tests/StoreRestart.ps1 -Trade` stopped host `player_20261221_122945.log` after replacing the seller file. Guest `player_20261221_122957.log` exited. Fresh host `player_20261221_123022.log` and guest `player_20261221_123034.log` recovered from a copy of the slot. The buyer file matched the staged account byte-for-byte, the seller file stayed unchanged and the pending record cleared. All four logs reported zero exceptions.
- **Automated checks.** All 83 groups and build compatibility passed. Four local UDP sessions covered private rows, competing buyers, wrong price, cancel, free transfer, a stale withdrawal after sale and seller disconnect. File tests covered interruption before, between and after replacements, corrupt staging, insufficient available balance and replay.

## Desktop and automated checks • protocol 48

- **Standalone ATM regression.** `./scripts/Start-Hub.ps1 -Bank` logged a single shared payout and a holder-credited deposit in `player_20261221_122024.log` and `player_20261221_122036.log`. Both desktop clients exited with zero exceptions.
- **Full ATM interruption with both accounts checked.** `./tests/StoreRestart.ps1 -Cash -Bundle` stopped host `player_20261221_121903.log` after guest `player_20261221_121915.log` deposited a 50-unit coin and withdrew it again, followed by another host withdrawal. Host `player_20261221_121939.log` and guest `player_20261221_121951.log` saw both coins. The test matched their GUIDs, blocked the locked grab, collected both on retry and checked that neither account file changed. All four logs reported zero exceptions. All 81 automated groups and build compatibility passed.
- **Native multi-grab after interruption.** Host `player_20261221_121512.log` and guest `player_20261221_121524.log` left two 50-unit coins outstanding. The first desktop recovery hit missing VR motion samples during the automatic grab. Host `player_20261221_121705.log` and guest `player_20261221_121717.log` passed with a preassembled bundle. Host `player_20261221_121811.log` and guest `player_20261221_121823.log` then passed with native automatic grip during assembly, a locked pickup, dissolution and a successful second grab. Both successful pairs logged zero exceptions.
- **Hub ATM interruption passed.** `./tests/StoreRestart.ps1 -Cash` used host `player_20261221_121309.log` and guest `player_20261221_121322.log`. The host withdrew 50. The guest took that coin, deposited it to the guest account and withdrew 50. The test stopped the host after the debit. Host `player_20261221_121346.log` and guest `player_20261221_121358.log` resumed from the copied slot. The same uncollected coin returned at its ATM. Pickup failed during the file lock and succeeded once after release. The guest account was byte-identical. All four logs reported zero exceptions.
- **Full checkout interruption repeat passed.** `./tests/StoreRestart.ps1` stopped host `player_20261221_121023.log` after guest `player_20261221_121036.log` paid for product 101261473. Fresh processes `player_20261221_121101.log` and `player_20261221_121113.log` verified the original delivery GUID, public visibility, refused pickup under lock, successful retry, cleared delivery records and unchanged guest account file. All four logs reported zero exceptions. These are two desktop processes at a time on one PC.
- **Locked host pickup after interruption.** The test stopped disposable host `player_20261221_120742.log` after the guest paid 250. The first recovery hit a desktop hand error while attempting grip audio. The fixture now disables that sound and uses the desktop release setup. Host `player_20261221_120931.log` and guest `player_20261221_120943.log` loaded a new copy of the interrupted slot, observed one uncollected product, rejected the host grab during a file lock and accepted it after unlocking. The guest account file was byte-identical and both recovery logs reported zero exceptions.
- **Handheld scanner and Hub return (`5b9fe0d`).** Host `player_20261221_120345.log` and guest `player_20261221_120357.log` recovered the 250 purchase and agreed on item 8. After extraction the host reported zero saved level shops and `stores.bin` had the STK1 header, confirming no outstanding deliveries. Both logs reported zero exceptions. All 80 automated groups and checkout build compatibility passed. The tests include locked pickup, partial collection, replay and a second debit interrupted while the first purchase was outstanding.
- **Fixed-scanner pickup recovery.** Host `player_20261221_120200.log` and guest `player_20261221_120212.log` rejected insufficient funds, then charged the guest 250. The trial cleared the spawned product, reopened the slot and tried to restore the item twice before broadcasting it. Both peers recorded one pickup of item 8, product 2445599952. The host reopened the stock again and found no outstanding delivery and two remaining boxes. Both logs had zero exceptions. This simulated loss of the scene within one host process.
- **Checkpoint rerun passed (`f453761`).** Host `player_20261221_115902.log` and guest `player_20261221_115914.log` used a fresh copy of the same Warehouses checkpoint. Both matched all four remaining layouts, retained the three original item IDs and extracted together. The host reopened one 4,505-point history entry. Both logs reported zero exceptions.
- **All six default facilities passed on desktop (`f453761`).** `./tests/FullCampaign.ps1` with seed `-2000510018` used disposable profiles. Host `player_20261221_115435.log` and guest `player_20261221_115448.log` matched all layouts from Upper Reach through Bridge, retained three shared item IDs after the first exit, returned with private stashes and logged zero exceptions. The host reopened one 4,505-point history entry. The host trial also verified kill objectives with contradictory host and guest health (`26b7418`). This scripted run covers one default route. Repeat the checkpoint variant after the cleanup changes and test story objectives, alternate routes and two separate VR PCs.
- **First fresh route.** Host `player_20261221_115120.log` and guest `player_20261221_115132.log` traversed all six default facilities and returned to the Hub. The same spawn-volume and protection-target errors appeared. The desktop trial now waits on the game clock for native kit delivery. Guest cleanup now removes local enemies from the AI targeting list when scheduling destruction.
- **Campaign route from a checkpoint.** `./tests/FullCampaign.ps1 -ResumeFixture 68990422-799d-486a-a8db-cb26683a1706` copied the Warehouses checkpoint. Host `player_20261221_114826.log` and guest `player_20261221_114839.log` agreed on Warehouses, Habs, Stilts and Bridge. Three item IDs survived, the guest pulled the Hub exit and the host reopened one stage-5 record worth 4,505 points. The first run logged four host spawn-volume exceptions and five guest protection-target exceptions. Keep C1 open until a clean repeat.

- **Build and automated checks passed.** All 80 test groups and the checkout compatibility test passed. Hub admission tests cover stale ports, changed keys, full rooms and valid re-registration (`ff00098`). Checkout tests cover stale live accounts, missing backups and mismatched balances, stash or receipts on both host and guest (`526f5ce`). Both peers must use protocol 48 and matching builds.
- **Native scores survived scoreboard restart.** `./tests/TravelRestart.ps1` saved the first facility in host and guest logs `player_20261221_113752.log` and `player_20261221_113805.log`. The next pair (`player_20261221_113911.log` and `player_20261221_113923.log`) recovered 1,705 and 1,550 points, respectively. These are each player's own scores.
- **Three facilities and host history passed.** `./tests/TravelRestart.ps1 -ThirdFacility` saved two completed levels in `player_20261221_114020.log` and `player_20261221_114033.log`. Fresh processes (`player_20261221_114157.log` and `player_20261221_114209.log`) restored 2,255 host points and 2,050 guest points in Warehouses, three carried items and the guest's original belt and rig. The guest pulled the Hub handle. The host saved and reopened one successful run at 2,805 points. The guest had no separate history file. This was one local desktop pair with a fixed seed.
- **Squad wipe and slot isolation passed.** `./tests/HistoryWipe.ps1` used host `player_20261221_114331.log` and guest `player_20261221_114344.log`. Both returned to the Hub. Slot 2 saved and reopened one death at 1,155 points. Slot 1's existing history stayed byte-identical. No separate guest run was written. This does not verify a real solo profile or the clear-history control.
- **Alternate payout record passed on desktop.** `./tests/PayoutRestart.ps1 -BlockJournal` blocked the normal staging file and the guest account write. Host `player_20261221_113455.log` and guest `player_20261221_113507.log` left a single pending payment in the host folder. Fresh host `player_20261221_113535.log` and guest `player_20261221_113547.log` recovered the original payment, rejected duplicate credit and received the next assignment reward. No pending records remained. All four logs reported zero exceptions.
- **Unavailable reward storage passed in account tests.** The test blocked the entire slot, changed the original loot and recipient arrays, submitted a duplicate, then rebuilt the journal against the same process buffer. Another slot stayed empty. Once storage recovered, the original recipients got both rewards once. A separate run left an existing staging file intact and recovered a missing guest payment from the alternate record with a fresh buffer.
- **Parked guest payout passed on desktop.** `./tests/GuestRestart.ps1 -ParkedReward` started a generated Hub assignment. Host `player_20261221_112720.log` completed it twice after guest `player_20261221_112733.log` quit. The host checked both saved accounts for one matching loot record each, 5 cash, 2 XP, 3 meat, 4 metal and 1 mustard added. Restarted guest `player_20261221_112844.log` matched the saved totals including 27 cumulative XP, returned with 73 health and acknowledged eight equipment drops. All three processes exited with zero exceptions.
- **Four-player UDP eligibility.** A downed guest and a guest parked beyond 30 seconds received the current level reward. A guest who confirmed the next map and vanished before their first pose previously stalled travel. The host now drops that seat at the following transition after the grace period. The test checks rewards on disk across three levels and Hub return after a wipe. This uses four sockets with simulated tracking.
- **Interrupted payout passed on desktop.** `./tests/PayoutRestart.ps1` locked the guest account write after the host received a generated assignment reward. Host `player_20261221_112248.log` and guest `player_20261221_112302.log` closed with one payment pending. Fresh host `player_20261221_112416.log` and guest `player_20261221_112429.log` recovered the receipt and identical loot, suppressed replay and paid a second assignment from the same template. Both accounts gained 10 cash, 4 XP, 6 meat, 8 metal, 2 mustard and two items over the two assignments. This used an injected save failure and orderly process exits.
- **Live reward retry passed in the account tests.** Four profiles included a locked guest and a full stash. Two overlapping payouts reached other recipients, a reconnected guest kept an intervening deposit, and freeing one stash position after restart delivered the last reward. A paid journal left behind at cleanup gave no repeat credit.
- **Second-facility restart passed on desktop.** `./tests/GuestRestart.ps1 -SecondFacility` advanced both players from Upper Reach to Offices, replaced the guest ticket and relaunched only the guest. Host `player_20261221_111439.log` and guests `player_20261221_111451.log` and `player_20261221_111636.log` recorded zero exceptions. Offices matched layout `5A65406F`. The guest returned to the parked position with 73 health, eight confirmed public drops and zero private copies. The script waits for native starter equipment before travel. Very early travel while the spawn room is still giving equipment remains unverified in normal play.
- **Activation and hand ownership passed locally.** A delayed health snapshot and a damaged restart confirmation left gear unavailable. The next authenticated confirmation restored the downed guest. A shared hand and an expired hand visual produced no personal drops or false receipts.
- **Export privacy passed.** `./tests/ExportCoop.ps1` verified nested ticket exclusions, save retention, summary-only diagnostics, overwrite protection and unchanged source tickets.

## Previous checks • protocol 47 and earlier

- **Build and automated checks passed.** The plugin compiled, checkout compatibility passed and 76 test groups passed. These include interrupted carrier transfers, microphone focus transitions, work-order checkpoint selection and fixed-kit packet validation.
- **Live retained gear passed.** `./tests/GuestRestart.ps1 -KeepEquipment` deliberately declined all host drops to exercise the retained path despite process loading time. Host `player_20261221_104956.log` and guests `player_20261221_105009.log` and `player_20261221_105234.log` show an identical facility, 73 health, eight items restored in native carriers, no loose pickups and no host drops. The trial checks weapon and attachment state, ammunition, item seeds, original tokens and carrier membership. A timed sub-30-second desktop restart, exact pocket positions, interrupted transactions and unsupported items still need work.
- **Live private extractor restart passed.** `./tests/GuestRestart.ps1 -PrivateGrid` put loaded pistol 37 in the private grid and closed the guest. Host log `player_20261221_105813.log` confirms the original pistol returned to the world after grace, with no extraction credit. Guest logs `player_20261221_105826.log` and `player_20261221_110037.log` cover the same facility, an injured guest and eight separate equipment drops. A fresh process inside 30 seconds is covered only by the UDP test.
- **Hub rejoin and offline host passed on desktop.** `./tests/GuestRestart.ps1 -OfflineHost` used host `player_20261221_110632.log`, original guest `player_20261221_110644.log` and restarted guest `player_20261221_110754.log`. The station restored the parked guest at 73 health, acknowledged eight public drops and restored zero private copies. After the host closed, guest `player_20261221_110826.log` stayed in the Hub with retry available. This did not test headset input or a host exiting during facility loading.
- **Live ATM handoff passed.** `./scripts/Start-Hub.ps1 -Bank` logged a host payout of 50, a guest deposit of 50 and one public guest withdrawal. Host `player_20261221_110248.log` and guest `player_20261221_110300.log` exited cleanly. This was a two-client Hub trial with temporary wallets.
- **ATM account tests passed.** Reopening the account during coin creation still showed the original balance. A locked save discarded the staged cash once and preserved both the account and its loadout hold. The next payout charged the correct amount. A hard exit after a completed debit still loses loose world cash with the host world.
- **Extractor restart passed over local UDP.** The host returned uncommitted reservations and stored items, cancelled failed saves and left committed deposits and completed draws untouched. The replacement guest could use the extractor again. A separate network interruption with the original guest process still running keeps the grid through the grace period.
- **Retained gear passed local UDP checks.** A pre-deadline guest recovered a belt and magazine with the same seeds and fired-round state. A second guest completed its first position acknowledgment before the deadline. When the host then dropped only the belt, the guest acknowledged the updated receipt and recovered only the declined hat. Repeating the claim returned nothing. A loopback relay duplicated one page, damaged another and dropped the repeated header. Recovery waited until the missing valid page arrived.
- **Live host and restarted guest passed after the 30-second deadline on protocol 45.** Host log `player_20261221_103111.log` records the parked avatar, eight distinct drops and the new endpoint. Guest logs `player_20261221_103123.log` and `player_20261221_103251.log` show the same Upper Reach layout CA803D3E and 73 health before and after restart. The fresh guest teleported to the saved anchor and acknowledged eight unique drop tokens. Reproduce with `./tests/GuestRestart.ps1`. The trial uses an empty replacement profile with only co-op data. It does not prove restoration of retained inventory or interrupted transactions.
- **Guest identity checks passed over local UDP.** A fresh guest socket received the parked pose sequence and time before and after the equipment deadline. An occupied slot, mismatched credentials or facility, wrong generated layout and travel during loading all prevented recovery. These checks leave the host route and avatar unchanged. A separate return test attaches a fresh route, restores position, preserves a downed timer, accepts a revive and verifies shot, appearance, voice and ping counters. Late packets from the original socket cannot take over the active seat.
- **Guest restart components passed local tests.** The route test captures only a playing guest, isolates the live key, rejects capture during travel and checks the next room and layout. File tests cover replacement, expiry, invalid data and cleanup. The station also validates LAN and private network separation, gameplay port and peer membership.
- **Fresh-process unlock trial passed.** `./tests/CampaignProgress.ps1` set the native Bunker 2 Offices flag in a disposable host profile. The second host restored that unlock from only `WorkOrders.json.gz`. Both pairs exited cleanly. See host logs `player_20261221_100245.log` and `player_20261221_100401.log`. The trial did not resume an interrupted run.
- **Scoreboard restart passed.** Host and guest quit at the first scoreboard in logs `player_20261221_101233.log` and `player_20261221_101246.log`. Fresh profiles with only co-op data resumed Bunker 2 Offices. Logs `player_20261221_101529.log` and `player_20261221_101541.log` confirm the matching layout, 30% host health, original guest rig and belt, both equipped pistols and hip item. Use `./tests/TravelRestart.ps1`. Mid-level reconnect after process loss remains open under N1.
- **Two-client facility trial passed on protocol 42.** Host log `player_20261221_095856.log` and guest log `player_20261221_095908.log` show the 30-second drop of a Bandito backpack, chest rig, belt, loaded pistol, two-round backpack magazine, metal container, five-round chest magazine and hard hat. Reconnect removed the confirmed originals and released the tether. A second metal container added while offline survived locally without a host duplicate. A simulated failed item restore kept the unconfirmed item and carrier private.
- **Three-endpoint voice test passed.** A host mute leaves the other guest’s playback intact. Muting and unmuting do not affect other speakers. Headset input remains unverified.
- **Two-client large sandbox trial passed on protocol 40.** Both games exited cleanly after 15 practical layouts, scoring, spinner reset and Hub return. The trial did not trigger a native fixed-kit grant.
- **Two-client reward and Hub return trial passed on protocol 41.** Host log `player_20261221_095236.log` and guest log `player_20261221_095248.log` show a clean return. Replaying a generated assignment from the pre-payment checkpoint kept both saved balances and XP unchanged. A new assignment from the same template paid both players again. Duplicate story completion paid both players once. A separate native checkpoint recovered its objective and generated assignment ID from backup and preserved the truncated primary byte for byte.
- **Unverified at the time of protocol 47.** Interrupted procedural payment across process restart, fixed-kit delivery and restarts, headset voice input, WAN play and four-player load.
