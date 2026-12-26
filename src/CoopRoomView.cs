using System.Collections.Generic;
using System.Linq;
using Game;
using UnityEngine;
using static PVZCard.Coop.CoopSkin;

namespace PVZCard.Coop;

public static partial class CoopUI
{
    private enum LobbyTab { Nearby, Address, P2p }

    private static string directIP;
    private static string directPort = "47778";
    private static Vector2 roomScroll;
    private static LobbyTab lobbyTab;
    private static bool confirmLeave;
    private static bool p2pPanel;
    private static List<CoopSaveFile.Slot> roomSaves;
    private static bool continueSave;
    private static int saveIndex;
    private static string newSaveName = "";

    internal static void ResetLobbySavePicker()
    {
        roomSaves = null;
        continueSave = false;
        saveIndex = 0;
        newSaveName = "";
    }

    internal static void CloseP2pPanel() => p2pPanel = false;

    private static void DrawLobby(CoopSession session)
    {
        Shade();
        var original = GUI.enabled;
        bool showConfirmation = confirmLeave || session.HasPendingLoad;
        try
        {
            GUI.enabled = original && !showConfirmation && !session.Reconnecting && !session.RunOverVisible;
            bool browsing = session.Mode == CoopMode.None;
            var window = Lobby.Draw(Centered(848, browsing ? 520 : 570), browsing ? "联机大厅" : Short(session.RoomName ?? "联机房间", 21),
                848, 848, false, out _);
            if (Button(new Rect(window.xMax - 55, window.y + 15, 36, 34), "×", size: 22)) LobbyOpen = false;

            var content = new Rect(window.x + 26, window.y + 72, window.width - 52, 360);
            var footer = new Rect(content.x, window.yMax - 66, content.width, 45);
            if (browsing) DrawBrowser(session, content, footer);
            else
            {
                DrawTeamRules(session, content);
                content.y += 50;
                DrawRoom(session, content, footer);
            }
        }
        finally { GUI.enabled = original; }
        if (showConfirmation) DrawConfirmation(session);
    }

    private static void DrawBrowser(CoopSession session, Rect area, Rect footer)
    {
        bool canJoin = SceneSwitcher.Instance == null || SceneSwitcher.Instance.CurrentSceneType == SceneType.Start;
        if (DrawActiveProfile(area, footer)) return;

        float tabY = area.y + 59, tabWidth = (area.width - 16) / 3;
        DrawLobbyTab(new Rect(area.x, tabY, tabWidth, 43), "附近房间", LobbyTab.Nearby);
        DrawLobbyTab(new Rect(area.x + tabWidth + 8, tabY, tabWidth, 43), "地址加入", LobbyTab.Address);
        DrawLobbyTab(new Rect(area.xMax - tabWidth, tabY, tabWidth, 43), "P2P 加入", LobbyTab.P2p);

        var body = new Rect(area.x, tabY + 53, area.width, area.yMax - tabY - 53);
        Frame(body, Surface.Inset);
        switch (lobbyTab)
        {
            case LobbyTab.Nearby:
                DrawNearbyRooms(session, body, canJoin);
                break;
            case LobbyTab.Address:
                DrawAddressJoin(session, body, canJoin);
                break;
            case LobbyTab.P2p:
                Label(new Rect(body.x + 24, body.y + 20, body.width - 48, 40), "与外网队友交换邀请和应答", 25, bold: true);
                Label(new Rect(body.x + 25, body.y + 73, body.width - 50, 32),
                    "先向房主索取邀请，配对成功后会自动进入房间。", 18, Muted);
                if (Button(new Rect(body.xMax - 249, body.yMax - 67, 224, 42), "打开 P2P 配对", Surface.Green, canJoin, 19))
                {
                    RememberName();
                    p2pPanel = true;
                }
                break;
        }
        DrawRoomStatus(session, new Rect(footer.x, footer.y, footer.width - 234, footer.height),
            canJoin ? null : "请回主菜单创建或加入房间");
        var createStyle = lobbyTab == LobbyTab.Nearby ? Surface.Green : Surface.Neutral;
        if (Button(new Rect(footer.xMax - 220, footer.y, 220, footer.height), "创建房间", createStyle, canJoin, 23))
        {
            RememberName();
            session.LastError = "";
            session.HostRoom();
        }
    }

    private static void DrawLobbyTab(Rect rect, string text, LobbyTab tab)
    {
        bool selected = lobbyTab == tab;
        if (Button(rect, text, selected ? Surface.Header : Surface.Inset, size: 20)) lobbyTab = tab;
        if (selected) Fill(new Rect(rect.x + 19, rect.yMax - 5, rect.width - 38, 3), Moss);
    }

    private static void DrawNearbyRooms(CoopSession session, Rect area, bool canJoin)
    {
        float x = area.x + 20;
        Label(new Rect(x, area.y + 5, 300, 35), "房间", 17, Muted);
        Label(new Rect(area.xMax - 252, area.y + 5, 106, 35), "人数", 17, Muted, TextAnchor.MiddleCenter);
        Fill(new Rect(x, area.y + 41, area.width - 40, 1), new Color(1, 1, 1, .16f));
        if (session.KnownRooms.Count == 0)
        {
            Outlined(new Rect(x, area.y + 65, area.width - 40, 56), "正在寻找局域网房间", 26);
            Label(new Rect(x, area.y + 128, area.width - 40, 32),
                "已知房主地址时，可切换到「地址加入」。", 17, Muted, TextAnchor.MiddleCenter);
            return;
        }

        var view = new Rect(x, area.y + 48, area.width - 37, area.height - 58);
        float width = view.width - 15;
        roomScroll = GUI.BeginScrollView(view, roomScroll, new Rect(0, 0, width, session.KnownRooms.Count * 54));
        try
        {
            for (int index = 0; index < session.KnownRooms.Count; index++)
            {
                var room = session.KnownRooms[index];
                float y = index * 54;
                bool available = room.state == "lobby" && room.count < room.max;
                Frame(new Rect(0, y, width, 51), Surface.Stone);
                Label(new Rect(14, y + 1, width - 250, 28), Short(room.room, 22), 20, bold: true);
                Label(new Rect(14, y + 28, width - 250, 20), $"{room.ip}  ·  {room.port}", 14, Muted);
                Label(new Rect(width - 232, y, 106, 51), $"{room.count}/{room.max}", 19, Cream, TextAnchor.MiddleCenter);
                string caption = room.count >= room.max ? "满员" : available ? "加入" : "已开局";
                if (Button(new Rect(width - 115, y + 6, 105, 39), caption, Surface.Green, canJoin && available, 19))
                    Connect(session, room.ip, room.port);
            }
        }
        finally { GUI.EndScrollView(); }
    }

    private static void DrawAddressJoin(CoopSession session, Rect area, bool canJoin)
    {
        float x = area.x + 24;
        Label(new Rect(x, area.y + 18, 152, 39), "房主地址", 21, bold: true);
        directIP = Field(new Rect(x + 155, area.y + 18, area.width - 204, 39), directIP, 64);
        Label(new Rect(x, area.y + 73, 152, 39), "端口", 21, bold: true);
        directPort = Field(new Rect(x + 155, area.y + 73, 152, 39), directPort, 5);
        Label(new Rect(x, area.yMax - 58, 440, 33), "也可直接把完整邀请地址粘贴到房主地址栏。", 16, Muted);
        if (!Button(new Rect(area.xMax - 249, area.yMax - 67, 224, 42), "加入房间", Surface.Green, canJoin, 21))
            return;

        string address = directIP?.Trim();
        string port = directPort;
        int colon = address?.LastIndexOf(':') ?? -1;
        if (colon > 0 && (colon == address.IndexOf(':') || address[colon - 1] == ']'))
        {
            port = address.Substring(colon + 1);
            address = address.Substring(0, colon);
        }
        address = address?.Trim('[', ']');
        if (!string.IsNullOrWhiteSpace(address) && int.TryParse(port, out int value) && value is > 0 and <= 65535)
            Connect(session, address, value);
        else session.LastError = "请填写房主地址和有效端口（1–65535）";
    }

    private static void RememberName()
    {
        var config = CoopConfig.Current;
        if (!config.fromCommandLine) config.name = config.Profile.Name;
        CoopConfig.Save();
    }

    private static void Connect(CoopSession session, string ip, int port)
    {
        CoopConfig.Current.lastIp = ip;
        RememberName();
        session.LastError = "";
        session.JoinRoom(ip, port);
    }

    private static void DrawRoomStatus(CoopSession session, Rect rect, string hint = null)
    {
        bool error = !string.IsNullOrEmpty(session.LastError);
        Label(rect, Short(error ? session.LastError : hint ?? session.Status, 35), 16, error ? Danger : Muted);
    }

    private static void DrawRoom(CoopSession session, Rect area, Rect footer)
    {
        bool playing = session.RunActive || session.RunStarting;
        var list = new Rect(area.x, area.y, 472, area.height);
        var settings = new Rect(list.xMax + 14, area.y, area.xMax - list.xMax - 14, area.height);
        Frame(list, Surface.Inset);
        Frame(settings, Surface.Inset);
        Label(new Rect(list.x + 18, list.y + 5, 175, 37), "队伍", 23, bold: true);
        Label(new Rect(list.xMax - 123, list.y + 5, 102, 37),
            $"{session.Players.Count}/{CoopSession.MaxPlayers} 人", 17, Moss, TextAnchor.MiddleRight, true);

        for (int index = 0; index < session.Players.Count; index++)
        {
            var player = session.Players[index];
            var row = new Rect(list.x + 12, list.y + 45 + index * 38, list.width - 24, 34);
            bool mine = player == session.LocalPlayer;
            Frame(row, mine ? Surface.Header : Surface.Stone);
            Swatch(new Rect(row.x + 10, row.y + 11, 13, 13), ColorUtil.Of(index));
            Label(new Rect(row.x + 34, row.y, row.width - 142, row.height),
                Short(player.name, 13) + (mine ? "（你）" : ""), 18, bold: true);
            string state = !player.connected ? "已离线" : playing ? PlayerStatus(session, player)
                : player.host ? "房主" : player.ready ? "已准备" : "未准备";
            Label(new Rect(row.xMax - 98, row.y, 86, row.height), state, 16,
                !player.connected ? Danger : player.ready || player.host ? Moss : Muted, TextAnchor.MiddleRight);
        }

        float x = settings.x + 17, w = settings.width - 34, y = settings.y;
        Label(new Rect(x, y + 7, w, 35), "怪物增幅", 22, bold: true);
        Label(new Rect(x, y + 40, w, 21), "每多 1 名玩家", 16, Muted);
        bool canEdit = session.IsHost && !playing;
        DrawStep(new Rect(x, y + 64, w, 35), "血量", session.MonsterHpScale, canEdit,
            change => session.SetMonsterScale(session.MonsterHpScale + change, session.MonsterAtkScale));
        DrawStep(new Rect(x, y + 105, w, 35), "攻击", session.MonsterAtkScale, canEdit,
            change => session.SetMonsterScale(session.MonsterHpScale, session.MonsterAtkScale + change));

        if (session.IsHost)
        {
            Fill(new Rect(x, y + 152, w, 1), new Color(1, 1, 1, .16f));
            Label(new Rect(x, y + 155, w, 26), $"房间端口  {session.Port}", 17, Muted);
            if (Button(new Rect(x, y + 185, (w - 8) / 2, 37), "复制地址", size: 17))
            {
                var ip = Discovery.LocalUnicast().FirstOrDefault(s => !s.Contains(":") && !s.StartsWith("127.")) ?? "127.0.0.1";
                GUIUtility.systemCopyBuffer = $"{ip}:{session.Port}";
                Notify("已复制邀请地址");
            }
            if (Button(new Rect(x + (w + 8) / 2, y + 185, (w - 8) / 2, 37), "P2P 联机", size: 17))
                p2pPanel = true;
            if (!playing) DrawSavePicker(session, new Rect(x, y + 238, w, 111));
            else if (session.ActiveSaveName != null)
                Label(new Rect(x, y + 245, w, 34), "存档  " + Short(session.ActiveSaveName, 15), 17, Muted);
        }

        if (Button(new Rect(footer.x, footer.y, 134, 43), session.IsHost ? "解散房间" : "离开房间", size: 17))
            confirmLeave = true;
        DrawRoomStatus(session, new Rect(footer.x + 148, footer.y, footer.width - 382, footer.height));
        var main = new Rect(footer.xMax - 220, footer.y, 220, footer.height);
        if (session.IsHost)
        {
            if (playing)
            {
                if (Button(main, "保存本局", Surface.Green, session.RunActive, 21)) session.RequestSave();
            }
            else if (Button(main, session.AllReady ? (continueSave ? "继续游戏" : "开始新游戏") : "等待队友准备",
                Surface.Green, session.AllReady, 21))
            {
                if (continueSave) session.RequestNamedLoadSave(roomSaves[saveIndex].Id);
                else session.StartNamedRun(newSaveName);
            }
        }
        else if (!playing && session.LocalPlayer != null)
        {
            bool ready = session.LocalPlayer.ready;
            if (Button(main, ready ? "取消准备" : "准备", ready ? Surface.Gold : Surface.Green, size: 21))
                session.ToggleReady();
        }
    }

    private static void DrawSavePicker(CoopSession session, Rect area)
    {
        roomSaves ??= CoopSaveFile.ListSlots();
        var mode = new Rect(area.x + 35, area.y, area.width - 70, 39);
        Frame(mode, Surface.Header);
        Outlined(mode, continueSave ? "继续" : "新游戏", 22);
        if (continueSave && Button(new Rect(area.x, area.y, 31, 39), "‹", size: 25))
        {
            continueSave = false;
            session.LastError = "";
        }
        if (!continueSave && Button(new Rect(area.xMax - 31, area.y, 31, 39), "›",
            enabled: roomSaves.Count > 0, size: 25))
        {
            continueSave = true;
            session.LastError = "";
        }

        var row = new Rect(area.x + 35, area.y + 47, area.width - 70, 37);
        if (!continueSave)
        {
            GUI.SetNextControlName("CoopSaveName");
            newSaveName = Field(row, newSaveName, CoopSaveFile.MaxNameLength);
            if (string.IsNullOrEmpty(newSaveName) && GUI.GetNameOfFocusedControl() != "CoopSaveName")
                Label(new Rect(row.x + 12, row.y, row.width - 24, row.height), "输入保存游戏名称", 16, Ink);
            return;
        }

        if (saveIndex > 0 && Button(new Rect(area.x, row.y, 31, row.height), "‹", size: 25)) saveIndex--;
        if (saveIndex < roomSaves.Count - 1 && Button(new Rect(area.xMax - 31, row.y, 31, row.height), "›", size: 25))
            saveIndex++;
        var slot = roomSaves[saveIndex];
        Frame(row, Surface.Paper);
        Label(new Rect(row.x + 8, row.y, row.width - 16, row.height), slot.Name, 19, Ink,
            TextAnchor.MiddleCenter, bold: true, fit: true);
        Label(new Rect(area.x, row.yMax + 2, area.width, 22),
            $"{saveIndex + 1}/{roomSaves.Count}  ·  {slot.SavedAt}", 13, Muted, TextAnchor.MiddleCenter);
    }

    private static void DrawP2pPanel(CoopSession session)
    {
        Shade();
        var box = Centered(660, 390);
        PanelShell(box, session.IsHost ? "P2P 联机 · 邀请队友" : "P2P 联机 · 加入房间");
        if (Button(new Rect(box.xMax - 55, box.y + 15, 36, 34), "×", size: 22)) p2pPanel = false;
        float x = box.x + 23, w = box.width - 46, y = box.y + 74;
        var status = new Rect(x, y, w, 44);
        Frame(status, Surface.Inset);
        Label(new Rect(x + 13, y, w - 26, 44),
            Short(CoopP2p.Status ?? (session.IsHost ? "为每位队友生成一份邀请" : "请先向房主索取邀请"), 37), 18);

        var first = new Rect(x, y + 58, w, 56);
        var second = new Rect(x, y + 120, w, 56);
        var third = new Rect(x, y + 182, w, 56);
        if (session.IsHost)
        {
            if (DrawPairingStep(first, "1", "为一名队友生成邀请", "生成邀请", CoopP2p.CanInvite(session) && !CoopP2p.Pending))
                CoopP2p.Invite(session);
            if (DrawPairingStep(second, "2", "复制邀请并发给队友", "复制邀请", CoopP2p.Code != null && CoopP2p.CanApplyAnswer))
            {
                GUIUtility.systemCopyBuffer = CoopP2p.Code;
                Notify("已复制 P2P 邀请");
            }
            if (DrawPairingStep(third, "3", "收到队友应答后完成配对", "粘贴应答", CoopP2p.CanApplyAnswer))
                CoopP2p.ApplyAnswer(GUIUtility.systemCopyBuffer);
        }
        else
        {
            if (DrawPairingStep(first, "1", "复制房主发来的邀请", "粘贴邀请",
                (session.Mode == CoopMode.None || session.Reconnecting) && !CoopP2p.Pending))
                CoopP2p.Accept(session, GUIUtility.systemCopyBuffer);
            if (DrawPairingStep(second, "2", "复制应答并发回房主", "复制应答", CoopP2p.Code != null))
            {
                GUIUtility.systemCopyBuffer = CoopP2p.Code;
                Notify("已复制 P2P 应答");
            }
            Label(new Rect(third.x + 42, third.y, third.width - 60, third.height), "房主粘贴应答后会自动加入。", 17, Muted);
        }
        if (Button(new Rect(x, box.yMax - 56, 155, 37), "取消配对", enabled: CoopP2p.Pending)) CoopP2p.Cancel();
        if (Button(new Rect(x + w - 131, box.yMax - 56, 131, 37), "返回")) p2pPanel = false;
    }

    private static bool DrawPairingStep(Rect row, string order, string label, string action, bool enabled)
    {
        Frame(row, Surface.Inset);
        Outlined(new Rect(row.x + 8, row.y, 36, row.height), order, 23, enabled ? Moss : Muted);
        Label(new Rect(row.x + 51, row.y, row.width - 237, row.height), label, 19);
        return Button(new Rect(row.xMax - 170, row.y + 8, 160, 40), action, Surface.Green, enabled, 18);
    }

    private static void DrawStep(Rect box, string caption, float value, bool canEdit, System.Action<float> onChange)
    {
        Label(new Rect(box.x, box.y, 68, box.height), caption, 19);
        Label(new Rect(box.xMax - 138, box.y, 91, box.height),
            $"+{Mathf.RoundToInt(value * 100)}%", 20, Cream, TextAnchor.MiddleCenter, true);
        if (!canEdit) return;
        if (Button(new Rect(box.xMax - 181, box.y, 38, box.height), "−", size: 22)) onChange(-.05f);
        if (Button(new Rect(box.xMax - 39, box.y, 38, box.height), "+", size: 22)) onChange(.05f);
    }

    private static void DrawConfirmation(CoopSession session)
    {
        Shade();
        var box = Centered(510, 211);
        bool leaving = confirmLeave;
        bool host = session.IsHost;
        var title = leaving ? host ? "解散房间？" : "离开房间？" : "继续联机存档？";
        PanelShell(box, title);
        string message = leaving
            ? host ? "队友会断开连接。" : "你将退出当前联机房间。"
            : $"存档有 {session.PendingLoad?.players?.Count ?? 0} 人，离线玩家将保留席位。";
        Label(new Rect(box.x + 24, box.y + 75, box.width - 48, 50), message, 19);
        if (Button(new Rect(box.x + 24, box.yMax - 69, 128, 43), "取消"))
        {
            confirmLeave = false;
            if (!leaving) session.CancelPendingLoad();
        }
        if (Button(new Rect(box.xMax - 153, box.yMax - 69, 129, 43), "确认", Surface.Gold, size: 19))
        {
            confirmLeave = false;
            if (leaving)
            {
                if (!session.DeferHostExit(session.LeaveRoom)) session.LeaveRoom();
                session.Discovery.StartListener();
            }
            else session.ConfirmPendingLoad();
        }
    }
}
