# Technical Overview of the Daisen Project

This document is intended for developers and modders working on the multiplayer modification of **Daisen**. It describes the engine, packages, project structure, scene lifecycle, global managers, save and configuration systems, input handling, and critical coupling points (singletons and static state) required for network synchronization.

---

## 1. Engine Version and Key Packages

- **Unity**: `6000.3.25f1` (`ProjectSettings/ProjectVersion.txt`).
- **Rendering**: Universal Render Pipeline (`com.unity.render-pipelines.universal` `17.3.0`), Visual Effect Graph (`17.3.0`), `RealToon`, `com.cqf.urpvolumetricfog`.
- **Input**: Unity Input System (`com.unity.inputsystem` `1.20.1`).
- **UI & Localization**: `com.unity.ugui` (`2.0.0`), `com.unity.localization` (`1.5.14`), `DTT.ProceduralUI`, `Assets/UI Toolkit`.
- **Animation & Tweening**: `PrimeTween` (`com.kyrylokuzyk.primetween`), `HonamiAnimationSystem` (custom timeline/cutscene system `HonamiDirector`).
- **AI & Navigation**: `com.unity.ai.navigation` (`2.0.17`), `GideON` (`GideON.Core`, `GideON.Unity` - utility/needs AI), custom FSM and `PhysicalNavAgent`.
- **Platform & Integrations**: `com.rlabrecque.steamworks.net`, `com.discord.game-sdk` (`3.1.0`), `com.unity.addressables` (`4.1.2`).

---

## 2. Directory Structure

### Repository Root
- `Assets/Project/` - main game assets and scripts (`Scripts`, `Scenes`, `Prefabs`, `ScriptableObjects`, `2DAssets`, `3DAssets`, `AudioAssets`, `Dialogues`, `Localization`, `Shaders`, `Timeline`, `VFX`, `Voices`).
- `Assets/DTT/`, `Assets/GideON/`, `Assets/HonamiAnimationSystem/`, `Assets/RealToon/` - third-party or modular subsystems with their own `.csproj` files.
- `Docs/` - design documentation (lore, weapons, script, characters).
- `CustomMusic/` and `BloodstormAlbum/` - music tracks for Bloodstorm mode.
- `input_bindings.json` - keybinding overrides saved in the game folder.

### Main Namespaces & Folders in `Assets/Project/Scripts/`
- `AI/` and `Enemy/` - Patamorph and NPC intelligence, vision, navigation, mutations, combat states.
- `Player/` - player controller, camera, health, healing, parkour/slide/rail-grind, adaptive combat profile (`Profile/`).
- `Weapon/` and `Inventory/` - base weapon (`BaseWeapon`), weapon modules, temperature, recoil, inventory, and loadouts.
- `Level/` - level logic (`Bloodstorm/`, `TrainingSphere/`, `MoveTool/`, `Destruction/`, `Events/`, `Interactable/`, `Builder/`).
- `Managers/` - scene and global managers (`InputManager`, `PauseManager`, `TimeManager`, `HealthManager`, `WeaponManager`, `WeaponTemperatureManager`, `EnemyManager`, `EnemySocialManager`, `EnemyDamageManager`, `AudioManager`, `ConfigManager`, `Objective/`).
- `Services/` - core services (`Startup/`, `Scene/`, `SaveSystem/`, `Config/`, `ObjectPool/`, `Health/`, `Difficulty/`, `ScoreSystem/`, `Leaderboard/`, `Bloodstorm/`, `Dismemberment/`, `FX/`, `Parry/`, `Melee/`, `ProjectTile/`, `Steamworks/`).
- `ToolPanel/` - Sandbox spawn menu and world/player settings panel.
- `UI/` - HUD, menus, end screens, tracked bars, hints.
- `Triggers/` (`Health/`, `PhysicsCatscene/`) - damage zones, explosions, physics cutscenes.
- `DialogueSystem/`, `NPC/`, `PhotoMode/` - dialogues, friendly NPCs, photo mode (see [world-and-services.md](file:///d:/UnityProjects/Daisen/docs/technical/world-and-services.md)).
- `CarletEcosystem/` - in-world OS (`CarletOS`, `CDE`, `CarletTouch`) for computers and devices.

---

## 3. Layers and Tags (`ProjectSettings/TagManager.asset`)

### Tags
- `CutsceneCamera`

### Layers
- `0: Default`
- `1: TransparentFX`
- `2: Ignore Raycast`
- `3: WeaponHand` (first-person hands and weapons)
- `4: Water`
- `5: UI`
- `6: Player`
- `7: Enemy`
- `8: InteractRaycast`
- `9: PlayerFPSBody`
- `14: BodyCollider` (`BodyHealth` hitboxes)
- `15: ProjectTile` (projectiles)
- `17: AimPostProccessing`
- `18: WeaponHand_VFX`
- `19: 3DUI`
- `30: Anime_Characters`
- `31: Anime_FPS_Hands`

---

## 4. Initialization, Scenes, and Loading

### Build Scene Order (`ProjectSettings/EditorBuildSettings.asset`)
1. `InitByStart` (`Assets/Project/Scenes/Service/InitByStart.unity`) - entry point.
2. `Disclaimer`, `SplashScreen`, `MainMenu`.
3. **Sandbox**: `Sandbox`, `SandboxTrainingSpheres`.
4. **Bloodstorm**: `BloodstormHUB`, `Hospital`, `TheLobbyBloodstorm`, `ThePoolBloodstorm`, `CrogisInstituteArena` (plus dev/test arenas `Arena1`, `Arena2` outside build).
5. **Service**: `SceneLoader`.
6. **Training Sphere**: `TrainingSpheresMenu`, `TrainingSphereEndScreen`, `TheBulk`, `Tutorial01..03`, `Ignis01..07`, `Lumen01..04`, `Arx01..03`.

### Startup & Game Loading Flow (`CentralLoader` and `BasicSceneLoader`)
1. **Entry Point (`InitByStart.unity`)**:
   - `Daisen.Services.Startup.CentralLoader` (`Assets/Project/Scripts/Services/Startup/CentralLoader.cs`) starts `LoadingSequence(ticket)` coroutine in `Start()`.
   - Sequentially executes a list of `StartupModule` (`Assets/Project/Scripts/Services/Startup/Modules/`), summing their `Weight` for the `TrackedBarUI` progress bar:
     - `ConfigStartupModule` - initializes settings via `ConfigLoad` (`AudioConfig`, `GameplayConfig`, `MouseConfig`, `KeyboardConfig`, `GamepadConfig`, `QualityConfig`, `DisplayConfig`, `UIConfig`).
     - `InputStartupModule` - warms up `InputManager` (`WarmUp()`).
     - `EventStartupModule`, `PrimeTweenStartupModule` - initializes events and `PrimeTween`.
     - `TMPFontStartupModule`, `UIWarmupStartupModule` - warms up `TextMeshPro` fonts and UI.
     - `AudioWarmupStartupModule`, `AnimationWarmupStartupModule` - warms up audio and animators.
     - `ShaderWarmupModule` - warms up shaders (`ShaderWarmup`) to prevent combat stutters.
     - `GarbageCollectionStartupModule` - runs GC cleanup before transitioning.
   - Upon completion (`onAllCompleted`), `CentralLoader` calls `loadSceneUI.LoadSceneData()` and resets `Application.backgroundLoadingPriority = ThreadPriority.Normal`.
2. **Startup Scene Chain**:
   - `InitByStart` -> `Disclaimer` -> `SplashScreen` -> `MainMenu`.
3. **Asynchronous Scene Loading (`BasicSceneLoader`, `SceneLoading`, `LoadSceneUI`)**:
   - `SceneLoading.sceneToLoad` (`Assets/Project/Scripts/Services/Scene/SceneLoading.cs`) - static field holding the target scene name (cleared on `SubsystemRegistration`).
   - `LoadSceneUI` (`Assets/Project/Scripts/UI/LoadSceneUI.cs`) - UI helper for buttons/triggers: either sets the scene in `BasicSceneLoader.Instance.AddScene(name)` (for `SceneLoader.unity`) or loads directly via `SceneManager.LoadSceneAsync(...)` / `LoadScene(...)`.
   - `BasicSceneLoader` (`Assets/Project/Scripts/Services/Scene/BasicSceneLoader.cs`) loads `SceneLoading.sceneToLoad` with `allowSceneActivation = false`, waits for `progress >= 0.9f`, waits `warmupFrames` (5 frames), and activates the scene on `LoadScene()`. On `OnSceneLoaded`, it resets `Time.timeScale = 1f`.

### Mode Selection and Build Variants
- In `MainMenu.unity`, the player selects a mode, loading its entry scene via `LoadSceneUI` / `BasicSceneLoader`:
  - **Bloodstorm** -> `BloodstormHUB.unity`
  - **Training Sphere** -> `TrainingSpheresMenu.unity`
  - **Sandbox** -> `Sandbox.unity` (or `SandboxTrainingSpheres.unity`)
- Availability of modes, categories (e.g., in `TrainingCategorySO`), and menu buttons is controlled by `BuildVariants` (`Assets/Project/Scripts/Services/BuildVariants/`):
  - `BuildVariant` (`BuildVariant.Current`) - active build profile (loaded via Preloaded Assets in builds, or `BuildProfile` in the Editor).
  - `BuildFeature` (`IsEnabled`) - ScriptableObject feature flag checked by `BuildFeatureGate`, `BuildFeatureButtonLock`, and `BuildFeatureText`.

---

## 5. Global Managers and Services

### Input (`InputManager`)
- File: `Assets/Project/Scripts/Managers/InputManager.cs` (`Daisen.Managers.InputManager`).
- `DontDestroyOnLoad` singleton (`InputManager.Instance`).
- Clones `InputSystem_Actions`, exposing action maps: `Player`, `UI`, `DebugKey`, `PhotoMode`, `RubiksCube`, `BuildTool`.
- Auto-detects active device (`Controls.KeyboardAndMouse` vs `Controls.Gamepad`), manages cursor state (`ShowCursor()`, `HideCursor()`), gamepad vibration, and persists overrides in `input_bindings.json`.

### Pause & Time (`PauseManager` and `TimeManager`)
- `PauseManager` (`Assets/Project/Scripts/Managers/Pause/PauseManager.cs`):
  - Scene singleton. Tracks `IPausable` (`OnPause()`, `OnUnpause()`).
  - Supports pause locking (`BlockPause()`, `UnblockPause()`) and checks active cutscenes via `HonamiDirector.IsAnyActiveWithTag("Cutscene")`.
- `TimeManager` (`Assets/Project/Scripts/Managers/TimeManager.cs`):
  - Controls `Time.timeScale` via `Pause()`, `Resume()`, and hit-stop `SlowDownTime(targetScale, duration, delay)` using the ticket pattern (`_restoreTicket`) and `Awaitable`.

### Health (`HealthManager`)
- File: `Assets/Project/Scripts/Managers/HealthManager.cs`.
- Scene singleton registering all `Health` and `IHitableDamage` instances in dictionaries (`_healthRegistry`, `_iHitableRegistered`) with hierarchy traversal (`transform.root` / `parent`).
- Emits global events `OnDamage(Health, GameObject)`, `OnHeal(Health)`, `OnDie(Health, GameObject)`.

### Object Pooling (`PoolManager`)
- File: `Assets/Project/Scripts/Services/ObjectPool/PoolManager.cs`.
- Scene singleton storing `Dictionary<string, ObjectPool>` by string key (`CreatePool(key, prefab, initialSize)`, `GetPool(key)`).
- Supports delayed returns via `ReturnAfterDelay(pool, obj, delay)`.

### Saves, Profiles, and Configuration
1. **`SaveSystem` (`Assets/Project/Scripts/Services/SaveSystem/SaveSystem.cs`)**:
   - Static class saving JSON (`JsonUtility`) to `Application.persistentDataPath/Saves` (and migrating legacy folders `Bloodstorm`, `TrainingSpheres`, `EmiliaPhone` from `persistentDataPath`).
   - Uses XOR encryption (`UseEncryption = true`) and atomic writes `WriteAtomically` (`.tmp` staging + `File.Replace` / `File.Move`).
   - `*InGameFolder` methods save directly to the game directory (used for `input_bindings.json`).
2. **`ProfileSystem` and `ProfileService` (`ProfileSystem.cs`, `ProfileService.cs`)**:
   - Organizes saves into `Saves/<CategoryName>/<ProfileName>/<fileName>.json`.
   - Falls back to an in-memory `_vacuumCache` if no category/profile is set.
   - `ProfileService` (`MonoBehaviour` wrapper for UI) also clears CarletOS (`CarletAccountStore.DeleteAll()`) and CarletTouch (`CarletTouchManager.PlayerPhoneDirectory`).
3. **`PlayerProfileManager` (`Assets/Project/Scripts/Player/Profile/PlayerProfileManager.cs`)**:
   - Auto-created on every scene load via `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]` (`SceneManager.sceneLoaded`).
   - Saves `adaptive_combat_profile.json` (accuracy, melee, kiting, overheat stats, and `PatamorphHive` memory) with inter-session decay (`sessionDecay = 0.85f`).
4. **Configuration (`SettingsManager`, `ConfigLoad`, `ConfigManager`)**:
   - `SettingsManager` (`Assets/Project/Scripts/Services/Config/SettingsManager.cs`) stores graphics, audio, input, and HUD settings in `PlayerPrefs` under `ConfigKeyConstant`.
   - `ConfigManager` notifies `IConfigurable.UpdateConfiguration()` subscribers when settings change.

### Difficulty (`DifficultyManager`)
- File: `Assets/Project/Scripts/Services/Difficulty/DifficultyManager.cs`.
- Notifies registered `IDifficulty` listeners of `DifficultyStatic.CurrentDifficulty` (`Easy`, `Normal`, `Hard`).

---

## 6. Critical Points for Multiplayer Modding

1. **Global `PlayerDependencies.Instance`**:
   - Gameplay systems, weapons, enemies, UI, `WeaponManager`, `WeaponTemperatureManager`, `PlayerProfileManager`, `SpawnItemButton`, and `MoveTool` reference a single static `PlayerDependencies.Instance`.
   - In multiplayer, separate **LocalPlayer** (HUD, camera, input, audio) from a **PlayerRegistry** (AI targeting, hitboxes, triggers, replication).
2. **Direct `InputManager.Instance` Access**:
   - `PlayerController`, `FPSCamera`, `Slide`, `PlayerJump`, `HealController`, and `BaseWeapon` read `InputManager.Instance` directly. Remote player proxies must not poll local input.
3. **`Time.timeScale` Manipulation in `TimeManager` & `PauseManager`**:
   - Hit-stop (`SlowDownTime`) and pause (`Time.timeScale = 0f`) mutate global `Time.timeScale`. In multiplayer, pause must not freeze simulation for other players, and hit-stop should be disabled or purely local/visual.
4. **Static Cross-Scene State (`[RuntimeInitializeOnLoadMethod]`)**:
   - `SceneLoading`, `BloodstormStaticData`, `TrainingSphereStaticData`, `DifficultyStatic`, `EnemyAdaptationData`, and `PatamorphHive` hold state in statics that must be synchronized from the host on join/scene change.
5. **`PoolManager` Without Network IDs**:
   - Pools are keyed by local strings. Networked projectiles, drops (`EssenceCrystalDrop`), and enemies need network-synchronized spawn/despawn IDs.
6. **Local `PlayerProfileManager`**:
   - Automatically spawns `[Daisen PlayerProfile Manager]` on every scene and drives `EnemyHealth` adaptation and `PatamorphHive`. In multiplayer, AI adaptation must run host/server-side.
