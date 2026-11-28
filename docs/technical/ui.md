# Технічний опис системи UI

Документ описує архітектуру інтерфейсу користувача в **Daisen**: технології рендерингу, навігацію, HUD гравця, меню паузи, систему хінтів, трекованих барів, адаптацію під геймпад/клавіатуру та прив'язки до систем гри.

---

## 1. Технології та базові утиліти

- **Основний фреймворк**: Unity uGUI (`com.unity.ugui`) + `TextMeshPro` + `DTT.ProceduralUI` (процедурні закруглені прямокутники/градієнти). Також у проєкті є папка `Assets/UI Toolkit`.
- **Анімації UI**: побудовані на `PrimeTween` та наборі модульних компонентів в `Assets/Project/Scripts/UI/Animation/` (`CanvasGroupAlpha`, `GraphicsAlpha`, `GraphicsPosition`, `GraphicsScale`, `GraphicsShake`, `TweenChainController`, `TweenGroupController`, `HackerTextEffect`, `UIBayerDitherEffect` тощо).
- **Локалізація**: `com.unity.localization` (динамічне оновлення при зміні `LocalizationSettings.SelectedLocaleChanged`).
- **Аудіо UI**: `UISfxManager` та `UISFXUser` (`Assets/Project/Scripts/Managers/UI/`).
- **Переходи між сценами**: `DiamondTransition`, `PanelFlipTransition`, `TileTransitionBase` (`Assets/Project/Scripts/UI/Transition/`) та `LoadSceneUI`.

---

## 2. Пауза та керування курсором (`PauseUI`)

- Файл: `Assets/Project/Scripts/UI/PauseUI.cs`.
- Підписується на події `PauseManager.Instance.OnPauseEvent` та `OnUnPauseEvent`.
- При паузі активує `pauseObject` і викликає `UIStaticUtils.SetCursorState(true)` (який делегує в `InputManager.Instance.ShowCursor()`). При знятті паузи ховає меню і курсор.
- `PlayerPauseInput` (`Assets/Project/Scripts/Player/PlayerPauseInput.cs`) слухає клавішу паузи.

---

## 3. Ігровий HUD (`Assets/Project/Scripts/UI/`)

### Здоров'я та ефекти екрану
- `PlayerHealthUI` (`PlayerHealthUI.cs` : `IConfigurable`):
  - Прив'язаний до `PlayerHealth` (серіалізоване поле). Оновлює `ProgressBar` (`healthSlider`), `TMP_Text` (`healthText`) та `DynamicIconUI` (звичайна, пошкоджена, критична іконки з тряскою при `CurrentHealth <= CryticalHealth`).
  - Підтримує формати відображення з конфігу (`ConfigKeyConstant.HealthDisplayType`: приховано, `ValueAndMax`, `Percentage0To100`, `Percentage100To0`).
- `HealControllerUI` (`HealControllerUI.cs`) та `HealOnScreen` (`HealOnScreen.cs`): відображають заряд лікування та екранний ефект лікування.
- `BloodOnScreen` (`BloodOnScreen.cs`), `BloodSplatterUI` (`BloodSplatterUI.cs`), `DamageIndicatorSystem` (`DamageIndicatorSystem.cs`), `DeathScreenEyelids` (`DeathScreenEyelids.cs`): індикація урону, напрямку атаки та смерті.

### Зброя, приціл та інвентар
- `WeaponHud` (`Weapon/WeaponHud.cs` : `IConfigurable`):
  - Підписується на `PlayerDependencies.Instance.WeaponInventory.OnChangeWeaponEvent`.
  - У `LateUpdate()` читає `WeaponTemperature.CurrentTemperature` та оновлює `ProgressBar` + текст (`ConfigKeyConstant.AmmoDisplayType`).
- `WeaponInventoryHud` (`Weapon/WeaponInventoryHud.cs` : `IConfigurable`):
  - Відображає слоти зброї (`WeaponInventoryHudElement[]`).
  - Підтримує 3 режими з конфігу (`ConfigKeyConstant.WeaponInventoryMode`): `Hide`, `Show`, `Auto` (автоматично ховається після `showCooldown` / `initialShowCooldown`).
- `Crosshair` (`Weapon/Crosshair.cs`) та `HitMark` (`Weapon/HitMark.cs`): приціл і маркер влучання.
- `OverheatUIText` (`Weapon/OverheatUIText.cs`), `WeaponTemperatureUI` (`Weapon/WeaponTemperatureUI.cs`): індикація перегріву.
- `WeaponLoadoutUI` (`Weapon/WeaponLoadout/WeaponLoadoutUI.cs`): екран вибору лоадауту зброї.

### Інші елементи HUD
- `SlideStaminaUI` (`Slide/SlideStaminaUI.cs`) та `PlayerSpeedUI` (`PlayerSpeedUI.cs`): стаміна підкату та спідометр гравця.
- `ObjectiveHUD` (`Objective/ObjectiveHUD.cs`) та `ObjectiveLineHUD`: поточні цілі місії.
- `InteractTipHUD` (`InteractTipHUD.cs`): підказка інтерактиву (`InteractRaycast`).
- `CutsceneSkipHUD` (`CutsceneSkipHUD.cs`): пропуск катсцен `HonamiDirector`.

---

## 4. Трековані прогрес-бари (`TrackedBarManager`)

- Файл: `Assets/Project/Scripts/UI/TrackedBar/TrackedBarManager.cs`.
- Сценний синглтон з пулом `TrackedBarUI[]` (розмір пулу `poolSize = 4`).
- Будь-яка ціль, що реалізує `ITrackedBarTarget`, може зареєструватись через `TrackedBarManager.Instance.Register(target)` (наприклад, боси, завантаження в `CentralLoader`, події).

---

## 5. Система хінтів та інформація про ворогів

- **Хінти (`UI/Hints/`)**: `HintUI`, `HintDataSO`, `HintTrigger`, `HintZoneTrigger`, `HintModule`, `WeaponOverheatHintModule`.
- **Інформація про ворогів (`UI/EnemyInfo/`)**: інтерактивні картки/сканер ворогів (`EnemyInfo`).
- **Модальні вікна (`UI/WindowMessage/`)**: `WindowMessageUI`, `WindowMessageDataSO`.

---

## 6. Навігація, геймпад та індикатори вводу

- **Селектор і фокус**:
  - `SelectManager` (`UI/Selector/SelectManager.cs`), `CustomSelectable`, `DefaultSelectObject`, `UIPanelFocusMemory`, `EventSystemMemory`.
  - `GamepadInteractableController`, `GamepadScrollController`, `SmartScrollToSelected`, `SliderGamepadHelper` - забезпечують повну навігацію з геймпада.
- **Динамічні іконки клавіш (`UI/Input/`)**:
  - `InputIconUI`, `AciveByInputType`, `KeyboardIcons`, `GamepadIcons` (автоматично підставляють іконки для Клавіатури/Миші, Xbox, PS4, PS5, Steam Deck, Switch згідно з `InputManager.Instance.CurrentControls` та `GetAutoDetectedGamepadStyle()`).

---

## 7. Спеціалізовані екрани

- **Головне меню (`UI/MainMenu/`)**: `MainMenuSlogan`, `DidYouKnowUI`, `TriangleGridCursorEffect`, `IdleCanvasGroupFade`.
- **Магазин (`UI/Shop/`)**: `WeaponShopUI`, `CurrencyUI`, `CurrencyWallet`, `ShopUIButtton`.
- **Лідерборди (`UI/Leaderboard/`)**: `LeaderboardUIManager`, `LeaderboardEntryUI`.
- **Bloodstorm (`UI/Bloodstorm/`)**: `BloodstormUI`, `BloodstormArenaUI`, `BloodstormStartWaveButton`, `BloodstormHeatResistanceUI`, `AlbumUIBloodstorm`.
- **Training Sphere (`UI/TrainingSphere/`)**: `TrainingCategoryUIManager`, `TrainingLevelTreeView`, `TrainingLevelStatsView`, `TrainingCategoryCompletedScreen`.
- **Налаштування (`UI/Config/`)**: прив'язка до `SettingsManager` та `IConfigurable`.

---

## 8. Особливості для мультиплеєра

1. **Прив'язка HUD до локального гравця**:
   - `WeaponHud`, `WeaponInventoryHud` читають `PlayerDependencies.Instance.WeaponInventory`, а `PlayerHealthUI` отримує `PlayerHealth` через інспектор.
   - У мультиплеєрі HUD повинен ініціалізуватися тільки після спавну **LocalPlayer** і прив'язуватися до його компонентів (ігноруючи віддалених гравців).
2. **Мережеві HUD-елементи (додатково для моду)**:
   - Для кооперативу знадобиться додатковий UI: список підключених гравців, індикатори здоров'я тіммейтів, нікнейми над головами гравців у світі (world-space UI) та екран очікування/лобі.
3. **Пауза (`PauseUI`)**:
   - Відкриття `PauseUI` у мережевій грі має відкривати оверлей меню без зупинки `Time.timeScale = 0f` (інакше симуляція клієнта розійдеться з сервером), а лише блокувати локальний ввід гравця (`PlayerController` / `FPSCamera`) та показувати курсор.
