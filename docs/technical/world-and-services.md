# Technical Description of World Systems, Audio, Dialogues, and Services

This document covers all remaining world, gameplay, audio, and platform systems in **Daisen**: checkpoints, missions/objectives, statistics, shop and world items, dialogues and NPCs, building (`BuilderTool`), destruction, gravity zones, water physics, audio/music, photo mode, chat, and Rich Presence.

---

## 1. Checkpoint System (`CheckpointSystem`)

- Files: `Assets/Project/Scripts/Services/Checkpoint/` (`CheckpointSystem.cs`, `Checkpoint.cs`, `CheckpointCaller.cs`, `ICheckpointState.cs`).
- Scene singleton `CheckpointSystem.Instance`.
- Components implementing `ICheckpointState` (`CaptureCheckpointState()`, `RestoreCheckpointState()`) register via `CheckpointSystem.RegisterState(this)` (including `PlayerHealth`, `HealController`, `WeaponInventory`).
- `SetCheckpoint(Checkpoint)` or `SaveCurrentPlayerPose()` stores player pose and invokes `CaptureCheckpointState()` on all registered states.
- `Load()`: if a checkpoint exists, moves the player, restores all `ICheckpointState` instances, and calls `RevivePlayer()`; otherwise restarts the scene via `SceneLoader`.
- **Multiplayer**: designed for a single player (`ResolvePlayerTransform()`, `MovePlayer()`). Co-op mods must store session checkpoints and teleport/revive all players.

---

## 2. Objectives, Missions, and Statistics

### Objectives & Missions (`Managers/Objective/`, `Level/Missions/`)
- `ObjectiveManager` (`Managers/Objective/ObjectiveManager.cs`), `ObjectiveData`, `ObjectiveTask`, `ObjectiveLinker`, `TimelineObjectiveTaskModule` - manage active level tasks and drive `ObjectiveHUD`.
- `Level/Missions/`: `MissionLevel.cs`, `LevelTimer.cs`, `ProgressTask.cs`, `ProgressTaskInteract.cs`, `DataDownloadScreen.cs` - hold/progress download and mission task logic.

### Statistics & Grading (`Services/Statistics/`)
- `StatisticsSession` (`StatisticsSession.cs`) manages `StatisticsModule` components:
  - `TimeStatisticsModule` (time)
  - `KillsStatisticsModule` (kills)
  - `DeathsStatisticsModule` (deaths)
  - `GradeStatisticsModule` (12-point grading using `StatisticsGradeCriterion`, used in Training Sphere).
- Results persist to `StatisticsRecord` / `StatisticsSaveData`.

---

## 3. Currency, Shop, and World Items (`Level/Base/`, `Level/Events/`)

### Currency & Shop (`Level/Base/`)
- `CurrencySystem` (`Currency/CurrencySystem.cs`) - static currency balance for Bloodstorm HUB.
- `ShopManager` (`Shoop/ShopManager.cs`) - shop singleton persisting purchased `ShopItem` entries via `ShopSave`.
- `WeaponShopManager`, `WeaponEquipManager`, `WeaponShopStatic`, `WeaponSlotsSave` - hub weapon purchasing and equipping.

### World Items & Interactions (`Level/Base/`, `Level/Events/`)
- `DroppedItemInteract`, `DroppedItemTrigger`, `InteractEvent` - base interactables for `InteractRaycast`.
- `ProprsHealth`, `PropsDeathModule` - destructible props with health.
- `WeaponItemInteract` (`Events/Items/WeaponItemInteract.cs`) - world weapon pickups.
- `HealItem`, `PickupEssenceCrystal` (`Events/Items/PickupEssenceCrystal.cs`) - essence crystals that home toward the player within `HealController.PickupRadius` and add `HealCount`.
- `Lootbox` (`Events/Props/Lootbox.cs`) - drop containers.
- `LookTrigger`, `TeleportByTrigger`, `EventOnWeaponOverheat` - look, teleport, and weapon overheat triggers.

---

## 4. Dialogues and Friendly NPCs (`DialogueSystem/`, `NPC/`)

### Dialogue System (`DialogueSystem/`)
- `DialogueManager` (`DialogueManager.cs`) - scene singleton holding the active `DialogueData` (`SetDialogue`, `ClearDialogue`, `GetMessage`).
- `DialogueBox` (`DialogueBox.cs`), `DialogueNPC` (`DialogueNPC.cs`), `RandomDialogueData`.
- Tag parsing and lip-sync (`DialogueSystem/Modules/`): `DialogueInlineTagParser`, `DialogueModuleInterpolator`, `MimicModule` + `DialogueVowelClassifier` (automatic vowel-driven facial mimicry).

### NPCs (`NPC/`)
- `NpcBase` (`NpcBase.cs`), `NpcCrowd` (`NpcCrowd.cs`), `NpcPace` (`NpcPace.cs`).
- Behaviours & Brain (`NPC/Behaviours/`, `NPC/Brain/`, `NPC/Body/`):
  - `NpcAction`, `NpcActionExecutor`, `NpcFacts`, `NpcGoal`, `NpcSensor`, `NpcForcedMoveNeed`.
  - Behaviours: `NpcIdleBehaviour`, `NpcWanderBehaviour`, `NpcForcedMoveBehaviour`.
  - Navigation: `NpcNavigation`, `NpcBody`.
- NPC Cutscenes (`NPC/Cutscene/`): `NpcCutsceneDirector`, `NpcCutsceneBeat`, `NpcCutsceneModule`, `NpcCutsceneMoveModule`, `NpcCutsceneWaypoint`.

---

## 5. Building, Destruction, Physics, and Triggers (`Level/`, `Triggers/`, `Services/WaterPhysics/`)

### Building System (`Level/Builder/`)
- `BuilderTool` (`Assets/Project/Scripts/Level/Builder/BuilderTool.cs` : `BaseWeapon`) - Sandbox building tool (`CanBeAutoSwapped => false`).
- Supports `BuilderToolState` modes (spawning, deleting, face extrusion), grid snapping (`gridSize`, `enableSnapping`, `snapRotation`), hologram preview (`hologramMaterial`), and `EditableBlock` editing.
- UI & Data: `BuilderToolUI`, `BuilderObjectMenu`, `BuildCategoryData`, `BuildObjectData`.

### Destruction (`Level/Destruction/`)
- `Destructible` + `DestructibleFragment` - breaks objects into physics fragments.
- `GlassDestruction` + `GlassShard` (`Destruction/Glass/`) - procedural/baked glass shattering.

### Gravity Zones, Water, and Terrain
- `GravityZone`, `GravityZonePoltergeistModule`, `ZeroGravityRigidbody` (`Level/GravityZones/`) - altered/zero-gravity volumes.
- `Fluid`, `BaseFluidInteractor`, `BasicFluidInteractor`, `ComplexFluidInteractor`, `BoatController` (`Services/WaterPhysics/`) - buoyancy and fluid physics; `WaterReflectionProjector` (`Level/WaterReflection/`).
- `QuadTerrainManager`, `QuadTerrainData`, `QuadTerrainPressModule` (`Level/QuadTerrain/`) - dynamic/procedural terrain.
- `EnvironmentScanTrigger` (`Level/EnvironmentScan/`) - triggers the scan wave (`EnvironmentScanFeature`).

### Triggers & Physics Cutscenes (`Triggers/`, `Services/PhysicsAttachment/`)
- `DamageArea` (`Triggers/Health/DamageArea.cs`), `ExplosionDamage`, `MechanicalHazard`, `SlowFallZoneTrigger`, `PlayerZoneTrigger`, `EventOnTrigger`, `TransformChangerOnStay`.
- `PhysicsCatsceneDirector`, `PhysicsCatsceneHingeModule`, `PhysicsCatsceneRigidbodyModule`, `PhysicsCatsceneVariance` (`Triggers/PhysicsCatscene/`) - scripted physics destruction/collapse sequences.
- `PhysicsHingeAttachment` (`Services/PhysicsAttachment/`).

---

## 6. Audio and Dynamic Music (`Services/Audio/`)

- **`AudioManager`** (`Managers/AudioManager.cs`) and **`BaseSFX`** (`Services/Audio/BaseSFX.cs`) - core SFX playback with `ISfxModule` extensions and mixer routing (`AudioAssets/Mixers`).
- **`MusicSystem`** (`Services/Audio/Music/MusicSystem.cs`):
  - Scene singleton managing pooled `AudioSource` and `Playback` instances with `PrimeTween` crossfades (`crossfadeDuration = 2f`) and track part switching (`Part` - e.g., calm vs combat layers).
  - Supports `MusicPlaylist`, `MusicTrack`, combat reactivity (`MusicEnemyZone`, `MusicProgressEnemyZone`, `MusicProgressTask`), `MusicCheckpoint`, and `TimelineMusicModule`.
  - Spatial/effect filters: `MusicBoxRaycast`, `MusicDistortion`, `MusicMuffle`, `MusicEffectBox`.
- **Specialized SFX**:
  - Player: `Footstep`, `FootstepSensor`, `JumpAndLandingSFX`, `SlideSFX`, `UseAidSFX`, `CollectEssenceCrystal`, `LandEssenceCrystal`, `DropHeadphonesEffect` + `HeadphonesCollisionHandler`.
  - Weapons: `WeaponSFX`, `WeaponOverheatSFX`, `KaishakuninSFX`.
  - Enemies: `ArcDroneSFX`, `LineDroneSFX`, `CorpseSFX`, `EnemyHealthSFX`.
  - Hub/Ambient: `HubMusicManager`, `AmbiantOST`, `BackgroundMusic`.

---

## 7. Photo Mode (`PhotoMode/`)

- `PhotoModeManager` (`PhotoMode/Core/PhotoModeManager.cs`) - scene singleton managing photo mode entry/exit, tabs (`PhotoModeTab`), UI hiding, and world simulation toggle.
- Components:
  - `FreeCamera` (`Camera/FreeCamera.cs`), `CameraSnapController`.
  - `PhotoModePostProcess` (`PostProcess/PhotoModePostProcess.cs`).
  - `CameraPathRecorder`, `CameraPathPlayer`, `CameraPathSerializer` (`Recording/`) - camera path recording and playback.
  - `ScreenshotCapture` (`Capture/`), `VideoFrameCapture` + `FFmpegEncoder` (`VideoExport/`) - screenshot and video export.
  - `DisableInPhotoMode` - hides HUD/hands during capture.

---

## 8. Chat, Rich Presence, and Steamworks (`Services/Chat/`, `Services/Presence/`, `Services/Steamworks/`)

- **`ChatService`** (`Services/Chat/ChatService.cs`):
  - `DontDestroyOnLoad` singleton backed by `SteamChatProvider` (`IChatProvider`).
  - Exposes `Acquire`, `Connect(ChatRoomRequest)`, and `Release` with automatic reconnect (`ReconnectDelaySeconds = 10f`). Ready for modders to reuse for Steam lobby chat.
- **`PresenceService`** (`Services/Presence/PresenceService.cs`):
  - `DontDestroyOnLoad` singleton (`IConfigurable`).
  - Supports `DiscordPresenceProvider` (`com.discord.game-sdk`) and `SteamPresenceProvider` (`com.rlabrecque.steamworks.net`).
  - Activity sources (`Presence/Sources/`): `BloodstormPresenceSource`, `TrainingSpherePresenceSource`, `StaticPresenceSource`.
- **`SteamAvatarCache`** (`Services/Steamworks/SteamAvatarCache.cs`) - caches Steam user avatars.

---

## 9. Multiplayer Considerations

1. **Reusable Chat & Presence**: `ChatService` (`SteamChatProvider`) and `PresenceService` already run as `DontDestroyOnLoad` services behind `IChatProvider` / `IPresenceProvider`.
2. **`BuilderTool` & Destruction (`Destructible`, `GlassDestruction`)**: `EditableBlock` placement/extrusion and prop/glass destruction (`ProprsHealth`) must be network-synchronized.
3. **Essence Crystals (`PickupEssenceCrystal`) & World Drops**: spawning and pickup of crystals and `WeaponItemInteract` items must be host-authoritative to prevent duplication.
4. **`PhotoModeManager` & `DialogueManager`**: photo mode in multiplayer must not pause `Time.timeScale = 0`, and story/NPC dialogues should either run locally or sync host triggers.
