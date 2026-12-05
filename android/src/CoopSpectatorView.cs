using TMPro;
using UnityEngine;

namespace PVZCard.Coop.Android;

internal static partial class CoopUi
{
    private static GameObject? _watchRoot;
    private static TextMeshProUGUI? _watchTitle, _watchSummary;
    private static CoopSpectator.View? _presentedWatchView;

    private static void BuildSpectator()
    {
        _watchRoot = Img("SpectatorInput", _root!.transform, Color.clear, 0, 0, 0, 0);
        var backdrop = _watchRoot.GetComponent<RectTransform>();
        backdrop.anchorMin = Vector2.zero;
        backdrop.anchorMax = Vector2.one;
        backdrop.offsetMin = backdrop.offsetMax = Vector2.zero;

        var bar = Img("SpectatorBar", backdrop, PanelBg, 0, 0, 956, 56).GetComponent<RectTransform>();
        bar.anchorMin = bar.anchorMax = bar.pivot = new Vector2(.5f, 1f);
        bar.anchoredPosition = new Vector2(0, -20);
        _watchTitle = Heading("SpectatorTitle", bar, "", 26, 16, 4, 378, 48);
        _watchTitle.overflowMode = TextOverflowModes.Ellipsis;
        _watchSummary = Txt("SpectatorSummary", bar, "", 21, 402, 4, 416, 48, Dim, TextAlignmentOptions.MidlineLeft);
        Btn("SpectatorClose", bar, "返回", 834, 5, 106, 46, CoopSpectator.Close, BtnAlt);
        _watchRoot.SetActive(false);
    }

    private static void UpdateSpectator()
    {
        if (_watchRoot == null)
            return;
        if (NativeModalOpen || _panel is { activeSelf: true } || LeaveConfirmOpen)
            CoopSpectator.Close();
        CoopSpectator.Tick();
        bool visible = CoopSpectator.Visible;
        _watchRoot.SetActive(visible);
        if (!visible)
        {
            _presentedWatchView = null;
            return;
        }

        _watchTitle!.text = $"观战 · {CoopInspection.SafeName(CoopSpectator.TargetName)}";
        var view = CoopSpectator.Latest;
        if (view == null)
        {
            _watchSummary!.text = "正在接收队友战场";
            return;
        }
        if (ReferenceEquals(view, _presentedWatchView))
            return;
        _presentedWatchView = view;
        _watchSummary!.text = $"回合 {view.turn + 1}";
    }
}
