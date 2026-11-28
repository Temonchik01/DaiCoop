# Technical Description of Player and Weapons

This document covers player architecture, movement physics, camera, health, healing, melee combat, inventory, pickup/overheat mechanics, and all player weapons in **Daisen**.

---

## 1. Central Dependency Hub (`PlayerDependencies`)

- File: `Assets/Project/Scripts/Player/PlayerDependencies.cs` (`Daisen.Player.PlayerDependencies`).
- Singleton `PlayerDependencies.Instance` aggregates all core player components and `ScriptableObject` configs:
  - **Data**: `PlayerPhysicsData`, `PlayerMovementData`, `PlayerJumpData`, `PlayerSlideData`, `PlayerCameraData`.
  - **Components**: `PlayerController`, `PlayerHealth`, `Slide`, `Crouch`, `PlayerJump`, `RailGrinder`, `FPSCamera`, `DynamicFOV`, `WeaponInventory`, `ItemInventory`, `InteractRaycast`, `TargetDetector`, `HealController`, `EntityAIDataHandler`.
  - **UI**: `GameObject[] hudElements`.
- `IsPlayerLocked`: returns `true` if `PlayerController` is disabled/blocked (`IsBlockMovement`, `IsFullyDisabled`, `!AreModulesEnabled`) or `FPSCamera.IsRotationLocked == true`.

---

## 2. Movement and Player Modules (`PlayerController`)

- File: `Assets/Project/Scripts/Player/PlayerController.cs` (`Daisen.Player.PlayerController` : `MonoBehaviour, IPausable, IConfigurable`).
- Built on `UnityEngine.CharacterController` (not `Rigidbody`).
- Supports modular extensions via `IPlayerModule` (`Initialize(PlayerController)`, `SetEnabled(bool)`, `OnUpdate(float)`) and `IPlayerStateListener`.
- Keyed lock/modifier system (`object blocker`):
  - `_movementBlockers` (`AddBlocker` / `RemoveBlocker`) - blocks movement.
  - `_runBlockers` - blocks sprinting.
  - `_speedCutLocks`, `_speedMultiplierLocks`, `_gravityScaleLocks` - dictionaries of speed and gravity modifiers.
- Physics and states:
  - Ground/ceiling checks (`groundCheck`, `coyoteTime`, `ceilingCheck`, `ceilingBumpForce`).
  - Air control (`airAcceleration`, `airMaxSpeed`, `airDirectionChangeMultiplier`), landing friction (`landingFriction`, `landingFrictionTime`), jump acceleration (`jumpAcceleration`).
  - Events: `OnStartWalk`, `OnStartRun`, `OnCancleWalk`, `OnWalking`, `OnRunning`, `OnJump`, `OnLanding`, `OnFullDisable`, `OnFullEnable`.

### Core Movement & Interaction Modules
- `PlayerJump` (`Assets/Project/Scripts/Player/PlayerJump.cs`): computes `_jumpVelocity = Mathf.Sqrt(JumpForce * -2f * GravityForce)`, checks `InputManager.Instance.Player.Jump` and `CanJump()`.
- `Slide` (`Assets/Project/Scripts/Player/Slide.cs`): slide with `slideDecelerationCurve`, `SphereCast` obstacle check (`slideObstacleLayerMask`), stuck detection (`stuckThreshold`, `stuckTimeLimit`), and integration with `Crouch` and `SlideStamina`.
- `Crouch` (`Assets/Project/Scripts/Player/Crouch.cs`): adjusts `CharacterController` height and camera crouch transform.
- `RailGrinder` (`Assets/Project/Scripts/Player/RailGrinder.cs`): spline/rail grinding (`IsGrinding` suspends normal `PlayerController.Update` movement).
- `MovingPlatformRider` (`Assets/Project/Scripts/Player/MovingPlatformRider.cs`): carries the player on `IMovingPlatform` objects.
- `PlayerFlyMode` (`Assets/Project/Scripts/Player/PlayerFlyMode.cs`) and `PlayerZeroGravityMode` (`Assets/Project/Scripts/Player/PlayerZeroGravityMode.cs`): special movement modes (including Sandbox FlyMode).

---

## 3. Camera and First-Person Hands

- `FPSCamera` (`Assets/Project/Scripts/Player/FPSCamera.cs` : `MonoBehaviour, IPausable, IConfigurable`):
  - Rotates body on Y (`_yRotation`) and `head` on X (`_xRotation`, clamped to `minVerticalAngle..maxVerticalAngle`).
  - Uses `Time.unscaledDeltaTime`, supports `ICameraModule` (`AddModule`, `RemoveModule`, `GetModule<T>`).
  - Includes smoothing (`SmoothDamp`), vertical look tilt offset (`UpdateTiltOffset`), recoil kick (`Kick`), target focusing (`SetFocus(Transform)` / `ResetFocus()`), and `_rotationBlockers`.
- Supporting camera & hand modules:
  - `CameraZoom` (`Assets/Project/Scripts/Player/CameraZoom.cs`), `CameraAimAssist` (`Assets/Project/Scripts/Player/CameraAimAssist.cs`), `DynamicFOV` (`Assets/Project/Scripts/Services/Camera/DynamicFOV.cs`), `CameraShake` (`Assets/Project/Scripts/Services/Camera/CameraShake.cs`).
  - `FPSHandManager` (`Assets/Project/Scripts/Player/FPSHandManager.cs`): attaches weapons (`AttachWeapon`) and ticks `IFPSHandModule` (`FPSHandRunModule`, `FPSHandSlideModule`, `FPSHandAimModule`, `FPSHandMenderModule`, `FPSHandMeleeKillScoreModule`).
  - `FirstPersonBodyController` (`Assets/Project/Scripts/Player/FirstPersonBodyController.cs`): syncs visible first-person body (`PlayerFPSBody`).

---

## 4. Health, OneLastShoot, and Healing

### `Health` and `PlayerHealth`
- Base class `Health` (`Assets/Project/Scripts/Services/Health/Health.cs`):
  - Fields: `maximumHealth`, `currentHealth`, `cryticalHealth`, `minimalToDie`, `cooldownHeal`, `cooldownDamage`, `godMode`.
  - Methods: `Damage(...)`, `Heal(...)`, `ForceHeal(...)`, `BlockDie()`, `BlockDamage()`, `BlockDamageFrames(int)`, `BlockDamageTemporary(float)`, `AddDamageMultiplier(float)`.
  - Registers with `HealthManager.Instance`.
- `PlayerHealth` (`Assets/Project/Scripts/Player/PlayerHealth.cs` : `Health, ICheckpointState`):
  - **OneLastShoot**: on lethal/critical damage (`CurrentHealth <= 4 && !_isBlockedLastShoot`), enters `isInLastShoot` for `lastShootDuration` (2s): clamps HP to `3`, blocks death (`BlockDie()`), and boosts speed (`lastShootSpeedMultiplier = 1.1f`). If the player does not heal before it expires, death is unblocked.
  - **Death (`OnDie`)**: disables `PlayerController`, `CharacterController`, `Slide`, `PlayerJump`, `FPSCamera`, `EntityAIDataHandler`, current weapon, blocks pause, and stores `GameDataGameOver.LastSceneAlive`.
  - **Revive (`ResetDeathState`)**: restores state, grants `reviveBonusHealth` if below threshold, and invokes `OnReviveEvent`.

### `HealController`
- File: `Assets/Project/Scripts/Player/HealController.cs` (`Daisen.Player.HealController` : `MonoBehaviour, IPausable, ICheckpointState`).
- Accumulates healing charge (`healCount`, up to `maxHeal = 100`) from `PickupEssenceCrystal` within `PickupRadius`.
- Pressing `InputManager.Instance.Player.Heal` triggers `OnStartHealing`, and `Heal()` restores HP, resets `healCount`, and activates **Heal Euphoria** (temporary movement speed boost) if HP reaches `euphoriaHealthRatio` (0.99).

---

## 5. Melee Combat and Parrying

- `FPSMeleeManager` (`Assets/Project/Scripts/Player/FPSMeleeManager.cs` : `IPlayerModule`):
  - Uses `AreaRaycastShoot` to sweep attacks for `_data.AttackActiveDuration` (`FPSMeleeSO`).
  - On hitting `IHitableDamage` (`BodyHealth`) or `ProprsHealth`, deals damage, sets `EnemyAdaptationData.IsMeleeHit`, pushes target `Rigidbody`, invokes `IMeleeHitHandler.OnMeleeHit()`, applies player recoil/boost (`ApplyRecoil`), triggers `CameraShake`, and invokes `TimeManager.SlowDownTime` (hit-stop).
- Parrying (`Assets/Project/Scripts/Services/Parry/`):
  - Interfaces `IParryable`, `IBeamParryHandler`; components `ParryableBeam`, `ReflectedBeam`, `WeaponMeleeParryModule` (`Assets/Project/Scripts/Weapon/WeaponMeleeParryModule.cs`).

---

## 6. Inventory, Weapon Pickup, and Weapon System

### `WeaponInventory` and Weapon Pickup
- File: `Assets/Project/Scripts/Inventory/WeaponInventory.cs` (`Daisen.Weapon.WeaponInventory`).
- Holds `BaseWeapon[] weaponList` (default size 3) and `defaultBaseWeaponOnStart`.
- Supports `InventoryProfile` (`GetProfile()`, `LoadProfile()`), `1..3` key switching, mouse wheel, and `QuickSwap`.
- Events: `OnChangeWeaponEvent`, `OnCurrentWeaponShoot`, `OnInventoryCleared`, `OnInventoryUpdated`, `OnPickupWeapon`.
- **Pickup and Replacement Mechanics**:
  - `PickupWeapon(BaseWeapon weaponObj, Transform itemTransform = null)`:
    1. Instantiates the weapon prefab and parents it to `FPSHandManager.WeaponAttachPoint` using offsets from `WeaponHandSetup` (`LocalPositionOffset`, `LocalEulerAnglesOffset`).
    2. Searches for the first empty slot in `weaponList`. If found, stores it there, equips it (`SetActiveWeapon`), and fires `OnPickupWeapon`.
    3. If all slots are full, disables the active weapon, spawns its physical drop prefab `DroppedWeaponRef` at `itemTransform` (or player position), destroys the active weapon instance, and places the new weapon into the current slot.
  - `PickupWeaponToSlot(weaponObj, targetSlotIndex, autoEquip)`: targeted slot placement replacing any existing weapon in that slot (without spawning `DroppedWeaponRef`; used at startup, in `WeaponLoadoutController`, `WeaponCasinoManager`, and the shop).
  - `WeaponAutoEquip` (`Assets/Project/Scripts/Inventory/WeaponAutoEquip.cs`): grants `weaponsToGive` via `PickupWeapon`.
  - `WeaponLoadoutController` (`Assets/Project/Scripts/Inventory/WeaponLoadout/WeaponLoadoutController.cs`): initial loadout selection UI (`WeaponLoadoutSO`) with randomization (`RandomizeAndConfirm`).

### `BaseWeapon` and Module Architecture
- File: `Assets/Project/Scripts/Weapon/BaseWeapon.cs` (`Daisen.Weapon.BaseWeapon` : `MonoBehaviour, IPausable`).
- Configured via `WeaponSo` (`WeaponWithTemperatureSo` for heat-based weapons).
- Features shot input buffering (`_pendingShotTime`), burst support (`shotsPerBurst`, `burstDelay`), QuickDraw damage bonus (`IsQuickDrawActive`: `+1` damage right after draw), and `_blockers`.
- Additional mechanics are implemented as child `IWeaponModule` components (`IShootModule`, `ISingleShootModule`, `IPressingShootModule`, `IHideModule`, `ITakeModule`, `IBlockModule`, `IUnblockModule`) collected in `Awake()`:
  - `WeaponTemperature` / `WeaponTemperatureFX` / `WeaponTemperatureMeleeBoost`
  - `WeaponAim` (`IAiming`)
  - `WeaponRecoilModule` (`RecoilSO`, `FPSRecoilManager`)
  - `WeaponMeleeModule`, `WeaponMeleeParryModule`
  - `WeaponKnockback`, `PropKnockbackOnHit`, `WeaponNoiseModule`, `WeaponTrailModule`, `WeaponFX`, `WeaponVibrationModule`, `WeaponBloodOnScreenModule`, `WeaponCriticalSwapScoreModule`.

### Weapon Temperature and Overheat (`WeaponTemperature`)
- Files: `Assets/Project/Scripts/Weapon/WeaponTemperature.cs`, `WeaponWithTemperatureSO.cs`, `Managers/WeaponTemperatureManager.cs`, `Inventory/WeaponAutoSwapAssist.cs`.
- **Inverted Charge Scale**:
  - Initializes `_currentTemperature = MaxTemperature`. Each shot (`OnShoot()`) calls `ChangeTemperatureManual(-1f)`, counting down toward `0` (on `Yota`, firing a grenade costs `-12`).
- **Critical Temperature & Heat Bonus Damage (`UpdateHeatBonusDamage`)**:
  - When `_currentTemperature <= CryticalTemperature` (and not overheated), `IsCryticalTemperature` becomes `true`.
  - Depending on `UseProgressiveHeatDamage`, the weapon gains bonus damage either progressively (`heatRatio * MaxHeatBonusDamage`) or flatly at `CryticalTemperature`. On the last shot (`_currentTemperature <= 1f`), there is a `35%` chance (`LastRoundBonusChance`) for `+1..3` extra damage.
- **Overheat (`TriggerOverheat`)**:
  - Triggered when `_currentTemperature < 1f` (or via `ForceOverheat()`):
    - Clamps `_currentTemperature = 0f`, sets `_isOverheat = true`, blocks the weapon (`baseWeapon.AddBlocker(this)`).
    - Records the overheat in `PlayerProfileManager.RecordOverheat()`.
    - Deals `DamageType.Burn` self-damage (`GetDamageOnOverheat`: `damageOnOverheatEasy` / `Normal` / `Hard`).
- **Cooling (`Reload`)**:
  - Begins after `TimeToStartReload` (or `TimeToStartReloadAfterBlocking` if overheated).
  - Recovers at `11f/s` while held, or `14f/s` while holstered (`baseWeapon.IsDisabled == true`), rewarding weapon swapping.
  - Clears `_isOverheat` and removes the weapon blocker when `MaxTemperature` is reached.
- **Auto-Swap & AI Reaction**:
  - `WeaponAutoSwapAssist`: if `AutoWeaponSwap` is enabled, waits for fire release + `releaseDelay` (0.25s) after `OnOverheat` and calls `WeaponInventory.TryEquipNextAvailableWeapon()` (switches to another non-overheated weapon with `CanBeAutoSwapped == true`).
  - `WeaponTemperatureManager`: emits `Cold`, `LowTemperature`, `MidTemperature`, and `Overheat` in `Update()`. `EnemySocialManager` subscribes to `Overheat` to trigger `ForcePushBehavior()`.

### Player Weapons (`Assets/Project/Scripts/Weapon/PlayerWeapons/`)
- `Archangel` (`Archangel/Archangel.cs`) - semi-auto hitscan (`RaycastShoot`); adds `+1..3` random bonus damage while aiming (`_aim.IsAiming`).
- `Siris` (`Rifle/Siris.cs`) - full-auto hitscan (`IsPressedShooting()`, `RaycastShoot`).
- `Pulsar` (`Pulsar/Pulsar.cs`, `PulsarLaserModule.cs`) - full-auto hitscan + toggleable laser sight (`LineRenderer` on AltShoot, persisted in `PlayerPrefs`, changes color on enemy hover).
- `Scarlet` (`Scarlet/Scarlet.cs`) - semi-auto hitscan; aiming reduces spread (`aimSpreadMultiplier = 0.35f`).
- `Tiara` (`Tiara/Tiara.cs`) - semi-auto hitscan.
- `Grimolip` (`Shotgun/Grimolip.cs`) - shotgun (`RaycastShoot` with multiple `PelletsCount`, blocked during `IsAltShootingState`).
- `Yota` (`Yota/Yota.cs`, `YotaGranade.cs`) - full-auto hitscan + underbarrel grenade launcher on AltShoot (`LaunchGrenade` spawns physical grenade with `launchForce = 25f`, costs `12` temperature, `1.5s` cooldown).
- `Kaishakunin` (`Kaishakunin/Kaishakunin.cs`) - melee katana (`AreaRaycastShoot`): damage and movement speed (`Wielder Haste`) scale with `HealController` essence, consumes `essenceCostPerAttack`, features an active parry window (`parryWindowDuration = 0.35f`, `parryRadius = 4f`, `parryAngle = 120°`, `minimumEssenceToParry = 10`) and dynamic blade emission.
- `MoveTool` (`Assets/Project/Scripts/Level/MoveTool/MoveTool.cs`) - Sandbox gravity/physics manipulation tool (`CanBeAutoSwapped => false`).

---

## 7. Multiplayer Considerations

1. **Local vs Remote Player Separation**:
   - Remote player proxies must not run `FPSCamera`, `InputManager`, `WeaponManager`, `FPSHandManager`, `CameraShake`, or `PlayerProfileManager`.
   - Replace `PlayerDependencies.Instance` lookups on player components with local prefab references (`GetComponent` / serialized fields).
2. **Third-Person Character Representation**:
   - The local player uses `WeaponHand` (layer 3) and `PlayerFPSBody` (layer 9). Remote players need a full-body 3D model with animator and world-space weapon visuals on `Anime_Characters` / `Default`.
3. **Authoritative Health & `OneLastShoot`**:
   - `PlayerHealth` runs `LastShootRoutineAsync` locally. In multiplayer, `IsDead` and `IsInLastShoot` must be authoritative/replicated so all clients and AI agree on target state.
4. **Hit/Projectile Authority**:
   - `BaseWeapon` and `FPSMeleeManager` run raycasts/sweeps locally. Networked play requires sending fire/hit events and spawning networked projectiles (`ProjectileShoot`).
5. **`WeaponManager` & `WeaponTemperatureManager`**:
   - Both are scene singletons bound to `PlayerDependencies.Instance.WeaponInventory` and should only track the local player in multiplayer.
