using Game.Cards;
using TMPro;
using UnityEngine;

namespace PVZCard.Coop.Android;

internal static partial class CoopUi
{
    private static GameObject? _watchRoot;
    private static TextMeshProUGUI? _watchTitle, _watchSummary, _watchCard;
    private static int _watchCardId;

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
        var cardInfo = Img("SpectatorCardInfo", bar, PanelBg, 0, 61, 956, 42);
        _watchCard = Txt("CardVitals", cardInfo.transform, "", 19, 10, 0, 936, 42, Cream, TextAlignmentOptions.Center);
        cardInfo.SetActive(false);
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
            _watchCardId = 0;
            return;
        }

        _watchTitle!.text = $"观战 · {CoopInspection.SafeName(CoopSpectator.TargetName)}";
        var view = CoopSpectator.Latest;
        if (view == null)
        {
            _watchSummary!.text = "正在接收队友战场";
            return;
        }
        string phase = view.executing ? "僵尸回合" : view.ready ? "已准备" : "出牌中";
        _watchSummary!.text = $"第 {view.turn + 1} 回合 · {phase} · 阳光 {view.sun}/{view.maxSun}";
        if (Input.GetMouseButtonDown(0)) _watchCardId = CoopSpectatorPresentation.CardAt(Input.mousePosition);
        var card = view.cards?.Find(card => card?.id == _watchCardId);
        _watchCard!.transform.parent.gameObject.SetActive(card != null);
        if (card != null)
            _watchCard.text = $"{CoopInspection.SafeName(card.name ?? ((CardType)card.type).ToString())} · 生命 {card.hp}/{card.maxHp} · 护甲 {card.armor} · 攻击 {card.attack}";
    }
}
