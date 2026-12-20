using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

// Private skin only for this plugin's OnGUI pass. All generated textures are
// shared by controls of a given style and released on disable.
internal sealed class BrowserTheme
{
    internal static readonly Color Surface = Hex(0x171D25), Panel = Hex(0x202934), Header = Hex(0x252F3D);
    internal static readonly Color Line = Hex(0x354352), Edge = Hex(0x435264), Teal = Hex(0x59DCCD);
    internal static readonly Color Text = Hex(0xEFF5FC), Soft = Hex(0xABBFD0), Gold = Hex(0xFFCF69);
    internal static readonly Color Well = Hex(0x111720), Active = Hex(0x1D514F), Hover = Hex(0x334455);
    internal static readonly Color Dangerous = Hex(0xA33D4B);
    readonly List<Texture2D> textures = new List<Texture2D>();
    readonly Dictionary<Color, Texture2D> tiles = new Dictionary<Color, Texture2D>();
    internal readonly GUISkin Skin;
    internal readonly GUIStyle Title, Heading, Muted, Hint, Center, Count, Accent, Caption, Wrapped, Tooltip, Star, CompactCaption;
    internal readonly GUIStyle Primary, Danger, Ghost, Nav, Row, Chip, Cell, Empty, Fill;
    internal readonly GUIStyle PageField;

    static Color Hex(int rgb)
    {
        return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
    }

    Font languageFont;
    internal BrowserTheme(GUISkin source)
    {
        Skin = (GUISkin)Object.Instantiate(source);
        Skin.hideFlags = HideFlags.HideAndDontSave;
        languageFont = Font.CreateDynamicFontFromOSFont(UiText.Language==3 ? new[]{"Malgun Gothic","Microsoft YaHei","Meiryo","Arial"} : UiText.Language==2 ? new[]{"Meiryo","Microsoft YaHei","Malgun Gothic","Arial"} : new[]{"Microsoft YaHei","Meiryo","Malgun Gothic","Arial"}, 14);
        if (languageFont != null) Skin.font = languageFont;
        Skin.label = Label(Text, 13);
        Title = Label(Text, 16, TextAnchor.MiddleLeft, true);
        Heading = Label(Text, 14, TextAnchor.MiddleLeft, true);
        Muted = Label(Soft, 12);
        Hint = Label(Soft, 12, TextAnchor.MiddleCenter);
        Center = Label(Text, 13, TextAnchor.MiddleCenter);
        Count = Label(Soft, 12, TextAnchor.MiddleRight);
        Accent = Label(Teal, 13, TextAnchor.MiddleCenter, true);
        Star = Label(Gold, 15, TextAnchor.MiddleCenter);
        Caption = Label(Text, 12, TextAnchor.MiddleCenter);
        CompactCaption = Label(Text, 12, TextAnchor.MiddleCenter);
        Caption.wordWrap = true;
        Wrapped = Label(Text, 13, TextAnchor.UpperLeft);
        Wrapped.wordWrap = true;
        Tooltip = Label(Text, 12, TextAnchor.UpperLeft);
        Tooltip.wordWrap = true;

        Skin.button = Button(Line, Edge, Active, Text);
        Primary = Button(Teal, Hex(0x84EBDF), Hex(0x42B6AE), Well);
        Primary.fontStyle = FontStyle.Bold;
        Danger = Button(Dangerous, Hex(0xBD4B56), Hex(0x923442), Text);
        Ghost = Button(Color.clear, Hover, Active, Soft);
        Nav = Button(Panel, Hover, Active, Text);
        Row = Button(Color.clear, Hover, Active, Text);
        Row.alignment = TextAnchor.MiddleLeft;
        Row.padding = new RectOffset(7, 6, 1, 1);
        Chip = Button(Active, Hex(0x256762), Active, Text);
        Cell = Button(Panel, Hover, Active, Text);
        Empty = Label(Soft, 14, TextAnchor.MiddleCenter);
        Fill = Label(Text, 13);
        Fill.border = new RectOffset(5, 5, 5, 5);
        Fill.normal.background = Tile(Color.white);

        var field = new GUIStyle(source.textField) {
            font = Skin.font, fontSize = 13, alignment = TextAnchor.MiddleLeft, wordWrap = false,
            fixedHeight = 0, fixedWidth = 0, clipping = TextClipping.Clip, richText = false,
            border = new RectOffset(5, 5, 5, 5), padding = new RectOffset(8, 8, 1, 1)
        };
        SetState(field.normal, Well, Text);
        SetState(field.hover, Hex(0x141E28), Text);
        SetState(field.active, Hex(0x123335), Text);
        SetState(field.focused, Hex(0x123335), Text);
        Skin.textField = field;
        PageField = new GUIStyle(field) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(2, 2, 1, 1) };
        Skin.settings.cursorColor = Teal;
        Skin.settings.selectionColor = new Color(.17f, .62f, .59f, .65f);
    }

    GUIStyle Label(Color color, int size, TextAnchor align = TextAnchor.MiddleLeft, bool bold = false)
    {
        var style = new GUIStyle {
            font = Skin.font, fontSize = size, alignment = align, clipping = TextClipping.Clip,
            fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, richText = false
        };
        style.normal.textColor = style.hover.textColor = style.active.textColor = style.focused.textColor = color;
        return style;
    }

    GUIStyle Button(Color normal, Color hover, Color press, Color ink)
    {
        var style = Label(ink, UiText.Language==1 ? 12 : 13, TextAnchor.MiddleCenter);
        style.padding = new RectOffset(3, 3, 1, 1);
        style.border = new RectOffset(5, 5, 5, 5);
        SetState(style.normal, normal, ink);
        SetState(style.hover, hover, ink);
        SetState(style.active, press, ink);
        SetState(style.focused, normal, ink);
        SetState(style.onNormal, Active, Teal);
        SetState(style.onHover, Hex(0x256762), Text);
        SetState(style.onActive, Active, Text);
        SetState(style.onFocused, Active, Teal);
        return style;
    }

    void SetState(GUIStyleState state, Color background, Color ink)
    {
        state.background = background.a == 0 ? null : Tile(background);
        state.textColor = ink;
    }

    Texture2D Tile(Color color)
    {
        Texture2D texture;
        if (tiles.TryGetValue(color, out texture)) return texture;
        const int size = 12;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0, Mathf.Abs(x + .5f - 6) - 2);
                float dy = Mathf.Max(0, Mathf.Abs(y + .5f - 6) - 2);
                var pixel = color;
                pixel.a *= Mathf.Clamp01(4.5f - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * size + x] = pixel;
            }
        texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true) {
            hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp
        };
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        textures.Add(texture);
        tiles.Add(color, texture);
        return texture;
    }

    internal void Dispose()
    {
        foreach (var texture in textures) Object.Destroy(texture);
        Object.Destroy(Skin);
        if (languageFont != null) Object.Destroy(languageFont);
    }
}
