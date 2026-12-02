using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace PVZCard.Coop;

internal static class CoopSkin
{
    internal enum Surface { Stone, Header, Paper, Inset, Green, Gold, Neutral, Disabled }

    internal static readonly Color Cream = new Color32(255, 246, 205, 255);
    internal static readonly Color Ink = new Color32(39, 43, 26, 255);
    internal static readonly Color Dark = new Color32(32, 39, 31, 255);
    internal static readonly Color Moss = new Color32(159, 209, 78, 255);
    internal static readonly Color Muted = new Color32(208, 211, 184, 255);
    internal static readonly Color Coin = new Color32(247, 193, 79, 255);
    internal static readonly Color Danger = new Color32(249, 147, 110, 255);

    private static readonly Dictionary<(int, TextAnchor, FontStyle), GUIStyle> Labels = new();
    private static readonly Dictionary<Surface, GUIStyle> Frames = new();
    private static readonly GUIContent VoteText = new();
    private static Font font;
    private static GUIStyle field;

    internal static void Label(Rect rect, string text, int size = 17, Color? color = null,
        TextAnchor align = TextAnchor.MiddleLeft, bool bold = false)
    {
        if (Event.current.type != EventType.Repaint) return;
        var style = LabelStyle(size, align, bold ? FontStyle.Bold : FontStyle.Normal);
        style.normal.textColor = color ?? Cream;
        GUI.Label(rect, text ?? "", style);
    }

    internal static float VoteNameWidth(string name, int size)
    {
        VoteText.text = name;
        var style = LabelStyle(size, TextAnchor.MiddleCenter, FontStyle.BoldAndItalic);
        return Mathf.Ceil(style.CalcSize(VoteText).x) + Mathf.Ceil(size * .18f);
    }

    internal static void DrawVoteName(Rect rect, string name, int size, Color color)
    {
        VoteText.text = name;
        var style = LabelStyle(size, TextAnchor.MiddleCenter, FontStyle.BoldAndItalic);
        style.normal.textColor = Color.black;
        float radius = Mathf.Max(1, size * .085f);
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                if (dx == 0 && dy == 0) continue;
                float offset = dx != 0 && dy != 0 ? radius * .7071f : radius;
                var edge = rect;
                edge.position += new Vector2(dx * offset, dy * offset);
                style.Draw(edge, VoteText, false, false, false, false);
            }
        }
        style.normal.textColor = color;
        style.Draw(rect, VoteText, false, false, false, false);
    }

    private static GUIStyle LabelStyle(int size, TextAnchor align, FontStyle fontStyle)
    {
        var key = (size, align, fontStyle);
        if (!Labels.TryGetValue(key, out var style))
        {
            style = new GUIStyle(GUI.skin.label)
            {
                font = Typeface, fontSize = size, alignment = align,
                fontStyle = fontStyle,
                clipping = TextClipping.Clip, richText = false, padding = new RectOffset()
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
        if (Event.current.type == EventType.Repaint)
            GetFrame(surface).Draw(rect, GUIContent.none, false, false, false, false);
    }

    internal static bool Button(Rect rect, string caption, Surface surface = Surface.Neutral,
        bool enabled = true, int size = 17)
    {
        enabled &= GUI.enabled;
        var raised = enabled && rect.Contains(Event.current.mousePosition);
        if (raised) rect.y -= 1;
        Frame(rect, enabled ? surface : Surface.Disabled);
        if (raised) Fill(new Rect(rect.x + 7, rect.y + 4, rect.width - 14, 2), new Color(1, 1, 1, .27f));
        bool onPaper = surface is Surface.Green or Surface.Gold or Surface.Paper;
        Label(rect, caption, size, !enabled ? Muted : onPaper ? Ink : Cream, TextAnchor.MiddleCenter, true);
        var original = GUI.enabled;
        GUI.enabled = enabled;
        if (raised) rect.y += 1;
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
                font = Typeface, fontSize = 17, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(3, 3, 0, 0)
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
        Fill(new Rect(rect.x + 4, rect.y + 4, width, 2), new Color(1, 1, 1, .25f));
    }

    private static GUIStyle GetFrame(Surface kind)
    {
        if (Frames.TryGetValue(kind, out var style)) return style;
        var (top, bottom) = kind switch
        {
            Surface.Stone => (new Color32(100, 110, 86, 255), new Color32(65, 74, 62, 255)),
            Surface.Header => (new Color32(99, 126, 56, 255), new Color32(54, 83, 40, 255)),
            Surface.Paper => (new Color32(246, 233, 181, 255), new Color32(223, 199, 137, 255)),
            Surface.Inset => (new Color32(59, 64, 52, 255), new Color32(44, 51, 43, 255)),
            Surface.Green => (new Color32(185, 219, 99, 255), new Color32(130, 171, 64, 255)),
            Surface.Gold => (new Color32(250, 208, 116, 255), new Color32(211, 156, 65, 255)),
            Surface.Neutral => (new Color32(111, 123, 93, 255), new Color32(79, 89, 71, 255)),
            _ => (new Color32(101, 107, 88, 255), new Color32(75, 82, 71, 255))
        };
        const int w = 46;
        const int h = 40;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            name = "Coop " + kind, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int edge = Mathf.Min(Mathf.Min(x, w - 1 - x), Mathf.Min(y, h - 1 - y));
            int cutLeft = y < h / 2 ? 9 - y : y - (h - 9);
            int cutRight = y < h / 2 ? 7 - y : y - (h - 11);
            int bevel = Mathf.Min(x - cutLeft, w - 1 - x - cutRight);
            if (bevel < 0) continue;
            edge = Mathf.Min(edge, bevel);
            Color tint = Color.Lerp(bottom, top, y / (h - 1f));
            if (edge <= 1) tint = Dark;
            else if (edge < 4) tint = y >= h * .48f ? Color.Lerp(tint, Color.white, .24f) : Color.Lerp(tint, Dark, .36f);
            else if ((x * 23 + y * 17) % 31 < 2) tint = Color.Lerp(tint, bottom, .28f);
            pixels[y * w + x] = tint;
        }
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        style = new GUIStyle { border = new RectOffset(12, 12, 10, 10) };
        style.normal.background = tex;
        Frames.Add(kind, style);
        return style;
    }
}
