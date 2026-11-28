using System;
using DaiCoop.Core;
using DaiCoop.Networking;
using DaiCoop.Player;
using Daisen.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DaiCoop.UI;

internal sealed class PartnerNativeHud
{
    private static readonly Color DefaultHealthColor = new(0.88f, 0.24f, 0.30f, 1f);
    private static readonly Color DefaultEssenceColor = new(0.22f, 0.78f, 0.96f, 1f);

    private readonly CoopSession _session;
    private readonly PlayerSyncModule _playerSync;
    private readonly LocalPlayerTracker _local;
    private readonly NetworkMetrics _metrics;

    private GameObject _root;
    private RectTransform _iconRt;
    private Image _iconImage;
    private RectTransform _hpFillRect;
    private Image _hpFillImg;
    private TextMeshProUGUI _hpText;
    private RectTransform _essenceFillRect;
    private Image _essenceFillImg;
    private TextMeshProUGUI _essenceText;
    private Image _essenceDotImg;

    // Sampled read-only from Daisen's native PlayerHealthUI & HealControllerUI (no Instantiate!)
    private Sprite _normalIcon;
    private Sprite _lowIcon;
    private Sprite _brokenIcon;
    private Sprite _lastIcon;
    private Color _healthColor = DefaultHealthColor;
    private Color _essenceColor = DefaultEssenceColor;
    private string _sampledScene;
    private float _nextSampleAt;

    // Smooth visual state
    private float _displayHpRatio = 1f;
    private float _displayEssenceRatio;
    private int _lastHp = int.MinValue;
    private float _damageShakeUntil;
    private Vector2 _iconBasePos;

    public bool IsActiveOnScreen => _root != null && _root.activeSelf;

    public static bool ShouldShowVitalsInScene(string scene) =>
        !string.IsNullOrEmpty(scene)
        && scene != "BloodstormHUB"
        && scene != "MainMenu"
        && scene != "SceneLoader"
        && scene != "TrainingSpheresMenu"
        && scene != "InitByStart"
        && scene != "Disclaimer"
        && scene != "SplashScreen";

    public PartnerNativeHud(
        CoopSession session,
        PlayerSyncModule playerSync,
        LocalPlayerTracker local,
        NetworkMetrics metrics)
    {
        _session = session;
        _playerSync = playerSync;
        _local = local;
        _metrics = metrics;
    }

    public void BuildInside(Transform parent)
    {
        if (_root != null) return;

        _root = CoopUiFactory.CreateUIObject("PartnerVitalsBlock", parent);
        CoopUiFactory.AddVLayout(_root, spacing: 6f, padH: 0, padV: 2);

        // 1. Health row: Daisen health icon + Health bar
        var hpRow = CoopUiFactory.CreateUIObject("HealthRow", _root.transform);
        CoopUiFactory.AddHLayout(hpRow, spacing: 8f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(hpRow, preferredHeight: 26f);

        var iconHolder = CoopUiFactory.CreateUIObject("IconHolder", hpRow.transform);
        CoopUiFactory.AddLayout(iconHolder, preferredHeight: 26f, preferredWidth: 26f);

        var iconGo = CoopUiFactory.CreateUIObject("HealthIcon", iconHolder.transform);
        _iconImage = iconGo.AddComponent<Image>();
        _iconImage.sprite = CoopUiFactory.CircleSprite;
        _iconImage.color = DefaultHealthColor;
        _iconImage.preserveAspect = true;
        _iconImage.raycastTarget = false;
        _iconRt = CoopUiFactory.Stretch(iconGo, 1f, 1f, 1f, 1f);
        _iconBasePos = _iconRt.anchoredPosition;

        CoopUiFactory.CreateProgressBar("HealthBar", hpRow.transform, 24f, out _hpFillRect, out _hpFillImg, out _hpText);
        var hpBarLe = _hpFillRect.parent.GetComponent<LayoutElement>();
        if (hpBarLe != null) hpBarLe.flexibleWidth = 1f;
        _hpFillImg.color = _healthColor;

        // 2. Essence row: Essence icon dot + Essence bar
        var essRow = CoopUiFactory.CreateUIObject("EssenceRow", _root.transform);
        CoopUiFactory.AddHLayout(essRow, spacing: 8f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(essRow, preferredHeight: 18f);

        var essIconHolder = CoopUiFactory.CreateUIObject("EssenceIconHolder", essRow.transform);
        CoopUiFactory.AddLayout(essIconHolder, preferredHeight: 18f, preferredWidth: 26f);

        var essDotGo = CoopUiFactory.CreateUIObject("EssenceDot", essIconHolder.transform);
        _essenceDotImg = essDotGo.AddComponent<Image>();
        _essenceDotImg.sprite = CoopUiFactory.CircleSprite;
        _essenceDotImg.color = _essenceColor;
        _essenceDotImg.raycastTarget = false;
        var essDotRt = essDotGo.GetComponent<RectTransform>();
        essDotRt.anchorMin = new Vector2(0.5f, 0.5f);
        essDotRt.anchorMax = new Vector2(0.5f, 0.5f);
        essDotRt.pivot = new Vector2(0.5f, 0.5f);
        essDotRt.sizeDelta = new Vector2(12f, 12f);

        CoopUiFactory.CreateProgressBar("EssenceBar", essRow.transform, 18f, out _essenceFillRect, out _essenceFillImg, out _essenceText);
        var essBarLe = _essenceFillRect.parent.GetComponent<LayoutElement>();
        if (essBarLe != null) essBarLe.flexibleWidth = 1f;
        _essenceFillImg.color = _essenceColor;
        _essenceText.fontSize = 11f;

        _root.SetActive(false);
    }

    public void Tick(bool showHud)
    {
        if (_root == null) return;

        string scene = _session.CurrentSceneName;
        bool shouldShow = showHud && ShouldShowVitalsInScene(scene) && (_session.HasPartner || _playerSync.IsDummyActive);
        if (_root.activeSelf != shouldShow)
            _root.SetActive(shouldShow);

        if (!shouldShow) return;

        if (_sampledScene != scene && Time.realtimeSinceStartup >= _nextSampleAt)
        {
            _nextSampleAt = Time.realtimeSinceStartup + 0.75f;
            TrySampleDaisenStyle(scene);
        }

        int hp, maxHp, critHp, essence, maxEssence;
        bool dead;

        if (_playerSync.IsDummyActive && !_session.HasPartner)
        {
            hp = _local.LocalHealth != null ? _local.LocalHealth.CurrentHealth : 100;
            maxHp = _local.LocalHealth != null ? Math.Max(1, _local.LocalHealth.maximumHealth) : 100;
            critHp = _local.LocalHealth != null ? _local.LocalHealth.CryticalHealth : 30;
            dead = _local.LocalHealth != null && _local.LocalHealth.IsDead;
            var heal = _local.ResolveHealController();
            essence = heal != null ? heal.HealCount : 0;
            maxEssence = heal != null ? Math.Max(1, heal.MaxHeal) : 100;
        }
        else
        {
            hp = _playerSync.PartnerHealth >= 0 ? _playerSync.PartnerHealth : _playerSync.PartnerMaxHealth;
            maxHp = Math.Max(1, _playerSync.PartnerMaxHealth);
            critHp = _playerSync.PartnerCriticalHealth;
            dead = _playerSync.PartnerDead;
            essence = _playerSync.PartnerEssence >= 0 ? _playerSync.PartnerEssence : 0;
            maxEssence = Math.Max(1, _playerSync.PartnerMaxEssence);
        }

        ApplyVitals(hp, maxHp, critHp, dead, essence, maxEssence);
    }

    public void ResetState()
    {
        _lastHp = int.MinValue;
        _lastIcon = null;
        _damageShakeUntil = 0f;
    }

    private void TrySampleDaisenStyle(string scene)
    {
        if (string.IsNullOrEmpty(scene) || scene == "MainMenu" || scene == "SceneLoader" || scene == "InitByStart")
            return;

        try
        {
            var srcHealth = UnityEngine.Object.FindObjectOfType<PlayerHealthUI>();
            if (srcHealth == null) return;

            _normalIcon = srcHealth.normalIcon;
            _lowIcon = srcHealth.lowIcon;
            _brokenIcon = srcHealth.brokenIcon;

            if (srcHealth.healthText != null && srcHealth.healthText.font != null)
            {
                _hpText.font = srcHealth.healthText.font;
                _essenceText.font = srcHealth.healthText.font;
            }

            if (srcHealth.healthSlider != null && srcHealth.healthSlider.Fill != null)
            {
                var fillGraphic = srcHealth.healthSlider.Fill.GetComponent<Graphic>();
                if (fillGraphic != null && fillGraphic.color.a > 0.1f)
                    _healthColor = fillGraphic.color;
            }

            var srcHeal = UnityEngine.Object.FindObjectOfType<HealControllerUI>();
            if (srcHeal != null)
            {
                if (srcHeal.defaultColor.a > 0.1f)
                    _essenceColor = srcHeal.defaultColor;
                else if (srcHeal.slider != null && srcHeal.slider.fillRect != null)
                {
                    var g = srcHeal.slider.fillRect.GetComponent<Graphic>();
                    if (g != null && g.color.a > 0.1f)
                        _essenceColor = g.color;
                }
            }

            _essenceFillImg.color = _essenceColor;
            _essenceDotImg.color = _essenceColor;
            _sampledScene = scene;
            _lastIcon = null;

            Plugin.Log.LogInfo($"[COOP UI] Sampled Daisen HUD style in '{scene}' (icons={_normalIcon != null}/{_lowIcon != null}/{_brokenIcon != null})");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[COOP UI] Style sample failed: {ex.Message}");
        }
    }

    private void ApplyVitals(int hp, int maxHp, int critHp, bool dead, int essence, int maxEssence)
    {
        if (_lastHp != int.MinValue && hp < _lastHp)
            _damageShakeUntil = Time.realtimeSinceStartup + 0.35f;
        _lastHp = hp;

        float targetHpRatio = dead ? 0f : Mathf.Clamp01((float)hp / Math.Max(1, maxHp));
        float targetEssRatio = Mathf.Clamp01((float)essence / Math.Max(1, maxEssence));
        float lerpT = Mathf.Clamp01(Time.unscaledDeltaTime * 12f);

        _displayHpRatio = Mathf.Lerp(_displayHpRatio, targetHpRatio, lerpT);
        _displayEssenceRatio = Mathf.Lerp(_displayEssenceRatio, targetEssRatio, lerpT);

        _hpFillRect.anchorMax = new Vector2(_displayHpRatio, 1f);
        _hpFillImg.color = dead
            ? CoopUiFactory.StatusDanger
            : (hp <= critHp ? CoopUiFactory.StatusWarn : _healthColor);
        _hpText.text = dead ? "DEAD" : $"{hp} / {maxHp}";

        _essenceFillRect.anchorMax = new Vector2(_displayEssenceRatio, 1f);
        _essenceText.text = $"Есенція: {essence} / {maxEssence}";

        // Health status icon (using Daisen's real normal/low/broken sprites when sampled)
        Sprite desiredIcon = (dead || hp <= 0)
            ? (_brokenIcon ?? _lowIcon ?? _normalIcon)
            : (hp <= critHp ? (_lowIcon ?? _normalIcon) : _normalIcon);

        if (desiredIcon != null)
        {
            if (desiredIcon != _lastIcon)
            {
                _lastIcon = desiredIcon;
                _iconImage.sprite = desiredIcon;
                _iconImage.color = Color.white;
            }
        }
        else
        {
            _iconImage.sprite = CoopUiFactory.CircleSprite;
            _iconImage.color = dead ? CoopUiFactory.StatusDanger : (hp <= critHp ? CoopUiFactory.StatusWarn : _healthColor);
        }

        // Subtle icon shake on damage or critical HP
        bool shake = (!dead && hp > 0 && hp <= critHp) || Time.realtimeSinceStartup < _damageShakeUntil;
        if (shake)
        {
            float t = Time.realtimeSinceStartup * 45f;
            _iconRt.anchoredPosition = _iconBasePos + new Vector2(Mathf.Sin(t) * 2.2f, Mathf.Cos(t * 1.3f) * 1.5f);
        }
        else if (_iconRt.anchoredPosition != _iconBasePos)
        {
            _iconRt.anchoredPosition = _iconBasePos;
        }
    }
}
