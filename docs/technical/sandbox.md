# Технічний опис режиму Sandbox

**Sandbox** - режим вільної гри з панеллю інструментів (`ToolPanel`), меню спавну об'єктів/ворогів/зброї (`SpawnMenu`), інструментом переміщення об'єктів (`MoveTool`), налаштуваннями світу/гравця та системою вибору локацій.

---

## 1. Сцени та вибір локації

- **Основні сцени**:
  - `Assets/Project/Scenes/Sandbox/Sandbox.unity`
  - `Assets/Project/Scenes/Sandbox/TrainingSpheres/SandboxTrainingSpheres.unity`
- **Тестування арен Bloodstorm**: у режимі тестування (`BloodstormStaticData.IsTestingLocation == true`) `BloodstormManager` також спавнить префаб `toolPanelPrefab`.
- **UI вибору локацій**: `Assets/Project/Scripts/UI/Sandbox/` (`SandboxLocationUI.cs`, `SandboxLocationButton.cs`, `SandboxLocationData.cs`).

---

## 2. Панель інструментів (`ToolPanelManager`)

- Файл: `Assets/Project/Scripts/ToolPanel/Core/ToolPanelManager.cs` (`Daisen.ToolPanel.Core.ToolPanelManager` : `IPausable`).
- Інтерфейс модулів: `IToolPanelModule` (`Initialize(ToolPanelManager)`, `SetActive(bool)`).
- При `Awake()` знаходить усі дочірні `IToolPanelModule`, ініціалізує їх і закриває панель (`SetPanelActive(false)`).
- Реєструється у `PauseManager.Instance` (при паузі автоматично закриває панель `OnPause()`).
- Перед відкриттям перевіряє `PlayerDependencies.Instance.IsPlayerLocked`. Якщо гравець заблокований (мертвий, у катсцені тощо), панель не відкривається.

### Модулі налаштувань (`Assets/Project/Scripts/ToolPanel/Settings/`)
- `ToolbarInputModule.cs` - обробка гарячої клавіші відкриття/закриття панелі.
- `CursorStateModule.cs` - вмикання/вимикання курсора при відкритті панелі.
- `BlockPlayerModule.cs`, `BlockCameraModule.cs`, `BlockWeaponModule.cs`, `BlockPauseModule.cs` - блокування керування гравцем, камерою, зброєю або паузою.
- `GodModeModule.cs` - безсмертя (`Health.SetGodModeState`).
- `FlyModeModule.cs` - режим польоту (`PlayerFlyMode`).
- `PlayerGhostModeModule.cs` - режим привида (проходження крізь стіни / ігнорування AI).
- `DisableWeaponTemperatureModule.cs` - вимкнення нагріву зброї.
- `TimeScaleModule.cs` - зміна швидкості часу (`TimeManager` / `Time.timeScale`).
- `AIToggleModule.cs`, `BlockAIMovementModule.cs` - глобальне ввімкнення/вимкнення AI та руху ворогів.
- `KillEnemiesModule.cs`, `KillPlayerModule.cs`, `KillSpawnedObjectsModule.cs` - швидке знищення ворогів, гравця або заспавнених об'єктів.
- `RebuildNavMeshModule.cs` - перебудова NavMesh у реальному часі.

---

## 3. Меню спавну (`SpawnMenu`)

- Директорія: `Assets/Project/Scripts/ToolPanel/SpawnMenu/`.
- **Дані**:
  - `SpawnCategoryData` (`Data/SpawnCategoryData.cs`) - категорія спавну (наприклад, Патаморфи, пропси, зброя) зі списком `SpawnItemData`.
  - `SpawnItemData` (`Data/SpawnItemData.cs`) - `ItemName`, `Icon`, `Prefab`.
  - `SpawnedObjectsTracker` (`Data/SpawnedObjectsTracker.cs`) - статичний трекер усіх заспавнених у сесії об'єктів (очищується у `SpawnMenuUI.OnDestroy()`, використовується `KillSpawnedObjectsModule`).
- **UI та позиціонування**:
  - `SpawnMenuUI` (`UI/SpawnMenuUI.cs` : `IToolPanelModule`): генерує кнопки категорій (`SpawnCategoryButton`) та предметів (`SpawnItemButton`), підтримує пам'ять фокусу для геймпада (`UIPanelFocusMemory`).
  - При затисканні AltShoot (`InputManager.Instance.IsPressedAltShooting()`) ховає курсор і дозволяє переміщувати точку спавну (`SpawnVisualizerModule.CurrentSpawnPosition`) рухом миші/стика по площині камери з рейкастом до землі.
  - `SpawnVisualizerModule` (`UI/SpawnVisualizerModule.cs`): візуалізує прев'ю місця спавну (`CurrentSpawnPosition`, `CurrentSpawnNormal`, `HasValidHit`).
  - `SpawnItemButton` (`UI/SpawnItemButton.cs`): інстанціює `itemData.Prefab`, реєструє в `SpawnedObjectsTracker` і вирівнює позицію за `SpawnPivot` (або за нижньою межею `Collider.bounds`, щоб об'єкт не провалювався під підлогу).

---

## 4. Інструмент переміщення (`MoveTool`)

- Файл: `Assets/Project/Scripts/Level/MoveTool/MoveTool.cs` (`Daisen.Level.MoveTool.MoveTool` : `BaseWeapon`).
- Реалізований як зброя гравця (`CanBeAutoSwapped => false`).
- **Механіка роботи**:
  - **Захоплення (`TryGrab`)**: пускає рейкаст із камери (`PlayerDependencies.Instance.FPSCamera.WorldCamera`) на відстань `maxGrabDistance` (50м). Ігнорує об'єкти з `MoveToolIgnore` або `IMovingPlatform`. Може захоплювати `Rigidbody` (включно з ієрархією `Joint`-ів через `CollectBodies`) або `EditableBlock`.
  - **Переміщення (`FixedUpdate` / `OnUpdate`)**: для `Rigidbody` вимикає гравітацію, ставить високий демпінг (`5f`) і задає `linearVelocity` до цільової точки перед камерою. Колесо миші змінює `_currentGrabDistance` (`minGrabDistance..maxGrabDistance`).
  - **Заморожування**: натискання AltShoot (`FreezeAndRelease`) фіксує об'єкт у просторі (kinematic/заморожений стан).

---

## 5. Особливості для мультиплеєра

1. **Мережевий спавн через `SpawnItemButton`**:
   - Зараз `SpawnItemButton` викликає локальний `Instantiate(itemData.Prefab, ...)`. У мультиплеєрі кнопка має надсилати запит на хост/сервер (наприклад, `SpawnItemRpc(categoryId, itemId, position, normal)`), щоб заспавнений ворог або проп з'явився у всіх гравців і мав `NetworkObject`.
2. **`ToolPanel` права доступу**:
   - Налаштування світу (`TimeScaleModule`, `AIToggleModule`, `KillEnemiesModule`, `RebuildNavMeshModule`) впливають на всю сцену. Їх потрібно або обмежити тільки для хоста, або синхронізувати як глобальні команди сервера.
   - Локальні налаштування (`FlyModeModule`, `GodModeModule`, `PlayerGhostModeModule`) мають застосовуватись лише до конкретного гравця.
3. **`MoveTool` у мережі**:
   - `MoveTool` напряму змінює `Rigidbody.linearVelocity` та `transform.position` захоплених об'єктів. Для мультиплеєра захоплення має передавати тимчасове володіння (ownership) мережевим об'єктом гравцю або виконуватись на стороні хоста.
4. **Спільний `SpawnedObjectsTracker`**:
   - Статичний список заспавнених об'єктів має підтримуватись на сервері, щоб `KillSpawnedObjectsModule` коректно деспавнив мережеві об'єкти.
