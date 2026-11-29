using System;
using System.Collections.Generic;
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
    private const int MaxSlots = 7;

    private static readonly Color DefaultHealthColor = new(0.88f, 0.24f, 0.30f, 1f);
    private static readonly Color DefaultEssenceColor = new(0.22f, 0.78f, 0.96f, 1f);

    private sealed class VitalsSlot
    {
        public GameObject Root;
        public GameObject DividerGo;
        public GameObject HeaderRowGo;
        public TextMeshProUGUI NameText;
        public TextMeshProUGUI PingText;
        public RectTransform IconRt;
        public Image IconImage;
        public RectTransform HpFillRect;
        public Image HpFillImg;
        public TextMeshProUGUI HpText;
        public RectTransform EssenceFillRect;
        public Image EssenceFillImg;
        public TextMeshProUGUI EssenceText;
        public Image EssenceDotImg;
        public Vector2 IconBasePos;

        public ulong BoundSteamId;
        public float DisplayHpRatio = 1f;
        public float DisplayEssenceRatio;
        public int LastHp = int.MinValue;
        public float DamageShakeUntil;
        public Sprite LastIcon;

        public void ResetVisualState(ulong newSteamId = 0)
        {
            BoundSteamId = newSteamId;
            LastHp = int.MinValue;
            LastIcon = null;
            DamageShakeUntil = 0f;
            DisplayHpRatio = 1f;
            DisplayEssenceRatio = 0f;
        }
    }

    private readonly CoopSession _session;
    private readonly PlayerSyncModule _playerSync;
    private readonly LocalPlayerTracker _local;
    private readonly NetworkMetrics _metrics;

    private GameObject _root;
    private readonly List<VitalsSlot> _slots = new();

    // Sampled read-only from Daisen's native PlayerHealthUI & HealControllerUI (no Instantiate!)
    private Sprite _normalIcon;
    private Sprite _lowIcon;
    private Sprite _brokenIcon;
    private TMP_FontAsset _sampledFont;
    private Color _healthColor = DefaultHealthColor;
    private Color _essenceColor = DefaultEssenceColor;
    private string _sampledScene;
    private float _nextSampleAt;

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

        EnsureSlotCount(1);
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

        if (_playerSync.IsDummyActive && !_session.HasPartner)
        {
            EnsureSlotCount(1);
            var slot = _slots[0];
            if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            if (slot.DividerGo.activeSelf) slot.DividerGo.SetActive(false);
            if (slot.HeaderRowGo.activeSelf) slot.HeaderRowGo.SetActive(false);

            if (slot.BoundSteamId != 1)
                slot.ResetVisualState(1);

            int hp = _local.LocalHealth != null ? _local.LocalHealth.CurrentHealth : 100;
            int maxHp = _local.LocalHealth != null ? Math.Max(1, _local.LocalHealth.maximumHealth) : 100;
            int critHp = _local.LocalHealth != null ? _local.LocalHealth.CryticalHealth : 30;
            bool dead = _local.LocalHealth != null && _local.LocalHealth.IsDead;
            var heal = _local.ResolveHealController();
            int essence = heal != null ? heal.HealCount : 0;
            int maxEssence = heal != null ? Math.Max(1, heal.MaxHeal) : 100;

            ApplyVitals(slot, hp, maxHp, critHp, dead, essence, maxEssence);

            for (int i = 1; i < _slots.Count; i++)
            {
                if (_slots[i].Root.activeSelf)
                    _slots[i].Root.SetActive(false);
            }
            return;
        }

        var peers = _session.PeerList;
        int visibleCount = Math.Min(peers.Count, MaxSlots);
        EnsureSlotCount(visibleCount);

        bool showHeaders = visibleCount > 1;
        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i];
            if (i >= visibleCount)
            {
                if (slot.Root.activeSelf)
                    slot.Root.SetActive(false);
                continue;
            }

            var peer = peers[i];
            if (!slot.Root.activeSelf)
                slot.Root.SetActive(true);

            bool showDivider = i > 0;
            if (slot.DividerGo.activeSelf != showDivider)
                slot.DividerGo.SetActive(showDivider);

            if (slot.HeaderRowGo.activeSelf != showHeaders)
                slot.HeaderRowGo.SetActive(showHeaders);

            if (slot.BoundSteamId != peer.SteamId.m_SteamID)
                slot.ResetVisualState(peer.SteamId.m_SteamID);

            if (showHeaders)
            {
                slot.NameText.text = peer.Name;
                slot.PingText.text = peer.PeerReady ? $"{peer.RttMilliseconds:0} мс" : "...";
                slot.PingText.color = !peer.PeerReady
                    ? CoopUiFactory.StatusWarn
                    : (peer.RttMilliseconds < 80f ? CoopUiFactory.TextMuted : CoopUiFactory.StatusWarn);
            }

            int hp = peer.Health >= 0 ? peer.Health : peer.MaxHealth;
            int maxHp = Math.Max(1, peer.MaxHealth);
            int critHp = peer.CriticalHealth;
            bool dead = peer.Dead;
            int essence = peer.Essence >= 0 ? peer.Essence : 0;
            int maxEssence = Math.Max(1, peer.MaxEssence);

            ApplyVitals(slot, hp, maxHp, critHp, dead, essence, maxEssence);
        }
    }

    public void ResetState()
    {
        for (int i = 0; i < _slots.Count; i++)
            _slots[i].ResetVisualState(0);
    }

    private void EnsureSlotCount(int count)
    {
        while (_slots.Count < count && _slots.Count < MaxSlots)
            _slots.Add(CreateSlot(_slots.Count));
    }

    private VitalsSlot CreateSlot(int index)
    {
        var slot = new VitalsSlot();
        slot.Root = CoopUiFactory.CreateUIObject($"PeerVitals_{index}", _root.transform);
        CoopUiFactory.AddVLayout(slot.Root, spacing: 5f, padH: 0, padV: 0);

        var divider = CoopUiFactory.CreatePanel("Divider", slot.Root.transform, CoopUiFactory.BorderSubtle, rounded: false, raycast: false);
        slot.DividerGo = divider.gameObject;
        CoopUiFactory.AddLayout(slot.DividerGo, preferredHeight: 1f);
        slot.DividerGo.SetActive(false);

        // Compact peer header row (shown when 2+ teammates are connected)
        slot.HeaderRowGo = CoopUiFactory.CreateUIObject("PeerHeader", slot.Root.transform);
        CoopUiFactory.AddHLayout(slot.HeaderRowGo, spacing: 6f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(slot.HeaderRowGo, preferredHeight: 16f);

        slot.NameText = CoopUiFactory.CreateText("Name", slot.HeaderRowGo.transform, "", 12f, CoopUiFactory.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        CoopUiFactory.AddLayout(slot.NameText.gameObject, preferredHeight: 16f, flexibleWidth: 1f);

        slot.PingText = CoopUiFactory.CreateText("Ping", slot.HeaderRowGo.transform, "", 11f, CoopUiFactory.TextMuted, TextAlignmentOptions.MidlineRight);
        CoopUiFactory.AddLayout(slot.PingText.gameObject, preferredHeight: 16f, preferredWidth: 52f);
        slot.HeaderRowGo.SetActive(false);

        // 1. Health row: Daisen health icon + Health bar
        var hpRow = CoopUiFactory.CreateUIObject("HealthRow", slot.Root.transform);
        CoopUiFactory.AddHLayout(hpRow, spacing: 8f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(hpRow, preferredHeight: 24f);

        var iconHolder = CoopUiFactory.CreateUIObject("IconHolder", hpRow.transform);
        CoopUiFactory.AddLayout(iconHolder, preferredHeight: 24f, preferredWidth: 24f);

        var iconGo = CoopUiFactory.CreateUIObject("HealthIcon", iconHolder.transform);
        slot.IconImage = iconGo.AddComponent<Image>();
        slot.IconImage.sprite = CoopUiFactory.CircleSprite;
        slot.IconImage.color = _healthColor;
        slot.IconImage.preserveAspect = true;
        slot.IconImage.raycastTarget = false;
        slot.IconRt = CoopUiFactory.Stretch(iconGo, 1f, 1f, 1f, 1f);
        slot.IconBasePos = slot.IconRt.anchoredPosition;

        CoopUiFactory.CreateProgressBar("HealthBar", hpRow.transform, 22f, out slot.HpFillRect, out slot.HpFillImg, out slot.HpText);
        var hpBarLe = slot.HpFillRect.parent.GetComponent<LayoutElement>();
        if (hpBarLe != null) hpBarLe.flexibleWidth = 1f;
        slot.HpFillImg.color = _healthColor;

        // 2. Essence row: Essence icon dot + Essence bar
        var essRow = CoopUiFactory.CreateUIObject("EssenceRow", slot.Root.transform);
        CoopUiFactory.AddHLayout(essRow, spacing: 8f, alignment: TextAnchor.MiddleLeft);
        CoopUiFactory.AddLayout(essRow, preferredHeight: 16f);

        var essIconHolder = CoopUiFactory.CreateUIObject("EssenceIconHolder", essRow.transform);
        CoopUiFactory.AddLayout(essIconHolder, preferredHeight: 16f, preferredWidth: 24f);

        var essDotGo = CoopUiFactory.CreateUIObject("EssenceDot", essIconHolder.transform);
        slot.EssenceDotImg = essDotGo.AddComponent<Image>();
        slot.EssenceDotImg.sprite = CoopUiFactory.CircleSprite;
        slot.EssenceDotImg.color = _essenceColor;
        slot.EssenceDotImg.raycastTarget = false;
        var essDotRt = essDotGo.GetComponent<RectTransform>();
        essDotRt.anchorMin = new Vector2(0.5f, 0.5f);
        essDotRt.anchorMax = new Vector2(0.5f, 0.5f);
        essDotRt.pivot = new Vector2(0.5f, 0.5f);
        essDotRt.sizeDelta = new Vector2(11f, 11f);

        CoopUiFactory.CreateProgressBar("EssenceBar", essRow.transform, 16f, out slot.EssenceFillRect, out slot.EssenceFillImg, out slot.EssenceText);
        var essBarLe = slot.EssenceFillRect.parent.GetComponent<LayoutElement>();
        if (essBarLe != null) essBarLe.flexibleWidth = 1f;
        slot.EssenceFillImg.color = _essenceColor;
        slot.EssenceText.fontSize = 11f;

        if (_sampledFont != null)
        {
            slot.HpText.font = _sampledFont;
            slot.EssenceText.font = _sampledFont;
        }

        slot.Root.SetActive(false);
        return slot;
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
                _sampledFont = srcHealth.healthText.font;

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

            for (int i = 0; i < _slots.Count; i++)
            {
                var slot = _slots[i];
                if (_sampledFont != null)
                {
                    slot.HpText.font = _sampledFont;
                    slot.EssenceText.font = _sampledFont;
                }
                slot.EssenceFillImg.color = _essenceColor;
                slot.EssenceDotImg.color = _essenceColor;
                slot.LastIcon = null;
            }

            _sampledScene = scene;
            Plugin.Log.LogInfo($"[COOP UI] Sampled Daisen HUD style in '{scene}' (icons={_normalIcon != null}/{_lowIcon != null}/{_brokenIcon != null})");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"[COOP UI] Style sample failed: {ex.Message}");
        }
    }

    private void ApplyVitals(VitalsSlot slot, int hp, int maxHp, int critHp, bool dead, int essence, int maxEssence)
    {
        bool firstUpdate = slot.LastHp == int.MinValue;
        if (!firstUpdate && hp < slot.LastHp)
            slot.DamageShakeUntil = Time.realtimeSinceStartup + 0.35f;
        slot.LastHp = hp;

        float targetHpRatio = dead ? 0f : Mathf.Clamp01((float)hp / Math.Max(1, maxHp));
        float targetEssRatio = Mathf.Clamp01((float)essence / Math.Max(1, maxEssence));
        if (firstUpdate)
        {
            slot.DisplayHpRatio = targetHpRatio;
            slot.DisplayEssenceRatio = targetEssRatio;
        }
        else
        {
            float lerpT = Mathf.Clamp01(Time.unscaledDeltaTime * 12f);
            slot.DisplayHpRatio = Mathf.Lerp(slot.DisplayHpRatio, targetHpRatio, lerpT);
            slot.DisplayEssenceRatio = Mathf.Lerp(slot.DisplayEssenceRatio, targetEssRatio, lerpT);
        }

        slot.HpFillRect.anchorMax = new Vector2(slot.DisplayHpRatio, 1f);
        slot.HpFillImg.color = dead
            ? CoopUiFactory.StatusDanger
            : (hp <= critHp ? CoopUiFactory.StatusWarn : _healthColor);
        slot.HpText.text = dead ? "DEAD" : $"{hp} / {maxHp}";

        slot.EssenceFillRect.anchorMax = new Vector2(slot.DisplayEssenceRatio, 1f);
        slot.EssenceText.text = $"Есенція: {essence} / {maxEssence}";

        // Health status icon (using Daisen's real normal/low/broken sprites when sampled)
        Sprite desiredIcon = (dead || hp <= 0)
            ? (_brokenIcon ?? _lowIcon ?? _normalIcon)
            : (hp <= critHp ? (_lowIcon ?? _normalIcon) : _normalIcon);

        if (desiredIcon != null)
        {
            if (desiredIcon != slot.LastIcon)
            {
                slot.LastIcon = desiredIcon;
                slot.IconImage.sprite = desiredIcon;
                slot.IconImage.color = Color.white;
            }
        }
        else
        {
            slot.IconImage.sprite = CoopUiFactory.CircleSprite;
            slot.IconImage.color = dead ? CoopUiFactory.StatusDanger : (hp <= critHp ? CoopUiFactory.StatusWarn : _healthColor);
        }

        // Subtle icon shake on damage or critical HP
        bool shake = (!dead && hp > 0 && hp <= critHp) || Time.realtimeSinceStartup < slot.DamageShakeUntil;
        if (shake)
        {
            float t = Time.realtimeSinceStartup * 45f;
            slot.IconRt.anchoredPosition = slot.IconBasePos + new Vector2(Mathf.Sin(t) * 2.2f, Mathf.Cos(t * 1.3f) * 1.5f);
        }
        else if (slot.IconRt.anchoredPosition != slot.IconBasePos)
        {
            slot.IconRt.anchoredPosition = slot.IconBasePos;
        }
    }
}
