using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace PVZCard.Coop.Android;

// Windows CoopSkin's MIT-licensed palette, rendered with Unity UI borders and insets.
internal static class CoopUiSkin
{
    internal static readonly Color Stone = ColorFromRgb(54, 53, 72);
    internal static readonly Color Header = ColorFromRgb(74, 74, 100);
    internal static readonly Color Inset = ColorFromRgb(42, 43, 61);
    internal static readonly Color Paper = ColorFromRgb(246, 239, 217);
    internal static readonly Color Green = ColorFromRgb(154, 184, 83);
    internal static readonly Color Gold = ColorFromRgb(187, 138, 73);
    internal static readonly Color Neutral = ColorFromRgb(90, 91, 119);
    internal static readonly Color Disabled = ColorFromRgb(65, 65, 83);
    internal static readonly Color Cream = ColorFromRgb(255, 253, 240);
    internal static readonly Color Moss = ColorFromRgb(209, 244, 132);
    internal static readonly Color Muted = ColorFromRgb(198, 199, 217);
    internal static readonly Color Coin = ColorFromRgb(255, 213, 114);
    internal static readonly Color Danger = ColorFromRgb(255, 165, 157);
    private static readonly Color Dark = ColorFromRgb(24, 24, 37);
    private static readonly Dictionary<int, Image> Faces = new();

    internal static void Apply(Image image, Color color)
    {
        uint theme = Pack(color);
        bool isFrame = theme == Pack(Stone) || theme == Pack(Header) || theme == Pack(Inset) ||
            theme == Pack(Paper) || theme == Pack(Green) || theme == Pack(Gold) ||
            theme == Pack(Neutral) || theme == Pack(Disabled);
        int id = image.GetInstanceID();
        Faces.TryGetValue(id, out var face);
        if (image.sprite != null)
        {
            image.sprite = null;
            image.type = Image.Type.Simple;
        }

        if (!isFrame)
        {
            if (face != null) face.gameObject.SetActive(false);
            image.color = color;
            return;
        }

        if (face == null)
        {
            var child = new GameObject("SurfaceFace");
            child.transform.SetParent(image.transform, false);
            child.transform.SetAsFirstSibling();
            var rect = child.AddComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            float edge = theme == Pack(Stone) ? 3f : 2f;
            rect.offsetMin = new Vector2(edge, edge);
            rect.offsetMax = new Vector2(-edge, -edge);
            face = child.AddComponent<Image>();
            face.raycastTarget = false;
            Faces[id] = face;
        }
        if (!face.gameObject.activeSelf) face.gameObject.SetActive(true);
        image.color = Dark;
        face.color = color;
    }

    internal static void UseNative(Image image, Sprite sprite, Color tint)
    {
        if (Faces.TryGetValue(image.GetInstanceID(), out var face) && face != null)
            face.gameObject.SetActive(false);
        image.sprite = sprite;
        image.type = Image.Type.Simple;
        image.color = tint;
    }

    internal static Color ColorFromRgb(int red, int green, int blue) => new(red / 255f, green / 255f, blue / 255f, 1f);

    private static uint Pack(Color color) => Rgb(color.r, 24) | Rgb(color.g, 16) | Rgb(color.b, 8) | Rgb(color.a, 0);

    private static uint Rgb(float value, int shift) => (uint)Mathf.RoundToInt(Mathf.Clamp01(value) * 255f) << shift;
}
