# Contributing to DaiCoop

Thank you for contributing to **DaiCoop**! This guide covers local setup, architecture conventions, and the Pull Request workflow.

---

## 1. Local Setup & Building

### Requirements
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (`net8.0`)
- **Daisen** with **BepInEx 6 (Unity IL2CPP)** installed (`BepInEx/core/*.dll` and `BepInEx/interop/*.dll`)

### Build & Install
- **Linux / Steam Deck**:
  ```bash
  ./scripts/build.sh
  # or with a custom game path:
  DAISEN_GAME_DIR="/path/to/Daisen" ./scripts/build.sh
  ```
- **Windows**:
  ```bat
  scripts\build.bat
  :: or set DAISEN_GAME_DIR before running
  ```

Both scripts compile `src/DaiCoop/DaiCoop.csproj` and install `DaiCoop.dll` directly into `<Daisen>/BepInEx/plugins/DaiCoop.dll`.

> Tip: Use **`F4`** in-game while solo to spawn a live dummy partner that mirrors your weapon, aim, pitch, flashlight, shots, overheat, and inspection.

---

## 2. Architecture & How to Extend DaiCoop

DaiCoop is organized around a modular component architecture (`src/DaiCoop/`) aligned with `docs/technical/`:

- **New synced enemy, NPC, or prop** → Use `Sync/NetworkEntityRegistry` + `Sync/SyncAspectBuilder`. Entities automatically receive `Transform`, `Physics`, `Health`, `HonamiAnimator`, `Combat`, and `AI` aspects based on their Unity components. Only add a short `IEnemyProfile` in `Enemies/EnemyProfileRegistry.cs` if an enemy has non-standard animation parameters or targeting rules.
- **New character / model visual** → Register a `CharacterDescriptor` in `Assets/AssetManager.cs` rather than creating a separate loader.
- **New game mode or subsystem** → Implement `Core/ICoopModule`, register its packet handlers via `PacketRouter`, and add it to `_modules` in `Core/CoopManager.cs`.
- **New Harmony patches** → Place thin forwarding patches in the matching file under `src/DaiCoop/Patches/`.

---

## 3. IL2CPP & Performance Guardrails

- **Keep IL2CPP `MonoBehaviour` count minimal**: only `CoopManager` and `TracerFade` are registered via `ClassInjector`. New modules should be plain C# classes (`ICoopModule`).
- **Avoid per-frame allocations & scans**: cache references like `WeaponInventory`, `PlayerFlashlight`, and prefabs in `LocalPlayerTracker` or `AssetManager`.
- **Add retry cooldowns**: never retry a missing asset or prefab lookup every frame in `Update`/`LateUpdate` (use a cooldown timer, e.g. 2 seconds) to prevent frame drops and log spam.
- **Null-safe Unity checks**: always guard both `mat != null` and `!string.IsNullOrEmpty(mat.name)` before calling string methods on Unity objects.
- **C# compiler compatibility**: avoid capturing `ref`/`out`/`in` parameters inside local functions (`CS1628`).
- **Protocol versioning**: if you make a breaking change to an existing `CoopMessage` payload, bump both `CoopTransport.Version` and `CoopSession.LobbyFilterKey`.

---

## 4. Pull Request Workflow

1. Fork the repository and create a feature branch from `main` (e.g. `feat/emote-sync` or `fix/sandbox-ragdoll`).
2. Make focused changes and verify a clean local build (`0 Warning(s), 0 Error(s)`).
3. Open a Pull Request against `main` using the PR template.
4. **PR CI** (`.github/workflows/pr-ci.yml`) will automatically build your PR in `Release` mode against Daisen's BepInEx interop assemblies and upload a testable `DaiCoop.dll` artifact.
5. Address any review feedback — once merged, releases are published by tagging `vX.Y.Z`.
