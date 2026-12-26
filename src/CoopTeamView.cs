using UnityEngine;
using static PVZCard.Coop.CoopSkin;

namespace PVZCard.Coop;

public static partial class CoopUI
{
    private static void DrawTeamRules(CoopSession session, Rect area)
    {
        float width = (area.width - 16) / 3;
        for (int i = 0; i < TeamPlay.RuleNames.Length; i++)
        {
            int flag = 1 << i;
            bool on = TeamPlay.Enabled(flag);
            var rect = new Rect(area.x + (width + 8) * i, area.y, width, 40);
            string text = TeamPlay.RuleNames[i] + (on ? "   开" : "   关");
            if (Button(rect, text, on ? Surface.Green : Surface.Inset, size: 18) && session.IsHost)
                session.ToggleTeamRule(flag);
        }
    }

    private static void DrawTeamMenu()
    {
        Shade();
        var page = TeamMenu.Build();
        var box = Centered(614, 190 + page.Options.Count * 74);
        PanelShell(box, page.Title, false);
        Label(new Rect(box.x + 14, box.y + 62, box.width - 28, 32), page.Hint, 17, Muted, TextAnchor.MiddleCenter);
        float y = box.y + 103;
        foreach (var option in page.Options)
        {
            var row = new Rect(box.x + 24, y, box.width - 48, 68);
            if (Button(row, "", option.Selected ? Surface.Header : Surface.Inset)) option.Click();
            float x = row.x + 21;
            if (option.Art != null)
            {
                var sprite = option.Art;
                var tex = sprite.texture;
                var uv = sprite.rect;
                GUI.DrawTextureWithTexCoords(new Rect(x, y + 6, 56, 56), tex,
                    new Rect(uv.x / tex.width, uv.y / tex.height, uv.width / tex.width, uv.height / tex.height));
                x += 72;
            }
            Label(new Rect(x, y + 3, row.xMax - x - 12, 34), option.Title, 21,
                option.Selected ? Moss : Cream, bold: true, fit: true);
            Label(new Rect(x, y + 35, row.xMax - x - 12, 26), option.Description, 16, Muted, fit: true);
            y += 74;
        }
        y = box.yMax - 64;
        if (page.Cancel != "" && Button(new Rect(box.x + 24, y, 152, 42), page.Cancel)) page.Back();
        if (page.Paged)
        {
            if (Button(new Rect(box.xMax - 263, y, 61, 42), "‹", enabled: page.Page > 1, size: 25)) TeamMenu.PageBy(-1);
            Label(new Rect(box.xMax - 200, y, 111, 42), $"{page.Page} / {page.Pages}", 18, Cream, TextAnchor.MiddleCenter);
            if (Button(new Rect(box.xMax - 85, y, 61, 42), "›", enabled: page.Page < page.Pages, size: 25)) TeamMenu.PageBy(1);
        }
        if (page.Accept != "" && Button(new Rect(box.xMax - 214, y, 190, 42), page.Accept,
            Surface.Green, page.Confirm != null, 20)) page.Confirm?.Invoke();
    }
}
