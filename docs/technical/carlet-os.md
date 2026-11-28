# Технічний опис CarletOS та екосистеми Carlet

**CarletEcosystem** (`Assets/Project/Scripts/CarletEcosystem/`) - повноцінна внутрішньоігрова операційна система (термінали/ПК у світі гри) та мобільна платформа **CarletTouch** (телефон гравця), з віртуальною файловою системою, віконним середовищем, шелом, браузером, IDE та аудіо-рушієм.

---

## 1. Архітектура підсистем

- `CarletOS/` - десктопна ОС: ядро (`Core/`), віртуальна файлова система (`VFS/`), шел (`Shell/`), термінал (`Terminal/`), налаштування та програми (`Apps/`).
- `CDE/` (Carlet Desktop Environment) - графічна оболонка: вікна, робочий стіл, панель задач, меню «Пуск», віртуальний курсор, діалоги файлів, контекстні меню.
- `CarletTouch/` - мобільна ОС/телефон гравця (`CarletTouchManager`, `CarletPay`, `CarletSync`, `IDent`).
- `OrionFlow/` - браузерний рушій (`OrionRenderer`, `OrionPanel`, `OrionSiteAsset`, `OrionAddress`).
- `CAE/` (Carlet Audio Engine) - ізольований аудіо-рушій ОС (`CAEAudioEngine`, `CAESoundBank`, `CAESoundChannel`).
- `CarletCera/` - візуальний дисплейний компонент (`CarletDisplayVolume`).

---

## 2. Завантаження та життєвий цикл (`CarletMotherboard`)

- Файл: `Assets/Project/Scripts/CarletEcosystem/CarletOS/Core/CarletMotherboard.cs`.
- Симулює апаратну частину конкретного ПК у сцені:
  - Стани живлення (`CarletSystemState`): `PowerOff` -> `BIOS` -> `BootingOS` -> `LoginScreen` -> `Running` -> `ShuttingDown`.
  - Генерує унікальний `HardwareID` на сесію, симулює датчики (`CPULoad`, `Temperature`), відстежує `Uptime` та ігровий час (`WorldNow` через `TimeSyncCompanion` або `WorldClock`).
  - Реєструє та оновлює підсистеми, що реалізують `ICarletSystem` (`GetSystem<T>()`).
  - Керує зміною активного користувача (`ActiveUser`, `OnActiveUserChanged`) та координує завершення сесії (`OnSessionEnding`, `CarletSessionEndSignal`).

---

## 3. Ядро ОС (`CarletOSKernel`)

- Файл: `Assets/Project/Scripts/CarletEcosystem/CarletOS/Core/CarletOSKernel.cs` (`ICarletSystem`).
- Центральний координатор ОС, який надає доступ до:
  - `CarletProgramManager` (`Programs`) - реєстрація та запуск `OSProgram` (`GUIProgram`, `CLIProgram`), асоціації файлів (`CarletFileAssociations`).
  - `CarletOSClipboard` (`Clipboard`) - буфер обміну (текст, PNG-зображення, віртуальні шляхи VFS; може синхронізуватися з системним буфером ОС хоста залежно від `CarletSharedClipboard`).
  - `CarletSettingsService` (`Settings`) - налаштування ОС та користувача (`CarletPreferencesFile`).
  - `CarletKeyboardManager` (`KeyboardManager`) - розкладки клавіатури та перехоплення вводу.
  - `CarletCompanionManager` - фонові сервіси-компаньйони (`CAEAudioCompanion`, `CarletSyncCompanion`, `PresenceCompanion`, `TimeSyncCompanion`).

---

## 4. Віртуальна файлова система та збереження (`CarletOSVFS`, `CarletAccountStore`)

- Файли: `CarletOSVFS.cs` (`CarletOS/VFS/`) та `CarletAccountStore.cs` (`CarletOS/Core/`).
- **Структура UNIX-подібного дерева**:
  - Системні директорії: `/Applications`, `/bin`, `/dev`, `/etc`, `/lib`, `/Library`, `/sbin`, `/System`, `/Users`, `/usr`, `/var`, `/tmp`.
  - Домашні теки користувачів: `/Users/<username>` з підтеками `Desktop`, `Documents`, `Downloads`, `Pictures`, `Music`, `Movies`, `Library`.
  - Підтримує UNIX-права доступу (`VFSPermissions`, бітові маски `rwx` та власники файлів).
- **Два типи сховища**:
  1. **Тимчасовий диск машини**: лежить у `Application.temporaryCachePath/CarletVFS_Machines/<HardwareID>/fs` (очищується при старті гри `DeleteStaleMachines`). Для тимчасових облікових записів (`IsTemporaryVFS`) створюється ізольована одноразова тека.
  2. **Постійні акаунти Carlet Sync**: зберігаються в `Application.persistentDataPath/CarletVFS/CarletSync/<account>/home` і монтуються поверх `/Users/<account>` (`MountSyncedHomes()`), тому доступні на будь-якому ПК у грі.

---

## 5. Графічна оболонка (`CDE`) та Вбудовані програми

- **Віконний менеджер (`CDEWindowManager`)**: керує вікнами (`CDEBaseWindow`), фокусом, переміщенням, зміною розміру (`CDEWindowBorderResizer`), анімаціями відкриття/закриття (`CDEWindowFadeAnimator`, `Glide`, `Scale`).
- **Десктоп і панель (`CDEDesktop`, `CDETaskbar`, `CDEStartMenu`, `CDEVirtualCursor`)**: рендерять робочий стіл, панель задач, календарний флайаут, годинник і програмний курсор всередині екрана.
- **Програми (`CarletOS/Apps/`)**:
  - `CarletBuilder` - повноцінне вбудоване IDE з підсвіткою синтаксису (`Lexers`), автодоповненням (`Completion`), діагностикою, системою плагінів та запуском (`BuildManager`, `RunManager`).
  - `OrionBrowser` - браузер із локальними сайтами та акаунтами (`OrionFlow`).
  - `Terminal` + `CarletShellInterpreter` (`CarletOS/Shell/`) - командний рядок та інтерпретатор скриптів (`if/else/end`, `while`, `for`, змінні `$VAR`, пайпи/команди, ліміт кроків `MaxStepsPerFrame = 2000`).
  - `Okular` (перегляд документів), `Pinta` (графічний редактор), `Quill` (текстовий редактор), `Talkito` (месенджер), `Calendar`, `Calculator`, `CarletEye`, `CarletPay`, `SystemSettings`, `OnScreenKeyboard`.

---

## 6. CarletTouch (телефон гравця)

- Файл: `Assets/Project/Scripts/CarletEcosystem/CarletTouch/Core/CarletTouchManager.cs`.
- Автономний мобільний пристрій гравця зі збереженням у `PlayerPhoneDirectory` (`Application.persistentDataPath`).
- Містить модулі (`CarletTouchCameraModule`, `CarletTouchHandsetModule`, `CarletTouchProfileModule`, `CarletTouchStorageModule`) та застосунки (`CarletPay`, `CarletSync`, `IDent`), включно зі скануванням QR-кодів (`CarletQRCodeGenerator`, `CarletQRScanRequest`).

---

## 7. Особливості для мультиплеєра

1. **Ізоляція ПК у світі (`CarletMotherboard`)**:
   - Кожен комп'ютер у сцені має власний екземпляр `CarletMotherboard`, `CarletOSKernel` та `CarletOSVFS`. У мультиплеєрі взаємодія з ПК (`CarletPlayerInteract`) має або блокувати доступ іншим гравцям на час сесії (один активний оператор), або синхронізувати стан живлення/екрана.
2. **Синхронізація VFS та Carlet Sync**:
   - `CarletAccountStore` читає й пише файли локально на диску клієнта. Якщо два гравці взаємодіють з одним сюжетним терміналом, стан виконання сценаріїв (`CarletOS/Scenarios`) або події відкриття дверей/активації з ОС мають реплікуватися від хоста.
3. **CarletTouch**:
   - Телефон належить локальному гравцю (`PlayerPhoneDirectory`) і в мережевій грі може залишатися суто клієнтським пристроєм (крім спільних транзакцій або QR-подій, якщо такі є в моді).
