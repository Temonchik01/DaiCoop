# Technical Description of Sandbox Mode

**Sandbox** is a free-play mode featuring a tool panel (`ToolPanel`), an object/enemy/weapon spawn menu (`SpawnMenu`), a physics/object manipulation tool (`MoveTool`), a building tool (`BuilderTool`), world/player toggles, and location selection.

---

## 1. Scenes and Location Selection

- **Main Scenes**:
  - `Assets/Project/Scenes/Sandbox/Sandbox.unity`
  - `Assets/Project/Scenes/Sandbox/TrainingSpheres/SandboxTrainingSpheres.unity`
- **Bloodstorm Arena Testing**: when `BloodstormStaticData.IsTestingLocation == true`, `BloodstormManager` also instantiates `toolPanelPrefab`.
- **Location Selection UI**: `Assets/Project/Scripts/UI/Sandbox/` (`SandboxLocationUI.cs`, `SandboxLocationButton.cs`, `SandboxLocationData.cs`).

---

## 2. Tool Panel (`ToolPanelManager`)

- File: `Assets/Project/Scripts/ToolPanel/Core/ToolPanelManager.cs` (`Daisen.ToolPanel.Core.ToolPanelManager` : `IPausable`).
- Module interface: `IToolPanelModule` (`Initialize(ToolPanelManager)`, `SetActive(bool)`).
- In `Awake()`, discovers all child `IToolPanelModule` components, initializes them, and closes the panel (`SetPanelActive(false)`).
- Registers with `PauseManager.Instance` (closes automatically on `OnPause()`).
- Before opening, checks `PlayerDependencies.Instance.IsPlayerLocked` (prevents opening while dead or in cutscenes).

### Settings Modules (`Assets/Project/Scripts/ToolPanel/Settings/`)
- `ToolbarInputModule.cs` - hotkey toggle handling.
- `CursorStateModule.cs` - cursor visibility management.
- `BlockPlayerModule.cs`, `BlockCameraModule.cs`, `BlockWeaponModule.cs`, `BlockPauseModule.cs` - input/control blockers.
- `GodModeModule.cs` - invulnerability (`Health.SetGodModeState`).
- `FlyModeModule.cs` - flight mode (`PlayerFlyMode`).
- `PlayerGhostModeModule.cs` - noclip/ghost mode.
- `DisableWeaponTemperatureModule.cs` - disables weapon overheating.
- `TimeScaleModule.cs` - time scale slider (`TimeManager` / `Time.timeScale`).
- `AIToggleModule.cs`, `BlockAIMovementModule.cs` - global AI and movement toggles.
- `KillEnemiesModule.cs`, `KillPlayerModule.cs`, `KillSpawnedObjectsModule.cs` - quick entity cleanup.
- `RebuildNavMeshModule.cs` - runtime NavMesh rebuild.

---

## 3. Spawn Menu (`SpawnMenu`)

- Directory: `Assets/Project/Scripts/ToolPanel/SpawnMenu/`.
- **Data**:
  - `SpawnCategoryData` (`Data/SpawnCategoryData.cs`) - spawn category containing `SpawnItemData[]`.
  - `SpawnItemData` (`Data/SpawnItemData.cs`) - `ItemName`, `Icon`, `Prefab`.
  - `SpawnedObjectsTracker` (`Data/SpawnedObjectsTracker.cs`) - static tracker of spawned objects (cleared in `SpawnMenuUI.OnDestroy()`, used by `KillSpawnedObjectsModule`).
- **UI & Placement**:
  - `SpawnMenuUI` (`UI/SpawnMenuUI.cs` : `IToolPanelModule`): populates `SpawnCategoryButton` and `SpawnItemButton` grids, preserves gamepad focus via `UIPanelFocusMemory`.
  - Holding AltShoot (`InputManager.Instance.IsPressedAltShooting()`) hides the cursor and moves `SpawnVisualizerModule.CurrentSpawnPosition` along the camera plane with downward ground raycasting.
  - `SpawnVisualizerModule` (`UI/SpawnVisualizerModule.cs`): renders the placement preview (`CurrentSpawnPosition`, `CurrentSpawnNormal`, `HasValidHit`).
  - `SpawnItemButton` (`UI/SpawnItemButton.cs`): instantiates `itemData.Prefab`, registers it in `SpawnedObjectsTracker`, and aligns it using `SpawnPivot` (or `Collider.bounds` lowest point along the surface normal).

---

## 4. Manipulation & Building Tools (`MoveTool`, `BuilderTool`)

- **`MoveTool`** (`Assets/Project/Scripts/Level/MoveTool/MoveTool.cs` : `BaseWeapon`, `CanBeAutoSwapped => false`):
  - **Grab (`TryGrab`)**: raycasts from `PlayerDependencies.Instance.FPSCamera.WorldCamera` up to `maxGrabDistance` (50m), ignoring `MoveToolIgnore` and `IMovingPlatform`. Grabs `Rigidbody` hierarchies (including `Joint` chains via `CollectBodies`) or `EditableBlock`.
  - **Move (`FixedUpdate` / `OnUpdate`)**: disables gravity on grabbed rigidbodies, sets damping to `5f`, and drives `linearVelocity` toward the target point in front of the camera. Mouse wheel adjusts `_currentGrabDistance` (`minGrabDistance..maxGrabDistance`).
  - **Freeze**: AltShoot (`FreezeAndRelease`) freezes the object in place.
- **`BuilderTool`** (`Assets/Project/Scripts/Level/Builder/BuilderTool.cs` : `BaseWeapon`): grid-snapped spawning, deletion, and face extrusion of `EditableBlock` structures (see [world-and-services.md](file:///d:/UnityProjects/Daisen/docs/technical/world-and-services.md)).

---

## 5. Multiplayer Considerations

1. **Networked Spawning via `SpawnItemButton`**:
   - `SpawnItemButton` calls local `Instantiate(itemData.Prefab, ...)`. In multiplayer, it must send a spawn request to the host/server so spawned enemies/props have `NetworkObject`s and appear for all players.
2. **`ToolPanel` Permissions**:
   - World-wide modules (`TimeScaleModule`, `AIToggleModule`, `KillEnemiesModule`, `RebuildNavMeshModule`) affect the entire session and should be host-only or server-synchronized.
   - Per-player modules (`FlyModeModule`, `GodModeModule`, `PlayerGhostModeModule`) should apply only to the requesting player.
3. **`MoveTool` & `BuilderTool` Authority**:
   - `MoveTool` directly sets `Rigidbody.linearVelocity` and `transform.position`. Grabbing should transfer temporary network ownership to the grabbing player or run on the host.
4. **Shared `SpawnedObjectsTracker`**:
   - The spawned objects list should be maintained server-side so `KillSpawnedObjectsModule` cleanly despawns networked objects.
