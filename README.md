# RETUBED Co-op

An experimental, unofficial two-player VR co-op mod for [RETUBED](https://github.com/TimBuckrue/RETUBED).

**Tracking prototype.** The isolated Hub lab exchanges head and hand transforms over UDP.
Campaign play, weapons, damage, voice, persistence and internet matchmaking are pending.

## Run the lab

Use PowerShell from the repository root. Standalone tests need the .NET 10 SDK.
The plugin build needs an installed Windows RETUBED port with BepInEx 5 enabled.
Set `RETUBED_ROOT` if this checkout is outside the installation's ModDev folder.

```powershell
dotnet run --project tests -c Release
./scripts/Build.ps1
./scripts/Start-Hub.ps1 -Smoke
./scripts/Start-Hub.ps1 -Pair
```

Close the game before each launch. Smoke runs one desktop game and a simulated
peer. Pair runs two desktop games with independent profiles, loader directories
and logs. Both tests interrupt tracking and check recovery. Desktop probes
exercise native AI registration and team filtering. They do not spawn enemies.
Inspect the BepInEx logs and game summaries under `build/lab` for exceptions.

## Two-PC headset check

Use the same game build and copy the same built `build/RetubedCoop.dll` into
both checkouts. Choose each PC's own LAN address for BindAddress. Start the host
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

Both players enter the Hub with fresh lab profiles. Check marker positions
against the same fixed landmark, then turn, crouch, teleport and move each
hand independently. Check that closing a guest removes its markers within
three seconds and rejoining restores them. Exit and relaunch for a new room.
Only share source or the plugin DLL. The ignored lab contains local runtime
libraries, test saves and logs.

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
