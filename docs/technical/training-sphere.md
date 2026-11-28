# Технічний опис режиму Training Sphere

**Training Sphere** - сюжетно-тренувальний режим із категоріями рівнів, системою розблокування, записом статистики та оцінок (12-бальна система), катсценами завершення рівня та секретним рівнем `TheBulk`.

---

## 1. Сцени та структура

- **Меню та екрани**:
  - `Assets/Project/Scenes/TrainingSphere/TrainingSpheresMenu.unity`
  - `Assets/Project/Scenes/TrainingSphere/TrainingSphereEndScreen.unity`
  - `Assets/Project/Scenes/Sandbox/TrainingSpheres/SandboxTrainingSpheres.unity`
- **Категорії та рівні**:
  - `Tutorial` (`Tutorial01` - `Tutorial03`)
  - `Ignis` (`Ignis01` - `Ignis07`)
  - `Lumen` (`Lumen01` - `Lumen04`)
  - `Arx` (`Arx01` - `Arx03`)
  - `TheBulk` (`Assets/Project/Scenes/TrainingSphere/TheBulk/TheBulk.unity`)

---

## 2. Конфігурація даних (`ScriptableObject`)

### `TrainingCategorySO`
- Файл: `Assets/Project/Scripts/Level/TrainingSphere/TrainingCategorySO.cs` (`Daisen.Level.TrainingCategorySO`).
- Поля:
  - `categoryName` (`LocalizedString`)
  - `accentColor` (`Color`)
  - `description` (`TrainingCategoryDescription`)
  - `avatarPrefab` (`GameObject`)
  - `levels` (`List<TrainingLevelSO>`)
  - `buildFeature` (`BuildFeature` - перевірка доступності категорії у поточному білд-варіанті через `IsAvailable`).
- Методи: `GetCompletionRatio()`, `GetFirstLevel()`, `GetNextLevel(TrainingLevelSO)`.

### `TrainingLevelSO`
- Файл: `Assets/Project/Scripts/Level/TrainingSphere/TrainingLevelSO.cs` (`Daisen.Level.TrainingLevelSO`).
- Поля:
  - `sceneName` (`string`) - назва сцени Unity.
  - `screenshot` (`Sprite`) - прев'ю рівня.
  - `requiredLevels` (`List<TrainingLevelSO>`) - залежності для розблокування.
  - `untrackedStatistics` (`List<string>`) - ключі статистики, які не записуються на цьому рівні (наприклад, `"Kills"`, якщо на рівні немає ворогів).
  - `gradeCriteria` (`List<StatisticsGradeCriterion>`) - критерії 12-бальної оцінки (наприклад, час у секундах).
- `IsUnlocked()`: повертає `true`, якщо `requiredLevels` порожній або хоча б один із вказаних рівнів пройдено.

---

## 3. Менеджер рівня, прогресія та збереження

### `TrainingSphereManager`
- Файл: `Assets/Project/Scripts/Level/TrainingSphere/TrainingSphereManager.cs`.
- Сценний синглтон (`TrainingSphereManager.Instance`, `TryGetInstance(out ...)`).
- При `Awake()`:
  - Знаходить `TrainingSphereEndScreen` та `StatisticsSession`.
  - Вимикає модулі статистики `StatisticsModule`, ключі яких є в `level.IsStatisticTracked(module.Key) == false`.
  - Передає `level.GradeCriteria` у `GradeStatisticsModule`.
  - Відновлює лічильник смертей на рівні з `TrainingSphereStaticData.Deaths` (щоб смерті накопичувались між рестартами рівня).
- `CompleteLevel()`:
  - Зупиняє запис статистики (`statistics.StopRecording()`).
  - Зберігає результат через `TrainingSphereSaveSystem.SetCompleted(level, true, statistics)`.
  - Скидає `TrainingSphereStaticData.Reset()` та викликає `OnLevelCompleted`.
- `OnDestroy()`: якщо рівень не пройдено в цій сесії, зберігає поточну кількість смертей у `TrainingSphereStaticData.SetDeaths(...)`.

### `TrainingSphereSaveSystem` та `TrainingSphereStaticData`
- `TrainingSphereSaveSystem` (`Assets/Project/Scripts/Level/TrainingSphere/TrainingSphereSaveSystem.cs`):
  - Зберігає список `TrainingSphereLevelSave` (`SceneName`, `IsCompleted`, `StatisticsRecord`) у файл `"TrainingSphereSave"` через `ProfileSystem`.
  - Надає методи `IsCompleted`, `CountCompleted`, `GetStatistics`, `TryGetTotalBestTime`, `SetCompleted`.
- `TrainingSphereStaticData` (`Assets/Project/Scripts/Level/TrainingSphere/TrainingSphereStaticData.cs`):
  - Статичний клас, що переживає перезавантаження сцени: `Deaths`, `CompletedCategory`, `BulkDestinationScene`.

---

## 4. Завершення рівня, катсцени та TheBulk

- `TrainingLevelCompleteTrigger` (`Assets/Project/Scripts/Level/TrainingSphere/TrainingLevelCompleteTrigger.cs`) та `TrainingSphereEndSequenceTrigger` активують завершення рівня.
- `TrainingSphereEndScreen` (`Assets/Project/Scripts/Level/TrainingSphere/TrainingSphereEndScreen.cs`):
  - `BeginEndSequence(delayOverride)`: блокує паузу (`PauseManager.Instance.BlockPause()`), чекає `startDelay` (використовує `Time.unscaledDeltaTime`), викликає `CompleteLevel()`, вмикає `endScreenObject` та запускає `HonamiDirector` (`director`).
  - Підтримує анімацію зникнення (`emiliaDissolve` через `DissolveEffect`).
  - **Механіка TheBulk**: із шансом `bulkChance` (за замовчуванням `0.02f` = 2%) замість стандартного переходу на наступний рівень/меню перенаправляє гравця у сцену `"TheBulk"`, записуючи цільову сцену в `TrainingSphereStaticData.BulkDestinationScene`.
- Додаткові скрипти:
  - `JumpPad.cs` - батути/трампліни на рівнях.
  - `MannequinExitEnding.cs` - логіка фіналу з манекенами.
  - `TrainingSphere/TheBulk/` (`BulkChaserDoor.cs`, `BulkRoute.cs`, `BulkWindow.cs`) - логіка рівня TheBulk.
  - UI в меню сфер (`Assets/Project/Scripts/UI/TrainingSphere/`): `TrainingCategoryUIManager`, `TrainingLevelTreeView`, `TrainingLevelNodeButton`, `TrainingLevelStatsView`, `TrainingCategoryCompletedScreen`, `TrainingSphereResultReveal`.

---

## 5. Особливості для мультиплеєра

1. **Тригери завершення рівня**:
   - `TrainingLevelCompleteTrigger` / `TrainingSphereEndSequenceTrigger` реагують на вхід одного гравця. У кооперативі потрібно вирішити: рівень завершується при вході першого гравця або коли всі живі гравці дійшли до фінішу.
2. **Статистика (`StatisticsSession`, `DeathsStatisticsModule`) та `TrainingSphereStaticData`**:
   - Лічильник смертей зберігається у статичному `TrainingSphereStaticData.Deaths`. У мультиплеєрі потрібно визначити, як обробляється смерть одного гравця (респавн на чекпойнті чи перезапуск рівня всією командою).
3. **Катсцени `HonamiDirector` та `TrainingSphereEndScreen`**:
   - При запуску фінальної послідовності пауза блокується локально, і запускається перехід сцени. Хост має синхронізувати перехід (включно з випадковим ролом `TheBulk`, щоб не розсинхронізувати сцени між хостом і клієнтами).
4. **Чекпойнти (`CheckpointSystem`)**:
   - Відновлення стану гравця (`PlayerHealth`, `HealController`, `WeaponInventory`) працює через `ICheckpointState` на локальному гравці.
