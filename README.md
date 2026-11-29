# DaiCoop

Co-op multiplayer mod for **Daisen** built on **BepInEx 6 (Unity IL2CPP, .NET 8)** using **Steamworks P2P** networking (`steam_api64.dll`).

Current mod version: `0.19.0` (protocol version `24`).

## Architecture & Repository Structure

DaiCoop uses a universal **NetworkEntity + ISyncAspect** engine (`src/DaiCoop/Sync/`) so enemies, NPCs, props, and `MoveTool` objects automatically synchronize via composable aspects (`Transform`, `Physics`, `Health`, `HonamiAnimator`, `Combat`, `AI`, `AiState`, `RemoteBody`) without writing per-component networking boilerplate.

```text
DaiCoop/
├── .github/workflows/release.yml
├── .gitignore
├── README.md
├── LICENSE
├── src/DaiCoop/
│   ├── DaiCoop.csproj
│   ├── Plugin.cs                      # BepInEx entry point & Harmony.PatchAll()
│   ├── Assets/                        # AssetManager, CharacterDescriptor (templates, materials, weapons, FPS rig)
│   ├── Core/                          # CoopManager coordinator, CoopSession, ICoopModule, SceneSync
│   ├── Networking/                    # CoopMessage, CoopTransport, PacketRouter, SteamLobbyService, NetworkMetrics
│   ├── Sync/                          # Universal NetworkEntityRegistry, SyncAspectBuilder, Aspects/*
│   ├── Player/                        # LocalPlayerTracker, PlayerSyncModule, WeaponSyncModule
│   ├── Visuals/                       # RemotePlayerVisual, RemoteWeaponRig, TracerFade
│   ├── Enemies/                       # IEnemyProfile, EnemyProfileRegistry, SceneEnemyScanner
│   ├── Bloodstorm/                    # BloodstormWaveModule, BloodstormEventModule
│   ├── Hub/                           # HubSyncModule, CarletComputerSync
│   ├── Training/                      # TrainingSceneModule
│   ├── Sandbox/                       # SandboxSpawnModule, MoveToolSyncModule
│   ├── UI/                            # CoopHud, Win32Input
│   └── Patches/                       # Domain-grouped Harmony patches
├── scripts/
│   ├── build.sh
│   ├── build.bat
│   └── pack-ci-deps.sh
└── docs/technical/                    # Technical reference docs for Daisen subsystems
```

## Requirements

- .NET 8 SDK (`net8.0`)
- **Daisen** with **BepInEx 6 (IL2CPP)** installed (`BepInEx/core/*.dll` and `BepInEx/interop/*.dll`)

## Building & Installing

```bash
./scripts/build.sh
```

Or specify the game directory explicitly:

```bash
DAISEN_GAME_DIR="/path/to/Daisen" ./scripts/build.sh
```

## In-Game Hotkeys

- `F1` — Create lobby
- `F2` — Find lobby
- `F3` — Leave lobby
- `F4` — Test model spawn
- `F5` — Join lobby ID from clipboard
- `F10` — Toggle HUD

## Releasing (GitHub Actions CI/CD)

Pushing a version tag (`v*`) triggers [`.github/workflows/release.yml`](.github/workflows/release.yml), which builds `DaiCoop.dll` in `Release` mode and publishes a GitHub Release with `DaiCoop.dll` and `DaiCoop-<tag>.zip`.

Run `./scripts/pack-ci-deps.sh` once locally to create `daisen-bepinex-deps.zip` and attach it to a `ci-deps` pre-release (or set `BEPINEX_DEPS_URL` secret). Then tag & push:

```bash
git tag v0.19.0
git push origin v0.19.0
```

## Contributing

Contributions are welcome! See [CONTRIBUTING.md](CONTRIBUTING.md) for local Linux/Windows build setup, architecture guidelines (`Sync/`, `Assets/`, `ICoopModule`), and the Pull Request workflow. Every PR is automatically compiled in CI against Daisen's BepInEx interop assemblies.
