using UnityEngine;
using static PVZCard.Coop.CoopSkin;

namespace PVZCard.Coop;

public static partial class CoopUI
{
    private enum ProfileEdit { None, Create, Rename }

    private static bool profilePickerOpen;
    private static ProfileEdit profileEdit;
    private static string profileNameInput = "";
    private static Vector2 profileScroll;

    private static void CloseProfilePicker()
    {
        profilePickerOpen = false;
        profileEdit = ProfileEdit.None;
    }

    private static bool DrawActiveProfile(Rect area, Rect footer)
    {
        var config = CoopConfig.Current;
        var active = config.Profile;
        Label(new Rect(area.x, area.y, 133, 43), "玩家档案", 22, bold: true);
        var current = new Rect(area.x + 133, area.y, area.width - 340, 43);
        Frame(current, Surface.Inset);
        Label(new Rect(current.x + 14, current.y + 1, current.width - 129, current.height - 2), active.Name, 20, bold: true);
        Label(new Rect(current.xMax - 111, current.y + 1, 98, current.height - 2), active.ShortId, 16, Muted, TextAnchor.MiddleRight);
        if (Button(new Rect(area.xMax - 194, area.y, 194, 43), profilePickerOpen ? "返回房间列表" : "切换档案", size: 19))
        {
            if (profilePickerOpen) CloseProfilePicker();
            else
            {
                profilePickerOpen = true;
                profileScroll = Vector2.zero;
            }
        }
        if (!profilePickerOpen) return false;

        var available = CoopPlayerProfile.List(config.checkpointIdentity, config.name);
        var list = new Rect(area.x, area.y + 56, area.width, area.height - 110);
        Frame(list, Surface.Inset);
        var view = new Rect(list.x + 10, list.y + 8, list.width - 20, list.height - 16);
        float width = view.width - 16;
        profileScroll = GUI.BeginScrollView(view, profileScroll, new Rect(0, 0, width, available.Count * 53));
        try
        {
            for (int index = 0; index < available.Count; index++)
            {
                var profile = available[index];
                bool selected = profile.Id == active.Id;
                float y = index * 53;
                Frame(new Rect(0, y, width, 48), selected ? Surface.Header : Surface.Stone);
                Label(new Rect(16, y, width - 348, 48), profile.Name, 21, bold: true);
                Label(new Rect(width - 303, y, 128, 48), profile.ShortId, 16, Muted);
                if (Button(new Rect(width - 134, y + 6, 120, 36), selected ? "当前档案" : "使用档案",
                    selected ? Surface.Neutral : Surface.Green, size: 17))
                    ApplyProfileSelection(CoopPlayerProfile.Select(profile.Id));
            }
        }
        finally { GUI.EndScrollView(); }

        if (profileEdit != ProfileEdit.None)
        {
            var row = new Rect(area.x, list.yMax + 9, area.width, 42);
            Label(new Rect(row.x, row.y, 124, row.height), "玩家昵称", 19);
            profileNameInput = Field(new Rect(row.x + 124, row.y, row.width - 358, row.height), profileNameInput, 16);
            bool valid = CoopPlayerProfile.ValidName(profileNameInput);
            if (Button(new Rect(row.xMax - 224, row.y, 110, row.height), "保存", Surface.Green, valid, 19))
            {
                if (profileEdit == ProfileEdit.Create)
                    ApplyProfileSelection(CoopPlayerProfile.Create(profileNameInput, config.checkpointIdentity, config.name));
                else if (active.Rename(profileNameInput))
                    ApplyProfileSelection(active);
                else Notify("无法保存玩家档案");
            }
            if (Button(new Rect(row.xMax - 107, row.y, 107, row.height), "取消", size: 19))
                profileEdit = ProfileEdit.None;
        }

        float step = footer.width / 5;
        Rect Action(int index) => new Rect(footer.x + index * step, footer.y, step - 7, footer.height);
        if (Button(Action(0), "新建档案", Surface.Green, size: 19))
        {
            profileEdit = ProfileEdit.Create;
            profileNameInput = "";
        }
        if (Button(Action(1), "改名", size: 19))
        {
            profileEdit = ProfileEdit.Rename;
            profileNameInput = active.Name;
        }
        if (Button(Action(2), "复制 UUID", size: 19))
        {
            GUIUtility.systemCopyBuffer = active.Id;
            Notify("已复制当前档案的 UUID");
        }
        if (Button(Action(3), "复制档案", size: 19))
        {
            GUIUtility.systemCopyBuffer = active.Export();
            Notify("档案已复制，可在另一设备导入");
        }
        if (Button(Action(4), "导入档案", size: 19))
        {
            var imported = CoopPlayerProfile.Import(GUIUtility.systemCopyBuffer, config.checkpointIdentity, config.name);
            if (imported == null) Notify("无法导入剪贴板中的档案");
            else ApplyProfileSelection(imported);
        }
        return true;
    }

    private static void ApplyProfileSelection(CoopPlayerProfile profile)
    {
        if (profile == null)
        {
            Notify("无法保存玩家档案");
            return;
        }
        CoopConfig.Current.name = profile.Name;
        CoopConfig.Save();
        ResetLobbySavePicker();
        CloseProfilePicker();
    }
}
