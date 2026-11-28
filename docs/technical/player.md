# Технічний опис системи Player та Зброї

Документ описує архітектуру гравця, фізику руху, камеру, здоров'я, лікування, ближній бій, інвентар та систему зброї у проєкті **Daisen**.

---

## 1. Центральний хаб залежностей (`PlayerDependencies`)

- Файл: `Assets/Project/Scripts/Player/PlayerDependencies.cs` (`Daisen.Player.PlayerDependencies`).
- Синглтон `PlayerDependencies.Instance` агрегує посилання на всі ключові компоненти та `ScriptableObject`-конфіги гравця:
  - **Дані**: `PlayerPhysicsData`, `PlayerMovementData`, `PlayerJumpData`, `PlayerSlideData`, `PlayerCameraData`.
  - **Компоненти**: `PlayerController`, `PlayerHealth`, `Slide`, `Crouch`, `PlayerJump`, `RailGrinder`, `FPSCamera`, `DynamicFOV`, `WeaponInventory`, `ItemInventory`, `InteractRaycast`, `TargetDetector`, `HealController`, `EntityAIDataHandler`.
  - **UI**: `GameObject[] hudElements`.
- Властивість `IsPlayerLocked`: повертає `true`, якщо `PlayerController` вимкнений, заблокований (`IsBlockMovement`, `IsFullyDisabled`, `!AreModulesEnabled`) або `FPSCamera.IsRotationLocked == true`.

---

## 2. Рух та модулі гравця (`PlayerController`)

- Файл: `Assets/Project/Scripts/Player/PlayerController.cs` (`Daisen.Player.PlayerController` : `MonoBehaviour, IPausable, IConfigurable`).
- Базується на `UnityEngine.CharacterController` (не `Rigidbody`).
- Підтримує підключення модулів через інтерфейс `IPlayerModule` (`Initialize(PlayerController)`, `SetEnabled(bool)`, `OnUpdate(float)`) та слухачів стану `IPlayerStateListener`.
- Механізм блокувань і модифікаторів через об'єкти-ключі (`object blocker`):
  - `_movementBlockers` (`AddBlocker` / `RemoveBlocker`) - блокує рух.
  - `_runBlockers` - блокує біг.
  - `_speedCutLocks`, `_speedMultiplierLocks`, `_gravityScaleLocks` - словники модифікаторів швидкості та гравітації.
- Фізика та стани:
  - Перевірка землі (`groundCheck`, `coyoteTime`) та стелі (`ceilingCheck`, `ceilingBumpForce`).
  - Інерція у повітрі (`airAcceleration`, `airMaxSpeed`, `airDirectionChangeMultiplier`), тертя при приземленні (`landingFriction`, `landingFrictionTime`), прискорення при стрибку (`jumpAcceleration`).
  - Події: `OnStartWalk`, `OnStartRun`, `OnCancleWalk`, `OnWalking`, `OnRunning`, `OnJump`, `OnLanding`, `OnFullDisable`, `OnFullEnable`.

### Основні модулі руху та взаємодії
- `PlayerJump` (`Assets/Project/Scripts/Player/PlayerJump.cs`): обчислює `_jumpVelocity = Mathf.Sqrt(JumpForce * -2f * GravityForce)`, перевіряє `InputManager.Instance.Player.Jump` та `CanJump()`.
- `Slide` (`Assets/Project/Scripts/Player/Slide.cs`): підкат із кривою сповільнення (`slideDecelerationCurve`), `SphereCast`-перевіркою перешкод (`slideObstacleLayerMask`), детектором застрягання (`stuckThreshold`, `stuckTimeLimit`) та інтеграцією з `Crouch` та `SlideStamina`.
- `Crouch` (`Assets/Project/Scripts/Player/Crouch.cs`): зміна висоти `CharacterController` і позиції камери.
- `RailGrinder` (`Assets/Project/Scripts/Player/RailGrinder.cs`): ковзання по сплайнах/рейках (`IsGrinding` вимикає стандартний рух у `PlayerController.Update`).
- `MovingPlatformRider` (`Assets/Project/Scripts/Player/MovingPlatformRider.cs`): перенесення гравця рухомими платформами (`IMovingPlatform`).
- `PlayerFlyMode` (`Assets/Project/Scripts/Player/PlayerFlyMode.cs`) та `PlayerZeroGravityMode` (`Assets/Project/Scripts/Player/PlayerZeroGravityMode.cs`): спеціальні режими пересування (включно з Sandbox FlyMode).

---

## 3. Камера та руки від першої особи

- `FPSCamera` (`Assets/Project/Scripts/Player/FPSCamera.cs` : `MonoBehaviour, IPausable, IConfigurable`):
  - Обертає тіло гравця по Y (`_yRotation`) та `head` по X (`_xRotation`, обмежено `minVerticalAngle..maxVerticalAngle`).
  - Використовує `Time.unscaledDeltaTime`, підтримує `ICameraModule` (`AddModule`, `RemoveModule`, `GetModule<T>`).
  - Має згладжування (`SmoothDamp`), нахил голови при погляді вгору/вниз (`UpdateTiltOffset`), вертикальну віддачу (`Kick`), фокус на цілі (`SetFocus(Transform)` / `ResetFocus()`) та блокувальники обертання (`_rotationBlockers`).
- Допоміжні модулі камери та рук:
  - `CameraZoom` (`Assets/Project/Scripts/Player/CameraZoom.cs`), `CameraAimAssist` (`Assets/Project/Scripts/Player/CameraAimAssist.cs`), `DynamicFOV` (`Assets/Project/Scripts/Services/Camera/DynamicFOV.cs`), `CameraShake` (`Assets/Project/Scripts/Services/Camera/CameraShake.cs`).
  - `FPSHandManager` (`Assets/Project/Scripts/Player/FPSHandManager.cs`): керує кріпленням зброї (`AttachWeapon`), модулями `IFPSHandModule` (`FPSHandRunModule`, `FPSHandSlideModule`, `FPSHandAimModule`, `FPSHandMenderModule`, `FPSHandMeleeKillScoreModule`).
  - `FirstPersonBodyController` (`Assets/Project/Scripts/Player/FirstPersonBodyController.cs`): синхронізація видимого тіла від першої особи (`PlayerFPSBody`).

---

## 4. Здоров'я, система Last Shoot та лікування

### `Health` та `PlayerHealth`
- Базовий клас `Health` (`Assets/Project/Scripts/Services/Health/Health.cs`):
  - Параметри: `maximumHealth`, `currentHealth`, `cryticalHealth`, `minimalToDie`, `cooldownHeal`, `cooldownDamage`, `godMode`.
  - Методи: `Damage(...)`, `Heal(...)`, `ForceHeal(...)`, `BlockDie()`, `BlockDamage()`, `BlockDamageFrames(int)`, `BlockDamageTemporary(float)`, `AddDamageMultiplier(float)`.
  - Реєструється у `HealthManager.Instance`.
- `PlayerHealth` (`Assets/Project/Scripts/Player/PlayerHealth.cs` : `Health, ICheckpointState`):
  - **OneLastShoot**: при отриманні смертельного/критичного урону (`CurrentHealth <= 4 && !_isBlockedLastShoot`) активується режим `isInLastShoot` на `lastShootDuration` (2с): HP фіксується на `3`, смерть тимчасово блокується (`BlockDie()`), швидкість збільшується (`lastShootSpeedMultiplier = 1.1f`). Якщо за цей час гравець не лікується, блок знімається.
  - **Смерть (`OnDie`)**: вимикає `PlayerController`, `CharacterController`, `Slide`, `PlayerJump`, `FPSCamera`, `EntityAIDataHandler`, поточну зброю, блокує паузу та записує `GameDataGameOver.LastSceneAlive`.
  - **Відродження (`ResetDeathState`)**: відновлює стан, додає `reviveBonusHealth` (якщо HP нижче порогу), викликає `OnReviveEvent`.

### `HealController`
- Файл: `Assets/Project/Scripts/Player/HealController.cs` (`Daisen.Player.HealController` : `MonoBehaviour, IPausable, ICheckpointState`).
- Накопичує заряд лікування (`healCount`, до `maxHeal = 100`) з підібраних кристалів есенції (`PickupEssenceCrystal` у радіусі `PickupRadius`).
- При натисканні `InputManager.Instance.Player.Heal` запускає анімацію/процес лікування (`OnStartHealing`), після чого `Heal()` відновлює HP, обнуляє `healCount` і при досягненні `euphoriaHealthRatio` (0.99) активує **Heal Euphoria** (тимчасове прискорення руху).

---

## 5. Ближній бій та парирування

- `FPSMeleeManager` (`Assets/Project/Scripts/Player/FPSMeleeManager.cs` : `IPlayerModule`):
  - Використовує `AreaRaycastShoot` для свіпу атаки протягом `_data.AttackActiveDuration` (`FPSMeleeSO`).
  - При влучанні у `IHitableDamage` (`BodyHealth`) або `ProprsHealth` завдає урону, вмикає `EnemyAdaptationData.IsMeleeHit`, штовхає `Rigidbody` цілі, викликає `IMeleeHitHandler.OnMeleeHit()`, відштовхує/підкидає гравця (`ApplyRecoil`), запускає `CameraShake` та `TimeManager.SlowDownTime` (hit-stop).
- Парирування (`Assets/Project/Scripts/Services/Parry/`):
  - Інтерфейси `IParryable`, `IBeamParryHandler`, компоненти `ParryableBeam`, `ReflectedBeam`, `WeaponMeleeParryModule` (`Assets/Project/Scripts/Weapon/WeaponMeleeParryModule.cs`).

---

## 6. Інвентар та система зброї

### `WeaponInventory`
- Файл: `Assets/Project/Scripts/Inventory/WeaponInventory.cs` (`Daisen.Weapon.WeaponInventory`).
- Зберігає масив слотів `BaseWeapon[] weaponList` (розмір за замовчуванням 3) та `defaultBaseWeaponOnStart`.
- Підтримує профілі (`InventoryProfile`, `GetProfile()`, `LoadProfile()`), перемикання клавішами `1..3`, колесом миші та швидке перемикання (`QuickSwap`).
- Події: `OnChangeWeaponEvent`, `OnCurrentWeaponShoot`, `OnInventoryCleared`, `OnInventoryUpdated`, `OnPickupWeapon`.

### `BaseWeapon` та модульна архітектура
- Файл: `Assets/Project/Scripts/Weapon/BaseWeapon.cs` (`Daisen.Weapon.BaseWeapon` : `MonoBehaviour, IPausable`).
- Конфігурується через `WeaponSo` (`WeaponWithTemperatureSO` для зброї з нагрівом).
- Має черги/буферизацію пострілу (`_pendingShotTime`), підтримку черг (`shotsPerBurst`, `burstDelay`), QuickDraw-бонус до урону (`IsQuickDrawActive`) та систему блокувальників (`_blockers`).
- Всі додаткові механіки реалізовані через інтерфейси модулів (`IWeaponModule`, `IShootModule`, `ISingleShootModule`, `IPressingShootModule`, `IHideModule`, `ITakeModule`, `IBlockModule`, `IUnblockModule`), які збираються у `Awake()` через `GetComponentsInChildren<IWeaponModule>(true)`:
  - `WeaponTemperature` / `WeaponTemperatureFX` / `WeaponTemperatureMeleeBoost`
  - `WeaponAim` (`IAiming`)
  - `WeaponRecoilModule` (`RecoilSO`, `FPSRecoilManager`)
  - `WeaponMeleeModule`, `WeaponMeleeParryModule`
  - `WeaponKnockback`, `PropKnockbackOnHit`, `WeaponNoiseModule`, `WeaponTrailModule`, `WeaponFX`, `WeaponVibrationModule`, `WeaponBloodOnScreenModule`, `WeaponCriticalSwapScoreModule`.

### Конкретна зброя гравця (`Assets/Project/Scripts/Weapon/PlayerWeapons/`)
- `Archangel` (`Archangel/Archangel.cs`)
- `Kaishakunin` (`Kaishakunin/Kaishakunin.cs`)
- `Pulsar` (`Pulsar/Pulsar.cs`, `PulsarLaserModule.cs`)
- `Siris` (`Rifle/Siris.cs`)
- `Scarlet` (`Scarlet/Scarlet.cs`)
- `Grimolip` (`Shotgun/Grimolip.cs`)
- `Tiara` (`Tiara/Tiara.cs`)
- `Yota` (`Yota/Yota.cs`, `YotaGranade.cs`)
- `MoveTool` (`Assets/Project/Scripts/Level/MoveTool/MoveTool.cs`) - гравітаційна гармата/інструмент переміщення у Sandbox.

---

## 7. Особливості для мультиплеєра

1. **Розділення Local vs Remote Player**:
   - Віддалений префаб гравця (Remote Proxy) не повинен запускати `FPSCamera`, `InputManager`, `WeaponManager`, `FPSHandManager`, `CameraShake` або `PlayerProfileManager`.
   - Замість `PlayerDependencies.Instance` компоненти на префабі гравця мають отримувати посилання через локальний `GetComponent` / серіалізовані поля цього префаба.
2. **Персонаж від 3-ї особи**:
   - Локальний гравець використовує `WeaponHand` (шар 3) та `PlayerFPSBody` (шар 9). Для віддалених гравців потрібна повнотіла 3D-модель з аніматором та візуальною зброєю на шарі `Anime_Characters` / `Default`.
3. **Стан здоров'я та `OneLastShoot`**:
   - `PlayerHealth` містить локальну логіку `LastShootRoutineAsync`, яка блокує смерть. У мультиплеєрі стан `IsDead` та `IsInLastShoot` має бути авторитетним (або синхронізованим), щоб усі гравці та AI бачили реальний стан цілі.
4. **Авторитетність пострілів та проєктайлів**:
   - `BaseWeapon` та `FPSMeleeManager` виконують рейкасти/свіпи локально. Для мережі потрібно надсилати події пострілу/влучання та спавнити мережеві проєктайли (`ProjectileShoot`).
5. **`WeaponManager` та `WeaponTemperatureManager`**:
   - Обидва є сценними синглтонами, прив'язаними до `PlayerDependencies.Instance.WeaponInventory`. У мультиплеєрі вони мають обслуговувати лише локального гравця.
