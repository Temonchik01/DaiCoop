# Технічний опис режиму Bloodstorm

**Bloodstorm** - нескінченний хвильовий режим виживання на аренах з динамічним масштабуванням складності, випадковими подіями між/під час хвиль, внутрішньою валютою, магазином у хабі, музичним альбомом та таблицею лідерів.

---

## 1. Сцени режиму

- **Хаб**: `Assets/Project/Scenes/BloodStorm/Hub/BloodstormHUB.unity`.
- **Арени у білді**:
  - `Assets/Project/Scenes/BloodStorm/Arena/Hospital/Hospital.unity`
  - `Assets/Project/Scenes/BloodStorm/Arena/Backrooms/The Lobby/TheLobbyBloodstorm.unity`
  - `Assets/Project/Scenes/BloodStorm/Arena/Backrooms/The Pool/ThePoolBloodstorm.unity`
  - `Assets/Project/Scenes/BloodStorm/Arena/CrogisInstitute/CrogisInstituteArena.unity`
- **Розробницькі арени**: `Arena1.unity`, `Arena2.unity` (`ConstantWave`).

---

## 2. Життєвий цикл хвиль (`BloodstormManager`)

- Файл: `Assets/Project/Scripts/Level/Bloodstorm/BloodstormManager.cs` (`Daisen.Level.BloodstormManager`).
- Конфігурація: `BloodstormData` (`Assets/Project/Scripts/Level/Bloodstorm/BloodstormData.cs`) - задає `waitTime` (час очікування між хвилями, за замовчуванням 6с) та затримки активації ворогів (`minActivationDelay`, `maxActivationDelay`).
- **Стартові налаштування**:
  - Ініціалізує `UnityEngine.Random.InitState` (випадковий сід або `customSeed`).
  - Якщо `BloodstormStaticData.IsTestingLocation == true`, спавнить `toolPanelPrefab` (режим тестування арени) і вимикає стандартний хвильовий цикл.
  - Інакше бере стартову хвилю з `BloodstormStaticData.StartWave` (можна почати вище 1-ї хвилі, не більше `MaxWave / 2`).
- **Логіка спавну та масштабування**:
  - Підраховує живих ворогів по масиву `BloodstormSpawnPoint[] spawnPoints`.
  - Коли всі вороги знищені (`aliveCount == 0 && !_isSpawning`), запускається таймер `_nextWaveTime = Time.time + bloodstormData.WaitTime` і скидається тривога в `EnemyZone.ResetAlert()`.
  - Функція `ReduceTimeToNextWave(float)` дозволяє достроково запустити хвилю (подія `BloodstormEarlyStartEvent`).
  - **Динамічне масштабування (`useDynamicScaling`)**: аналізує швидкість зачистки попередньої хвилі (`timePerEnemy = _lastWaveClearTime / effectiveEnemyCount`). При швидкій зачистці (`<= fastClearTimePerEnemy`) додає більше ворогів (`minIncreaseGoodPerformance..maxIncreaseGoodPerformance`), при повільній - менше або спрацьовує шанс зупинки росту (`stallChancePoorPerformance`).
  - Асинхронний спавн (`SpawnWaveAsync`) використовує `Awaitable<GameObject>` та патерн квитків (`_operationId`), потім послідовно активує заспавнених ворогів (`ActivateEnemiesSequenceAsync`).
- **Події**: `OnWaveStarted(int wave)`, `OnEnemyKilled`.

---

## 3. Хаб, збереження, валюта та лідерборди

- **Хаб (`BloodstormHubManager`)**: `Assets/Project/Scripts/Level/Bloodstorm/BloodstormHubManager.cs`.
  - При вході до хабу перераховує зароблені гроші з `BloodstormStaticData.Money` у `CurrencySystem`, виплачує щомісячну стипендію (`BloodstormStipend`), зберігає рекорди (`MaxWave`, `MaxKillCount`, `MaxScore`) у `BloodstormSave` через `ProfileSystem`.
  - Дозволяє налаштувати `StartWave` (до `MaxWave / 2`).
- **Статичні дані забігу (`BloodstormStaticData`)**: `Assets/Project/Scripts/Level/Bloodstorm/BloodstormStaticData.cs`.
  - Зберігає `Money`, `GlobalMoney`, `LastWave`, `LastKillCount`, `LastScore`, `StartWave`, `IsTestingLocation`. Скидається при перезавантаженні домену через `[RuntimeInitializeOnLoadMethod]`.
- **Рахунок та статистика**:
  - `ScoreManager` (`Assets/Project/Scripts/Services/ScoreSystem/ScoreManager.cs`) - веде `_currentScore` та `_scoreMultiplier` (`AddScore`, `AddScoreMultiplier`).
  - `KillsStatisticManager` (`Assets/Project/Scripts/Services/ScoreSystem/Kills/KillsStatisticManager.cs`).
- **Лідерборди**:
  - `BloodstormLeaderboard` (`Assets/Project/Scripts/Services/Bloodstorm/BloodstormLeaderboard.cs`), `LeaderboardService`, `SteamLeaderboardProvider`.
- **Завершення забігу**:
  - `BloodstormEndScreen`, `BloodstormEndScreenHUD` (`Assets/Project/Scripts/Services/Bloodstorm/BloodstormEndScreenHUD.cs`).

---

## 4. Події Bloodstorm (`BloodstormEventManager`)

- Файл: `Assets/Project/Scripts/Services/Bloodstorm/BloodstormEventManager.cs` (`Daisen.Level.BloodstormEventManager`).
- Знаходить на сцені всі об'єкти `BloodstormEvent` та ініціалізує їхні `IBloodstormEvent` (`Init(BloodstormManager)`).
- Між хвилями вирішує, чи активувати подію:
  - Враховує `globalEventChance` (20%), прогресивний бонус за кожні `waveIntervalForBaseChanceIncrease` (11) хвиль, та систему "anti-boredom" (`chanceIncrementPerWave`, гарантована подія після `maxWavesWithoutEvent` хвиль, старт не раніше `minWaveToStart..maxWaveToStart`).
  - Обирає випадкову подію за вагою (`BloodstormEventData.weight`), не повторюючи `_lastPlayedEvent`.
  - Активує подію за `triggerLeadTime` секунд до старту хвилі або в момент `OnWaveStarted`.

### Реалізовані події
- `BloodstormEssenceHungerEvent` - модифікатор голоду есенції.
- `BloodstormHeatBreachEvent` - порушення теплового режиму (перегрів/опір теплу, пов'язано з `BloodstormHeatResistanceUI`).
- `BloodstormMoveOrDieEvent` - вимога постійного руху.
- `BloodstormEarlyStartEvent` - можливість дострокового старту хвилі.
- **Shuffle Time (`ShuffleTimeManager`)**:
  - Файл: `Assets/Project/Scripts/Services/Bloodstorm/CustomEvents/ShuffleTime/ShuffleTimeManager.cs`.
  - Ставить гру на паузу (`PauseManager.Instance.Pause(false)` + `BlockPause()`), показує курсор і відкриває вибір з `2..5` випадкових карт (`ShuffleTimeCardData`).
  - Карти (`Assets/Project/Scripts/Services/Bloodstorm/CustomEvents/ShuffleTime/Cards/`): `ShuffleTimeDamageResistanceCard`, `ShuffleTimeFortunaCard`, `ShuffleTimeHarvestCard`, `ShuffleTimeJuventasCard`, `ShuffleTimeLibraCard`, `ShuffleTimeMercatorCard`, `ShuffleTimeSpoliaCard`, `ShuffleTimeTerminusCard`, `ShuffleTimeViaticumCard`.
- **Weapon Casino (`WeaponCasinoManager`)**:
  - Файл: `Assets/Project/Scripts/Services/Bloodstorm/CustomEvents/WeaponCasino/WeaponCasinoManager.cs`.
  - Крутить слоти (`WeaponCasinoSlotUI`) і тимчасово замінює інвентар гравця (`PlayerDependencies.Instance.WeaponInventory`) на випадкову зброю (`PickupWeaponToSlot`). Має `RestoreDefaultProfile()` для повернення вихідного інвентарю.

---

## 5. Музична система (`AlbumBloodstormManager`)

- Директорія: `Assets/Project/Scripts/Services/Bloodstorm/Music/`.
- `AlbumBloodstormManager`, `BloodstormMusicPlayManager`, `BloodstormMusicPreviewPlayer`, `BloodstormOfficialTrackList`, `BloodstormTrack`.
- Дозволяє вибирати офіційні треки або кастомні треки з папки `CustomMusic` для бою на аренах.

---

## 6. Критичні моменти для мультиплеєра

1. **Авторитетність `BloodstormManager` та спавну**:
   - Генерація сідів (`Random.InitState`), розрахунок кількості ворогів, вибір `BloodstormSpawnPoint` і спавн ворогів мають відбуватися **тільки на хості/сервері**.
2. **Синхронізація подій (`BloodstormEventManager`)**:
   - Рішення про вибір події та її активацію має приймати хост і розсилати клієнтам.
   - **Shuffle Time**: у поточній реалізації `ShuffleTimeManager` ставить на паузу всю гру через `PauseManager.Pause(false)`. У кооперативі пауза для одного гравця ламатиме іншого - або вибір карт має відбуватися без повної зупинки симуляції (або синхронна пауза для всіх), а модифікатори карт мають застосовуватися до конкретного гравця чи всієї команди.
   - **Weapon Casino**: напряму звертається до `PlayerDependencies.Instance.WeaponInventory`. У мультиплеєрі потрібно крутити казино/видавати зброю для кожного гравця індивідуально.
3. **Завершення гри та респавн**:
   - Зараз смерть одного `PlayerHealth` веде до екрану завершення (`BloodstormEndScreen`). У кооперативі поразка має наставати лише тоді, коли мертві всі гравці (або має бути механіка ревайву між хвилями).
4. **Статичний стан `BloodstormStaticData`**:
   - Гроші, рахунок, стартова хвиля зберігаються у статичних полях і `BloodstormSave`. При кооперативному запуску хост повинен ініціювати `StartWave` та стан забігу для всіх клієнтів.
