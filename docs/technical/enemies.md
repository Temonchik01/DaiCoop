# Технічний опис Ворогів та AI

Документ описує ієрархію класів ворогів, систему станів, групову координацію, навігацію (наземну та літаючу), адаптивний інтелект (`PatamorphHive`), систему влучань/розчленування та залежності від гравця.

---

## 1. Ієрархія класів ворогів

### Базові класи (`Assets/Project/Scripts/Enemy/StateSystem/`)
- `EnemyBase<T>` (`EnemyBase.cs` : `MonoBehaviour, IEnemyZone, IDifficulty, IManagedEnemy`):
  - Веде статичний список активних екземплярів цього типу `ActivePeers` (`ReadOnlySpan<T>`).
  - Керує `EnemyStateMachine<T> StateMachine`, групою `EnemyGroup<T> CurrentGroup` та дочірніми модулями `IEnemyModule<T>`.
  - Реєструється у `EnemyManager`, `EnemySocialManager` та `DifficultyManager`.
- `NavmeshEnemyBase<T>` (`NavmeshEnemyBase.cs` : `EnemyBase<T>, INoiseListener, IAIPausable, IAdaptiveEnemyDamage`):
  - Містить `EnemyHealth`, `NavmeshHendler`, `EnemyVisionWithSuspicion`, `EnemyZoneHendler`. Реєструється в `EnemyDamageManager`.
- `FlyingEnemyBase<T>` (`FlyingEnemyBase.cs` : `EnemyBase<T>, IFlyingAIPausable, IAdaptiveEnemyDamage`):
  - Містить `EnemyHealth`, `FlyingAIHandler`, `EnemyVisionWithSuspicion`, `EnemyZoneHendler`. Обчислює `TargetVelocity` та упередження `DodgeLead` через `PatamorphHive`.

### Конкретні вороги та NPC
- **Corpse** (`Assets/Project/Scripts/Enemy/Patamorphs/Corpse/Corpse.cs` : `NavmeshEnemyBase<Corpse>, IMutatable`):
  - Ближній бій (`CorpseStrike` з `AreaRaycastShoot` + `ColliderTriggerController`).
  - Стани (`Corpse/States/`): `CorpsePeacefulState`, `CorpseAggroDelayState`, `CorpseChaseState`, `CorpsePunchState` (+ `SecondPunchState`), `CorpseCirclingState`, `CorpseProwlState`, `CorpseWithdrawState`.
- **Infantryman** (`Assets/Project/Scripts/Enemy/Patamorphs/Infantryman/Infantryman.cs` : `NavmeshEnemyBase<Infantryman>, IMutatable, IProjectileImpactListener`):
  - Дальній бій (`ProjectileShoot`) + ближній бій (`AreaRaycastShoot`) + шанс передсмертного пострілу.
  - Стани (`Infantryman/States/`): `InfantrymanPeacefulState`, `InfantrymanChaseState`, `InfantrymanShootState`, `InfantrymanPunchState`, `InfantrymanFrustratedState`.
- **ArcDronePatamorph** (`Assets/Project/Scripts/Enemy/Patamorphs/Drone/ArcDronePatamorph.cs` : `FlyingEnemyBase<ArcDronePatamorph>`):
  - Літаючий дрон із проєктайлами/дробом та атакою при фрустрації.
  - Стани (`Drone/ArcStates/`): `ArcDronePatrolState`, `ArcDroneChaseState`, `ArcDroneShootState`, `ArcDroneShotgunState`, `ArcDroneFrustrationShootState`, `FlyingEnemyTurbulenceState<ArcDronePatamorph>`.
- **LineDronePatamorph** (`Assets/Project/Scripts/Enemy/Patamorphs/Drone/LineDronePatamorph.cs` : `FlyingEnemyBase<LineDronePatamorph>, IBeamParryHandler, IMeleeHitHandler`):
  - Літаючий дрон із променем, який можна парирувати (`ParryableBeam`), та самонавідним проєктайлом при смерті.
  - Стани (`Drone/LineStates/`): `LineDronePatrolState`, `LineDroneChaseState`, `LineDroneAimAndShootState`, `FlyingEnemyTurbulenceState<LineDronePatamorph>`.
- **HumanMannequin** (`Assets/Project/Scripts/Enemy/NPC/HumanMannequin/HumanMannequin.cs` : `NpcBase`):
  - Використовує утилітарний AI фреймворку **GideON** (`FleeNeed`, `HideNeed`, `ObserveNeed`, `IdleNeed`, `WanderNeed`, `ThreatResponseSensor`, `ThreatNavigation`, `GideonConfigLifecycle`).

---

## 2. Цикл оновлення, групи, мутації та Hive Mind

### Центральний тік (`EnemyManager`)
- `EnemyManager` (`Assets/Project/Scripts/Managers/EnemyManager.cs`) спочатку оновлює всі активні групи `EnemyGroup<T>.UpdateGroup()`, а потім викликає `IManagedEnemy.ManagedUpdate()` для незгрупованих ворогів (з опційним бюджетом `aiTickBudgetMs`).

### Соціальні групи та директори
- `EnemySocialManager` (`Assets/Project/Scripts/Managers/EnemySocialManager.cs`) кожні `evaluationInterval` (1.5с) групує `EnemyBase<T>.ActivePeers` у радіусі `groupingRadius` (15м, макс. 4 вороги) з урахуванням `EnemySocialTrait` (`Neutral`, `Loner`, `PackAnimal`, `Opportunist`).
- `EnemyGroup<T>` (`Assets/Project/Scripts/Enemy/StateSystem/Groups/EnemyGroup.cs`) координує поведінку через `CorpseGroupDirector` або `InfantrymanGroupDirector` (`CorpsePincerBehavior`, `CorpseBaitAmbushBehavior`, `InfantrymanSuppressionBehavior`, `InfantrymanBreachBehavior`).
- При перегріві зброї (`WeaponTemperatureManager.Instance.Overheat`) група викликає `ForcePushBehavior()`.

### `PatamorphHive` та `MutationRegistry`
- `PatamorphHive` (`Assets/Project/Scripts/Enemy/Patamorphs/Hive/PatamorphHive.cs`) та `PatamorphHiveObserver`: статична система навчання/пам'яті, збережена у `PlayerProfileManager.Profile.Hive`. Відстежує напрямок ухилення гравця, слайди, лікування під вогнем, перегрів зброї та рахунок дуелей.
- `MutationRegistry` (`Assets/Project/Scripts/AI/Mutations/MutationRegistry.cs`): 14 стратегій `MindMutationStrategy` (`Normal`, `Paranoid`, `Claustrophobic`, `Curious`, `Stubborn`, `Hyperactive`, `Flanker`, `Trapper`, `Unpredictable`, `Frenzied`, `CounterKiter`, `Ambusher`, `Frustrated`, `Encircler`), що обираються при старті на основі профілю гравця.

---

## 3. Сенсорика та пошук цілей

- `EntityAIDataHandler` (`Assets/Project/Scripts/AI/Enemy/EntityAIData/EntityAIDataHandler.cs`) веде статичний список усіх сутностей `ActiveEntities` (`EntityAIDataHandler.All`).
- `EnemyVisionManager` (`Assets/Project/Scripts/AI/Enemy/Vision/EnemyVisionManager.cs`) по черзі (2..8 сканів за кадр) оновлює `EnemyVisionWithSuspicion`.
- `EnemyVisionWithSuspicion.FindVisibleTarget()` перебирає `EntityAIDataHandler.All`, ігнорує свій `SquadData`, перевіряє FOV/дистанцію/висоту та пряму видимість (`Physics.Raycast`), накопичуючи `SuspicionThreshold`.

---

## 4. Навігація (NavMesh та політ)

### Наземна навігація
- `NavmeshManager` (`Assets/Project/Scripts/AI/Navmesh/NavmeshManager.cs`) - центральний синглтон, який:
  1. Оновлює `TargetMindData` (швидкість цілі, кутовий момент, кайтинг).
  2. Викликає `NavmeshHendler.ManagedAiUpdate`.
  3. Розраховує парне розштовхування натовпу (`ApplyCrowdSeparation`).
  4. Викликає `NavmeshHendler.ManagedMovementUpdate`.
- `NavmeshHendler` (`Assets/Project/Scripts/AI/Navmesh/NavmeshHendler.cs`) містить `NavmeshMind` і `NavmeshStateMachine` з тактичними станами (`Assets/Project/Scripts/AI/States/`: `NavmeshIdleState`, `NavmeshExploringState`, `NavmeshPursuingState`, `NavmeshCirclingState`, `NavmeshAttackDriveState`, `NavmeshDeepFlankState`, `NavmeshVectorFlankState`, `NavmeshEncircleState`, `NavmeshGroupBypassState`, `NavmeshGroupTrapperState`, `NavmeshGroupArtilleryState`, `NavmeshSyncWaitState`, `NavmeshFormationFollowState`, `NavmeshFleeingState`, `NavmeshTacticalRoamingState`).
- `PhysicalNavAgent` (`Assets/Project/Scripts/AI/Navmesh/PhysicalNavAgent.cs`): кастомний рух на базі `CharacterController` (замість стандартного `NavMeshAgent`), який будує `NavMeshPath`, обробляє гравітацію, перевірку землі, стірінг та повернення на NavMesh.

### Повітряна навігація
- `FlyingAIHandler` (`Assets/Project/Scripts/AI/Enemy/FlyingAIHandler.cs`): 3D-політ на базі `Rigidbody` з `SimplePathfinder`, `FlyingStateMachine`, перевірками висоти/стелі, уникненням перешкод ("вуса"), ривками та турбулентністю (`Assets/Project/Scripts/AI/States/Flying/`).

---

## 5. Урон, розчленування, дропи та спавн

- **Хітбокси та `EnemyHealth`**:
  - Кожен хітбокс має `BodyHealth` (`Assets/Project/Scripts/Services/Health/BodyHealth.cs` : `IHitableDamage, IHitableFX`), зареєстрований у `HealthManager`.
  - `BodyHealth.HitDamage(...)` додає множник зони (`increaseDamage`), формує `BodyHitInfo`, передає урон в `EnemyHealth` (`CombatHealth : Health`) і сповіщає `BodyModuleHost` (`IBodyHitModule`, `IBodyDeathModule`).
  - `EnemyHealth` (`Assets/Project/Scripts/Enemy/EnemyHealth.cs`) масштабує `MaximumHealth` через `EnemyAdaptationData` та `PlayerProfileManager`, зменшує урон залежно від адаптації до зброї (`GetDamageResistanceMultiplier`).
- **Розчленування та ефекти**:
  - `DetachablePart` (`Assets/Project/Scripts/Services/Dismemberment/DetachablePart.cs`): вимикає `SkinnedMeshRenderer`, спавнить фізичну копію кінцівки з `Rigidbody` і струменем крові (`bloodJetPrefab`).
  - `BodyFXModule` (`Assets/Project/Scripts/Services/FX/Body/BodyFXModule.cs`): пулені ефекти крові/влучань через `BodyFXPlayer` з бюджетом `CrowdParticleBudget`.
  - `BloodDecalSpawner` (`Assets/Project/Scripts/Services/FX/Blood/BloodDecalSpawner.cs`): малює кров на поверхнях через `BloodField.TryPaint(...)`.
- **Зброя, смерть, дроп**:
  - `EnemyWeapon` (`Assets/Project/Scripts/Enemy/EnemyWeapon.cs`): при смерті від'єднує зброю як `Rigidbody`.
  - `EssenceCrystalDrop` (`Assets/Project/Scripts/Enemy/EssenceCrystalDrop.cs`): спавнить пулені кристали есенції (`PickupEssenceCrystal`).
  - `EnemyDeath` (`Assets/Project/Scripts/Enemy/EnemyDeath.cs`): ховає меші, додає очки (`ScoreManager`) і вбивства (`KillsStatisticManager`), запускає `DissolveEffect`.
- **Спавнери та зони**:
  - `EnemySpawner` (`Assets/Project/Scripts/Level/EnemySpawner.cs`): спавнить ворогів у `EnemySpawnPoint[]` через `Awaitable`.
  - `EnemyZone` (`Assets/Project/Scripts/AI/EnemyZone.cs`): відстежує групу ворогів, підіймає тривогу (`AlertAllEnemies`), викликає `OnCleared` після знищення всіх ворогів.

---

## 6. Префаби та ScriptableObjects

- **Префаби**:
  - `Assets/Project/Prefabs/Characters/Enemies/Patamorph/Corpse/Corpse.prefab` (`CorpseRagdoll.prefab`)
  - `Assets/Project/Prefabs/Characters/Enemies/Patamorph/Infantryman/Infantryman.prefab` (`InfantrymanProjectile.prefab`, `InfantrymanProjectileBlue.prefab`)
  - `Assets/Project/Prefabs/Characters/Enemies/Patamorph/Drone/Arc/ArcDronePatamorph.prefab` (`ArcDronePatamorphProjectile.prefab`, `ArcProjectileBlue.prefab`)
  - `Assets/Project/Prefabs/Characters/Enemies/Patamorph/Drone/Line/LineDronePatamorph.prefab` (`LineProjectilePurple.prefab`)
  - `Assets/Project/Prefabs/Characters/NPC/HumanMannequin/HumanMannequin.prefab`
- **Дані (`Assets/Project/ScriptableObjects/AI/`)**:
  - `Enemies/Corpse/CorpseData{Easy,Normal,Hard}.asset`
  - `Enemies/Infantryman/InfantrymanData{Easy,Normal,Hard}.asset`
  - `NPC/HumanMannequin/HumanMannequinData.asset`
  - `Vision/Patamorph/CorpseVision.asset`, `InfantrymanVision.asset`, `InfantrymanVisionAttack.asset`

---

## 7. Критичні місця для мультиплеєра

Хоча `EnemyVisionWithSuspicion` уже шукає цілі у списку `EntityAIDataHandler.All` (що полегшує підтримку кількох гравців), у коді ворогів є жорсткі прив'язки до одного локального гравця:

1. **Пряме звернення до `PlayerDependencies.Instance`**:
   - `EnemyVisionWithSuspicion.IsTargetAlive(Transform)`: перевіряє `PlayerDependencies.Instance.PlayerHealth`.
   - `FlyingEnemyBase<T>` та `ArcDronePatamorph.Alert`: перенаправляють ціль на `PlayerController.CenterTransform`, порівнюючи з `PlayerDependencies.Instance.PlayerController.gameObject`.
   - `Corpse.GetTargetSpeed(Transform)`: читає швидкість із `PlayerDependencies.Instance.PlayerController`.
   - `EnemyHealth.GetCurrentWeapon()`: визначає зброю нападника через `PlayerDependencies.Instance.WeaponInventory.CurrentSelectBaseWeapon` (для адаптації), замість отримання зброї від джерела урону.
   - `EssenceCrystalDrop`: кешує одного `PlayerController` та `HealController`.
   - `EnemySpawner.GetPlayerStruggle()`: оцінює складність за станом одного `PlayerHealth` і `HealController`.
2. **Статичний `PatamorphHive.Player`**:
   - Задається один раз у `PatamorphHiveObserver.Start()`. Використовується у `PatamorphHive.IsPlayer(Transform)` та `NotifyAttackTelegraphed`.
3. **Глобальні статичні трекери**:
   - `EnemyAdaptationData` (`EnemyHealth.cs`) - статичний трекер урону/вбивств по зброї.
   - `EnemyDamageData.GlobalDamageMultiplier` - глобальний множник урону.
4. **Модель авторитетності**:
   - AI (`EnemyManager`, `NavmeshManager`, `EnemyVisionManager`, `EnemySocialManager`, `EnemySpawner`) має виконуватись лише на хості/сервері. Клієнти повинні отримувати позиції, повороти, стани анімації, події атак, розчленування (`DetachablePart`) та смерті (`EnemyDeath`).
