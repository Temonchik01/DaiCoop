using System;
using DaiCoop.Core;
using DaiCoop.Networking;
using Daisen.Managers;
using Daisen.Player;
using Steamworks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DaiCoop.UI;

internal sealed class CoopHud
{
    private const int LobbiesPerPage = 3;

    private readonly CoopSession _session;
    private readonly SteamLobbyService _lobby;
    private readonly NetworkMetrics _metrics;
    private readonly PartnerNativeHud _partnerNativeHud;
    private readonly Action<string> _onLeaveLobby;
    private readonly Action _onTestDummy;

    private GameObject _root;
    private bool _fontApplied;

    // Compact HUD
    private GameObject _hudRoot;
    private Image _hudStatusDot;
    private TextMeshProUGUI _hudTitleText;
    private GameObject _hudRoleBadgeGo;
    private Image _hudRoleBadgeBg;
    private TextMeshProUGUI _hudRoleBadgeText;
    private GameObject _hudMenuHintGo;
    private GameObject _hudSubRowGo;
    private TextMeshProUGUI _hudSubText;
    private GameObject _hudHpBarRoot;
    private RectTransform _hudHpFillRect;
    private Image _hudHpFillImg;
    private TextMeshProUGUI _hudHpText;

    // Partner death overlay
    private GameObject _deathOverlayRoot;
    private TextMeshProUGUI _deathTimerText;
    private RectTransform _deathFillRect;

    // Interactive Co-op Menu
    private GameObject _menuRoot;
    private RectTransform _menuWindowRt;
    private TextMeshProUGUI _menuStatusText;
    private GameObject _steamErrorCard;
    private TextMeshProUGUI _steamErrorText;

    // Offline panel
    private GameObject _offlineSection;
    private Button _btnPublic;
    private Button _btnFriends;
    private Button _btnCreateLobby;

    // Custom freeze-free Lobby ID input box (no TMP_InputField)
    private string _lobbyIdValue = "";
    private bool _idInputFocused;
    private UnityEngine.UI.Outline _idInputOutline;
    private TextMeshProUGUI _idInputText;
    private Button _btnJoinById;

    // Paginated lobby browser (no ScrollRect / RectMask2D)
    private Button _btnRefreshLobbies;
    private TextMeshProUGUI _btnRefreshText;
    private Button _btnQuickJoin;
    private GameObject _lobbyListEmptyGo;
    private TextMeshProUGUI _lobbyListEmptyText;
    private readonly GameObject[] _lobbyRowObjects = new GameObject[LobbiesPerPage];
    private readonly TextMeshProUGUI[] _lobbyRowNames = new TextMeshProUGUI[LobbiesPerPage];
    private readonly TextMeshProUGUI[] _lobbyRowCounts = new TextMeshProUGUI[LobbiesPerPage];
    private readonly Button[] _lobbyRowJoinBtns = new Button[LobbiesPerPage];
    private readonly ulong[] _lobbyRowIds = new ulong[LobbiesPerPage];
    private GameObject _lobbyPageRowGo;
    private Button _btnPrevPage;
    private Button _btnNextPage;
    private TextMeshProUGUI _lobbyPageText;
    private int _lobbyPage;
    private int _renderedLobbyListVersion = -1;
    private bool _renderedRefreshing;
    private int _renderedLobbyPage = -1;

    // In-lobby panel
    private GameObject _inLobbySection;
    private Image _lobbyRoleBadgeBg;
    private TextMeshProUGUI _lobbyRoleBadgeText;
    private TextMeshProUGUI _lobbyIdText;
    private TextMeshProUGUI _lobbySceneText;
    private GameObject _partnerPingBadgeGo;
    private Image _partnerPingBadgeBg;
    private TextMeshProUGUI _partnerPingText;
    private TextMeshProUGUI _partnerNameText;
    private GameObject _partnerHpBarRoot;
    private RectTransform _partnerHpFillRect;
    private Image _partnerHpFillImg;
    private TextMeshProUGUI _partnerHpText;
    private GameObject _partnerWaitingTextGo;

    // Footer
    private TextMeshProUGUI _hudToggleBtnText;

    // State
    private bool _friendsOnlyLobby;
    private string _toastText;
    private float _toastUntil;
    private bool _prevCursorShowed;
    private bool _blockedPlayerControls;
    private Il2CppSystem.Object _blockerKey;

    public bool ShowHud { get; set; } = true;
    public bool MenuOpen { get; private set; }

    public CoopHud(
        CoopSession session,
        SteamLobbyService lobby,
        NetworkMetrics metrics,
        PartnerNativeHud partnerNativeHud,
        Action<string> onLeaveLobby,
        Action onTestDummy)
    {
        _session = session;
        _lobby = lobby;
        _metrics = metrics;
        _partnerNativeHud = partnerNativeHud;
        _onLeaveLobby = onLeaveLobby;
        _onTestDummy = onTestDummy;
    }

    public void ToggleMenu() => SetMenuOpen(!MenuOpen);

    public void SetMenuOpen(bool open)
    {
        if (MenuOpen == open) return;
        EnsureBuilt();
        MenuOpen = open;
        _idInputFocused = false;

        Plugin.Log.LogInfo($"[COOP UI] SetMenuOpen({open}) scene={_session.CurrentSceneName} hasES={EventSystem.current != null}");

        if (MenuOpen)
        {
            UpdateMenu(0, false);
            if (_menuRoot != null)
                _menuRoot.SetActive(true);
            ApplyCursorAndInputLock();
            if (!_session.HasLobby && _lobby.CallbacksInitialized)
                _lobby.RefreshLobbyList();
        }
        else
        {
            if (_menuRoot != null)
                _menuRoot.SetActive(false);
            ReleaseCursorAndInputLock();
        }

        Plugin.Log.LogInfo($"[COOP UI] SetMenuOpen({open}) done");
    }

    public void ShowToast(string message, float seconds = 2.5f)
    {
        _toastText = message;
        _toastUntil = Time.realtimeSinceStartup + seconds;
    }

    public void Tick(bool pendingRemoteDeath, float partnerDeathAt, int partnerHealth, bool partnerDead)
    {
        if (_root == null)
        {
            if (CoopUiFactory.ResolveFont() == null && string.IsNullOrEmpty(_session.CurrentSceneName))
                return;
            EnsureBuilt();
        }

        if (_root == null) return;

        if (!_fontApplied)
        {
            var font = CoopUiFactory.ResolveFont();
            if (font != null)
            {
                CoopUiFactory.ApplyFontToHierarchy(_root, font);
                _fontApplied = true;
            }
        }

        MaintainMenuInputState();
        _partnerNativeHud?.Tick(ShowHud);
        UpdateDeathOverlay(pendingRemoteDeath, partnerDeathAt);
        UpdateCompactHud(partnerHealth, partnerDead);

        if (MenuOpen)
        {
            if (_idInputFocused && !_session.HasLobby)
            {
                if (PollNumericTextInput(ref _lobbyIdValue, 24, out bool submit))
                    RefreshIdInputVisual();
                if (submit)
                    TryJoinByInputId();
            }

            UpdateMenu(partnerHealth, partnerDead);
        }
    }

    private bool PollNumericTextInput(ref string text, int maxLen, out bool submitPressed)
    {
        submitPressed = false;
        bool changed = false;
        text ??= "";

        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb == null) return false;

        if (kb[UnityEngine.InputSystem.Key.LeftCtrl].isPressed || kb[UnityEngine.InputSystem.Key.RightCtrl].isPressed)
        {
            if (kb[UnityEngine.InputSystem.Key.V].wasPressedThisFrame)
            {
                string clip = Win32Clipboard.SafeGetText().Trim();
                if (!string.IsNullOrEmpty(clip))
                {
                    var digits = new System.Text.StringBuilder(maxLen);
                    for (int i = 0; i < clip.Length && digits.Length < maxLen; i++)
                    {
                        if (clip[i] >= '0' && clip[i] <= '9')
                            digits.Append(clip[i]);
                    }
                    if (digits.Length > 0)
                    {
                        text = digits.ToString();
                        changed = true;
                    }
                }
                return changed;
            }
        }

        if (kb[UnityEngine.InputSystem.Key.Backspace].wasPressedThisFrame && text.Length > 0)
        {
            text = text.Substring(0, text.Length - 1);
            changed = true;
        }

        if (kb[UnityEngine.InputSystem.Key.Enter].wasPressedThisFrame || kb[UnityEngine.InputSystem.Key.NumpadEnter].wasPressedThisFrame)
            submitPressed = true;

        for (int d = 0; d <= 9; d++)
        {
            if ((kb[(UnityEngine.InputSystem.Key)(UnityEngine.InputSystem.Key.Digit0 + d)].wasPressedThisFrame || kb[(UnityEngine.InputSystem.Key)(UnityEngine.InputSystem.Key.Numpad0 + d)].wasPressedThisFrame)
                && text.Length < maxLen)
            {
                text += (char)('0' + d);
                changed = true;
            }
        }

        return changed;
    }

    private void TryJoinByInputId()
    {
        string raw = (_lobbyIdValue ?? "").Trim();
        if (ulong.TryParse(raw, out ulong id) && id > 0)
        {
            _idInputFocused = false;
            RefreshIdInputVisual();
            _lobby.JoinLobbyById(id);
        }
        else
        {
            ShowToast("Некоректний ID лобі");
        }
    }

    private void RefreshIdInputVisual()
    {
        if (_idInputOutline != null)
            _idInputOutline.effectColor = _idInputFocused ? CoopUiFactory.Accent : CoopUiFactory.BorderSubtle;

        if (_idInputText == null) return;
        if (string.IsNullOrEmpty(_lobbyIdValue))
        {
            _idInputText.text = _idInputFocused ? "|" : "Натисніть для вводу або «Вставити»...";
            _idInputText.color = _idInputFocused ? CoopUiFactory.Accent : CoopUiFactory.TextPlaceholder;
        }
        else
        {
            _idInputText.text = _idInputFocused ? $"{_lobbyIdValue}|" : _lobbyIdValue;
            _idInputText.color = CoopUiFactory.TextPrimary;
        }
    }

    private void ApplyCursorAndInputLock()
    {
        try
        {
            var input = InputManager.Instance;
            if (input != null)
            {
                _prevCursorShowed = input.CursorShowed;
                input.ShowCursor();
            }
            else
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }

            if (_session.CurrentSceneName != "MainMenu" && (PauseManager.Instance == null || !PauseManager.Instance.IsPaused))
            {
                var deps = PlayerDependencies.Instance;
                if (deps != null)
                {
                    _blockerKey ??= new Il2CppSystem.Object();
                    deps.FPSCamera?.AddBlocker(_blockerKey);
                    deps.PlayerController?.AddBlocker(_blockerKey);
                    deps.WeaponInventory?.DisableCurrentWeapon();
                    _blockedPlayerControls = true;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[COOP UI] Cursor lock error: {ex.Message}");
        }
    }

    private void ReleaseCursorAndInputLock()
    {
        try
        {
            if (_blockedPlayerControls)
            {
                _blockedPlayerControls = false;
                var deps = PlayerDependencies.Instance;
                if (deps != null && _blockerKey != null)
                {
                    deps.FPSCamera?.RemoveBlocker(_blockerKey);
                    deps.PlayerController?.RemoveBlocker(_blockerKey);
                    deps.WeaponInventory?.EnableCurrentWeapon();
                }
            }

            var input = InputManager.Instance;
            if (input != null)
            {
                bool shouldKeepCursor = _prevCursorShowed
                    || _session.CurrentSceneName == "MainMenu"
                    || (PauseManager.Instance != null && PauseManager.Instance.IsPaused);
                if (!shouldKeepCursor)
                    input.HideCursor();
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[COOP UI] Cursor unlock error: {ex.Message}");
        }
    }

    private void MaintainMenuInputState()
    {
        if (!MenuOpen) return;

        try
        {
            var input = InputManager.Instance;
            if (input != null && !input.CursorShowed)
                input.ShowCursor();
            if (Cursor.lockState != CursorLockMode.None)
                Cursor.lockState = CursorLockMode.None;
            if (!Cursor.visible)
                Cursor.visible = true;
        }
        catch { }
    }

    private void EnsureBuilt()
    {
        if (_root != null) return;

        _root = new GameObject("DaiCoop_UI");
        UnityEngine.Object.DontDestroyOnLoad(_root);

        var canvas = _root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 5000;

        var scaler = _root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        _root.AddComponent<GraphicRaycaster>();

        BuildCompactHud(_root.transform);
        BuildDeathOverlay(_root.transform);
        BuildCoopMenu(_root.transform);

        _fontApplied = CoopUiFactory.ResolveFont() != null;
    }

    private void BuildCompactHud(Transform parent)
    {
        var panel = CoopUiFactory.CreatePanel("CompactHud", parent, CoopUiFactory.BgHud, rounded: true, raycast: false, outlineColor: CoopUiFactory.BorderSubtle);
        _hudRoot = panel.gameObject;

        var rt = panel.rectTransform;
        rt.anchorMin = new Vector2(1f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-18f, -18f);
        rt.sizeDelta = new Vector2(320f, 0f);

        CoopUiFactory.AddVLayout(_hudRoot, spacing: 6f, padH: 14, padV: 10);
        var fitter = _hudRoot.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var topRow = CoopUiFactory.CreateUIObject("TopRow", _hudRoot.transform);
        CoopUiFactory.AddHLayout(topRow, spacing: 8f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(topRow, preferredHeight: 24f);

        var dotGo = CoopUiFactory.CreateUIObject("StatusDot", topRow.transform);
        _hudStatusDot = dotGo.AddComponent<Image>();
        _hudStatusDot.sprite = CoopUiFactory.CircleSprite;
        _hudStatusDot.color = CoopUiFactory.StatusOffline;
        _hudStatusDot.raycastTarget = false;
        CoopUiFactory.AddLayout(dotGo, preferredHeight: 10f, preferredWidth: 10f);

        _hudTitleText = CoopUiFactory.CreateText("Title", topRow.transform, $"DaiCoop v{Plugin.Version}", 15f, CoopUiFactory.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        CoopUiFactory.AddLayout(_hudTitleText.gameObject, preferredHeight: 24f, flexibleWidth: 1f);

        var roleBadge = CoopUiFactory.CreatePanel("RoleBadge", topRow.transform, CoopUiFactory.Accent, rounded: true, raycast: false);
        _hudRoleBadgeGo = roleBadge.gameObject;
        _hudRoleBadgeBg = roleBadge;
        CoopUiFactory.AddLayout(_hudRoleBadgeGo, preferredHeight: 20f, preferredWidth: 62f);
        _hudRoleBadgeText = CoopUiFactory.CreateText("Text", roleBadge.transform, "HOST", 11f, CoopUiFactory.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
        CoopUiFactory.Stretch(_hudRoleBadgeText.gameObject);
        _hudRoleBadgeGo.SetActive(false);

        var hintBadge = CoopUiFactory.CreatePanel("MenuHint", topRow.transform, CoopUiFactory.Secondary, rounded: true, raycast: false);
        _hudMenuHintGo = hintBadge.gameObject;
        CoopUiFactory.AddLayout(_hudMenuHintGo, preferredHeight: 20f, preferredWidth: 88f);
        var hintText = CoopUiFactory.CreateText("Text", hintBadge.transform, "F10 • Меню", 11f, CoopUiFactory.TextMuted, TextAlignmentOptions.Center, FontStyles.Bold);
        CoopUiFactory.Stretch(hintText.gameObject);

        _hudSubRowGo = CoopUiFactory.CreateUIObject("SubRow", _hudRoot.transform);
        CoopUiFactory.AddHLayout(_hudSubRowGo, spacing: 6f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(_hudSubRowGo, preferredHeight: 20f);

        _hudSubText = CoopUiFactory.CreateText("SubText", _hudSubRowGo.transform, "", 13f, CoopUiFactory.TextMuted);
        CoopUiFactory.AddLayout(_hudSubText.gameObject, preferredHeight: 20f, flexibleWidth: 1f);

        var subHint = CoopUiFactory.CreateText("SubHint", _hudSubRowGo.transform, "[F10]", 12f, CoopUiFactory.TextMuted, TextAlignmentOptions.MidlineRight);
        CoopUiFactory.AddLayout(subHint.gameObject, preferredHeight: 20f, preferredWidth: 44f);
        _hudSubRowGo.SetActive(false);

        CoopUiFactory.CreateProgressBar("PartnerHpBar", _hudRoot.transform, 22f, out _hudHpFillRect, out _hudHpFillImg, out _hudHpText);
        _hudHpBarRoot = _hudHpFillRect.parent.gameObject;
        _hudHpBarRoot.SetActive(false);

        _partnerNativeHud?.BuildInside(_hudRoot.transform);
    }

    private void BuildDeathOverlay(Transform parent)
    {
        var panel = CoopUiFactory.CreatePanel("DeathOverlay", parent, CoopUiFactory.BgWindow, rounded: true, raycast: false, outlineColor: CoopUiFactory.StatusDanger);
        _deathOverlayRoot = panel.gameObject;

        var rt = panel.rectTransform;
        rt.anchorMin = new Vector2(0.5f, 0.76f);
        rt.anchorMax = new Vector2(0.5f, 0.76f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(520f, 152f);

        var topAccent = CoopUiFactory.CreatePanel("TopStripe", panel.transform, CoopUiFactory.StatusDanger, rounded: false, raycast: false);
        var stripeRt = topAccent.rectTransform;
        stripeRt.anchorMin = new Vector2(0f, 1f);
        stripeRt.anchorMax = new Vector2(1f, 1f);
        stripeRt.pivot = new Vector2(0.5f, 1f);
        stripeRt.sizeDelta = new Vector2(0f, 5f);

        var content = CoopUiFactory.CreateUIObject("Content", panel.transform);
        CoopUiFactory.Stretch(content, 24f, 16f, 24f, 18f);
        CoopUiFactory.AddVLayout(content, spacing: 10f, padH: 0, padV: 0);

        var title = CoopUiFactory.CreateText("Title", content.transform, "НАПАРНИК ПОМЕР", 30f, CoopUiFactory.StatusDanger, TextAlignmentOptions.Center, FontStyles.Bold);
        CoopUiFactory.AddLayout(title.gameObject, preferredHeight: 40f);

        _deathTimerText = CoopUiFactory.CreateText("Timer", content.transform, "Ви загинете через 5.0 с", 18f, CoopUiFactory.TextPrimary, TextAlignmentOptions.Center);
        CoopUiFactory.AddLayout(_deathTimerText.gameObject, preferredHeight: 26f);

        CoopUiFactory.CreateProgressBar("DeathBar", content.transform, 14f, out _deathFillRect, out var fillImg, out _);
        fillImg.color = CoopUiFactory.StatusDanger;

        _deathOverlayRoot.SetActive(false);
    }

    private void BuildCoopMenu(Transform parent)
    {
        var backdrop = CoopUiFactory.CreatePanel("CoopMenuBackdrop", parent, CoopUiFactory.BgBackdrop, rounded: false, raycast: true);
        _menuRoot = backdrop.gameObject;
        _menuRoot.SetActive(false);
        CoopUiFactory.Stretch(_menuRoot);

        var backdropBtn = _menuRoot.AddComponent<Button>();
        backdropBtn.transition = Selectable.Transition.None;
        backdropBtn.navigation = new Navigation { mode = Navigation.Mode.None };
        backdropBtn.onClick.AddListener((Action)(() => SetMenuOpen(false)));

        var win = CoopUiFactory.CreatePanel("Window", _menuRoot.transform, CoopUiFactory.BgWindow, rounded: true, raycast: true, outlineColor: CoopUiFactory.BorderSubtle);
        _menuWindowRt = win.rectTransform;
        _menuWindowRt.anchorMin = new Vector2(0.5f, 0.5f);
        _menuWindowRt.anchorMax = new Vector2(0.5f, 0.5f);
        _menuWindowRt.pivot = new Vector2(0.5f, 0.5f);
        _menuWindowRt.sizeDelta = new Vector2(580f, 670f);

        CoopUiFactory.AddVLayout(win.gameObject, spacing: 0f, padH: 0, padV: 0);

        // Header bar
        var header = CoopUiFactory.CreatePanel("Header", win.transform, CoopUiFactory.BgHeader, rounded: false, raycast: false);
        CoopUiFactory.AddLayout(header.gameObject, preferredHeight: 54f);
        CoopUiFactory.AddHLayout(header.gameObject, spacing: 10f, padH: 18, padV: 10, alignment: TextAnchor.MiddleLeft);

        var titleText = CoopUiFactory.CreateText("Title", header.transform, "DaiCoop", 21f, CoopUiFactory.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        CoopUiFactory.AddLayout(titleText.gameObject, preferredHeight: 30f, preferredWidth: 96f);

        var verPill = CoopUiFactory.CreatePanel("VersionPill", header.transform, CoopUiFactory.Secondary, rounded: true, raycast: false);
        CoopUiFactory.AddLayout(verPill.gameObject, preferredHeight: 22f, preferredWidth: 64f);
        var verText = CoopUiFactory.CreateText("Ver", verPill.transform, $"v{Plugin.Version}", 12f, CoopUiFactory.Accent, TextAlignmentOptions.Center, FontStyles.Bold);
        CoopUiFactory.Stretch(verText.gameObject);

        var headerSpacer = CoopUiFactory.CreateUIObject("Spacer", header.transform);
        CoopUiFactory.AddLayout(headerSpacer, preferredHeight: 10f, flexibleWidth: 1f);

        var closeBtn = CoopUiFactory.CreateButton(
            "CloseBtn", header.transform, "✕",
            CoopUiFactory.Secondary, CoopUiFactory.Danger, CoopUiFactory.DangerPress,
            16f, FontStyles.Bold, () => SetMenuOpen(false), out _);
        CoopUiFactory.AddLayout(closeBtn.gameObject, preferredHeight: 32f, preferredWidth: 32f);

        var accentLine = CoopUiFactory.CreatePanel("AccentLine", win.transform, CoopUiFactory.Accent, rounded: false, raycast: false);
        CoopUiFactory.AddLayout(accentLine.gameObject, preferredHeight: 2f);

        var body = CoopUiFactory.CreateUIObject("Body", win.transform);
        CoopUiFactory.AddVLayout(body, spacing: 12f, padH: 18, padV: 14);

        var statusCard = CoopUiFactory.CreatePanel("StatusBanner", body.transform, CoopUiFactory.BgCard, rounded: true, raycast: false, outlineColor: CoopUiFactory.BorderSubtle);
        CoopUiFactory.AddLayout(statusCard.gameObject, preferredHeight: 36f);
        _menuStatusText = CoopUiFactory.CreateText("StatusText", statusCard.transform, _session.StatusText, 14f, CoopUiFactory.TextPrimary);
        CoopUiFactory.Stretch(_menuStatusText.gameObject, 12f, 4f, 12f, 4f);

        var steamCard = CoopUiFactory.CreatePanel("SteamErrorCard", body.transform, CoopUiFactory.BgCard, rounded: true, raycast: false, outlineColor: CoopUiFactory.StatusWarn);
        _steamErrorCard = steamCard.gameObject;
        CoopUiFactory.AddLayout(_steamErrorCard, preferredHeight: 74f);
        _steamErrorText = CoopUiFactory.CreateText("Text", steamCard.transform, "Очікування ініціалізації Steamworks...", 14f, CoopUiFactory.StatusWarn, TextAlignmentOptions.Center, FontStyles.Normal, wrap: true);
        CoopUiFactory.Stretch(_steamErrorText.gameObject, 14f, 10f, 14f, 10f);
        _steamErrorCard.SetActive(false);

        BuildOfflineSection(body.transform);
        BuildInLobbySection(body.transform);

        var footerLine = CoopUiFactory.CreatePanel("FooterDivider", body.transform, CoopUiFactory.BorderSubtle, rounded: false, raycast: false);
        CoopUiFactory.AddLayout(footerLine.gameObject, preferredHeight: 1f);

        var footer = CoopUiFactory.CreateUIObject("Footer", body.transform);
        CoopUiFactory.AddHLayout(footer, spacing: 10f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(footer, preferredHeight: 34f);

        var testBtn = CoopUiFactory.CreateButton(
            "TestDummyBtn", footer.transform, "Тест моделі (F4)",
            CoopUiFactory.Secondary, CoopUiFactory.SecondaryHover, CoopUiFactory.SecondaryPress,
            13f, FontStyles.Normal, () =>
            {
                _onTestDummy?.Invoke();
                ShowToast("Тестова модель перемкнута");
            }, out _);
        CoopUiFactory.AddLayout(testBtn.gameObject, preferredHeight: 34f, preferredWidth: 162f);

        var hudBtn = CoopUiFactory.CreateButton(
            "ToggleHudBtn", footer.transform, "HUD: Увімкнено",
            CoopUiFactory.Secondary, CoopUiFactory.SecondaryHover, CoopUiFactory.SecondaryPress,
            13f, FontStyles.Normal, () =>
            {
                ShowHud = !ShowHud;
                _hudToggleBtnText.text = ShowHud ? "HUD: Увімкнено" : "HUD: Приховано";
            }, out _hudToggleBtnText);
        CoopUiFactory.AddLayout(hudBtn.gameObject, preferredHeight: 34f, preferredWidth: 152f);

        var footerHint = CoopUiFactory.CreateText("Hint", footer.transform, "F10 — закрити", 12f, CoopUiFactory.TextMuted, TextAlignmentOptions.MidlineRight);
        CoopUiFactory.AddLayout(footerHint.gameObject, preferredHeight: 34f, flexibleWidth: 1f);
    }

    private void BuildOfflineSection(Transform parent)
    {
        _offlineSection = CoopUiFactory.CreateUIObject("OfflineSection", parent);
        CoopUiFactory.AddVLayout(_offlineSection, spacing: 12f, padH: 0, padV: 0);

        // 1. Create Lobby Card
        var createCard = CoopUiFactory.CreatePanel("CreateCard", _offlineSection.transform, CoopUiFactory.BgCard, rounded: true, raycast: false, outlineColor: CoopUiFactory.BorderSubtle);
        CoopUiFactory.AddVLayout(createCard.gameObject, spacing: 10f, padH: 14, padV: 12);

        var createHeader = CoopUiFactory.CreateUIObject("Header", createCard.transform);
        CoopUiFactory.AddHLayout(createHeader, spacing: 8f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(createHeader, preferredHeight: 28f);

        var createTitle = CoopUiFactory.CreateText("Title", createHeader.transform, "СТВОРИТИ ЛОБІ", 13f, CoopUiFactory.Accent, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        CoopUiFactory.AddLayout(createTitle.gameObject, preferredHeight: 24f, flexibleWidth: 1f);

        _btnPublic = CoopUiFactory.CreateButton(
            "PublicBtn", createHeader.transform, "Публічне",
            CoopUiFactory.Accent, CoopUiFactory.AccentHover, CoopUiFactory.AccentPress,
            12f, FontStyles.Bold, () => SetLobbyVisibility(false), out _);
        CoopUiFactory.AddLayout(_btnPublic.gameObject, preferredHeight: 28f, preferredWidth: 100f);

        _btnFriends = CoopUiFactory.CreateButton(
            "FriendsBtn", createHeader.transform, "Для друзів",
            CoopUiFactory.Secondary, CoopUiFactory.SecondaryHover, CoopUiFactory.SecondaryPress,
            12f, FontStyles.Bold, () => SetLobbyVisibility(true), out _);
        CoopUiFactory.AddLayout(_btnFriends.gameObject, preferredHeight: 28f, preferredWidth: 104f);

        _btnCreateLobby = CoopUiFactory.CreateButton(
            "CreateLobbyBtn", createCard.transform, "Створити лобі (F1)",
            CoopUiFactory.Accent, CoopUiFactory.AccentHover, CoopUiFactory.AccentPress,
            15f, FontStyles.Bold, () =>
            {
                _idInputFocused = false;
                RefreshIdInputVisual();
                var type = _friendsOnlyLobby ? ELobbyType.k_ELobbyTypeFriendsOnly : ELobbyType.k_ELobbyTypePublic;
                _lobby.CreateLobby(type);
            }, out _);
        CoopUiFactory.AddLayout(_btnCreateLobby.gameObject, preferredHeight: 42f);

        // 2. Join by ID Card
        var joinCard = CoopUiFactory.CreatePanel("JoinByIdCard", _offlineSection.transform, CoopUiFactory.BgCard, rounded: true, raycast: false, outlineColor: CoopUiFactory.BorderSubtle);
        CoopUiFactory.AddVLayout(joinCard.gameObject, spacing: 8f, padH: 14, padV: 12);

        var joinTitle = CoopUiFactory.CreateText("Title", joinCard.transform, "ПРИЄДНАТИСЯ ЗА ID ЛОБІ", 13f, CoopUiFactory.Accent, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        CoopUiFactory.AddLayout(joinTitle.gameObject, preferredHeight: 20f);

        var joinRow = CoopUiFactory.CreateUIObject("JoinRow", joinCard.transform);
        CoopUiFactory.AddHLayout(joinRow, spacing: 8f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(joinRow, preferredHeight: 36f);

        // Clickable ID field (no TMP_InputField)
        var idBox = CoopUiFactory.CreatePanel("LobbyIdBox", joinRow.transform, CoopUiFactory.BgInput, rounded: true, raycast: true, outlineColor: CoopUiFactory.BorderSubtle);
        _idInputOutline = idBox.GetComponent<UnityEngine.UI.Outline>();
        CoopUiFactory.AddLayout(idBox.gameObject, preferredHeight: 36f, flexibleWidth: 1f);

        var idBoxBtn = idBox.gameObject.AddComponent<Button>();
        idBoxBtn.transition = Selectable.Transition.None;
        idBoxBtn.navigation = new Navigation { mode = Navigation.Mode.None };
        idBoxBtn.onClick.AddListener((Action)(() =>
        {
            _idInputFocused = !_idInputFocused;
            RefreshIdInputVisual();
        }));

        _idInputText = CoopUiFactory.CreateText("Value", idBox.transform, "Натисніть для вводу або «Вставити»...", 13f, CoopUiFactory.TextPlaceholder);
        CoopUiFactory.Stretch(_idInputText.gameObject, 10f, 4f, 10f, 4f);

        var pasteBtn = CoopUiFactory.CreateButton(
            "PasteBtn", joinRow.transform, "Вставити",
            CoopUiFactory.Secondary, CoopUiFactory.SecondaryHover, CoopUiFactory.SecondaryPress,
            13f, FontStyles.Normal, () =>
            {
                string clip = Win32Clipboard.SafeGetText().Trim();
                if (!string.IsNullOrEmpty(clip))
                {
                    _lobbyIdValue = clip;
                    _idInputFocused = false;
                    RefreshIdInputVisual();
                    ShowToast("ID вставлено з буфера обміну");
                }
                else
                {
                    ShowToast("Буфер обміну порожній");
                }
            }, out _);
        CoopUiFactory.AddLayout(pasteBtn.gameObject, preferredHeight: 36f, preferredWidth: 92f);

        _btnJoinById = CoopUiFactory.CreateButton(
            "JoinBtn", joinRow.transform, "Увійти",
            CoopUiFactory.Accent, CoopUiFactory.AccentHover, CoopUiFactory.AccentPress,
            14f, FontStyles.Bold, TryJoinByInputId, out _);
        CoopUiFactory.AddLayout(_btnJoinById.gameObject, preferredHeight: 36f, preferredWidth: 90f);

        // 3. Open Lobbies Browser Card (paginated, zero ScrollRect/RectMask2D)
        var browserCard = CoopUiFactory.CreatePanel("LobbyBrowserCard", _offlineSection.transform, CoopUiFactory.BgCard, rounded: true, raycast: false, outlineColor: CoopUiFactory.BorderSubtle);
        CoopUiFactory.AddVLayout(browserCard.gameObject, spacing: 8f, padH: 14, padV: 12);

        var browserHeader = CoopUiFactory.CreateUIObject("Header", browserCard.transform);
        CoopUiFactory.AddHLayout(browserHeader, spacing: 8f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(browserHeader, preferredHeight: 28f);

        var browserTitle = CoopUiFactory.CreateText("Title", browserHeader.transform, "ВІДКРИТІ ЛОБІ", 13f, CoopUiFactory.Accent, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        CoopUiFactory.AddLayout(browserTitle.gameObject, preferredHeight: 24f, flexibleWidth: 1f);

        _btnRefreshLobbies = CoopUiFactory.CreateButton(
            "RefreshBtn", browserHeader.transform, "Оновити",
            CoopUiFactory.Secondary, CoopUiFactory.SecondaryHover, CoopUiFactory.SecondaryPress,
            12f, FontStyles.Bold, () =>
            {
                _lobbyPage = 0;
                _lobby.RefreshLobbyList();
            }, out _btnRefreshText);
        CoopUiFactory.AddLayout(_btnRefreshLobbies.gameObject, preferredHeight: 28f, preferredWidth: 98f);

        _btnQuickJoin = CoopUiFactory.CreateButton(
            "QuickJoinBtn", browserHeader.transform, "Швидко (F2)",
            CoopUiFactory.Secondary, CoopUiFactory.SecondaryHover, CoopUiFactory.SecondaryPress,
            12f, FontStyles.Bold, () => _lobby.FindLobby(), out _);
        CoopUiFactory.AddLayout(_btnQuickJoin.gameObject, preferredHeight: 28f, preferredWidth: 108f);

        // List container box
        var listBox = CoopUiFactory.CreatePanel("LobbyListBox", browserCard.transform, CoopUiFactory.BgInput, rounded: true, raycast: false, outlineColor: CoopUiFactory.BorderSubtle);
        CoopUiFactory.AddLayout(listBox.gameObject, preferredHeight: 158f);
        CoopUiFactory.AddVLayout(listBox.gameObject, spacing: 6f, padH: 8, padV: 8);

        _lobbyListEmptyText = CoopUiFactory.CreateText(
            "EmptyText", listBox.transform,
            "Натисніть «Оновити», щоб знайти відкриті лобі,\nабо створіть своє.",
            13f, CoopUiFactory.TextMuted, TextAlignmentOptions.Center, FontStyles.Normal, wrap: true);
        _lobbyListEmptyGo = _lobbyListEmptyText.gameObject;
        CoopUiFactory.AddLayout(_lobbyListEmptyGo, preferredHeight: 140f);

        for (int i = 0; i < LobbiesPerPage; i++)
        {
            int slot = i;
            var row = CoopUiFactory.CreatePanel($"LobbyRow_{i}", listBox.transform, CoopUiFactory.BgRow, rounded: true, raycast: false, outlineColor: CoopUiFactory.BorderSubtle);
            CoopUiFactory.AddHLayout(row.gameObject, spacing: 8f, padH: 10, padV: 6, alignment: TextAnchor.MiddleLeft);
            CoopUiFactory.AddLayout(row.gameObject, preferredHeight: 42f);

            var nameText = CoopUiFactory.CreateText("HostName", row.transform, "", 14f, CoopUiFactory.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            CoopUiFactory.AddLayout(nameText.gameObject, preferredHeight: 28f, flexibleWidth: 1f);

            var countText = CoopUiFactory.CreateText("Players", row.transform, "1/2", 13f, CoopUiFactory.TextMuted, TextAlignmentOptions.Center);
            CoopUiFactory.AddLayout(countText.gameObject, preferredHeight: 28f, preferredWidth: 44f);

            var joinBtn = CoopUiFactory.CreateButton(
                "JoinBtn", row.transform, "Увійти",
                CoopUiFactory.Accent, CoopUiFactory.AccentHover, CoopUiFactory.AccentPress,
                13f, FontStyles.Bold, () =>
                {
                    ulong id = _lobbyRowIds[slot];
                    if (id > 0) _lobby.JoinLobbyById(id);
                }, out _);
            CoopUiFactory.AddLayout(joinBtn.gameObject, preferredHeight: 28f, preferredWidth: 80f);

            row.gameObject.SetActive(false);
            _lobbyRowObjects[i] = row.gameObject;
            _lobbyRowNames[i] = nameText;
            _lobbyRowCounts[i] = countText;
            _lobbyRowJoinBtns[i] = joinBtn;
        }

        // Pagination row
        _lobbyPageRowGo = CoopUiFactory.CreateUIObject("PageRow", browserCard.transform);
        CoopUiFactory.AddHLayout(_lobbyPageRowGo, spacing: 8f, alignment: TextAnchor.MiddleCenter);
        CoopUiFactory.AddLayout(_lobbyPageRowGo, preferredHeight: 26f);

        _btnPrevPage = CoopUiFactory.CreateButton(
            "PrevPage", _lobbyPageRowGo.transform, "◀",
            CoopUiFactory.Secondary, CoopUiFactory.SecondaryHover, CoopUiFactory.SecondaryPress,
            12f, FontStyles.Bold, () =>
            {
                if (_lobbyPage > 0) _lobbyPage--;
            }, out _);
        CoopUiFactory.AddLayout(_btnPrevPage.gameObject, preferredHeight: 26f, preferredWidth: 40f);

        _lobbyPageText = CoopUiFactory.CreateText("PageText", _lobbyPageRowGo.transform, "1 / 1", 12f, CoopUiFactory.TextMuted, TextAlignmentOptions.Center);
        CoopUiFactory.AddLayout(_lobbyPageText.gameObject, preferredHeight: 26f, preferredWidth: 70f);

        _btnNextPage = CoopUiFactory.CreateButton(
            "NextPage", _lobbyPageRowGo.transform, "▶",
            CoopUiFactory.Secondary, CoopUiFactory.SecondaryHover, CoopUiFactory.SecondaryPress,
            12f, FontStyles.Bold, () =>
            {
                int maxPage = Math.Max(0, (_lobby.FoundLobbies.Count - 1) / LobbiesPerPage);
                if (_lobbyPage < maxPage) _lobbyPage++;
            }, out _);
        CoopUiFactory.AddLayout(_btnNextPage.gameObject, preferredHeight: 26f, preferredWidth: 40f);
        _lobbyPageRowGo.SetActive(false);
    }

    private void BuildInLobbySection(Transform parent)
    {
        _inLobbySection = CoopUiFactory.CreateUIObject("InLobbySection", parent);
        CoopUiFactory.AddVLayout(_inLobbySection, spacing: 12f, padH: 0, padV: 0);

        var lobbyCard = CoopUiFactory.CreatePanel("CurrentLobbyCard", _inLobbySection.transform, CoopUiFactory.BgCard, rounded: true, raycast: false, outlineColor: CoopUiFactory.BorderSubtle);
        CoopUiFactory.AddVLayout(lobbyCard.gameObject, spacing: 8f, padH: 14, padV: 12);

        var lobbyHeader = CoopUiFactory.CreateUIObject("Header", lobbyCard.transform);
        CoopUiFactory.AddHLayout(lobbyHeader, spacing: 8f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(lobbyHeader, preferredHeight: 24f);

        var lobbyTitle = CoopUiFactory.CreateText("Title", lobbyHeader.transform, "ПОТОЧНЕ ЛОБІ", 13f, CoopUiFactory.Accent, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        CoopUiFactory.AddLayout(lobbyTitle.gameObject, preferredHeight: 22f, flexibleWidth: 1f);

        _lobbyRoleBadgeBg = CoopUiFactory.CreatePanel("RoleBadge", lobbyHeader.transform, CoopUiFactory.Accent, rounded: true, raycast: false);
        CoopUiFactory.AddLayout(_lobbyRoleBadgeBg.gameObject, preferredHeight: 22f, preferredWidth: 74f);
        _lobbyRoleBadgeText = CoopUiFactory.CreateText("Text", _lobbyRoleBadgeBg.transform, "ХОСТ", 11f, CoopUiFactory.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
        CoopUiFactory.Stretch(_lobbyRoleBadgeText.gameObject);

        var idRow = CoopUiFactory.CreateUIObject("IdRow", lobbyCard.transform);
        CoopUiFactory.AddHLayout(idRow, spacing: 8f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(idRow, preferredHeight: 34f);

        _lobbyIdText = CoopUiFactory.CreateText("LobbyIdText", idRow.transform, "ID: —", 15f, CoopUiFactory.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        CoopUiFactory.AddLayout(_lobbyIdText.gameObject, preferredHeight: 34f, flexibleWidth: 1f);

        var copyBtn = CoopUiFactory.CreateButton(
            "CopyIdBtn", idRow.transform, "Копіювати ID",
            CoopUiFactory.Accent, CoopUiFactory.AccentHover, CoopUiFactory.AccentPress,
            13f, FontStyles.Bold, () =>
            {
                if (_session.HasLobby)
                {
                    Win32Clipboard.SafeSetText(_session.CurrentLobby.m_SteamID.ToString());
                    ShowToast("ID лобі скопійовано в буфер!");
                }
            }, out _);
        CoopUiFactory.AddLayout(copyBtn.gameObject, preferredHeight: 34f, preferredWidth: 132f);

        _lobbySceneText = CoopUiFactory.CreateText("SceneText", lobbyCard.transform, "Сцена: —", 13f, CoopUiFactory.TextMuted);
        CoopUiFactory.AddLayout(_lobbySceneText.gameObject, preferredHeight: 20f);

        var partnerCard = CoopUiFactory.CreatePanel("PartnerCard", _inLobbySection.transform, CoopUiFactory.BgCard, rounded: true, raycast: false, outlineColor: CoopUiFactory.BorderSubtle);
        CoopUiFactory.AddVLayout(partnerCard.gameObject, spacing: 8f, padH: 14, padV: 12);

        var partnerHeader = CoopUiFactory.CreateUIObject("Header", partnerCard.transform);
        CoopUiFactory.AddHLayout(partnerHeader, spacing: 8f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(partnerHeader, preferredHeight: 24f);

        var partnerTitle = CoopUiFactory.CreateText("Title", partnerHeader.transform, "НАПАРНИК", 13f, CoopUiFactory.Accent, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        CoopUiFactory.AddLayout(partnerTitle.gameObject, preferredHeight: 22f, flexibleWidth: 1f);

        _partnerPingBadgeBg = CoopUiFactory.CreatePanel("PingBadge", partnerHeader.transform, CoopUiFactory.StatusOnline, rounded: true, raycast: false);
        _partnerPingBadgeGo = _partnerPingBadgeBg.gameObject;
        CoopUiFactory.AddLayout(_partnerPingBadgeGo, preferredHeight: 22f, preferredWidth: 74f);
        _partnerPingText = CoopUiFactory.CreateText("Text", _partnerPingBadgeBg.transform, "0 мс", 11f, CoopUiFactory.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
        CoopUiFactory.Stretch(_partnerPingText.gameObject);

        _partnerNameText = CoopUiFactory.CreateText("PartnerName", partnerCard.transform, "", 15f, CoopUiFactory.TextPrimary);
        CoopUiFactory.AddLayout(_partnerNameText.gameObject, preferredHeight: 24f);

        CoopUiFactory.CreateProgressBar("PartnerHpBar", partnerCard.transform, 24f, out _partnerHpFillRect, out _partnerHpFillImg, out _partnerHpText);
        _partnerHpBarRoot = _partnerHpFillRect.parent.gameObject;

        var waitingText = CoopUiFactory.CreateText(
            "WaitingText", partnerCard.transform,
            "Очікування напарника...\nСкопіюйте ID лобі вище та надішліть другу.",
            13f, CoopUiFactory.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, wrap: true);
        _partnerWaitingTextGo = waitingText.gameObject;
        CoopUiFactory.AddLayout(_partnerWaitingTextGo, preferredHeight: 40f);

        var leaveBtn = CoopUiFactory.CreateButton(
            "LeaveLobbyBtn", _inLobbySection.transform, "Вийти з лобі (F3)",
            CoopUiFactory.Danger, CoopUiFactory.DangerHover, CoopUiFactory.DangerPress,
            15f, FontStyles.Bold, () =>
            {
                _onLeaveLobby?.Invoke("Вийшли з лобі");
                ShowToast("Ви вийшли з лобі");
            }, out _);
        CoopUiFactory.AddLayout(leaveBtn.gameObject, preferredHeight: 42f);

        _inLobbySection.SetActive(false);
    }

    private void SetLobbyVisibility(bool friendsOnly)
    {
        _friendsOnlyLobby = friendsOnly;
        if (_friendsOnlyLobby)
        {
            CoopUiFactory.SetButtonColors(_btnPublic, CoopUiFactory.Secondary, CoopUiFactory.SecondaryHover, CoopUiFactory.SecondaryPress);
            CoopUiFactory.SetButtonColors(_btnFriends, CoopUiFactory.Accent, CoopUiFactory.AccentHover, CoopUiFactory.AccentPress);
        }
        else
        {
            CoopUiFactory.SetButtonColors(_btnPublic, CoopUiFactory.Accent, CoopUiFactory.AccentHover, CoopUiFactory.AccentPress);
            CoopUiFactory.SetButtonColors(_btnFriends, CoopUiFactory.Secondary, CoopUiFactory.SecondaryHover, CoopUiFactory.SecondaryPress);
        }
    }

    private void UpdateDeathOverlay(bool pendingRemoteDeath, float partnerDeathAt)
    {
        bool show = pendingRemoteDeath && _session.LocalSceneLoaded && _session.SessionScene == _session.CurrentSceneName;
        if (_deathOverlayRoot.activeSelf != show)
            _deathOverlayRoot.SetActive(show);

        if (!show) return;

        float remaining = Math.Max(0f, partnerDeathAt - Time.realtimeSinceStartup);
        _deathTimerText.text = $"Ви загинете через {remaining:0.0} с";
        _deathFillRect.anchorMax = new Vector2(Mathf.Clamp01(remaining / 5f), 1f);
    }

    private void UpdateCompactHud(int partnerHealth, bool partnerDead)
    {
        if (_hudRoot.activeSelf != ShowHud)
            _hudRoot.SetActive(ShowHud);

        if (!ShowHud) return;

        bool inLobby = _session.HasLobby;
        bool hasPartner = _session.HasPartner;
        bool dummyPreview = !hasPartner && _partnerNativeHud != null && _partnerNativeHud.IsActiveOnScreen;

        _hudStatusDot.color = hasPartner
            ? (_session.PeerReady ? CoopUiFactory.StatusOnline : CoopUiFactory.StatusWarn)
            : (dummyPreview ? CoopUiFactory.Accent : (inLobby || _session.IsConnecting ? CoopUiFactory.StatusWarn : CoopUiFactory.StatusOffline));

        _hudTitleText.text = hasPartner
            ? _session.PartnerName
            : (dummyPreview ? "Двійник (F4)" : (inLobby ? "Очікування напарника..." : $"DaiCoop v{Plugin.Version}"));

        bool showFallbackHpBar = inLobby && hasPartner
            && PartnerNativeHud.ShouldShowVitalsInScene(_session.CurrentSceneName)
            && (_partnerNativeHud == null || !_partnerNativeHud.IsActiveOnScreen);
        if (_hudRoleBadgeGo.activeSelf != inLobby) _hudRoleBadgeGo.SetActive(inLobby);
        if (_hudMenuHintGo.activeSelf == inLobby) _hudMenuHintGo.SetActive(!inLobby);
        if (_hudSubRowGo.activeSelf != inLobby) _hudSubRowGo.SetActive(inLobby);
        if (_hudHpBarRoot.activeSelf != showFallbackHpBar) _hudHpBarRoot.SetActive(showFallbackHpBar);

        if (!inLobby) return;

        _hudRoleBadgeText.text = _session.IsHost ? "HOST" : "CLIENT";
        _hudRoleBadgeBg.color = _session.IsHost ? CoopUiFactory.Accent : CoopUiFactory.Secondary;

        _hudSubText.text = hasPartner
            ? (_session.PeerReady ? $"P2P • {_metrics.RttMilliseconds:0} мс" : "Підключення P2P...")
            : $"ID: {_session.CurrentLobby.m_SteamID}";

        if (showFallbackHpBar)
            ApplyHpBar(_hudHpFillRect, _hudHpFillImg, _hudHpText, partnerHealth, partnerDead, "НАПАРНИК ЗАГИНУВ", "HP: ");
    }

    private void UpdateMenu(int partnerHealth, bool partnerDead)
    {
        bool hasToast = !string.IsNullOrEmpty(_toastText) && Time.realtimeSinceStartup < _toastUntil;
        _menuStatusText.text = hasToast ? _toastText : _session.StatusText;
        _menuStatusText.color = hasToast ? CoopUiFactory.Accent : CoopUiFactory.TextPrimary;

        bool steamReady = _lobby.CallbacksInitialized;
        if (_steamErrorCard.activeSelf == steamReady)
            _steamErrorCard.SetActive(!steamReady);

        if (!steamReady)
        {
            _steamErrorText.text = _lobby.SteamInitFailed
                ? "Помилка ініціалізації Steamworks.\nПерезапустіть гру через Steam."
                : "Очікування ініціалізації Steamworks...";
            if (_offlineSection.activeSelf) _offlineSection.SetActive(false);
            if (_inLobbySection.activeSelf) _inLobbySection.SetActive(false);
            if (_menuWindowRt != null && Math.Abs(_menuWindowRt.sizeDelta.y - 260f) > 1f)
                _menuWindowRt.sizeDelta = new Vector2(580f, 260f);
            return;
        }

        bool inLobby = _session.HasLobby;
        if (_offlineSection.activeSelf == inLobby) _offlineSection.SetActive(!inLobby);
        if (_inLobbySection.activeSelf != inLobby) _inLobbySection.SetActive(inLobby);

        float targetHeight = inLobby ? 470f : 670f;
        if (_menuWindowRt != null && Math.Abs(_menuWindowRt.sizeDelta.y - targetHeight) > 1f)
            _menuWindowRt.sizeDelta = new Vector2(580f, targetHeight);

        if (!inLobby)
        {
            bool canAct = !_session.IsConnecting;
            _btnCreateLobby.interactable = canAct;
            _btnJoinById.interactable = canAct;
            _btnQuickJoin.interactable = canAct && !_lobby.IsRefreshingList;
            _btnRefreshLobbies.interactable = canAct && !_lobby.IsRefreshingList;
            _btnRefreshText.text = _lobby.IsRefreshingList ? "Пошук..." : "Оновити";

            if (_renderedLobbyListVersion != _lobby.LobbyListVersion
                || _renderedRefreshing != _lobby.IsRefreshingList
                || _renderedLobbyPage != _lobbyPage)
            {
                _renderedLobbyListVersion = _lobby.LobbyListVersion;
                _renderedRefreshing = _lobby.IsRefreshingList;
                _renderedLobbyPage = _lobbyPage;
                UpdateLobbyRows();
            }
            return;
        }

        _lobbyRoleBadgeText.text = _session.IsHost ? "ХОСТ" : "КЛІЄНТ";
        _lobbyRoleBadgeBg.color = _session.IsHost ? CoopUiFactory.Accent : CoopUiFactory.Secondary;
        _lobbyIdText.text = $"ID: {_session.CurrentLobby.m_SteamID}";
        _lobbySceneText.text = $"Сцена: {(string.IsNullOrEmpty(_session.CurrentSceneName) ? "—" : _session.CurrentSceneName)}";

        bool hasPartner = _session.HasPartner;
        if (_partnerPingBadgeGo.activeSelf != hasPartner) _partnerPingBadgeGo.SetActive(hasPartner);
        if (_partnerNameText.gameObject.activeSelf != hasPartner) _partnerNameText.gameObject.SetActive(hasPartner);
        if (_partnerHpBarRoot.activeSelf != hasPartner) _partnerHpBarRoot.SetActive(hasPartner);
        if (_partnerWaitingTextGo.activeSelf == hasPartner) _partnerWaitingTextGo.SetActive(!hasPartner);

        if (hasPartner)
        {
            float rtt = _metrics.RttMilliseconds;
            _partnerPingText.text = $"{rtt:0} мс";
            _partnerPingBadgeBg.color = rtt < 60f
                ? CoopUiFactory.StatusOnline
                : (rtt < 120f ? CoopUiFactory.StatusWarn : CoopUiFactory.StatusDanger);

            string p2pState = _session.PeerReady ? "P2P підключено" : "Встановлення P2P...";
            _partnerNameText.text = $"{_session.PartnerName}  •  {p2pState}";
            ApplyHpBar(_partnerHpFillRect, _partnerHpFillImg, _partnerHpText, partnerHealth, partnerDead, "ЗАГИНУВ", "Здоров'я: ");
        }
    }

    private void UpdateLobbyRows()
    {
        var lobbies = _lobby.FoundLobbies;
        bool empty = lobbies.Count == 0;
        _lobbyListEmptyGo.SetActive(empty);

        if (empty)
        {
            _lobbyListEmptyText.text = _lobby.IsRefreshingList
                ? "Пошук відкритих лобі..."
                : "Відкритих лобі не знайдено.\nНатисніть «Оновити» або створіть своє.";
            for (int i = 0; i < LobbiesPerPage; i++)
            {
                _lobbyRowIds[i] = 0;
                _lobbyRowObjects[i].SetActive(false);
            }
            _lobbyPageRowGo.SetActive(false);
            return;
        }

        int totalPages = Math.Max(1, (lobbies.Count + LobbiesPerPage - 1) / LobbiesPerPage);
        if (_lobbyPage >= totalPages) _lobbyPage = totalPages - 1;
        if (_lobbyPage < 0) _lobbyPage = 0;
        _renderedLobbyPage = _lobbyPage;

        int start = _lobbyPage * LobbiesPerPage;
        for (int i = 0; i < LobbiesPerPage; i++)
        {
            int idx = start + i;
            if (idx < lobbies.Count)
            {
                var entry = lobbies[idx];
                _lobbyRowIds[i] = entry.LobbyId;
                _lobbyRowNames[i].text = entry.HostName;
                _lobbyRowCounts[i].text = $"{entry.MemberCount}/{entry.MaxMembers}";
                _lobbyRowJoinBtns[i].interactable = entry.MemberCount < entry.MaxMembers;
                _lobbyRowObjects[i].SetActive(true);
            }
            else
            {
                _lobbyRowIds[i] = 0;
                _lobbyRowObjects[i].SetActive(false);
            }
        }

        _lobbyPageRowGo.SetActive(totalPages > 1);
        _lobbyPageText.text = $"{_lobbyPage + 1} / {totalPages}";
        _btnPrevPage.interactable = _lobbyPage > 0;
        _btnNextPage.interactable = _lobbyPage < totalPages - 1;
    }

    private static void ApplyHpBar(RectTransform fillRect, Image fillImg, TextMeshProUGUI label, int hp, bool dead, string deadText, string prefix)
    {
        if (dead)
        {
            fillRect.anchorMax = new Vector2(0f, 1f);
            fillImg.color = CoopUiFactory.StatusDanger;
            label.text = deadText;
        }
        else if (hp >= 0)
        {
            float ratio = Mathf.Clamp01(hp / 100f);
            fillRect.anchorMax = new Vector2(ratio, 1f);
            fillImg.color = ratio > 0.5f
                ? CoopUiFactory.StatusOnline
                : (ratio > 0.25f ? CoopUiFactory.StatusWarn : CoopUiFactory.StatusDanger);
            label.text = $"{prefix}{hp}";
        }
        else
        {
            fillRect.anchorMax = new Vector2(1f, 1f);
            fillImg.color = CoopUiFactory.Secondary;
            label.text = "Очікування даних HP...";
        }
    }
}
