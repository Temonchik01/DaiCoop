# Загальний технічний опис проєкту Daisen

Документ призначений для розробників та модерів, які працюють над мультиплеєрною модифікацією гри **Daisen**. Тут описано рушій, пакети, структуру проєкту, життєвий цикл сцен, глобальні менеджери, систему збережень, вводу та критичні для мережевої синхронізації точки зв'язування (синглтони і статичні поля).

---

## 1. Версія рушія та ключові пакети

- **Unity**: `6000.3.25f1` (`ProjectSettings/ProjectVersion.txt`).
- **Рендеринг**: Universal Render Pipeline (`com.unity.render-pipelines.universal` `17.3.0`), Visual Effect Graph (`17.3.0`), `RealToon`, `com.cqf.urpvolumetricfog`.
- **Ввід**: Unity Input System (`com.unity.inputsystem` `1.20.1`).
- **UI та локалізація**: `com.unity.ugui` (`2.0.0`), `com.unity.localization` (`1.5.14`), `DTT.ProceduralUI`, `Assets/UI Toolkit`.
- **Анімації та твінінг**: `PrimeTween` (`com.kyrylokuzyk.primetween`), `HonamiAnimationSystem` (кастомна система таймлайну/катсцен `HonamiDirector`).
- **AI та навігація**: `com.unity.ai.navigation` (`2.0.17`), `GideON` (`GideON.Core`, `GideON.Unity` - utility/needs AI), кастомна FSM та `PhysicalNavAgent`.
- **Платформа та інтеграції**: `com.rlabrecque.steamworks.net`, `com.discord.game-sdk` (`3.1.0`), `com.unity.addressables` (`4.1.2`).

---

## 2. Структура директорій

### Корінь репозиторію
- `Assets/Project/` - основні ігрові асети та скрипти (`Scripts`, `Scenes`, `Prefabs`, `ScriptableObjects`, `2DAssets`, `3DAssets`, `AudioAssets`, `Dialogues`, `Localization`, `Shaders`, `Timeline`, `VFX`, `Voices`).
- `Assets/DTT/`, `Assets/GideON/`, `Assets/HonamiAnimationSystem/`, `Assets/RealToon/` - сторонні або модульні підсистеми зі своїми `.csproj`.
- `Docs/` - дизайн-документація (лор, зброя, сценарій, персонажі).
- `CustomMusic/` та `BloodstormAlbum/` - музика для режиму Bloodstorm.
- `input_bindings.json` - файл збереження перепризначень клавіш (у папці гри).

### Основні простори імен та папки в `Assets/Project/Scripts/`
- `AI/` та `Enemy/` - інтелект патаморфів та NPC, бачення, навігація, мутації, бойові стани.
- `Player/` - контролер гравця, камера, здоров'я, лікування, паркур/слайд/рейл-грайнд, профіль адаптивного бою (`Profile/`).
- `Weapon/` та `Inventory/` - базова зброя (`BaseWeapon`), модулі зброї, температура, віддача, інвентар та лоадаути.
- `Level/` - логіка рівнів (`Bloodstorm/`, `TrainingSphere/`, `MoveTool/`, `Destruction/`, `Events/`, `Interactable/`, `Builder/`).
- `Managers/` - сценні та глобальні менеджери (`InputManager`, `PauseManager`, `TimeManager`, `HealthManager`, `WeaponManager`, `WeaponTemperatureManager`, `EnemyManager`, `EnemySocialManager`, `EnemyDamageManager`, `AudioManager`, `ConfigManager`, `Objective/`).
- `Services/` - сервіси (`Startup/`, `Scene/`, `SaveSystem/`, `Config/`, `ObjectPool/`, `Health/`, `Difficulty/`, `ScoreSystem/`, `Leaderboard/`, `Bloodstorm/`, `Dismemberment/`, `FX/`, `Parry/`, `Melee/`, `ProjectTile/`, `Steamworks/`).
- `ToolPanel/` - меню спавну та налаштувань у Sandbox.
- `UI/` - інтерфейс HUD, меню, екранів результатів, трекованих барів, хінтів.
- `CarletEcosystem/` - внутрішньоігрова ОС (`CarletOS`, `CDE`, `CarletTouch`) для комп'ютерів/пристроїв у світі.

---

## 3. Шари та теги (`ProjectSettings/TagManager.asset`)

### Теги
- `CutsceneCamera`

### Шари (`Layers`)
- `0: Default`
- `1: TransparentFX`
- `2: Ignore Raycast`
- `3: WeaponHand` (руки та зброя від першої особи)
- `4: Water`
- `5: UI`
- `6: Player`
- `7: Enemy`
- `8: InteractRaycast`
- `9: PlayerFPSBody`
- `14: BodyCollider` (хітбокси `BodyHealth`)
- `15: ProjectTile` (проєктайли)
- `17: AimPostProccessing`
- `18: WeaponHand_VFX`
- `19: 3DUI`
- `30: Anime_Characters`
- `31: Anime_FPS_Hands`

---

## 4. Ініціалізація, сцени та завантаження

### Порядок сцен у білді (`ProjectSettings/EditorBuildSettings.asset`)
1. `InitByStart` (`Assets/Project/Scenes/Service/InitByStart.unity`) - точка входу.
2. `Disclaimer`, `SplashScreen`, `MainMenu`.
3. **Sandbox**: `Sandbox`, `SandboxTrainingSpheres`.
4. **Bloodstorm**: `BloodstormHUB`, `Hospital`, `TheLobbyBloodstorm`, `ThePoolBloodstorm`, `CrogisInstituteArena` (та тестові/розробницькі арени `Arena1`, `Arena2` поза білдом).
5. **Service**: `SceneLoader`.
6. **Training Sphere**: `TrainingSpheresMenu`, `TrainingSphereEndScreen`, `TheBulk`, `Tutorial01..03`, `Ignis01..07`, `Lumen01..04`, `Arx01..03`.

### Потік запуску та завантаження гри (`CentralLoader` та `BasicSceneLoader`)
1. **Точка входу (`InitByStart.unity`)**:
   - `Daisen.Services.Startup.CentralLoader` (`Assets/Project/Scripts/Services/Startup/CentralLoader.cs`) у `Start()` запускає корутину `LoadingSequence(ticket)`.
   - Послідовно виконує список `StartupModule` (`Assets/Project/Scripts/Services/Startup/Modules/`), сумуючи їхні ваги (`Weight`) для прогрес-бару `TrackedBarUI`:
     - `ConfigStartupModule` - ініціалізує налаштування через `ConfigLoad` (`AudioConfig`, `GameplayConfig`, `MouseConfig`, `KeyboardConfig`, `GamepadConfig`, `QualityConfig`, `DisplayConfig`, `UIConfig`).
     - `InputStartupModule` - прогріває `InputManager` (`WarmUp()`).
     - `EventStartupModule`, `PrimeTweenStartupModule` - ініціалізація подій та `PrimeTween`.
     - `TMPFontStartupModule`, `UIWarmupStartupModule` - прогрів шрифтів `TextMeshPro` та UI.
     - `AudioWarmupStartupModule`, `AnimationWarmupStartupModule` - прогрів аудіо та аніматорів.
     - `ShaderWarmupModule` - прогрів шейдерів (`ShaderWarmup`), щоб уникнути фрізів у бою.
     - `GarbageCollectionStartupModule` - очищення пам'яті перед переходом.
   - Після завершення (`onAllCompleted`) `CentralLoader` викликає `loadSceneUI.LoadSceneData()` і скидає `Application.backgroundLoadingPriority = ThreadPriority.Normal`.
2. **Ланцюжок стартових сцен**:
   - `InitByStart` -> `Disclaimer` -> `SplashScreen` -> `MainMenu`.
3. **Асинхронне завантаження сцен (`BasicSceneLoader`, `SceneLoading`, `LoadSceneUI`)**:
   - `SceneLoading.sceneToLoad` (`Assets/Project/Scripts/Services/Scene/SceneLoading.cs`) - статичне поле з назвою цільової сцени (скидається при `SubsystemRegistration`).
   - `LoadSceneUI` (`Assets/Project/Scripts/UI/LoadSceneUI.cs`) - UI-компонент для кнопок/тригерів: може або задати сцену в `BasicSceneLoader.Instance.AddScene(name)` (для переходу через `SceneLoader.unity`), або завантажити напряму через `SceneManager.LoadSceneAsync(...)` / `LoadScene(...)`.
   - `BasicSceneLoader` (`Assets/Project/Scripts/Services/Scene/BasicSceneLoader.cs`) вантажить `SceneLoading.sceneToLoad` з `allowSceneActivation = false`, чекає `progress >= 0.9f`, пропускає `warmupFrames` (5 кадрів) і активує сцену при виклику `LoadScene()`. При активації (`OnSceneLoaded`) примусово відновлює `Time.timeScale = 1f`.

### Вибір режиму та Build Variants
- У `MainMenu.unity` гравець обирає один із режимів, що завантажує відповідну вхідну сцену через `LoadSceneUI` / `BasicSceneLoader`:
  - **Bloodstorm** -> `BloodstormHUB.unity`
  - **Training Sphere** -> `TrainingSpheresMenu.unity`
  - **Sandbox** -> `Sandbox.unity` (або `SandboxTrainingSpheres.unity`)
- Доступність режимів, категорій (наприклад, у `TrainingCategorySO`) та кнопок меню контролюється системою `BuildVariants` (`Assets/Project/Scripts/Services/BuildVariants/`):
  - `BuildVariant` (`BuildVariant.Current`) - активний профіль білду (у білді підвантажується через Preloaded Assets, в Editor береться з `BuildProfile`).
  - `BuildFeature` (`IsEnabled`) - ScriptableObject-прапорець фічі, який перевіряється компонентами `BuildFeatureGate`, `BuildFeatureButtonLock`, `BuildFeatureText`.

---

## 5. Глобальні менеджери та сервіси

### Ввід (`InputManager`)
- Файл: `Assets/Project/Scripts/Managers/InputManager.cs` (`Daisen.Managers.InputManager`).
- `DontDestroyOnLoad` синглтон (`InputManager.Instance`).
- Клонує `InputSystem_Actions`, надає карти дій: `Player`, `UI`, `DebugKey`, `PhotoMode`, `RubiksCube`, `BuildTool`.
- Автоматично визначає пристрій (`Controls.KeyboardAndMouse` vs `Controls.Gamepad`), керує станом курсора (`ShowCursor()`, `HideCursor()`), вібрацією геймпада та збереженням біндів у `input_bindings.json`.

### Пауза і час (`PauseManager` і `TimeManager`)
- `PauseManager` (`Assets/Project/Scripts/Managers/Pause/PauseManager.cs`):
  - Сценний синглтон. Веде список `IPausable` (`OnPause()`, `OnUnpause()`).
  - Має блокування паузи (`BlockPause()`, `UnblockPause()`) та перевірку активних катсцен `HonamiDirector.IsAnyActiveWithTag("Cutscene")`.
- `TimeManager` (`Assets/Project/Scripts/Managers/TimeManager.cs`):
  - Керує `Time.timeScale` через `Pause()`, `Resume()` та ефект hit-stop `SlowDownTime(targetScale, duration, delay)` з використанням патерну квитків (`_restoreTicket`) та `Awaitable`.

### Здоров'я (`HealthManager`)
- Файл: `Assets/Project/Scripts/Managers/HealthManager.cs`.
- Сценний синглтон, який реєструє всі `Health` та `IHitableDamage` у словниках (`_healthRegistry`, `_iHitableRegistered`) з пошуком вгору по ієрархії (`transform.root` / `parent`).
- Генерує глобальні події `OnDamage(Health, GameObject)`, `OnHeal(Health)`, `OnDie(Health, GameObject)`.

### Пулінг об'єктів (`PoolManager`)
- Файл: `Assets/Project/Scripts/Services/ObjectPool/PoolManager.cs`.
- Сценний синглтон зі словником `Dictionary<string, ObjectPool>` за рядковим ключем (`CreatePool(key, prefab, initialSize)`, `GetPool(key)`).
- Має механізм відкладеного повернення `ReturnAfterDelay(pool, obj, delay)`.

### Система збережень, профілів та конфігурації
1. **`SaveSystem` (`Assets/Project/Scripts/Services/SaveSystem/SaveSystem.cs`)**:
   - Статичний клас, зберігає JSON (`JsonUtility`) у `Application.persistentDataPath/Saves` (та вміє мігрувати старі теки `Bloodstorm`, `TrainingSpheres`, `EmiliaPhone` з кореня `persistentDataPath`).
   - Використовує XOR-шифрування (`UseEncryption = true`) і атомарний запис `WriteAtomically` (запис у `.tmp` з подальшим `File.Replace` / `File.Move`), щоб краш не пошкодив збереження.
   - Окремі методи `*InGameFolder` зберігають файли у папці гри (так зберігається `input_bindings.json`).
2. **`ProfileSystem` та `ProfileService` (`ProfileSystem.cs`, `ProfileService.cs`)**:
   - Організує збереження у ієрархію `Saves/<CategoryName>/<ProfileName>/<fileName>.json`.
   - Якщо категорія або профіль не вибрані, працює в режимі тимчасового кешу в пам'яті (`_vacuumCache`).
   - `ProfileService` (`MonoBehaviour`-обгортка для UI-кнопок) також очищує дані CarletOS (`CarletAccountStore.DeleteAll()`) та CarletTouch (`CarletTouchManager.PlayerPhoneDirectory`).
3. **`PlayerProfileManager` (`Assets/Project/Scripts/Player/Profile/PlayerProfileManager.cs`)**:
   - Автоматично створюється на кожній сцені через `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]` (`SceneManager.sceneLoaded`).
   - Зберігає `adaptive_combat_profile.json` (статистику точності, мілі, кайтингу, перегріву, пам'ять `PatamorphHive`) з коефіцієнтом загасання між сесіями (`sessionDecay = 0.85f`).
4. **Конфігурація налаштувань (`SettingsManager`, `ConfigLoad`, `ConfigManager`)**:
   - `SettingsManager` (`Assets/Project/Scripts/Services/Config/SettingsManager.cs`) зберігає всі налаштування графіки, аудіо, вводу та HUD у `PlayerPrefs` за ключами `ConfigKeyConstant`.
   - При зміні налаштувань `ConfigManager` сповіщає підписників `IConfigurable.UpdateConfiguration()`.

### Складність (`DifficultyManager`)
- Файл: `Assets/Project/Scripts/Services/Difficulty/DifficultyManager.cs`.
- Сповіщає зареєстрованих `IDifficulty` про зміну `DifficultyStatic.CurrentDifficulty` (`Easy`, `Normal`, `Hard`).

---

## 6. Критичні точки для мультиплеєрного моду

При портуванні гри в мультиплеєр модерам потрібно звернути увагу на такі архітектурні особливості:

1. **Глобальний `PlayerDependencies.Instance`**:
   - Вся гра (зброя, вороги, UI, `WeaponManager`, `WeaponTemperatureManager`, `PlayerProfileManager`, `SpawnItemButton`, `MoveTool`) звертається до одного статичного `PlayerDependencies.Instance`.
   - У мультиплеєрі цей патерн треба замінити на розрізнення **LocalPlayer** (для HUD, камери, вводу, аудіо) та **PlayerRegistry / списку гравців** (для AI, хітбоксів, тригерів та реплікації).
2. **`InputManager.Instance` без прив'язки до конкретного Player**:
   - `PlayerController`, `FPSCamera`, `Slide`, `PlayerJump`, `HealController`, `BaseWeapon` читають `InputManager.Instance` напряму. Віддалені гравці не повинні читати локальний `InputManager`.
3. **Маніпуляція `Time.timeScale` у `TimeManager` та `PauseManager`**:
   - Hit-stop (`SlowDownTime`) та пауза (`Time.timeScale = 0f`) змінюють глобальний `Time.timeScale`. У мережевій грі пауза не повинна зупиняти симуляцію інших гравців, а hit-stop має бути або локально-візуальним, або вимкненим у мультиплеєрі.
4. **Статичні стани між сценами (`[RuntimeInitializeOnLoadMethod]`)**:
   - `SceneLoading`, `BloodstormStaticData`, `TrainingSphereStaticData`, `DifficultyStatic`, `EnemyAdaptationData`, `PatamorphHive` зберігають дані у статичних полях. У кооперативі їх потрібно синхронізувати з хостом при підключенні або зміні сцени.
5. **`PoolManager` без мережевих ID**:
   - Пули створюються локально за рядковим ключем. Для мережевих проєктайлів, дропів (`EssenceCrystalDrop`) і ворогів потрібна синхронізація спавну/деспавну через мережеві ID.
6. **Локальний `PlayerProfileManager`**:
   - Автоматично спавнить `[Daisen PlayerProfile Manager]` на кожній сцені і керує адаптацією ворогів (`EnemyHealth`) та `PatamorphHive`. У мультиплеєрі рішення AI та адаптація мають працювати на стороні хоста/сервера.
