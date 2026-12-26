using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PVZCard.Coop.Android;

internal static partial class CoopUi
{
    private static bool _profilesOpen;
    private static int _profilePage;
    private static GameObject? _profilePicker, _roomBrowserControls;
    private static TextMeshProUGUI? _activeUuid, _profilePageText, _profileToggle;
    private static readonly List<(TextMeshProUGUI Name, TextMeshProUGUI Uuid, TextMeshProUGUI Select)> ProfileRows = new();

    private static bool CanChangeProfile =>
        !CoopRuntime.IsConnected && !CoopSession.RunActive && CoopRuntime.Client?.Connecting != true;

    private static void BuildProfileView(Transform parent)
    {
        Heading("ProfileTitle", parent, "玩家档案", 26, 2, 0, 146, 48);
        var selected = Img("ActiveProfile", parent, Inset, 150, 0, 435, 48);
        _lobbyName = Heading("ProfileName", selected.transform, "", 24, 13, 0, 286, 48);
        _lobbyName.overflowMode = TextOverflowModes.Ellipsis;
        _activeUuid = Txt("ProfileId", selected.transform, "", 18, 302, 0, 110, 48, Dim, TextAlignmentOptions.MidlineRight);
        _profileToggle = Btn("ProfileToggle", parent, "切换档案", 597, 0, 240, 48, ToggleProfileView, BtnAlt);

        _profilePicker = Img("ProfilePicker", parent, Inset, 0, 66, 1084, 458);
        var list = _profilePicker.transform;
        ProfileRows.Clear();
        for (int index = 0; index < 5; index++)
        {
            int rowIndex = index;
            var row = Img($"Profile{index}", list, PanelBg, 18, 13 + index * 62, 1048, 56);
            var name = Heading("Name", row.transform, "", 25, 17, 0, 592, 56);
            name.overflowMode = TextOverflowModes.Ellipsis;
            var uuid = Txt("Uuid", row.transform, "", 19, 622, 0, 122, 56, Dim, TextAlignmentOptions.MidlineLeft);
            var use = Btn("Select", row.transform, "使用档案", 846, 5, 185, 46, () => PickProfile(rowIndex));
            ProfileRows.Add((name, uuid, use));
        }
        Btn("Previous", list, "‹", 409, 324, 62, 41, () => ChangeProfilePage(-1), BtnAlt);
        _profilePageText = Txt("Page", list, "", 19, 478, 324, 128, 41, Dim, TextAlignmentOptions.Center);
        Btn("Next", list, "›", 613, 324, 62, 41, () => ChangeProfilePage(1), BtnAlt);
        Rule(list, 18, 375, 1048);
        Btn("New", list, "新建档案", 18, 392, 199, 47, () => BeginEdit(EditField.NewProfile));
        Btn("Rename", list, "改名", 230, 392, 199, 47, () => BeginEdit(EditField.Name), BtnAlt);
        Btn("CopyUuid", list, "复制 UUID", 442, 392, 199, 47, () => CopyProfile(true), BtnAlt);
        Btn("CopyProfile", list, "复制档案", 654, 392, 199, 47, () => CopyProfile(false), BtnAlt);
        Btn("ImportProfile", list, "导入档案", 866, 392, 199, 47, ImportProfile, BtnAlt);
        _profilePicker.SetActive(false);
    }

    private static bool RefreshProfileView()
    {
        var cfg = CoopPlugin.Settings;
        var active = cfg.Profile;
        _lobbyName!.text = CoopInspection.SafeName(active.Name);
        _activeUuid!.text = active.ShortId;
        _roomBrowserControls!.SetActive(!_profilesOpen);
        _profilePicker!.SetActive(_profilesOpen);
        _profileToggle!.text = _profilesOpen ? "返回房间列表" : "切换档案";
        if (!_profilesOpen) return false;

        var profiles = CoopPlayerProfile.List(cfg.PlayerId, cfg.Name);
        int lastPage = Math.Max(0, (profiles.Count - 1) / ProfileRows.Count);
        _profilePage = Mathf.Clamp(_profilePage, 0, lastPage);
        _profilePageText!.text = $"{_profilePage + 1} / {lastPage + 1}";
        for (int index = 0; index < ProfileRows.Count; index++)
        {
            int item = _profilePage * ProfileRows.Count + index;
            var (name, uuid, select) = ProfileRows[index];
            var row = name.transform.parent.gameObject;
            row.SetActive(item < profiles.Count);
            if (item >= profiles.Count) continue;
            var profile = profiles[item];
            bool selected = profile.Id == active.Id;
            CoopUiSkin.Apply(row.GetComponent<Image>(), selected ? BarBg : PanelBg);
            name.text = CoopInspection.SafeName(profile.Name);
            uuid.text = profile.ShortId;
            select.text = selected ? "当前档案" : "使用档案";
            SetButtonColor(select, selected ? BtnOff : BtnBg);
        }
        return true;
    }

    private static void ToggleProfileView()
    {
        if (!CanChangeProfile) { Toast("连接结束后可切换档案"); return; }
        _profilesOpen = !_profilesOpen;
        if (_profilesOpen) _profilePage = 0;
        RefreshLobby(CoopRoster.Snapshot());
    }

    private static void ChangeProfilePage(int offset)
    {
        _profilePage += offset;
        RefreshLobby(CoopRoster.Snapshot());
    }

    private static void PickProfile(int row)
    {
        if (!CanChangeProfile) { Toast("连接结束后可切换档案"); return; }
        var cfg = CoopPlugin.Settings;
        var profiles = CoopPlayerProfile.List(cfg.PlayerId, cfg.Name);
        int index = _profilePage * ProfileRows.Count + row;
        if (index < profiles.Count) ApplyProfileSelection(CoopPlayerProfile.Select(profiles[index].Id));
    }

    private static void CopyProfile(bool uuidOnly)
    {
        var profile = CoopPlugin.Settings.Profile;
        GUIUtility.systemCopyBuffer = uuidOnly ? profile.Id : profile.Export();
        Toast(uuidOnly ? "已复制当前档案的 UUID" : "档案已复制，可在另一设备导入");
    }

    private static void ImportProfile()
    {
        if (!CanChangeProfile) { Toast("连接结束后可切换档案"); return; }
        var cfg = CoopPlugin.Settings;
        var profile = CoopPlayerProfile.Import(GUIUtility.systemCopyBuffer, cfg.PlayerId, cfg.Name);
        if (profile == null) Toast("无法导入剪贴板中的档案");
        else ApplyProfileSelection(profile);
    }

    private static void ApplyProfileSelection(CoopPlayerProfile? profile)
    {
        if (profile == null)
        {
            Toast("无法保存玩家档案");
            return;
        }
        var cfg = CoopPlugin.Settings;
        cfg.Name = profile.Name;
        cfg.Save();
        _profilesOpen = false;
        RefreshLobby(CoopRoster.Snapshot());
    }
}
