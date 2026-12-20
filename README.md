# RETUBED Co-op

An experimental, unofficial two-player VR co-op mod for [RETUBED](https://github.com/TimBuckrue/RETUBED).

**Early development.** There is no playable multiplayer build yet. The first milestone is a private two-PC test where each player can see the other player’s head and hands in the same room.

## First milestone

1. Compare game builds, mod versions and room layouts before admitting a peer.
2. Send timestamped head and hand poses in a shared coordinate system.
3. Smooth remote movement and remove the remote avatar on disconnect.
4. Verify that single-player controls and saves remain unchanged.

The proposed host runs the campaign simulation. Shared weapons, damage, enemies, loot and extraction will each need separate synchronization and playtesting.

## Contributing

Keep game-specific integration separate from the transport and pose data. Include tests for invalid packets and version mismatches. Use your own local installation for game references. Please keep game assets, recovered source, third-party binaries, logs and player data out of commits.

## License

The original code in this repository is available under the [MIT License](LICENSE). This project does not distribute the game or the port.
