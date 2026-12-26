using System;
using System.Collections.Generic;
using Game;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PVZCard.Coop.Android;

internal static partial class CoopUi
{
    private const float LobbyWidth = 1136f;
    private const float LobbyHeight = 686f;
    private static GameObject? _lobbyBackdrop;
    private static RectTransform? _lobbyGrip;
    private static TextMeshProUGUI? _lobbyTitle, _lobbyStatus, _lobbyName, _lobbyAddress, _lobbyPort, _lobbyEmpty;
    private static TextMeshProUGUI? _lobbyCount, _hpScale, _atkScale, _lobbyReady, _lobbyEndpoint, _toast, _checkpoint;
    private static TextMeshProUGUI? _roomPageText;
    private static TextMeshProUGUI? _ruleHint;
    private static TextMeshProUGUI? _p2pHostCopy, _p2pHostAnswer, _p2pGuestCopy;
    private static GameObject? _p2pHostControls, _p2pRejoinControls;
    private static TextMeshProUGUI? _p2pRejoinCopy;
    private static readonly List<GameObject> MonsterControls = new();
    private static GameObject? _browser, _nearby, _direct, _room;
    private static Image? _nearbyTab, _addressTab;
    private static readonly List<(TextMeshProUGUI Name, TextMeshProUGUI Address, TextMeshProUGUI Count, TextMeshProUGUI Join)> RoomRows = new();
    private static readonly List<(TextMeshProUGUI Name, TextMeshProUGUI Status)> LobbyPlayers = new();
    private static List<CoopDiscovery.Room> _rooms = new();
    private static int _roomPage;
    private static bool _showAddress;

    private static void BuildLobby()
    {
        _lobbyBackdrop = Img("LobbyBackdrop", _root!.transform, new Color(.08f, .08f, .13f, .60f), 0, 0, 0, 0);
        var shade = _lobbyBackdrop.GetComponent<RectTransform>();
        shade.anchorMin = Vector2.zero;
        shade.anchorMax = Vector2.one;
        shade.offsetMin = shade.offsetMax = Vector2.zero;

        _panel = Img("LobbyWindow", _root.transform, PanelBg, 0, 0, LobbyWidth, LobbyHeight);
        var rect = _panel.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = Vector2.zero;
        _lobbyGrip = Rect("LobbyHeader", _panel.transform, 22, 12, 900, 62);
        _lobbyTitle = Heading("LobbyTitle", _lobbyGrip, "联机大厅", 40, 8, 0, 876, 57);
        _lobbyTitle.overflowMode = TextOverflowModes.Ellipsis;
        Btn("FontMinus", _panel.transform, "A−", 905, 22, 50, 40, () => ChangeFontScale(-.05f), BtnAlt);
        Btn("FontPlus", _panel.transform, "A+", 962, 22, 50, 40, () => ChangeFontScale(.05f), BtnAlt);
        Btn("Help", _panel.transform, "?", 1019, 22, 40, 40, ShowHelp, BtnAlt);
        Btn("Close", _panel.transform, "×", 1066, 22, 42, 40, () => SetVisible(false), BtnAlt);
        Rule(_panel.transform, 26, 79, 1084);

        BuildRoomBrowser(_panel.transform);
        BuildConnectedRoom(_panel.transform);
        _lobbyStatus = Txt("LobbyStatus", _panel.transform, "", 20, 28, 651, 1050, 22, Faint, TextAlignmentOptions.MidlineLeft);
        _toast = Txt("Toast", _panel.transform, "", 20, 470, 643, 632, 35, CoopUiSkin.Coin, TextAlignmentOptions.MidlineRight);
    }

    private static void BuildRoomBrowser(Transform lobby)
    {
        _browser = Rect("RoomBrowser", lobby, 26, 96, 1084, 548).gameObject;
        var parent = _browser.transform;
        BuildProfileView(parent);
        _roomBrowserControls = Rect("RoomBrowserControls", parent, 0, 0, 1084, 548).gameObject;
        parent = _roomBrowserControls.transform;
        Btn("CreateRoom", parent, "创建房间", 850, 0, 234, 48,
            () => Toast(CoopPlugin.OpenHost() ? "房间已创建" : "无法开房，请检查端口或连接状态"));
        _nearbyTab = Btn("NearbyTab", parent, "附近房间", 0, 66, 538, 52, () => SetLobbyTab(false), BtnAlt)
            .transform.parent.GetComponent<Image>();
        _addressTab = Btn("AddressTab", parent, "地址加入", 546, 66, 538, 52, () => SetLobbyTab(true), BtnAlt)
            .transform.parent.GetComponent<Image>();

        _nearby = Img("NearbyRooms", parent, Inset, 0, 126, 1084, 360);
        var nearby = _nearby.transform;
        Txt("RoomColumn", nearby, "房间", 21, 22, 7, 290, 36, Dim, TextAlignmentOptions.MidlineLeft);
        Txt("CountColumn", nearby, "人数", 21, 793, 7, 84, 36, Dim, TextAlignmentOptions.Center);
        Rule(nearby, 20, 42, 1044);
        _lobbyEmpty = Heading("Empty", nearby, "正在寻找局域网房间", 28, 75, 110, 934, 70, TextAlignmentOptions.Center);

        for (int index = 0; index < 4; index++)
        {
            int slot = index;
            var row = Img($"Room{index}", nearby, PanelBg, 20, 51 + 60 * index, 1044, 55);
            var name = Heading("RoomName", row.transform, "", 24, 14, 3, 733, 28);
            name.overflowMode = TextOverflowModes.Ellipsis;
            var address = Txt("RoomAddress", row.transform, "", 17, 14, 29, 733, 24, Dim, TextAlignmentOptions.MidlineLeft);
            var count = Txt("RoomCount", row.transform, "", 23, 754, 2, 120, 50, Cream, TextAlignmentOptions.Center);
            var join = Btn("Join", row.transform, "加入", 890, 6, 142, 43, () => JoinRoom(slot));
            RoomRows.Add((name, address, count, join));
        }
        Btn("Previous", nearby, "‹", 760, 305, 60, 39, () => ChangeRoomPage(-1), BtnAlt);
        _roomPageText = Txt("Page", nearby, "", 19, 828, 306, 110, 36, Dim, TextAlignmentOptions.Center);
        Btn("Next", nearby, "›", 946, 305, 60, 39, () => ChangeRoomPage(1), BtnAlt);
        Btn("Refresh", nearby, "刷新列表", 23, 302, 152, 44, () =>
        {
            _roomPage = 0;
            RefreshLobby(CoopRoster.Snapshot());
            Toast(_rooms.Count == 0 ? "正在寻找房间" : $"发现 {_rooms.Count} 个房间");
        }, BtnAlt);

        _direct = Img("DirectAddress", parent, Inset, 0, 126, 1084, 360);
        var addressPanel = _direct.transform;
        Heading("AddressTitle", addressPanel, "房主地址", 25, 26, 27, 158, 50);
        _lobbyAddress = Field("Address", addressPanel, 189, 27, 862, 50, () => BeginEdit(EditField.Address));
        Heading("PortTitle", addressPanel, "端口", 25, 26, 94, 158, 50);
        _lobbyPort = Field("Port", addressPanel, 189, 94, 232, 50, () => BeginEdit(EditField.Port));
        Txt("PasteHint", addressPanel, "也可以把房主地址和端口一起粘贴到地址栏", 21, 28, 294, 695, 46,
            Dim, TextAlignmentOptions.MidlineLeft);
        Btn("JoinAddress", addressPanel, "加入房间", 815, 286, 235, 54, OnConnect);
        Rule(addressPanel, 24, 179, 1036);
        Btn("P2pGuestAccept", addressPanel, "粘贴 P2P 邀请", 26, 202, 287, 50,
            () => CoopP2p.Accept(GUIUtility.systemCopyBuffer), BtnAlt);
        _p2pGuestCopy = Btn("P2pGuestCopy", addressPanel, "复制应答", 330, 202, 200, 50, CopyP2pCode, BtnAlt);
    }

    private static void BuildConnectedRoom(Transform lobby)
    {
        _room = Rect("ConnectedRoom", lobby, 26, 96, 1084, 552).gameObject;
        var roster = Img("Roster", _room.transform, Inset, 0, 0, 666, 480);
        Heading("RosterTitle", roster.transform, "队伍", 29, 20, 8, 170, 50);
        _lobbyCount = Txt("RosterCount", roster.transform, "", 24, 510, 8, 132, 48, Green, TextAlignmentOptions.MidlineRight);
        for (int index = 0; index < 8; index++)
        {
            var row = Img($"Player{index}", roster.transform, PanelBg, 16, 64 + index * 50, 634, 44);
            var name = Heading("PlayerName", row.transform, "", 23, 15, 1, 440, 41);
            name.overflowMode = TextOverflowModes.Ellipsis;
            var status = Txt("PlayerStatus", row.transform, "", 21, 457, 1, 159, 41, Dim, TextAlignmentOptions.MidlineRight);
            LobbyPlayers.Add((name, status));
        }
        var settings = Img("RoomRules", _room.transform, Inset, 684, 0, 400, 480);
        BuildSavePicker(settings.transform);
        Heading("RulesTitle", settings.transform, "怪物增幅", 27, 20, 139, 340, 36);
        _ruleHint = Txt("RuleHint", settings.transform, "每多 1 名玩家", 18, 20, 172, 342, 28, Dim, TextAlignmentOptions.MidlineLeft);
        _hpScale = Txt("RoomHpScale", settings.transform, "", 24, 20, 203, 245, 40, Cream, TextAlignmentOptions.MidlineLeft);
        _atkScale = Txt("RoomAtkScale", settings.transform, "", 24, 20, 248, 245, 40, Cream, TextAlignmentOptions.MidlineLeft);
        AddMonsterButtons(settings.transform, true, 203);
        AddMonsterButtons(settings.transform, false, 248);
        Rule(settings.transform, 20, 294, 360);
        _lobbyEndpoint = Txt("HostEndpoint", settings.transform, "", 20, 20, 299, 360, 46, Dim);
        MonsterControls.Add(Btn("CopyRoomAddress", settings.transform, "复制地址", 20, 348, 360, 37, () =>
        {
            if (CoopRuntime.Host?.Endpoint is { } address && address.Contains(':'))
            {
                GUIUtility.systemCopyBuffer = address;
                Toast("已复制房主地址");
            }
        }, BtnAlt).transform.parent.gameObject);
        _p2pHostControls = Rect("HostP2p", settings.transform, 20, 389, 360, 82).gameObject;
        Btn("P2pInvite", _p2pHostControls.transform, "生成 P2P 邀请", 0, 0, 360, 36, CoopP2p.Invite, BtnAlt);
        _p2pHostCopy = Btn("P2pCopyInvite", _p2pHostControls.transform, "复制邀请", 0, 43, 175, 36, CopyP2pCode, BtnAlt);
        _p2pHostAnswer = Btn("P2pPasteAnswer", _p2pHostControls.transform, "粘贴应答", 185, 43, 175, 36,
            () => CoopP2p.ApplyAnswer(GUIUtility.systemCopyBuffer), BtnAlt);
        _p2pRejoinControls = Rect("RejoinP2p", settings.transform, 20, 335, 360, 100).gameObject;
        Btn("P2pRejoinAccept", _p2pRejoinControls.transform, "粘贴 P2P 邀请", 0, 0, 360, 45,
            () => CoopP2p.Accept(GUIUtility.systemCopyBuffer), BtnAlt);
        _p2pRejoinCopy = Btn("P2pRejoinCopy", _p2pRejoinControls.transform, "复制应答", 0, 53, 360, 45, CopyP2pCode, BtnAlt);
        BuildTeamRules(_room.transform);
        Btn("Leave", _room.transform, "离开房间", 0, 497, 178, 54, RequestLeaveRoom, BtnAlt);
        _checkpoint = Btn("RoomCheckpoint", _room.transform, "保存本局", 610, 497, 228, 54,
            () => CoopRuntime.Host?.RequestCheckpoint(), BtnAlt);
        _lobbyReady = Btn("Ready", _room.transform, "准备", 850, 497, 234, 54, OnReady);
    }

    private static void AddMonsterButtons(Transform settings, bool health, float y)
    {
        var prefix = health ? "MonsterHealth" : "MonsterAttack";
        MonsterControls.Add(Btn(prefix + "Minus", settings, "−", 269, y, 48, 42,
            () => CoopRuntime.Host?.AdjustMonsterScale(health, -.05f), BtnAlt).transform.parent.gameObject);
        MonsterControls.Add(Btn(prefix + "Plus", settings, "+", 326, y, 48, 42,
            () => CoopRuntime.Host?.AdjustMonsterScale(health, .05f), BtnAlt).transform.parent.gameObject);
    }

    private static void RefreshLobby(List<CoopPlayer> players)
    {
        if (_panel is not { activeSelf: true } || _lobbyTitle == null)
            return;
        var cfg = CoopPlugin.Settings;
        bool connected = CoopRuntime.IsConnected;
        bool showRoom = connected || CoopSession.RunActive;
        _browser!.SetActive(!showRoom);
        _room!.SetActive(showRoom);
        _lobbyTitle.text = showRoom ? CoopInspection.SafeName(CoopRoster.Room) : "联机大厅";
        string statusText = connected ? "已连接" : showRoom ? "与房主断开" : "未连接";
        _lobbyStatus!.text = CoopP2p.Status.Length == 0 ? $"{statusText}   ·   Android {CoopPlugin.VersionString}" : CoopP2p.Status;
        if (_toast != null && (Time.unscaledTime >= _toastUntil || connected && _toast.text == "连接中…"))
            _toast.text = "";
        var host = CoopRuntime.Host;
        RefreshSavePicker(host);

        if (showRoom)
        {
            RefreshTeamRules();
            _p2pHostControls!.SetActive(host != null);
            _p2pRejoinControls!.SetActive(!connected && CoopRuntime.Client?.UsesP2p == true);
            _p2pHostCopy!.transform.parent.gameObject.SetActive(CoopP2p.Code != null);
            _p2pHostAnswer!.transform.parent.gameObject.SetActive(CoopP2p.CanApplyAnswer);
            _p2pRejoinCopy!.transform.parent.gameObject.SetActive(CoopP2p.Code != null);
            _lobbyCount!.text = $"{players.Count}/8 人";
            bool mobile = CoopSession.HostedOnAndroid;
            _ruleHint!.text = mobile ? "每多 1 名玩家 · 共享敌人状态" : "每多 1 名玩家";
            _hpScale!.text = $"血量       +{Mathf.RoundToInt(cfg.MonsterHpPerPlayer * 100)}%";
            _atkScale!.text = $"攻击       +{Mathf.RoundToInt(cfg.MonsterAtkPerPlayer * 100)}%";
            foreach (var control in MonsterControls)
                control.SetActive(host != null && (!host.Running || control.name == "CopyRoomAddress"));
            _lobbyEndpoint!.text = CoopRuntime.Client?.UsesP2p == true ? "P2P 房间" :
                $"房主地址\n{host?.Endpoint ?? $"{cfg.Host}:{cfg.Port}"}";
            _checkpoint!.transform.parent.gameObject.SetActive(host?.Running == true);
            _checkpoint.text = host?.SaveQueued == true ? "保存等待中" : "保存本局";
            var selectedSave = host == null ? null : SelectedSave(host);
            bool hostReady = host != null && (selectedSave == null ? host.CanStart : host.CanResume(selectedSave));
            string launchLabel = selectedSave != null
                ? hostReady ? "继续游戏" : "等待原队员准备"
                : hostReady ? "开始新游戏" : "等待队友准备";
            _lobbyReady!.text = CoopSession.RunActive || host?.Running == true ? "联机进行中" : host != null
                ? launchLabel :
                CoopRoster.LocalReady() ? "取消准备" : "准备";
            SetButtonColor(_lobbyReady, CoopSession.RunActive || host != null && !hostReady ? BtnOff : BtnBg);
            for (int index = 0; index < LobbyPlayers.Count; index++)
            {
                var (name, status) = LobbyPlayers[index];
                var row = name.transform.parent.gameObject;
                row.SetActive(index < players.Count);
                if (index >= players.Count)
                    continue;
                var player = players[index];
                bool local = player.Id == CoopRoster.SelfId;
                CoopUiSkin.Apply(row.GetComponent<Image>(), local ? BarBg : PanelBg);
                name.text = $"<color={CoopDamageFeedback.ColorAt(index)}>■</color>  {CoopInspection.SafeName(player.Name)}{(local ? "（你）" : "")}";
                status.text = !player.Connected ? "离线" : CoopSession.RunActive ? FieldStatus(player) : player.Host ? "房主" : player.Ready ? "已准备" : "未准备";
                status.color = !player.Connected ? CoopUiSkin.Danger : player.Host || player.Ready ? Green : Dim;
            }
            return;
        }

        if (RefreshProfileView()) return;
        SelectTab();
        _p2pGuestCopy!.transform.parent.gameObject.SetActive(CoopP2p.Code != null);
        _lobbyAddress!.text = string.IsNullOrWhiteSpace(cfg.Host) ? "输入房主地址" : CoopInspection.SafeName(cfg.Host);
        _lobbyPort!.text = cfg.Port.ToString();
        if (_showAddress)
            return;

        _rooms = CoopDiscovery.Snapshot();
        int lastPage = Math.Max(0, (_rooms.Count - 1) / RoomRows.Count);
        _roomPage = Mathf.Clamp(_roomPage, 0, lastPage);
        _roomPageText!.text = $"{_roomPage + 1} / {lastPage + 1}";
        _lobbyEmpty!.gameObject.SetActive(_rooms.Count == 0);
        for (int slot = 0; slot < RoomRows.Count; slot++)
        {
            int index = _roomPage * RoomRows.Count + slot;
            var (name, address, count, join) = RoomRows[slot];
            name.transform.parent.gameObject.SetActive(index < _rooms.Count);
            if (index >= _rooms.Count)
                continue;
            var room = _rooms[index];
            name.text = $"{CoopInspection.SafeName(room.HostName)} 的房间";
            address.text = $"{room.Host}  ·  {room.Port}";
            count.text = $"{room.Count}/{room.Max}";
            join.text = room.Count >= room.Max ? "满员" : room.State == "run" ? "已开局" : "加入";
            SetButtonColor(join, room.Count >= room.Max || room.State == "run" ? BtnOff : BtnBg);
        }
    }

    private static void CopyP2pCode()
    {
        if (CoopP2p.Code is not { } code)
            return;
        GUIUtility.systemCopyBuffer = code;
        Toast("已复制 P2P 配对码");
    }

    private static void SetLobbyTab(bool address)
    {
        _showAddress = address;
        RefreshLobby(CoopRoster.Snapshot());
    }

    private static void SelectTab()
    {
        _nearby!.SetActive(!_showAddress);
        _direct!.SetActive(_showAddress);
        CoopUiSkin.Apply(_nearbyTab!, _showAddress ? Inset : BarBg);
        CoopUiSkin.Apply(_addressTab!, _showAddress ? BarBg : Inset);
    }

    private static void ChangeRoomPage(int delta)
    {
        _roomPage += delta;
        RefreshLobby(CoopRoster.Snapshot());
    }

    private static void JoinRoom(int slot)
    {
        if (CoopRuntime.IsConnected || CoopSession.RunActive)
            return;
        int index = _roomPage * RoomRows.Count + slot;
        if (index < 0 || index >= _rooms.Count)
            return;
        var room = _rooms[index];
        if (room.Count >= room.Max || room.State == "run")
            return;
        var cfg = CoopPlugin.Settings;
        cfg.Host = room.Host;
        cfg.Port = room.Port;
        OnConnect();
    }

    private static TextMeshProUGUI Field(string name, Transform parent, float x, float y, float width, float height, Action action)
    {
        var label = Btn(name, parent, "", x, y, width, height, action, CoopUiSkin.Paper);
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.margin = new Vector4(14, 0, 14, 0);
        label.color = CoopUiSkin.ColorFromRgb(34, 33, 46);
        return label;
    }

    private static TextMeshProUGUI Heading(string name, Transform parent, string text, int size,
        float x, float y, float width, float height, TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
    {
        var label = Txt(name, parent, text, size, x, y, width, height, Cream, alignment);
        label.fontStyle = FontStyles.Bold;
        return label;
    }

    private static void Rule(Transform parent, float x, float y, float width)
    {
        var rule = Img("Rule", parent, new Color(1f, 1f, 1f, .22f), x, y, width, 1f);
        rule.GetComponent<Image>().raycastTarget = false;
    }

    private static void SetButtonColor(TextMeshProUGUI label, Color color) =>
        CoopUiSkin.Apply(label.transform.parent.GetComponent<Image>(), color);
}
