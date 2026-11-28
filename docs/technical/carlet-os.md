# Technical Description of CarletOS and the Carlet Ecosystem

**CarletEcosystem** (`Assets/Project/Scripts/CarletEcosystem/`) is a full in-world operating system (for terminals/PCs in game levels) and mobile platform **CarletTouch** (the player's phone), complete with a virtual filesystem, window manager, shell, browser, IDE, and audio engine.

---

## 1. Subsystem Architecture

- `CarletOS/` - desktop OS: kernel (`Core/`), virtual filesystem (`VFS/`), shell (`Shell/`), terminal (`Terminal/`), settings, and apps (`Apps/`).
- `CDE/` (Carlet Desktop Environment) - GUI shell: windows, desktop, taskbar, start menu, virtual cursor, file dialogs, context menus.
- `CarletTouch/` - player's mobile OS (`CarletTouchManager`, `CarletPay`, `CarletSync`, `IDent`).
- `OrionFlow/` - browser engine (`OrionRenderer`, `OrionPanel`, `OrionSiteAsset`, `OrionAddress`).
- `CAE/` (Carlet Audio Engine) - isolated OS audio engine (`CAEAudioEngine`, `CAESoundBank`, `CAESoundChannel`).
- `CarletCera/` - display/monitor visual component (`CarletDisplayVolume`).

---

## 2. Boot and Lifecycle (`CarletMotherboard`)

- File: `Assets/Project/Scripts/CarletEcosystem/CarletOS/Core/CarletMotherboard.cs`.
- Simulates the hardware of a specific in-world PC:
  - Power states (`CarletSystemState`): `PowerOff` -> `BIOS` -> `BootingOS` -> `LoginScreen` -> `Running` -> `ShuttingDown`.
  - Generates a per-run `HardwareID`, simulates hardware sensors (`CPULoad`, `Temperature`), tracks `Uptime` and in-world time (`WorldNow` via `TimeSyncCompanion` or `WorldClock`).
  - Registers and ticks subsystems implementing `ICarletSystem` (`GetSystem<T>()`).
  - Manages active user switching (`ActiveUser`, `OnActiveUserChanged`) and coordinates session shutdown (`OnSessionEnding`, `CarletSessionEndSignal`).

---

## 3. OS Kernel (`CarletOSKernel`)

- File: `Assets/Project/Scripts/CarletEcosystem/CarletOS/Core/CarletOSKernel.cs` (`ICarletSystem`).
- Central OS coordinator providing access to:
  - `CarletProgramManager` (`Programs`) - registers and launches `OSProgram` (`GUIProgram`, `CLIProgram`), manages `CarletFileAssociations`.
  - `CarletOSClipboard` (`Clipboard`) - text, PNG image, and VFS path clipboard (optionally synced with host OS clipboard via `CarletSharedClipboard`).
  - `CarletSettingsService` (`Settings`) - OS and user preferences (`CarletPreferencesFile`).
  - `CarletKeyboardManager` (`KeyboardManager`) - keyboard layouts and input capture.
  - `CarletCompanionManager` - background services (`CAEAudioCompanion`, `CarletSyncCompanion`, `PresenceCompanion`, `TimeSyncCompanion`).

---

## 4. Virtual Filesystem and Persistence (`CarletOSVFS`, `CarletAccountStore`)

- Files: `CarletOSVFS.cs` (`CarletOS/VFS/`) and `CarletAccountStore.cs` (`CarletOS/Core/`).
- **UNIX-like Directory Tree**:
  - System directories: `/Applications`, `/bin`, `/dev`, `/etc`, `/lib`, `/Library`, `/sbin`, `/System`, `/Users`, `/usr`, `/var`, `/tmp`.
  - User homes: `/Users/<username>` with `Desktop`, `Documents`, `Downloads`, `Pictures`, `Music`, `Movies`, `Library`.
  - Enforces UNIX permissions (`VFSPermissions`, `rwx` bitmasks and file owners).
- **Two Storage Modes**:
  1. **Session Machine Disk**: stored in `Application.temporaryCachePath/CarletVFS_Machines/<HardwareID>/fs` (cleaned at startup by `DeleteStaleMachines`). Temporary accounts (`IsTemporaryVFS`) use a throwaway directory.
  2. **Persistent Carlet Sync Accounts**: stored in `Application.persistentDataPath/CarletVFS/CarletSync/<account>/home` and mounted over `/Users/<account>` (`MountSyncedHomes()`), persisting across all in-game PCs.

---

## 5. Desktop Environment (`CDE`) and Built-in Apps

- **Window Manager (`CDEWindowManager`)**: manages windows (`CDEBaseWindow`), focus, dragging, resizing (`CDEWindowBorderResizer`), and animations (`CDEWindowFadeAnimator`, `Glide`, `Scale`).
- **Desktop & Taskbar (`CDEDesktop`, `CDETaskbar`, `CDEStartMenu`, `CDEVirtualCursor`)**: renders the desktop, taskbar, calendar flyout, clock, and software cursor.
- **Apps (`CarletOS/Apps/`)**:
  - `CarletBuilder` - full in-game IDE with syntax highlighting (`Lexers`), autocomplete (`Completion`), diagnostics, plugin service, and build/run pipeline (`BuildManager`, `RunManager`).
  - `OrionBrowser` - web browser for local sites and accounts (`OrionFlow`).
  - `Terminal` + `CarletShellInterpreter` (`CarletOS/Shell/`) - CLI and shell script interpreter (`if/else/end`, `while`, `for`, `$VAR` expansion, commands, capped at `MaxStepsPerFrame = 2000`).
  - `Okular` (document viewer), `Pinta` (image editor), `Quill` (text editor), `Talkito` (messenger), `Calendar`, `Calculator`, `CarletEye`, `CarletPay`, `SystemSettings`, `OnScreenKeyboard`.

---

## 6. CarletTouch (Player's Phone)

- File: `Assets/Project/Scripts/CarletEcosystem/CarletTouch/Core/CarletTouchManager.cs`.
- Standalone mobile device persisting data to `PlayerPhoneDirectory` (`Application.persistentDataPath`).
- Includes modules (`CarletTouchCameraModule`, `CarletTouchHandsetModule`, `CarletTouchProfileModule`, `CarletTouchStorageModule`) and apps (`CarletPay`, `CarletSync`, `IDent`), including QR code scanning (`CarletQRCodeGenerator`, `CarletQRScanRequest`).

---

## 7. Multiplayer Considerations

1. **World PC Isolation (`CarletMotherboard`)**:
   - Each in-world PC owns its own `CarletMotherboard`, `CarletOSKernel`, and `CarletOSVFS`. In multiplayer, `CarletPlayerInteract` should either lock a PC to one operator at a time or synchronize power/screen state.
2. **VFS & Scenario Synchronization**:
   - `CarletAccountStore` reads/writes locally on disk. If players interact with story terminals (`CarletOS/Scenarios`), world-affecting triggers (doors, unlocks) must be replicated from the host.
3. **CarletTouch**:
   - Belongs to the local player (`PlayerPhoneDirectory`) and can remain client-local except for shared multiplayer events if needed.
