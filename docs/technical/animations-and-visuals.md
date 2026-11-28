df# Технічний опис Анімацій та Візуалу

Документ описує анімаційні системи (`HonamiAnimationSystem`, процедурний `MotionController`, твіни) та візуальний конвеєр (URP, кастомні `ScriptableRendererFeature`, шейдери, постпроцесінг, деколі крові та VFX).

---

## 1. Анімаційна система

### `HonamiAnimationSystem` (`Assets/HonamiAnimationSystem/Runtime/`)
Замість стандартного `AnimatorController` у проєкті широко використовується власна система анімацій **Honami**:
- `HonamiAnimator` (`Core/HonamiAnimator.cs`) - базовий компонент відтворення графів станів (`HonamiController`, `HonamiState`, `HonamiTransition`), параметрів (`HonamiParameterStore`, `StringToHash`), подій (`HonamiEventMarker`) та бленд-спейсів (`HonamiBlendSpaceSolver`).
- `HonamiLinkedAnimator` (`Core/HonamiLinkedAnimator.cs`) - синхронізує ("лінкує") анімацію рук та зброї (`brain.Link(weaponAnimator)`).
- `HonamiDirector` (`Timeline/HonamiDirector.cs`) - система катсцен і таймлайнів. Має теги (наприклад, `"Cutscene"`), за якими `PauseManager.IsBlockedByDirector` блокує паузу під час катсцен, та інтегрується з `CutsceneSkipHUD`.

### Анімація зброї та ближнього бою
- `WeaponAnimator` (`Assets/Project/Scripts/Weapon/PlayerWeapons/WeaponAnimator.cs`):
  - Підписується на `BaseWeapon.OnShootEvent`, `WeaponPunch.OnPunchEvent`, `WeaponTemperature.OnOverheat` та `WeaponAim`.
  - У `LateUpdate()` передає параметри (`Velocity`, `IsAim`, `Inspection`, `Shoot`, `Punch`, `Overheat`) у `HonamiLinkedAnimator` (`brain`) або локальний `HonamiAnimator`.
  - Напряму читає `PlayerDependencies.Instance.PlayerController` (швидкість, `IsGrounded`, `IsSit`, `Slide.IsSliding`) для обчислення плавної швидкості руху рук.
- Спеціалізовані аніматори зброї: `MenderAnimator.cs`, `KaishakuninAnimation.cs`, `TiaraAnimation.cs`, `YotaAnimation.cs`, `FPSMeleeAnimator.cs`.

### Процедурні рухи (`MotionController`)
- Файл: `Assets/Project/Scripts/Services/Animation/MotionControllers/MotionController.cs`.
- У `LateUpdate()` накопичує зміщення позиції та повороту від усіх компонентів `IMotionProvider` на об'єкті та плавно застосовує їх до `targetPivot` (`SmoothDamp` для позиції, `Slerp` для повороту).
- Слухає `PlayerController.OnFullDisable` / `OnFullEnable` для призупинення.
- Реалізовані провайдери (`MotionControllers/Motions/`):
  - `IdleBreathMotion.cs` - дихання в простої.
  - `HeadbobMotion.cs` - похитування при ходьбі/бігу.
  - `WeaponStrafeMotion.cs` - нахил зброї при стрейфі.
  - `CameraLookTiltMotion.cs` - інерція при обертанні камери.
  - `JumpLandMotion.cs` - поштовх при стрибку та приземленні.
  - `SlideMotion.cs` - нахил/позиція при підкаті.
- Умови (`MotionControllers/Conditions/`): `MotionPlayerConditions`, `MotionWeaponConditions`.

### PrimeTween та допоміжні анімації середовища
- Для процедурних UI- та world-анімацій використовується `PrimeTween`.
- У `Assets/Project/Scripts/Services/Animation/` реалізовані легкі компоненти для рівня: `PositionTween`, `RotationTween`, `ScaleTween`, `GroupRotationTween`, `VolumeWeightTween`, `BlinkController`, `SwingingLamp`, `ConveyorBelt`, `CameraPathMover`.

---

## 2. Візуал, шейдери та URP-рендеринг

### Основний пайплайн та ієрархія рендерингу

Проєкт працює на **URP 17.3.0** (`Assets/Settings/Rendering/Quality/URP_Assets.asset` та `URP_Assets_Renderer.asset`, `m_RenderingMode: 2` - Deferred/Forward+ конфігурація) із використанням `RealToon` для стилізованого шейдингу персонажів і зброї.

#### 1. Ієрархія камер (Camera Stack у `CombatPlayer.prefab`)
Рендеринг кадру поділений на стек із двох камер (`WorldCamera` -> `WeaponCamera`):
1. **`WorldCamera` (`CameraType.Base`, `MainCamera`)**:
   - `near/far`: `0.01 .. 500`, `RenderShadows: true`, `Dithering: true`.
   - `CullingMask` (`57303`): рендерить світ та сутності - шари `Default` (0), `TransparentFX` (1), `Ignore Raycast` (2), `Water` (4), `Player` (6), `Enemy` (7), `InteractRaycast` (8), `PlayerFPSBody` (9), `BodyCollider` (14), `ProjectTile` (15).
   - Виключає шари рук/зброї та UI (`WeaponHand`, `UI`, `WeaponHand_VFX`, `3DUI`, `Anime_Characters`, `Anime_FPS_Hands`).
   - `VolumeLayerMask` (`577` + шар `31` у рантаймі): `Default` (0), `Player` (6), `PlayerFPSBody` (9) та глобальний `ColorGradingController` (31).
   - `ConfigCamera` (`Assets/Project/Scripts/Services/Camera/ConfigCamera.cs`) керує режимом згладжування (`None`, `FXAA`, `SMAA High`, `TAA High`) з `ConfigKeyConstant.CameraAA`.
2. **`WeaponCamera` (`CameraType.Overlay`, дочірня до `WorldCamera`)**:
   - `near/far`: `0.01 .. 150`, `RenderShadows: false`, `ClearDepth: true` (зброя не провалюється у стіни світу).
   - `CullingMask` (`2147876872`): рендерить лише `WeaponHand` (3), `WeaponHand_VFX` (18), `3DUI` (19), `Anime_FPS_Hands` (31).
   - `VolumeLayerMask` (`2147745800`): `WeaponHand` (3), `WeaponHand_VFX` (18), `Anime_FPS_Hands` (31) (включно з `WeaponVolume` та `ColorGradingController`).
   - `WeaponMirrorController` (`Assets/Project/Scripts/Services/Camera/WeaponMirrorController.cs`): підтримує віддзеркалення зброї під ліву руку через `projectionMatrix *= Scale(-1, 1, 1)` та `GL.invertCulling = true`.
   - Для `RosalinaFeature`: Overlay-камери пропускаються, якщо на них немає компонента `RosalinaOverlayCameraSupport`.

#### 2. Порядок проходів у `URP_Assets_Renderer.asset`
Усі активні `ScriptableRendererFeature` у рендерері виконуються в такій послідовності:
1. `DecalRendererFeature` - стандартні URP-деколі.
2. `RenderObjects` - додатковий прохід об'єктів за шарами.
3. `ScreenSpaceAmbientOcclusion` (SSAO).
4. `VolumetricFogRendererFeature` - об'ємний туман (`com.cqf.urpvolumetricfog`).
5. **`RosalinaFeature`** (`renderPassEvent: 450` - `BeforeRenderingTransparents`) - головний стилізаційний пайплайн (13 модулів).
6. **`RosalinaLightHaloFeature`** (`renderPassEvent: 550`) - ореоли світла.
7. **`HeatHazeFeature`** (`renderPassEvent: 550`) - теплові спотворення повітря (`Level/HeatHaze/`).
8. **`DeathEffectFeature`** (`renderPassEvent: 600`) - екранний ефект при смерті.
9. **`EnvironmentScanFeature`** (`renderPassEvent: 600`) - хвиля сканування оточення.
10. **`GlassRefractionFeature`** - заломлення скла (`Glass.shader`, `GlassSurface.cs`).

#### 3. Модулі `RosalinaFeature` (порядок застосування всередині `RosalinaPass`)
`RosalinaFeature` (`Assets/Project/Shaders/Rosalina/RosalinaFeature.cs`) спочатку будує маску освітлених/стилізованих об'єктів (`LitMask`, за замовчуванням у режимі `DrawExcludedLayers`, який інвертує виключені шари, наприклад гравця/зброю), а потім послідовно застосовує 13 модулів:
1. `PainterlyModule` (керується `QualityConfig.SetPainterlyQuality`)
2. `ColorCorrectionModule`
3. `UnlitProtectionModule`
4. `LocalAOModule` (`RosalinaLocalAO`)
5. `HeightShadowsModule`
6. `DirectionalLightModule` (`RosalinaDirectionalLighting`)
7. `CurvatureModule` (керується `QualityConfig.SetCurvatureEnable`)
8. `DepthFogModule` (`RosalinaDepthFog`)
9. `PosterizeModule` (керується `QualityConfig.SetPosterizeEnable`)
10. `OverallGradingModule`
11. `ShadowsHighlightsModule`
12. `LiminalModule` (`RosalinaLiminalLighting`, керується `QualityConfig.SetLightDiffusionQuality`)
13. `SubsurfaceBleedModule`
Інтенсивність усього `RosalinaFeature` на сцені може перевизначатися через `RosalinaSceneOverride.Instance.intensity`.

### Кольорокорекція, постпроцесінг та якість (`QualityConfig`, `ColorGradingController`)
- `QualityConfig` (`Assets/Project/Scripts/Services/Config/QualityConfig.cs`):
  - Застосовує `renderScale` (0.2..2.0), пресети тіней `ShadowPreset[]` (`Low`, `Medium`, `High` - через `UniversalRenderPipelineAsset` та reflection для внутрішніх полів soft shadows) і перемикачі модулів Rosalina.
- `ColorGradingController` (`Assets/Project/Scripts/Services/Rendering/ColorGradingController.cs`):
  - `DontDestroyOnLoad` синглтон, створює глобальний `Volume` на шарі `31` (`LookLayer`) із пріоритетом `250`.
  - Автоматично підключається до `RenderPipelineManager.beginCameraRendering`, щоб кожна камера (світ + overlay зброї) мала біт шару 31 у `UniversalAdditionalCameraData.volumeLayerMask`.
  - Перемикає `VolumeProfile` зі списку `ColorGradingCatalog` з плавним фейдом через `PrimeTween`.
- `PostProcessingSetup` (`Assets/Project/Scripts/Services/Config/PostProcessingSetup.cs`):
  - Читає `ConfigKeyConstant.MotionBlur` та керує компонентом `MotionBlur` у `Volume`.

### Ефекти бою, крові та розчинення (`Assets/Project/Scripts/Services/FX/`)
- `BloodField` / `BloodPatch` / `BloodDecalSpawner` (`FX/Blood/`): малювання постійних слідів крові на геометрії рівня від зіткнень частинок (`OnParticleCollision`).
- `BodyFXModule` / `BodyFXPlayer` / `BodyFXProfile` (`FX/Body/`): пулені партикли влучань і смерті з контролем бюджету (`CrowdParticleBudget`).
- `DissolveEffect` (`FX/DissolveEffect.cs`, `EnemyDissolve.shader`, `DissolveOverlay.shader`): шейдерне розчинення ворогів після смерті та персонажів у катсценах.
- `CharacterFillEffect.cs`, `MaterialPropertyFader.cs`, `BulletHoleHeat.cs`, `LOWHealthFX.cs`, `DistancePostFX.cs`.

---

## 3. Ієрархія файлів візуальних та медіа-асетів (`Assets/Project/`)

Для орієнтації в проєкті всі 3D-моделі, текстури, матеріали, VFX, префаби, шейдери та звуки структуровані в `Assets/Project/` таким чином:

### 3D-моделі, текстури та матеріали (`Assets/Project/3DAssets/`)
- `3DAssets/Characters/` - моделі, текстури та матеріали персонажів:
  - `MainCharacters/` - головні персонажі (включно з FPS-руками та тілом).
  - `Enemys/` - патаморфи (`Corpse`, `Infantryman`, `ArcDrone`, `LineDrone`).
  - `NPC/` - NPC (наприклад, `HumanMannequin`).
- `3DAssets/Weapons/` - моделі та текстури зброї:
  - `Pistols/`, `Rifle/`, `Shotguns/`, `Melee/`, `Mender/`, `BuildTool/`, `EmptyType/`, `VFX/`.
- `3DAssets/Environment/` - моделі оточення, текстури й матеріали локацій:
  - `Backrooms/`, `CrogisInstituteArena/`, `Hospital/`, `Office/`, `Palace/`, `Heaven/`, `Sandbox/`, `StoryMode/`, `TrainingSphere/`, `General/`.
- `3DAssets/Items/` - предмети (`EssenceCrystal/`, `TS_Crystal/`, `Empty/`).
- `3DAssets/LevelDesign/Meshes/` - базові меші для левел-дизайну.
- `3DAssets/MainMenu/Skybox/`, `3DAssets/LightMask/`, `3DAssets/Materials/Testing/`, `3DAssets/Old/`.

### 2D-графіка, UI-спрайти та логотипи (`Assets/Project/2DAssets/`)
- `2DAssets/UI/` - інтерфейсні текстури, іконки та спрайти (`Bloodstorm/`, `Builder/`, `CarletOS/`, `Crosshair/`, `Cursors/`, `Elements/`, `Enhancement/`, `Sandbox/`, `TrainingSphere/`, `Tutorial/`).
- `2DAssets/Logos/` - логотипи (`Daisen`, `DaisenCompany`, `LOYALStudio`, `LOYALPublishing`, `IDent`, `Unity`, `PrimeTween`, `Discord`, `X`, `Bluesky`).
- `2DAssets/Icon/`, `2DAssets/MiniGames/EssenciarDefence/`, `2DAssets/Puns/`, `2DAssets/ScanLines/`.

### Шрифти (`Assets/Project/Fonts/`)
- `BoldPixels/`, `Geologica/`, `JetBrainsMono/`, `NotoSerifCJK/` (`Japanese/`, `Korean/`), `Oxanium/`, `Roboto/`, `Tiny5/` (із підтеками `TextMesh/` для TMP-асетів).

### Візуальні ефекти та шейдери (`Assets/Project/VFX/` та `Shaders/`)
- `VFX/Blood/` та `VFX/Blood VFX URP/` - системи частинок крові, декалі (`Decals/`, `Enemies/`).
- `VFX/MuzzleFlash_01/`, `VFX/Overheat_01/`, `VFX/Scope_01/`, `VFX/Blindness/`, `VFX/Environment_VFX/` (`Fog_01/`, `GunShotImpact/`).
- `VFX/VFX_SharedAssets/` (`Meshes/`, `Shaders/`, `Textures/`), `VFX/VFX_Prefab_Combos/`, `VFX/WIPs/`.
- `Shaders/` - кастомні шейдери та `ScriptableRendererFeature`:
  - `Rosalina/` (`Hlsl/`, `Modules/`, `RosalinaFeature.cs`, `RosalinaLightHaloFeature.cs`)
  - `BloodField/`, `NewAndbetterSkyBoxShader/`, `UI/`, `Weapon/`
  - `DeathEffect.shader`, `DissolveOverlay.shader`, `EnemyDissolve.shader`, `EnvironmentScan.shader`, `Glass.shader`, `EdgeGlowShader.shader`, `EdgeLines_Emission.shader`, `FillColor.shadergraph`.

### Префаби, Таймлайни та Конфіги (`Prefabs/`, `Timeline/`, `ScriptableObjects/`)
- `Prefabs/`:
  - `Characters/` (`Enemies/`, `MainCharacter/`, `NPC/`)
  - `Weapons/` - готові префаби зброї гравця
  - `Services/Player/` - базові префаби гравця (`CombatPlayer.prefab`, `CasualPlayer.prefab`, `TrainingCombatPlayer.prefab`)
  - `CarletEcosystem/` (`CarletOS/`, `CarletTouch/`)
  - `Environment/` (`Arena/`, `Backrooms/`, `Crogis/`, `Hospital/`, `Office/`, `Heaven/`, `StoryMode/`, `TrainingSphere/`, `General/`, `LevelDesign/`)
  - `Items/`, `Props/`, `UI/`, `VFX/`.
- `Timeline/` - асети катсцен `HonamiDirector` (`MainMenu/Animation/`, `TS/Menu/`, `TS/Tutorial/`, `TS/Common_Exit_1/`, `TS/Common_Exit_2/`).
- `ScriptableObjects/` - дані зброї (`Player/PlayerWeapon/`), рухів (`Player/Motions/`), кольорокорекції (`Rendering/ColorGrading/`), ефектів тіла й крові (`FX/Blood/`, `FX/Body/`, `FX/BulletHoles/`, `FX/UsingScreenshake/`), UI-іконок (`UI/Input/`).

### Аудіо та озвучка (`AudioAssets/` та `Voices/`)
- `AudioAssets/Mixers/`, `AudioAssets/OST/` (`Bloodstorm/`, `HUB/`, `MainMenu/`, `TrainingSphere/`), `AudioAssets/SFX/` (`Bloodstorm/`, `CarletOS/`, `Enemies/`, `Environment/`, `Player/`, `TrainingSphere/`, `UI/`, `Weapons/`), `AudioAssets/Voices/`.
- `Voices/` - акценти, ефекти та репліки (`TrainingSphere/Tutorial01/`, `Tutorial02/`).
- Додаткові зовнішні ресурси в корені репозиторію: `Assets/SourceAssets/` (сторонні асет-паки, наприклад `QuickOutline`, `DevTex`, `Procedural Skybox`), `Assets/RealToon/`, `CustomMusic/`, `BloodstormAlbum/`.

---

## 4. Особливості для мультиплеєра

1. **Анімації віддалених гравців**:
   - `WeaponAnimator` та `MotionController` жорстко зав'язані на `PlayerDependencies.Instance.PlayerController` і призначені виключно для виду від першої особи (FPS-руки).
   - Для мережевих персонажів від третьої особи потрібен окремий драйвер анімацій, який бере синхронізовану швидкість, стан присідання/підкату/стрибка та тригери пострілу з мережевого стану гравця.
2. **Катсцени `HonamiDirector`**:
   - Блокують паузу локально. У кооперативі запуск і пропуск (`CutsceneSkipHUD`) катсцен має синхронізуватися між учасниками.
3. **Клієнтський рендеринг і VFX**:
   - `QualityConfig`, `ColorGradingController`, `PostProcessingSetup` та `Rosalina` є суто клієнтськими і не потребують мережевої синхронізації.
   - `BloodDecalSpawner` та `BodyFXModule` мають запускатися локально на кожному клієнті у відповідь на синхронізовані події влучання/смерті.
