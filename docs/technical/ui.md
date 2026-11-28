# Technical Description of the UI System

This document covers the UI architecture in **Daisen**: rendering technologies, navigation, player HUD, pause menu, hint system, tracked bars, gamepad/keyboard adaptation, and bindings to game systems.

---

## 1. Technologies and Base Utilities

- **Core Framework**: Unity uGUI (`com.unity.ugui`) + `TextMeshPro` + `DTT.ProceduralUI` (procedural rounded shapes/gradients). `Assets/UI Toolkit` is also present.
- **UI Animations**: built on `PrimeTween` and modular animation components in `Assets/Project/Scripts/UI/Animation/` (`CanvasGroupAlpha`, `GraphicsAlpha`, `GraphicsPosition`, `GraphicsScale`, `GraphicsShake`, `TweenChainController`, `TweenGroupController`, `HackerTextEffect`, `UIBayerDitherEffect`, etc.).
- **Localization**: `com.unity.localization` (reacts dynamically to `LocalizationSettings.SelectedLocaleChanged`).
- **UI Audio**: `UISfxManager` and `UISFXUser` (`Assets/Project/Scripts/Managers/UI/`).
- **Scene Transitions**: `DiamondTransition`, `PanelFlipTransition`, `TileTransitionBase` (`Assets/Project/Scripts/UI/Transition/`) and `LoadSceneUI`.

---

## 2. Pause and Cursor Control (`PauseUI`)

- File: `Assets/Project/Scripts/UI/PauseUI.cs`.
- Subscribes to `PauseManager.Instance.OnPauseEvent` and `OnUnPauseEvent`.
- On pause, activates `pauseObject` and calls `UIStaticUtils.SetCursorState(true)` (which delegates to `InputManager.Instance.ShowCursor()`). On unpause, hides the menu and locks the cursor.
- `PlayerPauseInput` (`Assets/Project/Scripts/Player/PlayerPauseInput.cs`) listens for the pause input action.

---

## 3. Gameplay HUD (`Assets/Project/Scripts/UI/`)

### Health and Screen Effects
- `PlayerHealthUI` (`PlayerHealthUI.cs` : `IConfigurable`):
  - Bound to a serialized `PlayerHealth` reference. Updates `ProgressBar` (`healthSlider`), `TMP_Text` (`healthText`), and `DynamicIconUI` (normal, damaged, critical icons with shake when `CurrentHealth <= CryticalHealth`).
  - Supports display formats from `ConfigKeyConstant.HealthDisplayType` (hidden, `ValueAndMax`, `Percentage0To100`, `Percentage100To0`).
- `HealControllerUI` (`HealControllerUI.cs`) and `HealOnScreen` (`HealOnScreen.cs`): heal charge indicator and screen healing effect.
- `BloodOnScreen` (`BloodOnScreen.cs`), `BloodSplatterUI` (`BloodSplatterUI.cs`), `DamageIndicatorSystem` (`DamageIndicatorSystem.cs`), `DeathScreenEyelids` (`DeathScreenEyelids.cs`): damage feedback, directional indicators, and death screen.

### Weapons, Crosshair, and Inventory
- `WeaponHud` (`Weapon/WeaponHud.cs` : `IConfigurable`):
  - Subscribes to `PlayerDependencies.Instance.WeaponInventory.OnChangeWeaponEvent`.
  - In `LateUpdate()`, reads `WeaponTemperature.CurrentTemperature` and updates `ProgressBar` + text (`ConfigKeyConstant.AmmoDisplayType`).
- `WeaponInventoryHud` (`Weapon/WeaponInventoryHud.cs` : `IConfigurable`):
  - Displays weapon slots (`WeaponInventoryHudElement[]`).
  - Supports 3 modes via `ConfigKeyConstant.WeaponInventoryMode`: `Hide`, `Show`, `Auto` (auto-hides after `showCooldown` / `initialShowCooldown`).
- `Crosshair` (`Weapon/Crosshair.cs`) and `HitMark` (`Weapon/HitMark.cs`): dynamic crosshair and hit markers.
- `OverheatUIText` (`Weapon/OverheatUIText.cs`), `WeaponTemperatureUI` (`Weapon/WeaponTemperatureUI.cs`): overheat indicators.
- `WeaponLoadoutUI` (`Weapon/WeaponLoadout/WeaponLoadoutUI.cs`): loadout selection screen.

### Other HUD Elements
- `SlideStaminaUI` (`Slide/SlideStaminaUI.cs`) and `PlayerSpeedUI` (`PlayerSpeedUI.cs`): slide stamina and speedometer.
- `ObjectiveHUD` (`Objective/ObjectiveHUD.cs`) and `ObjectiveLineHUD`: mission objectives.
- `InteractTipHUD` (`InteractTipHUD.cs`): interaction prompt (`InteractRaycast`).
- `CutsceneSkipHUD` (`CutsceneSkipHUD.cs`): `HonamiDirector` cutscene skip prompt.

---

## 4. Tracked Progress Bars (`TrackedBarManager`)

- File: `Assets/Project/Scripts/UI/TrackedBar/TrackedBarManager.cs`.
- Scene singleton managing a pool of `TrackedBarUI[]` (`poolSize = 4`).
- Any `ITrackedBarTarget` can register via `TrackedBarManager.Instance.Register(target)` (used by bosses, `CentralLoader`, events, etc.).

---

## 5. Hints and Enemy Info

- **Hints (`UI/Hints/`)**: `HintUI`, `HintDataSO`, `HintTrigger`, `HintZoneTrigger`, `HintModule`, `WeaponOverheatHintModule`.
- **Enemy Info (`UI/EnemyInfo/`)**: enemy info cards/scanner (`EnemyInfo`).
- **Window Messages (`UI/WindowMessage/`)**: `WindowMessageUI`, `WindowMessageDataSO`.

---

## 6. Navigation, Gamepad, and Input Prompts

- **Selection & Focus**:
  - `SelectManager` (`UI/Selector/SelectManager.cs`), `CustomSelectable`, `DefaultSelectObject`, `UIPanelFocusMemory`, `EventSystemMemory`.
  - `GamepadInteractableController`, `GamepadScrollController`, `SmartScrollToSelected`, `SliderGamepadHelper` provide full gamepad navigation.
- **Dynamic Input Icons (`UI/Input/`)**:
  - `InputIconUI`, `AciveByInputType`, `KeyboardIcons`, `GamepadIcons` (automatically swap prompts for Keyboard/Mouse, Xbox, PS4, PS5, Steam Deck, Switch using `InputManager.Instance.CurrentControls` and `GetAutoDetectedGamepadStyle()`).

---

## 7. Specialized Screens

- **Main Menu (`UI/MainMenu/`)**: `MainMenuSlogan`, `DidYouKnowUI`, `TriangleGridCursorEffect`, `IdleCanvasGroupFade`.
- **Shop (`UI/Shop/`)**: `WeaponShopUI`, `CurrencyUI`, `CurrencyWallet`, `ShopUIButtton`.
- **Leaderboards (`UI/Leaderboard/`)**: `LeaderboardUIManager`, `LeaderboardEntryUI`.
- **Bloodstorm (`UI/Bloodstorm/`)**: `BloodstormUI`, `BloodstormArenaUI`, `BloodstormStartWaveButton`, `BloodstormHeatResistanceUI`, `AlbumUIBloodstorm`.
- **Training Sphere (`UI/TrainingSphere/`)**: `TrainingCategoryUIManager`, `TrainingLevelTreeView`, `TrainingLevelStatsView`, `TrainingCategoryCompletedScreen`.
- **Settings (`UI/Config/`)**: bound to `SettingsManager` and `IConfigurable`.

---

## 8. Multiplayer Considerations

1. **Binding HUD to the Local Player**:
   - `WeaponHud` and `WeaponInventoryHud` read `PlayerDependencies.Instance.WeaponInventory`, and `PlayerHealthUI` uses an inspector reference to `PlayerHealth`.
   - In multiplayer, HUD initialization must wait for **LocalPlayer** spawn and bind strictly to the local player's components.
2. **Additional Multiplayer UI**:
   - Co-op mods will need lobby/connection UI, teammate health/status widgets, and world-space player nameplates.
3. **Pause (`PauseUI`)**:
   - Opening `PauseUI` in multiplayer must show the menu overlay without setting `Time.timeScale = 0f` (which would desync simulation), instead locking local player input (`PlayerController` / `FPSCamera`) and showing the cursor.
