# DaiCoop

Co-op multiplayer mod for **Daisen** built on **BepInEx 6 (Unity IL2CPP, .NET 8)** using **Steamworks P2P** networking (`steam_api64.dll`).

Current mod version: `0.15.3` (protocol version `21`).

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
