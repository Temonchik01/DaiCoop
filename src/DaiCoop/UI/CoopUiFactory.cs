using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace DaiCoop.UI;

internal static class CoopUiFactory
{
    public static readonly Color BgBackdrop = new(0f, 0f, 0f, 0.70f);
    public static readonly Color BgWindow = new(0.067f, 0.067f, 0.067f, 0.97f);
    public static readonly Color BgHeader = new(0.98f, 0.506f, 0.184f, 1f);
    public static readonly Color BgCard = new(0.12f, 0.12f, 0.12f, 1f);
    public static readonly Color BgRow = new(0.17f, 0.17f, 0.17f, 1f);
    public static readonly Color BgHud = new(0.10f, 0.10f, 0.10f, 0.62f);
    public static readonly Color BgInput = new(0.04f, 0.04f, 0.04f, 1f);
    public static readonly Color BgTrack = new(0.04f, 0.04f, 0.04f, 0.90f);
    public static readonly Color BorderSubtle = new(0.30f, 0.30f, 0.30f, 0.90f);

    public static readonly Color Accent = new(0.98f, 0.506f, 0.184f, 1f);
    public static readonly Color AccentHover = new(1f, 0.62f, 0.34f, 1f);
    public static readonly Color AccentPress = new(0.902f, 0.325f, 0.11f, 1f);

    public static readonly Color Secondary = new(0.21f, 0.21f, 0.21f, 1f);
    public static readonly Color SecondaryHover = new(0.45f, 0.26f, 0.13f, 1f);
    public static readonly Color SecondaryPress = new(0.14f, 0.14f, 0.14f, 1f);

    public static readonly Color Danger = new(0.82f, 0.20f, 0.20f, 1f);
    public static readonly Color DangerHover = new(0.92f, 0.28f, 0.26f, 1f);
    public static readonly Color DangerPress = new(0.64f, 0.14f, 0.14f, 1f);

    public static readonly Color TextPrimary = new(1f, 1f, 1f, 1f);
    public static readonly Color TextMuted = new(0.62f, 0.62f, 0.62f, 1f);
    public static readonly Color TextPlaceholder = new(0.42f, 0.42f, 0.42f, 1f);

    public static readonly Color StatusOnline = new(0.40f, 0.85f, 0.45f, 1f);
    public static readonly Color StatusWarn = new(1f, 0.72f, 0.20f, 1f);
    public static readonly Color StatusDanger = new(0.93f, 0.26f, 0.22f, 1f);
    public static readonly Color StatusOffline = new(0.45f, 0.45f, 0.45f, 1f);

    private const string GameFontName = "Geologica-SemiBold SDF";

    private static Sprite _roundedSprite;
    private static Sprite _circleSprite;
    private static TMP_FontAsset _cachedFont;
    private static float _nextFontSearchAt;

    public static Sprite RoundedSprite
    {
        get
        {
            if (_roundedSprite == null)
                _roundedSprite = CreateRoundedRectSprite(32, 2);
            return _roundedSprite;
        }
    }

    public static Sprite CircleSprite
    {
        get
        {
            if (_circleSprite == null)
                _circleSprite = CreateCircleSprite(32);
            return _circleSprite;
        }
    }

    public static bool HasGameFont => _cachedFont != null;

    public static TMP_FontAsset ResolveFont()
    {
        if (_cachedFont != null) return _cachedFont;

        // The game's font is only in memory once a scene that uses it has loaded, so retry with a throttle.
        if (Time.realtimeSinceStartup >= _nextFontSearchAt)
        {
            _nextFontSearchAt = Time.realtimeSinceStartup + 1f;
            var fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            for (int i = 0; i < fonts.Length; i++)
            {
                if (fonts[i] != null && fonts[i].name == GameFontName)
                {
                    _cachedFont = fonts[i];
                    return _cachedFont;
                }
            }
        }

        return TMP_Settings.instance != null ? TMP_Settings.defaultFontAsset : null;
    }

    public static void ApplyFontToHierarchy(GameObject root, TMP_FontAsset font)
    {
        if (root == null || font == null) return;
        var texts = root.GetComponentsInChildren<TextMeshProUGUI>(true);
        for (int i = 0; i < texts.Length; i++)
        {
            if (texts[i] != null && texts[i].font != font)
                texts[i].font = font;
        }
    }

    public static GameObject CreateUIObject(string name, Transform parent)
    {
        var go = new GameObject(name);
        var rt = go.AddComponent<RectTransform>();
        if (parent != null)
            rt.SetParent(parent, false);
        rt.localScale = Vector3.one;
        return go;
    }

    public static RectTransform Stretch(GameObject go, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
    {
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(left, bottom);
        rt.offsetMax = new Vector2(-right, -top);
        return rt;
    }

    public static Image CreatePanel(string name, Transform parent, Color color, bool rounded = true, bool raycast = false, Color? outlineColor = null)
    {
        var go = CreateUIObject(name, parent);
        var img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = raycast;
        if (rounded)
        {
            img.sprite = RoundedSprite;
            img.type = Image.Type.Sliced;
        }
        if (outlineColor.HasValue)
        {
            var outline = go.AddComponent<UnityEngine.UI.Outline>();
            outline.effectColor = outlineColor.Value;
            outline.effectDistance = new Vector2(1.25f, -1.25f);
        }
        return img;
    }

    public static TextMeshProUGUI CreateText(
        string name,
        Transform parent,
        string text,
        float fontSize,
        Color color,
        TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft,
        FontStyles style = FontStyles.Normal,
        bool wrap = false)
    {
        var go = CreateUIObject(name, parent);
        var tmp = go.AddComponent<TextMeshProUGUI>();
        var font = ResolveFont();
        if (font != null) tmp.font = font;
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = alignment;
        tmp.fontStyle = style;
        tmp.raycastTarget = false;
        tmp.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        tmp.overflowMode = wrap ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis;
        return tmp;
    }

    public static Button CreateButton(
        string name,
        Transform parent,
        string label,
        Color normalColor,
        Color hoverColor,
        Color pressColor,
        float fontSize,
        FontStyles fontStyle,
        Action onClick,
        out TextMeshProUGUI labelText)
    {
        var img = CreatePanel(name, parent, Color.white, rounded: true, raycast: true);
        var btn = img.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.transition = Selectable.Transition.ColorTint;
        btn.navigation = new Navigation { mode = Navigation.Mode.None };

        var colors = btn.colors;
        colors.m_NormalColor = normalColor;
        colors.m_HighlightedColor = hoverColor;
        colors.m_SelectedColor = normalColor;
        colors.m_PressedColor = pressColor;
        colors.m_DisabledColor = new Color(normalColor.r * 0.5f, normalColor.g * 0.5f, normalColor.b * 0.5f, 0.55f);
        colors.m_ColorMultiplier = 1f;
        colors.m_FadeDuration = 0.08f;
        btn.colors = colors;

        labelText = CreateText("Label", img.transform, label, fontSize, TextPrimary, TextAlignmentOptions.Center, fontStyle);
        Stretch(labelText.gameObject, 8f, 2f, 8f, 2f);

        if (onClick != null)
            btn.onClick.AddListener(onClick);

        return btn;
    }

    public static void SetButtonColors(Button btn, Color normal, Color hover, Color press)
    {
        if (btn == null) return;
        var colors = btn.colors;
        colors.m_NormalColor = normal;
        colors.m_HighlightedColor = hover;
        colors.m_SelectedColor = normal;
        colors.m_PressedColor = press;
        btn.colors = colors;
    }

    public static void AddAccentBar(GameObject panel, Color color, float width = 4f)
    {
        var bar = CreatePanel("AccentBar", panel.transform, color, rounded: false, raycast: false);
        bar.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        var rt = bar.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = new Vector2(width, 0f);
    }

    public static GameObject CreateKeyHint(string name, Transform parent, string key, string label, float height)
    {
        var root = CreateUIObject(name, parent);
        AddHLayout(root, spacing: 6f, alignment: TextAnchor.MiddleRight);

        var keyBox = CreatePanel("Key", root.transform, Accent, rounded: true, raycast: false, outlineColor: TextPrimary);
        AddLayout(keyBox.gameObject, preferredHeight: height, preferredWidth: height + 12f);
        var keyText = CreateText("Text", keyBox.transform, key, height * 0.55f, TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
        Stretch(keyText.gameObject);

        var labelText = CreateText("Label", root.transform, label, height * 0.65f, TextPrimary, TextAlignmentOptions.MidlineLeft);
        AddLayout(labelText.gameObject, preferredHeight: height);
        return root;
    }

    public static LayoutElement AddLayout(GameObject go, float preferredHeight = -1f, float preferredWidth = -1f, float flexibleWidth = -1f, float minHeight = -1f)
    {
        var le = go.AddComponent<LayoutElement>();
        if (preferredHeight >= 0f) le.preferredHeight = preferredHeight;
        if (preferredWidth >= 0f) le.preferredWidth = preferredWidth;
        if (flexibleWidth >= 0f) le.flexibleWidth = flexibleWidth;
        if (minHeight >= 0f) le.minHeight = minHeight;
        return le;
    }

    public static VerticalLayoutGroup AddVLayout(GameObject go, float spacing, int padH, int padV)
    {
        var vlg = go.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = spacing;
        vlg.padding = new RectOffset(padH, padH, padV, padV);
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        vlg.childAlignment = TextAnchor.UpperLeft;
        return vlg;
    }

    public static HorizontalLayoutGroup AddHLayout(GameObject go, float spacing, int padH = 0, int padV = 0, TextAnchor alignment = TextAnchor.MiddleLeft)
    {
        var hlg = go.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = spacing;
        hlg.padding = new RectOffset(padH, padH, padV, padV);
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;
        hlg.childAlignment = alignment;
        return hlg;
    }

    public static void CreateProgressBar(
        string name,
        Transform parent,
        float height,
        out RectTransform fillRect,
        out Image fillImage,
        out TextMeshProUGUI labelText)
    {
        var track = CreatePanel(name, parent, BgTrack, rounded: true, raycast: false);
        AddLayout(track.gameObject, preferredHeight: height);

        var fill = CreatePanel("Fill", track.transform, StatusOnline, rounded: true, raycast: false);
        fillRect = fill.rectTransform;
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = new Vector2(1f, 1f);
        fillRect.offsetMin = new Vector2(2f, 2f);
        fillRect.offsetMax = new Vector2(-2f, -2f);
        fillImage = fill;

        labelText = CreateText("Label", track.transform, "", 12f, TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
        Stretch(labelText.gameObject, 4f, 0f, 4f, 0f);
    }

    private static Sprite CreateRoundedRectSprite(int size, int radius)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.hideFlags = HideFlags.HideAndDontSave;

        float r = radius;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = 0f;
                float dy = 0f;
                if (x < r) dx = r - x;
                else if (x > size - 1 - r) dx = x - (size - 1 - r);

                if (y < r) dy = r - y;
                else if (y > size - 1 - r) dy = y - (size - 1 - r);

                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(r + 0.5f - dist);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }
        tex.Apply();

        float border = radius + 2f;
        var sprite = Sprite.Create(
            tex,
            new Rect(0f, 0f, size, size),
            new Vector2(0.5f, 0.5f),
            100f,
            0,
            SpriteMeshType.FullRect,
            new Vector4(border, border, border, border));
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }

    private static Sprite CreateCircleSprite(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.hideFlags = HideFlags.HideAndDontSave;

        float center = (size - 1) * 0.5f;
        float radius = center - 1f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - center;
                float dy = y - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(radius + 0.5f - dist);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }
        tex.Apply();

        var sprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}
