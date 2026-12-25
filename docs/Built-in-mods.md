# Built-in mods

Status: proposal, 2026-12-24. Asked for by the owner: put Facility Shuffle, Conventional Dispenser
Ammo and the health regeneration from Hit Feedback & Regen into the co-op mod.

- Compile their code into the co-op DLL as features with a host switch each. The host's
  switches and settings apply to everybody. Hit Feedback's own effects stay separate.
- One source: the separate mods and co-op build from the same files, so a fix reaches both.
- Do not bundle the three DLLs. The mod list refuses an ID that two entries provide
  (`tools/validate.py`), and the separate mods are listed there for solo players.
- If a separate mod is installed too, only one copy may patch the game. Two copies would
  double loot changes, enemies and healing.
- Default off for new players, since installing co-op should not change their campaign.
  Where the separate mod was in use, take over its settings and start on.
- Raids set all three themselves.
- Resumed shuffled runs, the station's build check, lab scripts (`-FacilityShuffle`) and
  `CampaignTravel.ShuffleId` depend on the separate mod today and have to change.
- Order: ammo (about 200 lines), regeneration, then Facility Shuffle (about 1,700).
