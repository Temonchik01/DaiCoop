# DaiCoop

Co-op multiplayer mod for **Daisen** built on **BepInEx 6 (Unity IL2CPP, .NET 8)** using **Steamworks P2P** networking (`steam_api64.dll`).

Current mod version: `0.16.1` (protocol version `23`).

## Repository Structure

```text
DaiCoop/
├── .gitignore
├── README.md
├── src/
│   └── DaiCoop/
│       ├── DaiCoop.csproj
│       ├── Plugins.cs
│       └── CoopTransport.cs
├── scripts/
│   └── build.sh
└── docs/
    └── technical/
        ├── overview.md
        ├── animations-and-visuals.md
        ├── bloodstorm.md
        ├── carlet-os.md
        ├── enemies.md
        ├── player.md
        ├── sandbox.md
        ├── training-sphere.md
        └── ui.md
```

## Requirements

- .NET 8 SDK (`net8.0`)
- **Daisen** with **BepInEx 6 (IL2CPP)** installed (`BepInEx/core/*.dll` and `BepInEx/interop/*.dll`)

## Building & Installing

Run the build script (it auto-detects the Steam library path or accepts `DAISEN_GAME_DIR`):

```bash
./scripts/build.sh
```

Or specify the game directory explicitly:

```bash
DAISEN_GAME_DIR="/path/to/Daisen" ./scripts/build.sh
```

This compiles `src/DaiCoop/DaiCoop.csproj` and copies `DaiCoop.dll` to `$DAISEN_GAME_DIR/BepInEx/plugins/DaiCoop.dll`.

## In-Game Hotkeys

- `F1` — Create lobby
- `F2` — Find lobby
- `F3` — Leave lobby
- `F4` — Test
- `F5` — Join from clipboard
- `F10` — Toggle HUD

## Releasing (GitHub Actions CI/CD)

Pushing a version tag (`v*`) triggers [`.github/workflows/release.yml`](.github/workflows/release.yml), which builds `DaiCoop.dll` in `Release` mode and publishes a GitHub Release with `DaiCoop.dll` and a ready-to-extract `DaiCoop-<tag>.zip`.

Because Daisen's `BepInEx/core/*.dll` and `BepInEx/interop/*.dll` are not stored in Git, run `./scripts/pack-ci-deps.sh` once locally to create `daisen-bepinex-deps.zip`, then provide it to CI in either way:
- **Recommended**: Create a GitHub pre-release tagged `ci-deps` and attach `daisen-bepinex-deps.zip` (CI downloads it automatically via `GITHUB_TOKEN`), or
- Set `BEPINEX_DEPS_URL` in **Settings → Secrets and variables → Actions** to a direct download URL for `daisen-bepinex-deps.zip`.

To create a release:
```bash
git tag v0.16.1
git push origin v0.16.1
```
