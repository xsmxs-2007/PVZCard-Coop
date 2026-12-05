using Game;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PVZCard.Coop.Android;

internal static partial class CoopUi
{
    private const float PaintButtonGap = 8f;
    private static RectTransform? _paintToolbar;
    private static TextMeshProUGUI[] _paintLabels = [];
    private static Image[] _paintButtons = [];
    private static TextMeshProUGUI? _voteTally;
    private static RectTransform? _voteTallyBox;
    private static RectTransform? _mapNativeSettings;
    private static float _scanMapToolbarAt;

    private static void BuildPaintToolbar()
    {
        CoopPaintMesh.Initialize(_root!.transform);
        _paintToolbar = Rect("PaintToolbar", _root.transform, 0f, 0f, 0f, 0f);
        _paintLabels =
        [
            Btn("Pen", _paintToolbar, "画笔", 0f, 0f, 0f, 0f, () => CoopPaint.Toggle(CoopPaint.Tool.Pen)),
            Btn("Eraser", _paintToolbar, "橡皮", 0f, 0f, 0f, 0f, () => CoopPaint.Toggle(CoopPaint.Tool.Eraser)),
            Btn("ClearInk", _paintToolbar, "清空", 0f, 0f, 0f, 0f, CoopPaint.ClearBoard, BtnAlt),
        ];
        foreach (var label in _paintLabels)
            label.fontStyle = FontStyles.Bold;
        _paintButtons = System.Array.ConvertAll(_paintLabels, label => label.transform.parent.GetComponent<Image>());
        var tally = Img("Tally", _paintToolbar, Inset, 0f, 0f, 0f, 0f);
        _voteTallyBox = tally.GetComponent<RectTransform>();
        _voteTally = Heading("Votes", tally.transform, "", 24, 0f, 0f, 0f, 0f, TextAlignmentOptions.Center);
        _paintToolbar.gameObject.SetActive(false);
    }

    private static bool CanShowPaint() => CanShowField && SceneSwitcher.Instance.CurrentSceneType == SceneType.OverWorld;

    private static void UpdatePaintToolbar()
    {
        if (_paintToolbar == null)
            return;
        bool show = CanShowPaint();
        _paintToolbar.gameObject.SetActive(show && CoopRuntime.IsConnected);
        bool capturing = CoopPaint.Current != CoopPaint.Tool.Browse;
        var pointer = (Vector2)Input.mousePosition;
        CoopPaint.Tick(show, capturing && (Hit(_paintToolbar, pointer) || IsOverClickable(pointer)));
        if (!_paintToolbar.gameObject.activeSelf)
            return;

        var nativeSprite = PlacePaintToolbar();
        ApplyMapButton(_paintButtons[0], nativeSprite, CoopPaint.Current == CoopPaint.Tool.Pen, true);
        ApplyMapButton(_paintButtons[1], nativeSprite, CoopPaint.Current == CoopPaint.Tool.Eraser, true);
        ApplyMapButton(_paintButtons[2], nativeSprite, false, true);
    }

    private static Sprite? PlacePaintToolbar()
    {
        if (_mapNativeSettings == null && Time.unscaledTime >= _scanMapToolbarAt)
        {
            _scanMapToolbarAt = Time.unscaledTime + .5f;
            _mapNativeSettings = GameObject.Find("UI_TestPanel/Setting")?.GetComponent<RectTransform>();
        }
        const float gap = PaintButtonGap;
        var root = _root!.GetComponent<RectTransform>();
        float canvasWidth = root.rect.width;
        var chip = _chip!.GetComponent<RectTransform>();
        float rowRight = canvasWidth + chip.anchoredPosition.x - chip.rect.width - gap;
        float nextRow = chip.anchoredPosition.y - chip.rect.height - gap;
        var position = new Vector2(600f, -12f);
        var size = new Vector2(168f, 76f);
        Sprite? sprite = null;
        if (_mapNativeSettings != null && _mapNativeSettings.gameObject.activeInHierarchy)
        {
            var nativeCanvas = _mapNativeSettings.GetComponentInParent<Canvas>();
            var camera = nativeCanvas != null && nativeCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? nativeCanvas.worldCamera : null;
            var bounds = _mapNativeSettings.rect;
            var topLeft = _mapNativeSettings.TransformPoint(new Vector3(bounds.xMin, bounds.yMax, 0f));
            var bottomRight = _mapNativeSettings.TransformPoint(new Vector3(bounds.xMax, bounds.yMin, 0f));
            var top = RectTransformUtility.WorldToScreenPoint(camera, topLeft);
            var bottom = RectTransformUtility.WorldToScreenPoint(camera, bottomRight);
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(root, top, null, out var localTop) &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(root, bottom, null, out var localBottom) &&
                localBottom.x > localTop.x && localTop.y > localBottom.y)
            {
                size = new Vector2(localBottom.x - localTop.x, localTop.y - localBottom.y);
                position = new Vector2(localBottom.x - root.rect.xMin + gap, localTop.y - root.rect.yMax);
                nextRow = Mathf.Min(nextRow, localBottom.y - root.rect.yMax - gap);
                sprite = _mapNativeSettings.GetComponent<Image>()?.sprite;
            }
        }

        int columns = 4;
        float width = size.x * columns + gap * (columns - 1);
        if (width + gap * 2f > canvasWidth)
        {
            columns = 2;
            width = size.x * columns + gap * (columns - 1);
        }
        if (position.x + width > rowRight)
            position = new Vector2(canvasWidth - width - gap, nextRow);

        var toolbar = _paintToolbar!;
        int rows = 4 / columns;
        toolbar.sizeDelta = new Vector2(width, size.y * rows + gap * (rows - 1));
        toolbar.anchoredPosition = position;
        ClampWindow(toolbar);
        float fontScale = CoopPlugin.Settings.UiFontScale;
        for (int i = 0; i < _paintButtons.Length; i++)
        {
            PlacePaintItem(_paintButtons[i].rectTransform, i, columns, size);
            _paintLabels[i].fontSize = Mathf.Round(size.y * .59f * fontScale);
        }
        PlacePaintItem(_voteTallyBox!, 3, columns, size);
        _voteTally!.rectTransform.sizeDelta = size;
        _voteTally.fontSize = Mathf.Round(size.y * .42f * fontScale);
        return sprite;
    }

    private static void PlacePaintItem(RectTransform item, int index, int columns, Vector2 size)
    {
        item.sizeDelta = size;
        item.anchoredPosition = new Vector2(index % columns * (size.x + PaintButtonGap),
            -(index / columns) * (size.y + PaintButtonGap));
    }

    private static void ApplyMapButton(Image image, Sprite? source, bool selected, bool enabled)
    {
        if (source == null)
        {
            CoopUiSkin.Apply(image, !enabled ? BtnOff : selected ? CoopUiSkin.Gold : BtnBg);
            return;
        }
        var tint = !enabled ? new Color(.65f, .65f, .68f, .86f) : selected ? new Color(1f, .82f, .57f) : Color.white;
        CoopUiSkin.UseNative(image, source, tint);
    }

    private static void RefreshVoteTally(System.Collections.Generic.List<CoopPlayer> players)
    {
        int online = 0, voted = 0;
        foreach (var player in players)
        {
            if (!player.Connected) continue;
            online++;
            if (player.VoteLayer >= 0) voted++;
        }
        if (_voteTally != null)
            _voteTally.text = $"投票 {voted}/{online}";
    }
}
