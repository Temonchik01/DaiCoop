# Technical Description of Animations and Visuals

This document covers the animation systems (`HonamiAnimationSystem`, procedural `MotionController`, tweens), the rendering pipeline (URP, camera stack, custom `ScriptableRendererFeature`s, shaders, post-processing, blood decals, VFX), and the full visual/media asset file hierarchy.

---

## 1. Animation System

### `HonamiAnimationSystem` (`Assets/HonamiAnimationSystem/Runtime/`)
Instead of Unity's standard `AnimatorController`, the project relies heavily on the custom **Honami** animation system:
- `HonamiAnimator` (`Core/HonamiAnimator.cs`) - core state-graph player (`HonamiController`, `HonamiState`, `HonamiTransition`), parameters (`HonamiParameterStore`, `StringToHash`), events (`HonamiEventMarker`), and blend spaces (`HonamiBlendSpaceSolver`).
- `HonamiLinkedAnimator` (`Core/HonamiLinkedAnimator.cs`) - links hand and weapon animators (`brain.Link(weaponAnimator)`).
- `HonamiDirector` (`Timeline/HonamiDirector.cs`) - cutscene/timeline director. Uses tags (such as `"Cutscene"`) checked by `PauseManager.IsBlockedByDirector` and `CutsceneSkipHUD`.

### Weapon and Melee Animators
- `WeaponAnimator` (`Assets/Project/Scripts/Weapon/PlayerWeapons/WeaponAnimator.cs`):
  - Subscribes to `BaseWeapon.OnShootEvent`, `WeaponPunch.OnPunchEvent`, `WeaponTemperature.OnOverheat`, and `WeaponAim`.
  - In `LateUpdate()`, pushes `Velocity`, `IsAim`, `Inspection`, `Shoot`, `Punch`, and `Overheat` to `HonamiLinkedAnimator` (`brain`) or local `HonamiAnimator`.
  - Reads `PlayerDependencies.Instance.PlayerController` (velocity, `IsGrounded`, `IsSit`, `Slide.IsSliding`) to compute smoothed hand velocity.
- Specialized weapon animators: `MenderAnimator.cs`, `KaishakuninAnimation.cs`, `TiaraAnimation.cs`, `YotaAnimation.cs`, `FPSMeleeAnimator.cs`.

### Procedural Motion (`MotionController`)
- File: `Assets/Project/Scripts/Services/Animation/MotionControllers/MotionController.cs`.
- In `LateUpdate()`, accumulates position and rotation offsets from all `IMotionProvider` components and applies them to `targetPivot` (`SmoothDamp` for position, `Slerp` for rotation).
- Listens to `PlayerController.OnFullDisable` / `OnFullEnable` to suspend motion.
- Implemented providers (`MotionControllers/Motions/`):
  - `IdleBreathMotion.cs` - idle breathing.
  - `HeadbobMotion.cs` - walk/run headbob.
  - `WeaponStrafeMotion.cs` - weapon tilt during strafing.
  - `CameraLookTiltMotion.cs` - look inertia.
  - `JumpLandMotion.cs` - jump/landing impulse.
  - `SlideMotion.cs` - slide tilt/offset.
- Conditions (`MotionControllers/Conditions/`): `MotionPlayerConditions`, `MotionWeaponConditions`.

### PrimeTween & Environment Animations
- Procedural UI and world animations use `PrimeTween`.
- `Assets/Project/Scripts/Services/Animation/` contains lightweight level animation components: `PositionTween`, `RotationTween`, `ScaleTween`, `GroupRotationTween`, `VolumeWeightTween`, `BlinkController`, `SwingingLamp`, `ConveyorBelt`, `CameraPathMover`.

---

## 2. Visuals, Shaders, and URP Rendering Hierarchy

### Core Pipeline and Rendering Hierarchy
The project runs on **URP 17.3.0** (`Assets/Settings/Rendering/Quality/URP_Assets.asset` and `URP_Assets_Renderer.asset`, `m_RenderingMode: 2`) with `RealToon` for stylized character/weapon shading.

#### 1. Camera Hierarchy (Camera Stack in `CombatPlayer.prefab`)
Frame rendering is split into a two-camera stack (`WorldCamera` -> `WeaponCamera`):
1. **`WorldCamera` (`CameraType.Base`, `MainCamera`)**:
   - `near/far`: `0.01 .. 500`, `RenderShadows: true`, `Dithering: true`.
   - `CullingMask` (`57303`): renders world and entities - layers `Default` (0), `TransparentFX` (1), `Ignore Raycast` (2), `Water` (4), `Player` (6), `Enemy` (7), `InteractRaycast` (8), `PlayerFPSBody` (9), `BodyCollider` (14), `ProjectTile` (15).
   - Excludes hand/weapon and UI layers (`WeaponHand`, `UI`, `WeaponHand_VFX`, `3DUI`, `Anime_Characters`, `Anime_FPS_Hands`).
   - `VolumeLayerMask` (`577` + layer `31` at runtime): `Default` (0), `Player` (6), `PlayerFPSBody` (9), and global `ColorGradingController` (31).
   - `ConfigCamera` (`Assets/Project/Scripts/Services/Camera/ConfigCamera.cs`) configures AA (`None`, `FXAA`, `SMAA High`, `TAA High`) via `ConfigKeyConstant.CameraAA`.
2. **`WeaponCamera` (`CameraType.Overlay`, child of `WorldCamera`)**:
   - `near/far`: `0.01 .. 150`, `RenderShadows: false`, `ClearDepth: true` (prevents weapon clipping into world geometry).
   - `CullingMask` (`2147876872`): renders only `WeaponHand` (3), `WeaponHand_VFX` (18), `3DUI` (19), `Anime_FPS_Hands` (31).
   - `VolumeLayerMask` (`2147745800`): `WeaponHand` (3), `WeaponHand_VFX` (18), `Anime_FPS_Hands` (31) (including `WeaponVolume` and `ColorGradingController`).
   - `WeaponMirrorController` (`Assets/Project/Scripts/Services/Camera/WeaponMirrorController.cs`): mirrors weapons for left-handed mode via `projectionMatrix *= Scale(-1, 1, 1)` and `GL.invertCulling = true`.
   - For `RosalinaFeature`: Overlay cameras are skipped unless they have `RosalinaOverlayCameraSupport`.

#### 2. `ScriptableRendererFeature` Execution Order in `URP_Assets_Renderer.asset`
Active renderer features execute in the following order:
1. `DecalRendererFeature` - standard URP decals.
2. `RenderObjects` - layer-filtered object pass.
3. `ScreenSpaceAmbientOcclusion` (SSAO).
4. `VolumetricFogRendererFeature` - volumetric fog (`com.cqf.urpvolumetricfog`).
5. **`RosalinaFeature`** (`renderPassEvent: 450` - `BeforeRenderingTransparents`) - main stylization pipeline (13 modules).
6. **`RosalinaLightHaloFeature`** (`renderPassEvent: 550`) - light halos.
7. **`HeatHazeFeature`** (`renderPassEvent: 550`) - heat distortion (`Level/HeatHaze/`).
8. **`DeathEffectFeature`** (`renderPassEvent: 600`) - death screen effect.
9. **`EnvironmentScanFeature`** (`renderPassEvent: 600`) - environment scan wave.
10. **`GlassRefractionFeature`** - glass refraction (`Glass.shader`, `GlassSurface.cs`).

#### 3. `RosalinaFeature` Internal Module Order (`RosalinaPass`)
`RosalinaFeature` (`Assets/Project/Shaders/Rosalina/RosalinaFeature.cs`) builds a stylization mask (`LitMask`, defaulting to `DrawExcludedLayers`, which inverts excluded layers such as player/weapon), then applies 13 modules in sequence:
1. `PainterlyModule` (controlled by `QualityConfig.SetPainterlyQuality`)
2. `ColorCorrectionModule`
3. `UnlitProtectionModule`
4. `LocalAOModule` (`RosalinaLocalAO`)
5. `HeightShadowsModule`
6. `DirectionalLightModule` (`RosalinaDirectionalLighting`)
7. `CurvatureModule` (controlled by `QualityConfig.SetCurvatureEnable`)
8. `DepthFogModule` (`RosalinaDepthFog`)
9. `PosterizeModule` (controlled by `QualityConfig.SetPosterizeEnable`)
10. `OverallGradingModule`
11. `ShadowsHighlightsModule`
12. `LiminalModule` (`RosalinaLiminalLighting`, controlled by `QualityConfig.SetLightDiffusionQuality`)
13. `SubsurfaceBleedModule`
Scene-wide `RosalinaFeature` intensity can be overridden via `RosalinaSceneOverride.Instance.intensity`.

### Color Grading, Post-Processing, and Quality (`QualityConfig`, `ColorGradingController`)
- `QualityConfig` (`Assets/Project/Scripts/Services/Config/QualityConfig.cs`):
  - Applies `renderScale` (0.2..2.0), `ShadowPreset[]` (`Low`, `Medium`, `High` via `UniversalRenderPipelineAsset` + reflection for internal soft shadow properties), and Rosalina module overrides.
- `ColorGradingController` (`Assets/Project/Scripts/Services/Rendering/ColorGradingController.cs`):
  - `DontDestroyOnLoad` singleton creating a global `Volume` on layer `31` (`LookLayer`) with priority `250`.
  - Hooks `RenderPipelineManager.beginCameraRendering` so every camera (world and weapon overlay) includes layer bit 31 in `UniversalAdditionalCameraData.volumeLayerMask`.
  - Crossfades `VolumeProfile` presets from `ColorGradingCatalog` using `PrimeTween`.
- `PostProcessingSetup` (`Assets/Project/Scripts/Services/Config/PostProcessingSetup.cs`):
  - Reads `ConfigKeyConstant.MotionBlur` and toggles/configures `MotionBlur`.

### Combat FX, Blood, and Dissolve (`Assets/Project/Scripts/Services/FX/`)
- `BloodField` / `BloodPatch` / `BloodDecalSpawner` (`FX/Blood/`): paints persistent blood decals onto level geometry from `OnParticleCollision`.
- `BodyFXModule` / `BodyFXPlayer` / `BodyFXProfile` (`FX/Body/`): pooled hit/death particles bounded by `CrowdParticleBudget`.
- `DissolveEffect` (`FX/DissolveEffect.cs`, `EnemyDissolve.shader`, `DissolveOverlay.shader`): shader dissolve on enemy deaths and cutscenes.
- `CharacterFillEffect.cs`, `MaterialPropertyFader.cs`, `BulletHoleHeat.cs`, `LOWHealthFX.cs`, `DistancePostFX.cs`.

---

## 3. Visual and Media Asset File Hierarchy (`Assets/Project/`)

All 3D models, textures, materials, VFX, prefabs, shaders, and audio assets are organized under `Assets/Project/` as follows:

### 3D Models, Textures, and Materials (`Assets/Project/3DAssets/`)
- `3DAssets/Characters/` - character models, textures, and materials:
  - `MainCharacters/` - main characters (including FPS hands and body).
  - `Enemys/` - Patamorphs (`Corpse`, `Infantryman`, `ArcDrone`, `LineDrone`).
  - `NPC/` - NPCs (e.g., `HumanMannequin`).
- `3DAssets/Weapons/` - weapon models and textures:
  - `Pistols/`, `Rifle/`, `Shotguns/`, `Melee/`, `Mender/`, `BuildTool/`, `EmptyType/`, `VFX/`.
- `3DAssets/Environment/` - environment models, textures, and materials:
  - `Backrooms/`, `CrogisInstituteArena/`, `Hospital/`, `Office/`, `Palace/`, `Heaven/`, `Sandbox/`, `StoryMode/`, `TrainingSphere/`, `General/`.
- `3DAssets/Items/` - item models (`EssenceCrystal/`, `TS_Crystal/`, `Empty/`).
- `3DAssets/LevelDesign/Meshes/` - level design blockout/modular meshes.
- `3DAssets/MainMenu/Skybox/`, `3DAssets/LightMask/`, `3DAssets/Materials/Testing/`, `3DAssets/Old/`.

### 2D Graphics, UI Sprites, and Logos (`Assets/Project/2DAssets/`)
- `2DAssets/UI/` - UI textures, icons, and sprites (`Bloodstorm/`, `Builder/`, `CarletOS/`, `Crosshair/`, `Cursors/`, `Elements/`, `Enhancement/`, `Sandbox/`, `TrainingSphere/`, `Tutorial/`).
- `2DAssets/Logos/` - logos (`Daisen`, `DaisenCompany`, `LOYALStudio`, `LOYALPublishing`, `IDent`, `Unity`, `PrimeTween`, `Discord`, `X`, `Bluesky`).
- `2DAssets/Icon/`, `2DAssets/MiniGames/EssenciarDefence/`, `2DAssets/Puns/`, `2DAssets/ScanLines/`.

### Fonts (`Assets/Project/Fonts/`)
- `BoldPixels/`, `Geologica/`, `JetBrainsMono/`, `NotoSerifCJK/` (`Japanese/`, `Korean/`), `Oxanium/`, `Roboto/`, `Tiny5/` (with `TextMesh/` subfolders for TMP font assets).

### VFX and Shaders (`Assets/Project/VFX/` and `Shaders/`)
- `VFX/Blood/` and `VFX/Blood VFX URP/` - blood particle systems and decals (`Decals/`, `Enemies/`).
- `VFX/MuzzleFlash_01/`, `VFX/Overheat_01/`, `VFX/Scope_01/`, `VFX/Blindness/`, `VFX/Environment_VFX/` (`Fog_01/`, `GunShotImpact/`).
- `VFX/VFX_SharedAssets/` (`Meshes/`, `Shaders/`, `Textures/`), `VFX/VFX_Prefab_Combos/`, `VFX/WIPs/`.
- `Shaders/` - custom shaders and `ScriptableRendererFeature`s:
  - `Rosalina/` (`Hlsl/`, `Modules/`, `RosalinaFeature.cs`, `RosalinaLightHaloFeature.cs`)
  - `BloodField/`, `NewAndbetterSkyBoxShader/`, `UI/`, `Weapon/`
  - `DeathEffect.shader`, `DissolveOverlay.shader`, `EnemyDissolve.shader`, `EnvironmentScan.shader`, `Glass.shader`, `EdgeGlowShader.shader`, `EdgeLines_Emission.shader`, `FillColor.shadergraph`.

### Prefabs, Timelines, and Configs (`Prefabs/`, `Timeline/`, `ScriptableObjects/`)
- `Prefabs/`:
  - `Characters/` (`Enemies/`, `MainCharacter/`, `NPC/`)
  - `Weapons/` - player weapon prefabs
  - `Services/Player/` - player rig prefabs (`CombatPlayer.prefab`, `CasualPlayer.prefab`, `TrainingCombatPlayer.prefab`)
  - `CarletEcosystem/` (`CarletOS/`, `CarletTouch/`)
  - `Environment/` (`Arena/`, `Backrooms/`, `Crogis/`, `Hospital/`, `Office/`, `Heaven/`, `StoryMode/`, `TrainingSphere/`, `General/`, `LevelDesign/`)
  - `Items/`, `Props/`, `UI/`, `VFX/`.
- `Timeline/` - `HonamiDirector` cutscene assets (`MainMenu/Animation/`, `TS/Menu/`, `TS/Tutorial/`, `TS/Common_Exit_1/`, `TS/Common_Exit_2/`).
- `ScriptableObjects/` - weapon data (`Player/PlayerWeapon/`), motions (`Player/Motions/`), color grading (`Rendering/ColorGrading/`), body/blood FX (`FX/Blood/`, `FX/Body/`, `FX/BulletHoles/`, `FX/UsingScreenshake/`), input icons (`UI/Input/`).

### Audio and Voices (`AudioAssets/` and `Voices/`)
- `AudioAssets/Mixers/`, `AudioAssets/OST/` (`Bloodstorm/`, `HUB/`, `MainMenu/`, `TrainingSphere/`), `AudioAssets/SFX/` (`Bloodstorm/`, `CarletOS/`, `Enemies/`, `Environment/`, `Player/`, `TrainingSphere/`, `UI/`, `Weapons/`), `AudioAssets/Voices/`.
- `Voices/` - accents, effects, and voice lines (`TrainingSphere/Tutorial01/`, `Tutorial02/`).
- Additional root folders: `Assets/SourceAssets/` (third-party asset packs such as `QuickOutline`, `DevTex`, `Procedural Skybox`), `Assets/RealToon/`, `CustomMusic/`, `BloodstormAlbum/`.

---

## 4. Multiplayer Considerations

1. **Remote Player Animations**:
   - `WeaponAnimator` and `MotionController` are tightly coupled to `PlayerDependencies.Instance.PlayerController` and are built strictly for first-person FPS hands.
   - Networked third-person player avatars need a separate animation driver fed by replicated velocity, crouch/slide/jump states, and fire triggers.
2. **`HonamiDirector` Cutscenes**:
   - Cutscenes block pause locally. In co-op, cutscene playback and skipping (`CutsceneSkipHUD`) should be synchronized across players.
3. **Client-Side Rendering & VFX**:
   - `QualityConfig`, `ColorGradingController`, `PostProcessingSetup`, and `Rosalina` are purely client-side.
   - `BloodDecalSpawner` and `BodyFXModule` should trigger locally on each client in response to replicated hit/death events.
