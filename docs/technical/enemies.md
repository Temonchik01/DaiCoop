# Technical Description of Enemies and AI

This document covers enemy class hierarchy, state machines, group coordination, ground and flying navigation, adaptive intelligence (`PatamorphHive`, `EnemyAdaptationData`, `EnemyDamageManager`), hitboxes/dismemberment, and player dependencies.

---

## 1. Enemy Class Hierarchy

### Base Classes (`Assets/Project/Scripts/Enemy/StateSystem/`)
- `EnemyBase<T>` (`EnemyBase.cs` : `MonoBehaviour, IEnemyZone, IDifficulty, IManagedEnemy`):
  - Maintains static `ActivePeers` (`ReadOnlySpan<T>`).
  - Owns `EnemyStateMachine<T> StateMachine`, `EnemyGroup<T> CurrentGroup`, and child `IEnemyModule<T>` modules.
  - Registers with `EnemyManager`, `EnemySocialManager`, and `DifficultyManager`.
- `NavmeshEnemyBase<T>` (`NavmeshEnemyBase.cs` : `EnemyBase<T>, INoiseListener, IAIPausable, IAdaptiveEnemyDamage`):
  - Holds `EnemyHealth`, `NavmeshHendler`, `EnemyVisionWithSuspicion`, `EnemyZoneHendler`. Registers with `EnemyDamageManager`.
- `FlyingEnemyBase<T>` (`FlyingEnemyBase.cs` : `EnemyBase<T>, IFlyingAIPausable, IAdaptiveEnemyDamage`):
  - Holds `EnemyHealth`, `FlyingAIHandler`, `EnemyVisionWithSuspicion`, `EnemyZoneHendler`. Computes `TargetVelocity` and `DodgeLead` via `PatamorphHive`.

### Concrete Enemies and NPCs
- **Corpse** (`Assets/Project/Scripts/Enemy/Patamorphs/Corpse/Corpse.cs` : `NavmeshEnemyBase<Corpse>, IMutatable`):
  - Melee combatant (`CorpseStrike` with `AreaRaycastShoot` + `ColliderTriggerController`).
  - States (`Corpse/States/`): `CorpsePeacefulState`, `CorpseAggroDelayState`, `CorpseChaseState`, `CorpsePunchState` (+ `SecondPunchState`), `CorpseCirclingState`, `CorpseProwlState`, `CorpseWithdrawState`.
- **Infantryman** (`Assets/Project/Scripts/Enemy/Patamorphs/Infantryman/Infantryman.cs` : `NavmeshEnemyBase<Infantryman>, IMutatable, IProjectileImpactListener`):
  - Ranged (`ProjectileShoot`) + melee (`AreaRaycastShoot`) + death-shot chance.
  - States (`Infantryman/States/`): `InfantrymanPeacefulState`, `InfantrymanChaseState`, `InfantrymanShootState`, `InfantrymanPunchState`, `InfantrymanFrustratedState`.
- **ArcDronePatamorph** (`Assets/Project/Scripts/Enemy/Patamorphs/Drone/ArcDronePatamorph.cs` : `FlyingEnemyBase<ArcDronePatamorph>`):
  - Flying drone with projectile/shotgun attacks and frustration spin.
  - States (`Drone/ArcStates/`): `ArcDronePatrolState`, `ArcDroneChaseState`, `ArcDroneShootState`, `ArcDroneShotgunState`, `ArcDroneFrustrationShootState`, `FlyingEnemyTurbulenceState<ArcDronePatamorph>`.
- **LineDronePatamorph** (`Assets/Project/Scripts/Enemy/Patamorphs/Drone/LineDronePatamorph.cs` : `FlyingEnemyBase<LineDronePatamorph>, IBeamParryHandler, IMeleeHitHandler`):
  - Flying drone with a parryable beam (`ParryableBeam`) and homing death projectile.
  - States (`Drone/LineStates/`): `LineDronePatrolState`, `LineDroneChaseState`, `LineDroneAimAndShootState`, `FlyingEnemyTurbulenceState<LineDronePatamorph>`.
- **HumanMannequin** (`Assets/Project/Scripts/Enemy/NPC/HumanMannequin/HumanMannequin.cs` : `NpcBase`):
  - Uses **GideON** utility/needs AI (`FleeNeed`, `HideNeed`, `ObserveNeed`, `IdleNeed`, `WanderNeed`, `ThreatResponseSensor`, `ThreatNavigation`, `GideonConfigLifecycle`).

---

## 2. Tick Loop, Groups, Adaptation, and Hive Mind

### Central Tick (`EnemyManager`)
- `EnemyManager` (`Assets/Project/Scripts/Managers/EnemyManager.cs`) updates active `EnemyGroup<T>.UpdateGroup()` first, then ticks ungrouped `IManagedEnemy.ManagedUpdate()` (optionally capped by `aiTickBudgetMs`).

### Social Grouping and Directors
- `EnemySocialManager` (`Assets/Project/Scripts/Managers/EnemySocialManager.cs`) evaluates `EnemyBase<T>.ActivePeers` every `evaluationInterval` (1.5s) within `groupingRadius` (15m, max 4) using `EnemySocialTrait` (`Neutral`, `Loner`, `PackAnimal`, `Opportunist`).
- `EnemyGroup<T>` (`Assets/Project/Scripts/Enemy/StateSystem/Groups/EnemyGroup.cs`) coordinates `EnemyGroupBehavior<T>` via `CorpseGroupDirector` or `InfantrymanGroupDirector` (`CorpsePincerBehavior`, `CorpseBaitAmbushBehavior`, `InfantrymanSuppressionBehavior`, `InfantrymanBreachBehavior`).
- Subscribes to `WeaponTemperatureManager.Instance.Overheat` to trigger `ForcePushBehavior()`.

### `PatamorphHive`, Adaptation, and `MutationRegistry`
- **`PatamorphHive` (`Assets/Project/Scripts/Enemy/Patamorphs/Hive/PatamorphHive.cs`) & `PatamorphHiveObserver`**:
  - Static learning/memory system persisted in `PlayerProfileManager.Profile.Hive` (decays between sessions by `SessionFade = 0.85f`, scaled by `DifficultyIntelligence.AdaptiveLearningScale`).
  - **Dodge Prediction (`NotifyAttackTelegraphed`, `TryReadDodgeSide`, `DodgeLead`)**: when an attack is telegraphed, lateral player movement is sampled `0.45s` later (`DodgeSampleDelay`). Ranged enemies then probabilistically apply `DodgeLead` (`0.6..1.6m`) toward the player's habitual strafe side.
  - **Maneuver & Mutation Learning (`RecordManeuverOutcome`, `ManeuverFactor`, `RecordMutationOutcome`)**: tracks group maneuver/mutation success and adjusts selection weights (`ManeuverFactor` clamped `0.35..2.0`).
  - **Habit & Spatial Tracking**: `SlidesOutOfStrikes`, `HealsUnderFire` (`HealPunish`), `OverheatPunish`, `ShotgunRespect`, `GetPlayerSkill(species)` (species duel scores), plus `Nests` and `Graves` (areas where the player lingers or enemies died).
- **`MutationRegistry` (`Assets/Project/Scripts/AI/Mutations/MutationRegistry.cs`)**:
  - 14 `MindMutationStrategy` IDs (`Normal`, `Paranoid`, `Claustrophobic`, `Curious`, `Stubborn`, `Hyperactive`, `Flanker`, `Trapper`, `Unpredictable`, `Frenzied`, `CounterKiter`, `Ambusher`, `Frustrated`, `Encircler`) selected in `Start()` from player profile and hive lessons.
- **Weapon Adaptation & HP Scaling (`EnemyAdaptationData` in `EnemyHealth.cs`)**:
  - Tracks per-`WeaponSo` stats (up to 64 weapons; resets on `LoadSceneMode.Single` and decays every `60s` via `StabilizeOverTime`).
  - `RecordKill` / `RecordDamage` add DPS-scaled points (`GetDPSMultiplier`, `0.5x` for `IsMeleeHit`) to the active weapon while **subtracting** points from other weapons, encouraging weapon switching.
  - **Damage Resistance (`GetDamageResistanceMultiplier`)**: up to `50%` damage reduction against overused weapons (`(damageTaken / 500f) * 0.05f`, halved for melee).
  - **HP Bonus (`ApplyAdaptation`)**: up to `+50%` HP from effective kills (`GetHealthBonus`), plus profile bonuses (`+10%` if `HitAccuracy > 0.7`, `+5%` or `+15%` at high K/D).
- **Adaptive Enemy Damage (`EnemyDamageManager` & `EnemyDamageData`)**:
  - Files: `Assets/Project/Scripts/Managers/EnemyDamageManager.cs`, `Assets/Project/Scripts/Enemy/EnemyDamageData.cs`.
  - Adjusts `GlobalDamageMultiplier` (`1.0..2.0`) via `HealthManager.OnHeal` and `OnDamage`:
    - **Punishment**: rare heals (`>= 30s`) at high HP (`>= 80%`) increase multiplier by `+0.1`.
    - **Forgiveness**: frequent heals (`<= 15s`) at low HP (`<= 40%`) or `OneLastShoot` activation decrease it by `-0.1` (`* 0.5` on Hard).
    - **Passive Decay**: `-0.015/s` down to minimum.
  - Multiplied by profile factors (`IsAggressive +5%`, `IsReckless +10%`, `HitAccuracy > 0.7 +5%`, capped at `MaxDamageMultiplier + 0.15`).
- **Adaptive Spawner (`EnemySpawner` in `Assets/Project/Scripts/Level/EnemySpawner.cs`)**:
  - Tracks `KillPressure` (fraction of enemies killed faster than `fastKillTime = 5s` over a 31-spawn window) and `GetPlayerStruggle()` (low `CurrentHealth + HealCount` relative to `CryticalHealth`).
  - Reduces `aliveCap` (down to `40%`) and biases spawn counts downward when the player is struggling.

---

## 3. Sensing and Target Acquisition

- `EntityAIDataHandler` (`Assets/Project/Scripts/AI/Enemy/EntityAIData/EntityAIDataHandler.cs`) maintains `static List<EntityAIDataHandler> ActiveEntities` (`EntityAIDataHandler.All`).
- `EnemyVisionManager` (`Assets/Project/Scripts/AI/Enemy/Vision/EnemyVisionManager.cs`) round-robins `2..8` vision scans per frame across `EnemyVisionWithSuspicion` handlers.
- `EnemyVisionWithSuspicion.FindVisibleTarget()` iterates `EntityAIDataHandler.All`, skips matching `SquadData`, checks FOV/range/height and `Physics.Raycast` LOS, building up `SuspicionThreshold`.

---

## 4. Navigation (NavMesh and Flight)

### Ground Navigation
- `NavmeshManager` (`Assets/Project/Scripts/AI/Navmesh/NavmeshManager.cs`) singleton:
  1. Updates `TargetMindData` (target velocity, angular momentum, kiting/retreat confidence).
  2. Ticks `NavmeshHendler.ManagedAiUpdate`.
  3. Computes pairwise crowd separation (`ApplyCrowdSeparation`).
  4. Ticks `NavmeshHendler.ManagedMovementUpdate`.
- `NavmeshHendler` (`Assets/Project/Scripts/AI/Navmesh/NavmeshHendler.cs`) owns `NavmeshMind` and `NavmeshStateMachine` with tactical states (`Assets/Project/Scripts/AI/States/`: `NavmeshIdleState`, `NavmeshExploringState`, `NavmeshPursuingState`, `NavmeshCirclingState`, `NavmeshAttackDriveState`, `NavmeshDeepFlankState`, `NavmeshVectorFlankState`, `NavmeshEncircleState`, `NavmeshGroupBypassState`, `NavmeshGroupTrapperState`, `NavmeshGroupArtilleryState`, `NavmeshSyncWaitState`, `NavmeshFormationFollowState`, `NavmeshFleeingState`, `NavmeshTacticalRoamingState`).
- `PhysicalNavAgent` (`Assets/Project/Scripts/AI/Navmesh/PhysicalNavAgent.cs`): custom `CharacterController`-based mover (does not use `NavMeshAgent` for movement; computes `NavMeshPath` corners, gravity, ground checks, steering, and off-NavMesh recovery).

### Flying Navigation
- `FlyingAIHandler` (`Assets/Project/Scripts/AI/Enemy/FlyingAIHandler.cs`): `Rigidbody`-based 3D flight with `SimplePathfinder`, `FlyingStateMachine`, altitude/ceiling raycasts, whisker obstacle avoidance, dashes, and turbulence (`Assets/Project/Scripts/AI/States/Flying/`).

---

## 5. Damage, Dismemberment, Drops, and Spawning

- **Hitboxes & `EnemyHealth`**:
  - Hitboxes use `BodyHealth` (`Assets/Project/Scripts/Services/Health/BodyHealth.cs` : `IHitableDamage, IHitableFX`) registered in `HealthManager`.
  - `BodyHealth.HitDamage(...)` applies `increaseDamage`, constructs `BodyHitInfo`, routes damage to `EnemyHealth` (`CombatHealth : Health`), and dispatches `BodyModuleHost` (`IBodyHitModule`, `IBodyDeathModule`).
- **Dismemberment & Body FX**:
  - `DetachablePart` (`Assets/Project/Scripts/Services/Dismemberment/DetachablePart.cs`): disables `SkinnedMeshRenderer`, detaches a `Rigidbody` limb copy, and optionally spawns `bloodJetPrefab`.
  - `BodyFXModule` (`Assets/Project/Scripts/Services/FX/Body/BodyFXModule.cs`): pooled hit/death VFX via `BodyFXPlayer` bounded by `CrowdParticleBudget`.
  - `BloodDecalSpawner` (`Assets/Project/Scripts/Services/FX/Blood/BloodDecalSpawner.cs`): paints persistent blood via `BloodField.TryPaint(...)` on `OnParticleCollision`.
- **Weapons, Death, Drops**:
  - `EnemyWeapon` (`Assets/Project/Scripts/Enemy/EnemyWeapon.cs`): detaches weapon `Rigidbody` on death.
  - `EssenceCrystalDrop` (`Assets/Project/Scripts/Enemy/EssenceCrystalDrop.cs`): spawns pooled `PickupEssenceCrystal` drops.
  - `EnemyDeath` (`Assets/Project/Scripts/Enemy/EnemyDeath.cs`): hides meshes, increments `ScoreManager` and `KillsStatisticManager`, triggers `DissolveEffect`.
- **Zones**:
  - `EnemyZone` (`Assets/Project/Scripts/AI/EnemyZone.cs`): tracks zone enemies, propagates `AlertAllEnemies`, fires `OnCleared` when all die.

---

## 6. Key Prefabs and ScriptableObjects

- **Prefabs**:
  - `Assets/Project/Prefabs/Characters/Enemies/Patamorph/Corpse/Corpse.prefab` (`CorpseRagdoll.prefab`)
  - `Assets/Project/Prefabs/Characters/Enemies/Patamorph/Infantryman/Infantryman.prefab` (`InfantrymanProjectile.prefab`, `InfantrymanProjectileBlue.prefab`)
  - `Assets/Project/Prefabs/Characters/Enemies/Patamorph/Drone/Arc/ArcDronePatamorph.prefab` (`ArcDronePatamorphProjectile.prefab`, `ArcProjectileBlue.prefab`)
  - `Assets/Project/Prefabs/Characters/Enemies/Patamorph/Drone/Line/LineDronePatamorph.prefab` (`LineProjectilePurple.prefab`)
  - `Assets/Project/Prefabs/Characters/NPC/HumanMannequin/HumanMannequin.prefab`
- **Data (`Assets/Project/ScriptableObjects/AI/`)**:
  - `Enemies/Corpse/CorpseData{Easy,Normal,Hard}.asset`
  - `Enemies/Infantryman/InfantrymanData{Easy,Normal,Hard}.asset`
  - `NPC/HumanMannequin/HumanMannequinData.asset`
  - `Vision/Patamorph/CorpseVision.asset`, `InfantrymanVision.asset`, `InfantrymanVisionAttack.asset`

---

## 7. Critical Places for Multiplayer

While `EnemyVisionWithSuspicion` already scans `EntityAIDataHandler.All` (making multi-player targeting straightforward), several single-player assumptions must be refactored:

1. **Direct `PlayerDependencies.Instance` Lookups**:
   - `EnemyVisionWithSuspicion.IsTargetAlive(Transform)`: checks `PlayerDependencies.Instance.PlayerHealth`.
   - `FlyingEnemyBase<T>` and `ArcDronePatamorph.Alert`: redirect target to `PlayerController.CenterTransform` by comparing against `PlayerDependencies.Instance.PlayerController.gameObject`.
   - `Corpse.GetTargetSpeed(Transform)`: reads speed from `PlayerDependencies.Instance.PlayerController`.
   - `EnemyHealth.GetCurrentWeapon()`: reads `PlayerDependencies.Instance.WeaponInventory.CurrentSelectBaseWeapon` instead of identifying the weapon from the damage source.
   - `EssenceCrystalDrop`: caches a single `PlayerController` and `HealController`.
   - `EnemySpawner.GetPlayerStruggle()`: evaluates struggle from a single `PlayerHealth` and `HealController`.
2. **Static `PatamorphHive.Player`**:
   - Set once in `PatamorphHiveObserver.Start()`, used by `PatamorphHive.IsPlayer(Transform)` and `NotifyAttackTelegraphed`.
3. **Global Static Trackers**:
   - `EnemyAdaptationData` (`EnemyHealth.cs`) and `EnemyDamageData.GlobalDamageMultiplier`.
4. **Authority Model**:
   - AI (`EnemyManager`, `NavmeshManager`, `EnemyVisionManager`, `EnemySocialManager`, `EnemySpawner`) must run on the host/server only; clients receive transforms, animation states, attack events, dismemberment (`DetachablePart`), and death (`EnemyDeath`).
