using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace PVZCard.Coop;

internal static class CoopSkin
{
    internal enum Surface { Stone, Header, Paper, Inset, Green, Gold, Neutral, Disabled, MapTool, MapSelected }
    internal static readonly Color Cream = new Color32(255, 253, 240, 255);
    internal static readonly Color Ink = new Color32(34, 33, 46, 255);
    internal static readonly Color Dark = new Color32(24, 24, 37, 255);
    internal static readonly Color Moss = new Color32(209, 244, 132, 255);
    internal static readonly Color Muted = new Color32(198, 199, 217, 255);
    internal static readonly Color Coin = new Color32(255, 213, 114, 255);
    internal static readonly Color Danger = new Color32(255, 165, 157, 255);

    private static readonly Dictionary<(int, TextAnchor, FontStyle, bool), GUIStyle> Labels = new();
    private static readonly Dictionary<Surface, GUIStyle> Frames = new();
    private static readonly GUIContent Text = new();
    private static readonly Vector2[] Outline = { Vector2.left, Vector2.right, Vector2.up, Vector2.down,
        new(-.707f, -.707f), new(.707f, -.707f), new(-.707f, .707f), new(.707f, .707f) };
    private static Font font;
    private static GUIStyle field;
    private static Texture2D mapButton;
    private static Rect mapButtonUv;
    internal static float FrameOpacity = 1f;

    internal static void Label(Rect rect, string text, int size = 17, Color? color = null,
        TextAnchor align = TextAnchor.MiddleLeft, bool bold = false, bool fit = false)
    {
        if (Event.current.type != EventType.Repaint) return;
        var weight = bold ? FontStyle.Bold : FontStyle.Normal;
        var style = LabelStyle(size, align, weight);
        Text.text = text ?? "";
        if (fit && style.CalcSize(Text).x > rect.width)
        {
            do { style = LabelStyle(--size, align, weight, wrap: true); }
            while (size > 10 && style.CalcHeight(Text, rect.width) > rect.height);
        }
        style.normal.textColor = color ?? Cream;
        var interactive = GUI.enabled;
        GUI.enabled = true;
        GUI.Label(rect, Text, style);
        GUI.enabled = interactive;
    }

    internal static float VoteNameWidth(string name, int size)
    {
        Text.text = name;
        var style = LabelStyle(size, TextAnchor.MiddleCenter, FontStyle.BoldAndItalic);
        return Mathf.Ceil(style.CalcSize(Text).x) + Mathf.Ceil(size * .18f);
    }

    internal static void DrawVoteName(Rect rect, string name, int size, Color color)
    {
        var style = LabelStyle(size, TextAnchor.MiddleCenter, FontStyle.BoldAndItalic);
        DrawOutline(rect, name, style, color, Mathf.Max(1, size * .085f));
    }

    internal static void Outlined(Rect rect, string text, int size, Color? color = null,
        TextAnchor align = TextAnchor.MiddleCenter)
    {
        if (Event.current.type != EventType.Repaint) return;
        DrawOutline(rect, text, LabelStyle(size, align, FontStyle.Bold), color ?? Cream, Mathf.Max(1, size * .08f));
    }

    private static void DrawOutline(Rect rect, string text, GUIStyle style, Color color, float radius)
    {
        var interactive = GUI.enabled;
        GUI.enabled = true;
        Text.text = text;
        style.normal.textColor = Dark;
        foreach (var direction in Outline)
        {
            var edge = rect;
            edge.position += direction * radius;
            style.Draw(edge, Text, false, false, false, false);
        }
        style.normal.textColor = color;
        style.Draw(rect, Text, false, false, false, false);
        GUI.enabled = interactive;
    }

    private static GUIStyle LabelStyle(int size, TextAnchor align, FontStyle fontStyle, bool wrap = false)
    {
        var key = (size, align, fontStyle, wrap);
        if (!Labels.TryGetValue(key, out var style))
        {
            style = new GUIStyle(GUI.skin.label)
            {
                font = Typeface, fontSize = size, alignment = align,
                fontStyle = fontStyle, clipping = TextClipping.Clip, richText = false,
                wordWrap = wrap, padding = new RectOffset()
            };
            Labels.Add(key, style);
        }
        return style;
    }

    internal static void UseGameFont(TMP_Text caption)
    {
        var source = caption?.font?.sourceFontFile;
        if (!source || source == font) return;
        font = source;
        Labels.Clear();
        field = null;
    }

    private static Font Typeface => font ? font : TMP_Settings.defaultFontAsset?.sourceFontFile;

    internal static void UseMapButton(Sprite sprite)
    {
        if (!sprite || !sprite.texture || (sprite.packed && sprite.packingMode == SpritePackingMode.Tight) ||
            sprite.packingRotation != SpritePackingRotation.None) return;
        mapButton = sprite.texture;
        var source = sprite.textureRect;
        mapButtonUv = new Rect(source.x / mapButton.width, source.y / mapButton.height,
            source.width / mapButton.width, source.height / mapButton.height);
    }

    internal static void Fill(Rect rect, Color color)
    {
        if (Event.current.type != EventType.Repaint || rect.width <= 0 || rect.height <= 0) return;
        var previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = previous;
    }

    internal static void Frame(Rect rect, Surface surface)
    {
        if (Event.current.type != EventType.Repaint) return;
        var interactive = GUI.enabled;
        var tint = GUI.color;
        GUI.enabled = true;
        GUI.color = new Color(tint.r, tint.g, tint.b, tint.a * FrameOpacity);
        GetFrame(surface).Draw(rect, GUIContent.none, false, false, false, false);
        GUI.color = tint;
        GUI.enabled = interactive;
    }

    internal static bool Button(Rect rect, string caption, Surface surface = Surface.Neutral,
        bool enabled = true, int size = 17)
    {
        enabled &= GUI.enabled;
        var visual = rect;
        bool hover = enabled && rect.Contains(Event.current.mousePosition);
        if (hover) visual.y -= 1;
        bool onMap = surface is Surface.MapTool or Surface.MapSelected;
        if (onMap && mapButton)
        {
            if (Event.current.type == EventType.Repaint)
            {
                var old = GUI.color;
                GUI.color *= !enabled ? new Color(.65f, .65f, .68f, .86f) :
                    surface == Surface.MapSelected ? new Color(1f, .82f, .57f, 1f) : Color.white;
                GUI.DrawTextureWithTexCoords(visual, mapButton, mapButtonUv, true);
                GUI.color = old;
            }
        }
        else
        {
            Surface shape = surface switch { Surface.MapTool => Surface.Green, Surface.MapSelected => Surface.Gold, _ => surface };
            Frame(visual, enabled ? shape : Surface.Disabled);
            if (hover) Fill(new Rect(visual.x + 8, visual.y + 3, visual.width - 16, 2), new Color(1, 1, 1, .32f));
        }
        if (onMap || (enabled && surface is Surface.Green or Surface.Gold))
            Outlined(visual, caption, size, enabled ? Cream : Muted);
        else Label(visual, caption, size, !enabled ? Muted : surface == Surface.Paper ? Ink : Cream,
            TextAnchor.MiddleCenter, true);
        var original = GUI.enabled;
        GUI.enabled = enabled;
        bool pressed = GUI.Button(rect, GUIContent.none, GUIStyle.none);
        GUI.enabled = original;
        return pressed;
    }

    internal static string Field(Rect rect, string value, int limit)
    {
        Frame(rect, Surface.Paper);
        if (field == null)
        {
            field = new GUIStyle(GUI.skin.textField)
            {
                font = Typeface, fontSize = 19, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(6, 6, 0, 0)
            };
            foreach (var state in new[] { field.normal, field.hover, field.active, field.focused })
            {
                state.background = null;
                state.textColor = Ink;
            }
        }
        rect.xMin += 8;
        rect.xMax -= 8;
        return GUI.TextField(rect, value ?? "", limit, field);
    }

    internal static void Meter(Rect rect, float fraction, Color color)
    {
        Frame(rect, Surface.Inset);
        var width = (rect.width - 8) * Mathf.Clamp01(fraction);
        if (width <= 0) return;
        Fill(new Rect(rect.x + 4, rect.y + 4, width, rect.height - 8), color);
    }

    private static GUIStyle GetFrame(Surface kind)
    {
        if (Frames.TryGetValue(kind, out var style)) return style;
        Color32 color = kind switch
        {
            Surface.Stone => new Color32(54, 53, 72, 255),
            Surface.Header => new Color32(74, 74, 100, 255),
            Surface.Paper => new Color32(246, 239, 217, 255),
            Surface.Inset => new Color32(42, 43, 61, 255),
            Surface.Green => new Color32(154, 184, 83, 255),
            Surface.Gold => new Color32(187, 138, 73, 255),
            Surface.Neutral => new Color32(90, 91, 119, 255),
            _ => new Color32(65, 65, 83, 255)
        };
        const int w = 42;
        const int h = 36;
        float radius = kind is Surface.Stone or Surface.Header ? 9 : 6;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            name = "Coop " + kind, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float dx = Mathf.Abs(x + .5f - w / 2f) - (w / 2f - radius);
            float dy = Mathf.Abs(y + .5f - h / 2f) - (h / 2f - radius);
            float distance = new Vector2(Mathf.Max(dx, 0), Mathf.Max(dy, 0)).magnitude +
                Mathf.Min(Mathf.Max(dx, dy), 0) - radius;
            float edge = kind == Surface.Stone ? 3.1f : 1.5f;
            Color tint = Color.Lerp(Dark, color, Mathf.Clamp01(-distance - edge + .6f));
            tint.a *= Mathf.Clamp01(.75f - distance);
            pixels[y * w + x] = tint;
        }
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        style = new GUIStyle { border = new RectOffset(11, 11, 11, 11) };
        style.normal.background = tex;
        Frames.Add(kind, style);
        return style;
    }
}
