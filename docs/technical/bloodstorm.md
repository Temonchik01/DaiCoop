# Technical Description of Bloodstorm Mode

**Bloodstorm** is an endless wave-based arena survival mode featuring dynamic difficulty scaling, inter-wave and mid-wave custom events, in-game currency, a hub shop, custom music albums, and leaderboards.

---

## 1. Mode Scenes

- **Hub**: `Assets/Project/Scenes/BloodStorm/Hub/BloodstormHUB.unity`.
- **Build Arenas**:
  - `Assets/Project/Scenes/BloodStorm/Arena/Hospital/Hospital.unity`
  - `Assets/Project/Scenes/BloodStorm/Arena/Backrooms/The Lobby/TheLobbyBloodstorm.unity`
  - `Assets/Project/Scenes/BloodStorm/Arena/Backrooms/The Pool/ThePoolBloodstorm.unity`
  - `Assets/Project/Scenes/BloodStorm/Arena/CrogisInstitute/CrogisInstituteArena.unity`
- **Dev Arenas**: `Arena1.unity`, `Arena2.unity` (`ConstantWave`).

---

## 2. Wave Lifecycle (`BloodstormManager`)

- File: `Assets/Project/Scripts/Level/Bloodstorm/BloodstormManager.cs` (`Daisen.Level.BloodstormManager`).
- Configuration: `BloodstormData` (`Assets/Project/Scripts/Level/Bloodstorm/BloodstormData.cs`) - defines `waitTime` (inter-wave wait, default 6s) and enemy activation delays (`minActivationDelay`, `maxActivationDelay`).
- **Startup**:
  - Initializes `UnityEngine.Random.InitState` (random seed or `customSeed`).
  - If `BloodstormStaticData.IsTestingLocation == true`, spawns `toolPanelPrefab` (arena test mode) and disables the wave loop.
  - Otherwise reads `BloodstormStaticData.StartWave` (allows starting above wave 1, up to `MaxWave / 2`).
- **Spawning and Scaling Logic**:
  - Counts living enemies across `BloodstormSpawnPoint[] spawnPoints`.
  - When `aliveCount == 0 && !_isSpawning`, starts `_nextWaveTime = Time.time + bloodstormData.WaitTime` and resets `EnemyZone.ResetAlert()`.
  - `ReduceTimeToNextWave(float)` allows early wave starts (`BloodstormEarlyStartEvent`).
  - **Dynamic Scaling (`useDynamicScaling`)**: evaluates clear speed (`timePerEnemy = _lastWaveClearTime / effectiveEnemyCount`). Fast clears (`<= fastClearTimePerEnemy`) add more enemies (`minIncreaseGoodPerformance..maxIncreaseGoodPerformance`), while slow clears add fewer or roll `stallChancePoorPerformance`.
  - Asynchronous spawning (`SpawnWaveAsync`) uses `Awaitable<GameObject>` and the ticket pattern (`_operationId`), then sequentially activates enemies (`ActivateEnemiesSequenceAsync`).
- **Events**: `OnWaveStarted(int wave)`, `OnEnemyKilled`.

---

## 3. Hub, Saves, Currency, and Leaderboards

- **Hub (`BloodstormHubManager`)**: `Assets/Project/Scripts/Level/Bloodstorm/BloodstormHubManager.cs`.
  - Transfers earned run money from `BloodstormStaticData.Money` to `CurrencySystem`, pays monthly stipend (`BloodstormStipend`), and saves records (`MaxWave`, `MaxKillCount`, `MaxScore`) to `BloodstormSave` via `ProfileSystem`.
  - Allows configuring `StartWave` (clamped to `MaxWave / 2`).
- **Static Run Data (`BloodstormStaticData`)**: `Assets/Project/Scripts/Level/Bloodstorm/BloodstormStaticData.cs`.
  - Holds `Money`, `GlobalMoney`, `LastWave`, `LastKillCount`, `LastScore`, `StartWave`, `IsTestingLocation`. Reset on domain reload via `[RuntimeInitializeOnLoadMethod]`.
- **Score & Kills**:
  - `ScoreManager` (`Assets/Project/Scripts/Services/ScoreSystem/ScoreManager.cs`) tracks `_currentScore` and `_scoreMultiplier` (`AddScore`, `AddScoreMultiplier`).
  - `KillsStatisticManager` (`Assets/Project/Scripts/Services/ScoreSystem/Kills/KillsStatisticManager.cs`).
- **Leaderboards**:
  - `BloodstormLeaderboard` (`Assets/Project/Scripts/Services/Bloodstorm/BloodstormLeaderboard.cs`), `LeaderboardService`, `SteamLeaderboardProvider`.
- **End Screen**:
  - `BloodstormEndScreen`, `BloodstormEndScreenHUD` (`Assets/Project/Scripts/Services/Bloodstorm/BloodstormEndScreenHUD.cs`).

---

## 4. Bloodstorm Events (`BloodstormEventManager`)

- File: `Assets/Project/Scripts/Services/Bloodstorm/BloodstormEventManager.cs` (`Daisen.Level.BloodstormEventManager`).
- Discovers all `BloodstormEvent` objects in the scene and initializes their `IBloodstormEvent` components (`Init(BloodstormManager)`).
- Between waves, rolls whether to activate an event:
  - Uses `globalEventChance` (20%), progression bonus every `waveIntervalForBaseChanceIncrease` (11) waves, and an anti-boredom pity system (`chanceIncrementPerWave`, guaranteed after `maxWavesWithoutEvent`, starting from `minWaveToStart..maxWaveToStart`).
  - Picks a weighted random event (`BloodstormEventData.weight`), avoiding `_lastPlayedEvent`.
  - Activates `triggerLeadTime` seconds before the wave or at `OnWaveStarted`.

### Implemented Events
- `BloodstormEssenceHungerEvent` - essence hunger modifier.
- `BloodstormHeatBreachEvent` - thermal breach / heat resistance modifier (paired with `BloodstormHeatResistanceUI`).
- `BloodstormMoveOrDieEvent` - constant movement requirement.
- `BloodstormEarlyStartEvent` - early wave trigger.
- **Shuffle Time (`ShuffleTimeManager`)**:
  - File: `Assets/Project/Scripts/Services/Bloodstorm/CustomEvents/ShuffleTime/ShuffleTimeManager.cs`.
  - Pauses the game (`PauseManager.Instance.Pause(false)` + `BlockPause()`), unlocks the cursor, and presents `2..5` random cards (`ShuffleTimeCardData`).
  - Cards (`Assets/Project/Scripts/Services/Bloodstorm/CustomEvents/ShuffleTime/Cards/`): `ShuffleTimeDamageResistanceCard`, `ShuffleTimeFortunaCard`, `ShuffleTimeHarvestCard`, `ShuffleTimeJuventasCard`, `ShuffleTimeLibraCard`, `ShuffleTimeMercatorCard`, `ShuffleTimeSpoliaCard`, `ShuffleTimeTerminusCard`, `ShuffleTimeViaticumCard`.
- **Weapon Casino (`WeaponCasinoManager`)**:
  - File: `Assets/Project/Scripts/Services/Bloodstorm/CustomEvents/WeaponCasino/WeaponCasinoManager.cs`.
  - Spins slots (`WeaponCasinoSlotUI`) and temporarily replaces the player's `WeaponInventory` with random weapons (`PickupWeaponToSlot`). Includes `RestoreDefaultProfile()` to restore the original loadout.

---

## 5. Music System (`AlbumBloodstormManager`)

- Directory: `Assets/Project/Scripts/Services/Bloodstorm/Music/`.
- `AlbumBloodstormManager`, `BloodstormMusicPlayManager`, `BloodstormMusicPreviewPlayer`, `BloodstormOfficialTrackList`, `BloodstormTrack`.
- Allows selecting official tracks or custom tracks from `CustomMusic/` for arena combat.

---

## 6. Multiplayer Considerations

1. **Host-Authoritative `BloodstormManager`**:
   - Seed initialization (`Random.InitState`), enemy count scaling, `BloodstormSpawnPoint` selection, and enemy spawning must execute on the host/server only.
2. **Synchronizing `BloodstormEventManager`**:
   - Event selection and activation must be decided by the host and broadcast to clients.
   - **Shuffle Time**: currently pauses the entire game via `PauseManager.Pause(false)`. In co-op, card selection should either run without freezing simulation (or use a synchronized team pause), and card effects should apply per-player or team-wide.
   - **Weapon Casino**: directly mutates `PlayerDependencies.Instance.WeaponInventory`. In multiplayer, each player needs their own casino roll/weapon assignment.
3. **Game Over & Respawn**:
   - Currently, a single `PlayerHealth` death triggers `BloodstormEndScreen`. In co-op, defeat should occur only when all players are dead (or support between-wave revives).
4. **`BloodstormStaticData` State**:
   - Money, score, and start wave live in static fields and `BloodstormSave`. The host must synchronize `StartWave` and run state to joining clients.
