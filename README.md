# DaiCoop

Co-op multiplayer mod for **Daisen** built on **BepInEx 6 (Unity 6 IL2CPP, .NET 8)** using **Steamworks P2P** networking (`steam_api64.dll`).

- **Current version**: `v0.20.0`
- **Network protocol**: `v28` (`daicoop_v28`)
- **Roadmap**: see [ROADMAP.md](ROADMAP.md)

---

## Features

- **Steamworks P2P Co-op (2-4 Players)**: Create or join public lobbies via Steam matchmaking or direct Lobby ID with no port forwarding required.
- **Native In-Game Co-op Menu & HUD**: Built-in lobby management menu (`F10`), clipboard copy/paste for Lobby IDs, partner health HUD, and world-space player nameplates.
- **Full Third-Person Player & Weapon Visuals**: Animated remote player characters (`Emilia`) with movement, crouching, sprinting, aiming, flashlight, tracers, overheat, inspect, and Honami FPS-to-3P weapon rigging.
- **Universal Entity & Enemy Sync**: Composable `NetworkEntity + ISyncAspect` engine replicating enemy AI state machines (`AiStateSyncAspect`), buffered timestamped movement (`TransformSyncAspect`), multi-layer Honami animations, remote physics takeover (`RemoteBodyAspect`), projectiles, raycasts, melee attacks, hit feedback, and authoritative deaths.
- **Bloodstorm Mode**: Synchronized arena loading, shared seeds, wave progression, wave events, and co-op pause/hit-stop time isolation.
- **BloodstormHUB (Office)**: Synchronized Maria NPC and CarletOS computer power/login state.
- **Sandbox & Training Spheres**: Automatic scene sync when guests join or host changes scenes, synchronized Sandbox spawning, dropped-item pickup despawn, and early `MoveTool` authority transfer.
- **Crash-Safe Diagnostics**: Structured console logging (`CoopLog`), auto-flushed `BepInEx/DaiCoop_session.log`, automatic crash detection, periodic sync heartbeats, and instant state dumps (`F9`).

---

## Installation (For Players)

1. Install **BepInEx 6 (Unity IL2CPP x64)** into your **Daisen** game folder and launch the game once so BepInEx generates `BepInEx/interop/`.
2. Download the latest release (`DaiCoop-v*.zip` or `DaiCoop.dll`) from [GitHub Releases](https://github.com/Temonchik01/DaiCoop/releases).
3. Place `DaiCoop.dll` into:
   ```text
   <Daisen Game Folder>/BepInEx/plugins/DaiCoop.dll
   ```
4. Launch **Daisen** through Steam. All players in a lobby must run the same DaiCoop version.

---

## How to Play & Hotkeys

1. **Host**: Press `F1` (or open the menu with `F10`) to create a Steam lobby and copy the Lobby ID.
2. **Guest**: Press `F2` to find an open lobby, or copy the host's Lobby ID and press `F5` (or paste it in the `F10` menu).
3. Joining guests automatically transition to the host's current scene.

| Key | Action |
| :--- | :--- |
| `F1` | Create Steam lobby (Host) |
| `F2` | Find and join an open lobby |
| `F3` | Leave lobby and continue solo |
| `F4` | Spawn a local test dummy (mirrors weapon, aim, and shots) |
| `F5` | Join Lobby ID from clipboard |
| `F9` | Dump full diagnostic state (players, network, entities) to console & log |
| `F10` | Toggle Co-op Menu / HUD |

---

## Troubleshooting & Bug Reports

- **Session Logs**: DaiCoop writes an auto-flushed diagnostic log to `BepInEx/DaiCoop_session.log` (the previous run is kept at `BepInEx/DaiCoop_session.prev.log` if the game crashes).
- **Reporting Desyncs**: Press `F9` when a desync occurs, then open an [Issue](https://github.com/Temonchik01/DaiCoop/issues) attaching `BepInEx/LogOutput.log` and `BepInEx/DaiCoop_session.log` from both Host and Guest.
- **Connection Rejected / No Sync**: Confirm all players are on the same mod version and protocol (`v28`).

---

## Architecture & Repository Structure

DaiCoop is organized around modular `ICoopModule` subsystems coordinated by `CoopManager`, plus a universal **NetworkEntity + ISyncAspect** engine (`src/DaiCoop/Sync/`) so enemies, NPCs, and props automatically synchronize via composable aspects (`Transform`, `Physics`, `Health`, `HonamiAnimator`, `Combat`, `AI`, `AiState`, `RemoteBody`).

```text
DaiCoop/
├── .github/
│   ├── CODEOWNERS
│   ├── ISSUE_TEMPLATE/
│   ├── pull_request_template.md
│   └── workflows/                     # pr-ci.yml, release.yml, issue-triage.yml
├── docs/technical/                    # Technical reference docs for Daisen subsystems
├── scripts/
│   ├── build.sh                       # Linux/macOS build & install helper
│   ├── build.bat                      # Windows build & install helper
│   └── pack-ci-deps.sh                # Packs BepInEx core/interop DLLs for CI
├── src/DaiCoop/
│   ├── DaiCoop.csproj
│   ├── Plugin.cs                      # BepInEx entry point & Harmony.PatchAll()
│   ├── Assets/                        # AssetManager, CharacterDescriptor (templates, materials, 3P weapons, FPS rig)
│   ├── Core/                          # CoopManager, CoopSession, PeerState, CoopLog, ICoopModule, SceneSyncModule
│   ├── Networking/                    # CoopMessage, CoopTransport, PacketRouter, SteamLobbyService, NetworkMetrics
│   ├── Sync/                          # NetworkEntityRegistry, SyncAspectBuilder, Aspects/*
│   ├── Player/                        # LocalPlayerTracker, PlayerSyncModule, WeaponSyncModule
│   ├── Visuals/                       # RemotePlayerVisual, RemoteWeaponRig, TracerFade
│   ├── Enemies/                       # IEnemyProfile, EnemyProfileRegistry, SceneEnemyScanner
│   ├── Bloodstorm/                    # BloodstormWaveModule, BloodstormEventModule
│   ├── Hub/                           # HubSyncModule, CarletComputerSync
│   ├── Training/                      # TrainingSceneModule
│   ├── Sandbox/                       # SandboxSpawnModule, MoveToolSyncModule
│   ├── UI/                            # CoopHud, CoopUiFactory, PartnerNativeHud, Win32Clipboard
│   └── Patches/                       # Domain-grouped Harmony patches (Combat, Bloodstorm, Time, Sandbox, etc.)
├── CONTRIBUTING.md
├── ROADMAP.md
├── LICENSE
└── README.md
```

---

## Building from Source

### Requirements

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (`net8.0`)
- **Daisen** with **BepInEx 6 (IL2CPP)** installed (`BepInEx/core/*.dll` and `BepInEx/interop/*.dll`)

### Linux / Proton

```bash
./scripts/build.sh
```

Or specify the game directory explicitly:

```bash
DAISEN_GAME_DIR="/path/to/Daisen" ./scripts/build.sh
```

### Windows

```bat
scripts\build.bat
```

Or set `DAISEN_GAME_DIR` before running `scripts\build.bat`.

---

## Contributing & License

Contributions are welcome! See [CONTRIBUTING.md](CONTRIBUTING.md) for local setup, coding guidelines (`Sync/`, `Assets/`, `ICoopModule`), and the Pull Request workflow. Every PR is automatically compiled in CI via `pr-ci.yml`.

Check [ROADMAP.md](ROADMAP.md) to see planned milestones and open areas to help with.

Licensed under the terms in [LICENSE](LICENSE).
