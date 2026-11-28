# Technical Description of Training Sphere Mode

**Training Sphere** is a structured challenge/story-training mode featuring level categories, unlock dependencies, statistics and 12-point grading, completion cutscenes, and the secret `TheBulk` level.

---

## 1. Scenes and Structure

- **Menus and Screens**:
  - `Assets/Project/Scenes/TrainingSphere/TrainingSpheresMenu.unity`
  - `Assets/Project/Scenes/TrainingSphere/TrainingSphereEndScreen.unity`
  - `Assets/Project/Scenes/Sandbox/TrainingSpheres/SandboxTrainingSpheres.unity`
- **Categories and Levels**:
  - `Tutorial` (`Tutorial01` - `Tutorial03`)
  - `Ignis` (`Ignis01` - `Ignis07`)
  - `Lumen` (`Lumen01` - `Lumen04`)
  - `Arx` (`Arx01` - `Arx03`)
  - `TheBulk` (`Assets/Project/Scenes/TrainingSphere/TheBulk/TheBulk.unity`)

---

## 2. Data Configuration (`ScriptableObject`)

### `TrainingCategorySO`
- File: `Assets/Project/Scripts/Level/TrainingSphere/TrainingCategorySO.cs` (`Daisen.Level.TrainingCategorySO`).
- Fields:
  - `categoryName` (`LocalizedString`)
  - `accentColor` (`Color`)
  - `description` (`TrainingCategoryDescription`)
  - `avatarPrefab` (`GameObject`)
  - `levels` (`List<TrainingLevelSO>`)
  - `buildFeature` (`BuildFeature` - build-variant availability check via `IsAvailable`).
- Methods: `GetCompletionRatio()`, `GetFirstLevel()`, `GetNextLevel(TrainingLevelSO)`.

### `TrainingLevelSO`
- File: `Assets/Project/Scripts/Level/TrainingSphere/TrainingLevelSO.cs` (`Daisen.Level.TrainingLevelSO`).
- Fields:
  - `sceneName` (`string`) - Unity scene name.
  - `screenshot` (`Sprite`) - level preview.
  - `requiredLevels` (`List<TrainingLevelSO>`) - unlock prerequisites.
  - `untrackedStatistics` (`List<string>`) - statistic keys disabled on this level (e.g., `"Kills"` on pacified/puzzle levels).
  - `gradeCriteria` (`List<StatisticsGradeCriterion>`) - 12-point grading thresholds (e.g., time in seconds).
- `IsUnlocked()`: returns `true` if `requiredLevels` is empty or at least one prerequisite level is completed.

---

## 3. Level Manager, Progression, and Saves

### `TrainingSphereManager`
- File: `Assets/Project/Scripts/Level/TrainingSphere/TrainingSphereManager.cs`.
- Scene singleton (`TrainingSphereManager.Instance`, `TryGetInstance(out ...)`).
- In `Awake()`:
  - Locates `TrainingSphereEndScreen` and `StatisticsSession`.
  - Disables `StatisticsModule` components where `level.IsStatisticTracked(module.Key) == false`.
  - Passes `level.GradeCriteria` to `GradeStatisticsModule`.
  - Restores persistent level deaths from `TrainingSphereStaticData.Deaths` (so deaths accumulate across restarts).
- `CompleteLevel()`:
  - Stops `statistics.StopRecording()`.
  - Saves completion and stats via `TrainingSphereSaveSystem.SetCompleted(level, true, statistics)`.
  - Calls `TrainingSphereStaticData.Reset()` and invokes `OnLevelCompleted`.
- `OnDestroy()`: if the level was not completed this session, saves deaths back to `TrainingSphereStaticData.SetDeaths(...)`.

### `TrainingSphereSaveSystem` and `TrainingSphereStaticData`
- `TrainingSphereSaveSystem` (`Assets/Project/Scripts/Level/TrainingSphere/TrainingSphereSaveSystem.cs`):
  - Persists `TrainingSphereLevelSave` (`SceneName`, `IsCompleted`, `StatisticsRecord`) to `"TrainingSphereSave"` via `ProfileSystem`.
  - Provides `IsCompleted`, `CountCompleted`, `GetStatistics`, `TryGetTotalBestTime`, `SetCompleted`.
- `TrainingSphereStaticData` (`Assets/Project/Scripts/Level/TrainingSphere/TrainingSphereStaticData.cs`):
  - Static data surviving scene reloads: `Deaths`, `CompletedCategory`, `BulkDestinationScene`.

---

## 4. Level Completion, Cutscenes, and TheBulk

- `TrainingLevelCompleteTrigger` (`Assets/Project/Scripts/Level/TrainingSphere/TrainingLevelCompleteTrigger.cs`) and `TrainingSphereEndSequenceTrigger` initiate level completion.
- `TrainingSphereEndScreen` (`Assets/Project/Scripts/Level/TrainingSphere/TrainingSphereEndScreen.cs`):
  - `BeginEndSequence(delayOverride)`: blocks pause (`PauseManager.Instance.BlockPause()`), waits `startDelay` (`Time.unscaledDeltaTime`), calls `CompleteLevel()`, activates `endScreenObject`, and starts `HonamiDirector` (`director`).
  - Supports character dissolve (`emiliaDissolve` via `DissolveEffect`).
  - **TheBulk Mechanic**: with probability `bulkChance` (default `0.02f` = 2%), redirects the next scene transition to `"TheBulk"`, storing the intended destination in `TrainingSphereStaticData.BulkDestinationScene`.
- Additional scripts:
  - `JumpPad.cs` - level jump pads.
  - `MannequinExitEnding.cs` - mannequin exit sequence logic.
  - `TrainingSphere/TheBulk/` (`BulkChaserDoor.cs`, `BulkRoute.cs`, `BulkWindow.cs`) - TheBulk level mechanics.
  - Menu UI (`Assets/Project/Scripts/UI/TrainingSphere/`): `TrainingCategoryUIManager`, `TrainingLevelTreeView`, `TrainingLevelNodeButton`, `TrainingLevelStatsView`, `TrainingCategoryCompletedScreen`, `TrainingSphereResultReveal`.

---

## 5. Multiplayer Considerations

1. **Completion Triggers**:
   - `TrainingLevelCompleteTrigger` / `TrainingSphereEndSequenceTrigger` react to a single player entering. Co-op mods must decide whether the first player or all living players must reach the exit.
2. **Death Counter & Restarts (`TrainingSphereStaticData.Deaths`)**:
   - Death counts persist across scene reloads in a static field. Multiplayer needs a clear rule for individual player death (checkpoint respawn vs team restart).
3. **`HonamiDirector` Cutscenes & `TheBulk` Redirect**:
   - Scene transitions and the `bulkChance` roll must be host-authoritative so all clients load the same next scene (including `"TheBulk"`).
4. **Checkpoints (`CheckpointSystem`)**:
   - `ICheckpointState` (`PlayerHealth`, `HealController`, `WeaponInventory`) restores local player state only.
