using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PVZCard.Coop.Android;

internal static partial class CoopUi
{
    private static readonly List<TextMeshProUGUI> TeamRules = new();
    private static readonly List<(TextMeshProUGUI Button, Image Art)> TeamOptions = new();
    private static GameObject? _teamShade, _teamPrev, _teamNext;
    private static TextMeshProUGUI? _teamHeading, _teamHint, _teamAccept, _teamCancel, _teamPageNumber;
    private static TeamPage? _teamPage;

    private static void BuildTeamRules(Transform room)
    {
        for (int i = 0; i < 3; i++)
        {
            int flag = 1 << i;
            TeamRules.Add(Btn("Rule" + flag, room, "", 188 + 217 * i, 497, 208, 54,
                () => CoopRuntime.Host?.ToggleTeamRule(flag), BtnAlt));
        }
    }

    private static void RefreshTeamRules()
    {
        for (int i = 0; i < TeamRules.Count; i++)
        {
            var button = TeamRules[i];
            button.transform.parent.gameObject.SetActive(!CoopSession.RunActive);
            bool enabled = TeamPlay.Enabled(1 << i);
            button.text = TeamPlay.RuleNames[i] + (enabled ? "   开" : "   关");
            SetButtonColor(button, enabled ? BtnBg : BtnAlt);
        }
    }

    private static void BuildTeamMenu()
    {
        _teamShade = Img("TeamShade", _root!.transform, new Color(.08f, .08f, .13f, .6f), 0, 0, 0, 0);
        var shade = _teamShade.GetComponent<RectTransform>();
        shade.anchorMin = Vector2.zero;
        shade.anchorMax = Vector2.one;
        shade.offsetMin = shade.offsetMax = Vector2.zero;
        var box = Img("TeamDialog", shade, PanelBg, 0, 0, 820, 616).GetComponent<RectTransform>();
        box.anchorMin = box.anchorMax = box.pivot = new Vector2(.5f, .5f);
        box.anchoredPosition = Vector2.zero;
        var header = Img("TitleBar", box, BarBg, 16, 15, 788, 67);
        _teamHeading = Heading("Title", header.transform, "", 32, 18, 0, 752, 66, TextAlignmentOptions.Center);
        _teamHint = Txt("Hint", box, "", 22, 25, 86, 770, 48, Dim, TextAlignmentOptions.Center);
        for (int i = 0; i < 4; i++)
        {
            int index = i;
            var label = Btn("Option" + i, box, "", 26, 139 + i * 96, 768, 86, () =>
            {
                if (_teamPage != null && index < _teamPage.Options.Count) _teamPage.Options[index].Click();
            }, Inset);
            var art = Rect("CardArt", label.transform.parent, 18, 7, 72, 72).gameObject.AddComponent<Image>();
            art.preserveAspect = true;
            art.raycastTarget = false;
            TeamOptions.Add((label, art));
        }
        _teamCancel = Btn("Back", box, "", 26, 536, 194, 55, () => _teamPage?.Back(), BtnAlt);
        _teamAccept = Btn("Confirm", box, "", 545, 536, 249, 55, () => _teamPage?.Confirm?.Invoke());
        _teamPrev = Btn("Previous", box, "‹", 483, 536, 78, 55, () => TeamMenu.PageBy(-1), BtnAlt).transform.parent.gameObject;
        _teamNext = Btn("Next", box, "›", 716, 536, 78, 55, () => TeamMenu.PageBy(1), BtnAlt).transform.parent.gameObject;
        _teamPageNumber = Txt("Page", box, "", 23, 562, 536, 154, 55, Cream, TextAlignmentOptions.Center);
        _teamShade.SetActive(false);
    }

    private static void RefreshTeamMenu()
    {
        if (_teamShade == null) return;
        bool visible = TeamMenu.Visible && CanShowField && CoopRuntime.IsConnected &&
            !(SingletonBasePanel<GameEventPanel>.TryGetInstance(out var panel) && panel.IsVisible);
        _teamShade.SetActive(visible);
        if (!visible) return;
        var page = _teamPage = TeamMenu.Build();
        _teamHeading!.text = CoopInspection.SafeName(page.Title);
        _teamHint!.text = page.Hint;
        for (int i = 0; i < TeamOptions.Count; i++)
        {
            var (button, art) = TeamOptions[i];
            button.transform.parent.gameObject.SetActive(i < page.Options.Count);
            if (i >= page.Options.Count) continue;
            var option = page.Options[i];
            SetButtonColor(button, option.Selected ? BtnBg : Inset);
            button.text = $"<b>{CoopInspection.SafeName(option.Title)}</b>\n<size=85%>{option.Description}</size>";
            art.gameObject.SetActive(option.Art != null);
            art.sprite = option.Art;
        }
        _teamCancel!.text = page.Cancel;
        _teamCancel.transform.parent.gameObject.SetActive(page.Cancel != "");
        _teamAccept!.text = page.Accept;
        _teamAccept.transform.parent.gameObject.SetActive(page.Accept != "");
        SetButtonColor(_teamAccept, page.Confirm != null ? BtnBg : BtnOff);
        _teamPrev!.SetActive(page.Paged && page.Page > 1);
        _teamNext!.SetActive(page.Paged && page.Page < page.Pages);
        _teamPageNumber!.text = page.Paged ? $"{page.Page} / {page.Pages}" : "";
    }
}
