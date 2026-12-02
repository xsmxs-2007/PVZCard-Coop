using System.Linq;
using Game;
using UnityEngine;
using static PVZCard.Coop.CoopSkin;

namespace PVZCard.Coop;

public static partial class CoopUI
{
    private static string playerName;
    private static string directIP;
    private static string directPort = "47778";
    private static Vector2 roomScroll;
    private static bool confirmLeave;
    private static bool p2pPanel;

    internal static void CloseP2pPanel() => p2pPanel = false;

    private static void DrawLobby(CoopSession session)
    {
        Shade();
        var original = GUI.enabled;
        var showConfirmation = confirmLeave || session.HasPendingLoad;
        try
        {
            GUI.enabled = original && !showConfirmation && !session.Reconnecting && !session.RunOverVisible;
            var window = Lobby.Draw(Centered(836, 550), "联机大厅", 836, 836, false, out _);
            if (Button(new Rect(window.xMax - 54, window.y + 12, 41, 34), "×")) LobbyOpen = false;

            var left = new Rect(window.x + 18, window.y + 72, 505, 402);
            var right = new Rect(left.xMax + 13, left.y, 282, left.height);
            if (session.Mode == CoopMode.None)
                DrawBrowser(session, left, right);
            else
                DrawRoom(session, left, right);

            var status = new Rect(window.x + 18, window.yMax - 59, 800, 41);
            Frame(status, Surface.Inset);
            bool error = !string.IsNullOrEmpty(session.LastError);
            var message = error ? session.LastError : session.Status;
            Label(new Rect(status.x + 12, status.y, status.width - 94, status.height),
                Short(message, 47), 15, error ? Danger : Cream);
            Label(new Rect(status.xMax - 72, status.y, 61, status.height),
                "F8 关闭", 13, Muted, TextAnchor.MiddleRight);
        }
        finally { GUI.enabled = original; }
        if (showConfirmation) DrawConfirmation(session);
    }

    private static void DrawBrowser(CoopSession session, Rect list, Rect actions)
    {
        Frame(list, Surface.Inset);
        Frame(actions, Surface.Paper);
        Label(new Rect(list.x + 16, list.y + 5, 160, 36), "附近的房间", 21, bold: true);
        Label(new Rect(list.xMax - 153, list.y + 7, 132, 32),
            $"{session.KnownRooms.Count} 个房间", 15, Muted, TextAnchor.MiddleRight);
        bool canJoin = SceneSwitcher.Instance == null || SceneSwitcher.Instance.CurrentSceneType == SceneType.Start;
        if (session.KnownRooms.Count == 0)
        {
            Label(new Rect(list.x + 18, list.y + 112, list.width - 36, 38),
                "正在寻找局域网房间", 21, Cream, TextAnchor.MiddleCenter, true);
            Label(new Rect(list.x + 20, list.y + 150, list.width - 40, 34),
                "搜索不到时，可以填写房主地址直接连接。", 16, Muted, TextAnchor.MiddleCenter);
        }
        else
        {
            var view = new Rect(list.x + 11, list.y + 48, list.width - 22, list.height - 59);
            float rowWidth = view.width - 17;
            roomScroll = GUI.BeginScrollView(view, roomScroll,
                new Rect(0, 0, rowWidth, session.KnownRooms.Count * 62));
            try
            {
                for (int index = 0; index < session.KnownRooms.Count; index++)
                {
                    var room = session.KnownRooms[index];
                    float y = index * 62;
                    var card = new Rect(0, y, rowWidth, 55);
                    Frame(card, Surface.Neutral);
                    Label(new Rect(13, y + 3, rowWidth - 152, 26), Short(room.room, 18), 17, bold: true);
                    Label(new Rect(13, y + 27, rowWidth - 152, 22),
                        $"{room.ip} : {room.port}   ·   {room.count}/{room.max}", 14, Muted);
                    bool available = room.state == "lobby" && room.count < room.max;
                    string caption = room.count >= room.max ? "满员" : available ? "加入" : "已开局";
                    if (Button(new Rect(rowWidth - 98, y + 8, 88, 38), caption, Surface.Green, canJoin && available))
                        Connect(session, room.ip, room.port);
                }
            }
            finally { GUI.EndScrollView(); }
        }

        float x = actions.x + 14, yTop = actions.y + 10, w = actions.width - 28;
        Label(new Rect(x, yTop, w, 28), "你的名字", 17, Ink, bold: true);
        playerName = Field(new Rect(x, yTop + 32, w, 38), playerName, 16);
        if (Button(new Rect(x, yTop + 84, w, 47), "创建房间", Surface.Green, canJoin, 20))
        {
            RememberName();
            session.LastError = "";
            session.HostRoom();
        }
        Fill(new Rect(x + 4, yTop + 149, w - 8, 1), new Color(.35f, .3f, .18f, .40f));
        Label(new Rect(x, yTop + 159, w, 31), "直接连接", 20, Ink, bold: true);
        Label(new Rect(x, yTop + 193, 165, 24), "房主 IP", 15, Ink);
        Label(new Rect(x + 185, yTop + 193, 64, 24), "端口", 15, Ink);
        directIP = Field(new Rect(x, yTop + 220, 176, 38), directIP, 64);
        directPort = Field(new Rect(x + 183, yTop + 220, w - 183, 38), directPort, 5);
        if (Button(new Rect(x, yTop + 269, w, 43), "加入房间", Surface.Green, canJoin))
        {
            string address = directIP?.Trim();
            string port = directPort;
            int colon = address?.LastIndexOf(':') ?? -1;
            if (colon > 0 && (colon == address.IndexOf(':') || address[colon - 1] == ']'))
            {
                port = address.Substring(colon + 1);
                address = address.Substring(0, colon).Trim('[', ']');
            }
            if (!string.IsNullOrWhiteSpace(address) && int.TryParse(port, out int value) && value is > 0 and <= 65535)
                Connect(session, address, value);
            else session.LastError = "请填写房主地址和有效端口（1–65535）";
        }
        if (canJoin && Button(new Rect(x, yTop + 325, w, 36), "P2P 加入", Surface.Gold))
        {
            RememberName();
            p2pPanel = true;
        }
        if (!canJoin) Label(new Rect(x, yTop + 324, w, 31), "请回主菜单建房或加入。", 14, Ink);
    }

    private static void RememberName()
    {
        var name = string.IsNullOrWhiteSpace(playerName) ? "玩家" : playerName.Trim();
        CoopConfig.Current.name = name;
        CoopConfig.Save();
    }

    private static void Connect(CoopSession session, string ip, int port)
    {
        CoopConfig.Current.lastIp = ip;
        RememberName();
        session.LastError = "";
        session.JoinRoom(ip, port);
    }

    private static void DrawRoom(CoopSession session, Rect panel, Rect side)
    {
        var playing = session.RunActive || session.RunStarting;
        Frame(panel, Surface.Inset);
        Label(new Rect(panel.x + 16, panel.y + 5, 400, 36), Short(session.RoomName, 19), 21, bold: true);
        Label(new Rect(panel.xMax - 96, panel.y + 6, 74, 32),
            $"{session.Players.Count}/{CoopSession.MaxPlayers} 人", 16, Moss, TextAnchor.MiddleRight, true);

        for (int index = 0; index < CoopSession.MaxPlayers; index++)
        {
            var card = new Rect(panel.x + 12 + index % 2 * 242, panel.y + 48 + index / 2 * 81, 236, 74);
            if (index >= session.Players.Count)
            {
                Frame(card, Surface.Stone);
                Label(new Rect(card.x + 16, card.y + 5, card.width - 30, 64), "空位", 16, Muted);
                continue;
            }
            var player = session.Players[index];
            Frame(card, Surface.Paper);
            Swatch(new Rect(card.x + 12, card.y + 14, 17, 17), ColorUtil.Of(index));
            string name = Short(player.name, 8) + (player == session.LocalPlayer ? "（你）" : "");
            Label(new Rect(card.x + 37, card.y + 6, card.width - 48, 32), name, 17, Ink, bold: true);
            string status = !player.connected ? "已离线" : playing ? PlayerStatus(session, player)
                : player.host ? "房主" : player.ready ? "已准备" : "未准备";
            Label(new Rect(card.x + 37, card.y + 39, card.width - 50, 25), status, 15, Ink);
        }

        Frame(side, Surface.Paper);
        float x = side.x + 14, y = side.y + 11, w = side.width - 28;
        Label(new Rect(x, y, w, 29), "怪物增幅", 20, Ink, bold: true);
        Label(new Rect(x, y + 31, w, 22), "每多 1 名玩家", 15, Ink);
        bool canEdit = session.IsHost && !playing;
        DrawStep(new Rect(x, y + 60, w, 30), "血量", session.MonsterHpScale, canEdit,
            change => session.SetMonsterScale(session.MonsterHpScale + change, session.MonsterAtkScale));
        DrawStep(new Rect(x, y + 97, w, 30), "攻击", session.MonsterAtkScale, canEdit,
            change => session.SetMonsterScale(session.MonsterHpScale, session.MonsterAtkScale + change));

        if (session.IsHost)
        {
            Label(new Rect(x, y + 139, w, 24), $"房间端口  {session.Port}", 15, Ink);
            if (Button(new Rect(x, y + 168, 123, 35), "复制地址"))
            {
                var ip = Discovery.LocalUnicast().FirstOrDefault(s => !s.Contains(":") && !s.StartsWith("127.")) ?? "127.0.0.1";
                GUIUtility.systemCopyBuffer = $"{ip}:{session.Port}";
                Notify("已复制邀请地址  " + GUIUtility.systemCopyBuffer);
            }
            if (Button(new Rect(x + 130, y + 168, w - 130, 35), "P2P 联机", Surface.Gold))
                p2pPanel = true;
            if (playing)
            {
                if (Button(new Rect(x, y + 220, w, 46), "保存本局", Surface.Green, session.RunActive))
                    session.RequestSave();
            }
            else
            {
                if (Button(new Rect(x, y + 220, w, 46), session.AllReady ? "开始游戏" : "等待队友准备",
                    Surface.Green, session.AllReady, 19))
                    session.RequestStartRun();
                if (CoopSaveFile.Exists && Button(new Rect(x, y + 277, w, 40), "继续联机存档", Surface.Gold, session.AllReady))
                    session.RequestLoadSave();
            }
        }
        else if (!playing && session.LocalPlayer != null &&
            Button(new Rect(x, y + 220, w, 46), session.LocalPlayer.ready ? "取消准备" : "准备",
                session.LocalPlayer.ready ? Surface.Gold : Surface.Green, size: 20))
        {
            session.ToggleReady();
        }
        if (Button(new Rect(x, side.yMax - 54, w, 39), session.IsHost ? "解散房间" : "离开房间"))
            confirmLeave = true;
    }

    private static void DrawP2pPanel(CoopSession session)
    {
        Shade();
        var box = Centered(618, 330);
        PanelShell(box, "P2P 联机");
        if (Button(new Rect(box.xMax - 58, box.y + 12, 43, 34), "×")) p2pPanel = false;
        var status = new Rect(box.x + 22, box.y + 69, box.width - 44, 45);
        Frame(status, Surface.Inset);
        Label(new Rect(status.x + 12, status.y, status.width - 24, status.height),
            Short(CoopP2p.Status ?? (session.IsHost ? "为每位队友生成一份邀请" : "请先向房主索取邀请"), 36), 16);
        if (session.IsHost)
        {
            Label(new Rect(status.x, box.y + 130, status.width, 30),
                "生成邀请并发给队友，收到应答后粘贴完成配对。", 16, Cream);
            if (Button(new Rect(status.x, box.y + 179, 168, 42), "生成邀请",
                Surface.Green, CoopP2p.CanInvite(session) && !CoopP2p.Pending))
                CoopP2p.Invite(session);
            if (Button(new Rect(status.x + 201, box.y + 179, 168, 42), "复制邀请",
                Surface.Gold, CoopP2p.Code != null))
                GUIUtility.systemCopyBuffer = CoopP2p.Code;
            if (Button(new Rect(status.xMax - 168, box.y + 179, 168, 42), "粘贴队友应答",
                Surface.Green, CoopP2p.CanApplyAnswer))
                CoopP2p.ApplyAnswer(GUIUtility.systemCopyBuffer);
        }
        else
        {
            Label(new Rect(status.x, box.y + 130, status.width, 30),
                "粘贴房主邀请，复制应答并发回房主。", 16, Cream);
            if (Button(new Rect(status.x, box.y + 179, 250, 42), "粘贴房主邀请",
                Surface.Green, (session.Mode == CoopMode.None || session.Reconnecting) && !CoopP2p.Pending))
                CoopP2p.Accept(session, GUIUtility.systemCopyBuffer);
            if (Button(new Rect(status.xMax - 250, box.y + 179, 250, 42), "复制应答",
                Surface.Gold, CoopP2p.Code != null))
                GUIUtility.systemCopyBuffer = CoopP2p.Code;
        }
        if (Button(new Rect(status.x, box.yMax - 63, 168, 39), "取消配对", enabled: CoopP2p.Pending))
            CoopP2p.Cancel();
        if (Button(new Rect(status.xMax - 168, box.yMax - 63, 168, 39), "返回")) p2pPanel = false;
    }

    private static void DrawStep(Rect box, string caption, float value, bool canEdit, System.Action<float> onChange)
    {
        Label(new Rect(box.x, box.y, 56, 30), caption, 17, Ink);
        Label(new Rect(box.x + 89, box.y, 88, 30), $"+{Mathf.RoundToInt(value * 100)}%",
            18, Ink, TextAnchor.MiddleCenter, true);
        if (!canEdit) return;
        if (Button(new Rect(box.x + 56, box.y, 32, 30), "−")) onChange(-.05f);
        if (Button(new Rect(box.x + 179, box.y, 32, 30), "+")) onChange(.05f);
    }

    private static void DrawConfirmation(CoopSession session)
    {
        Shade();
        var box = Centered(496, 192);
        bool leaving = confirmLeave;
        bool host = session.IsHost;
        var title = leaving ? host ? "解散房间？" : "离开房间？" : "继续联机存档？";
        PanelShell(box, title);
        string message = leaving
            ? host ? "房间内的队友会断开连接。" : "你将退出当前联机房间。"
            : $"存档有 {session.PendingLoad?.players?.Count ?? 0} 人，离线玩家将保留席位。";
        Label(new Rect(box.x + 22, box.y + 66, box.width - 44, 42), message, 17);
        if (Button(new Rect(box.xMax - 258, box.yMax - 57, 110, 39), "取消"))
        {
            confirmLeave = false;
            if (!leaving) session.CancelPendingLoad();
        }
        if (Button(new Rect(box.xMax - 133, box.yMax - 57, 110, 39), "确认", Surface.Gold))
        {
            confirmLeave = false;
            if (leaving)
            {
                session.LeaveRoom();
                session.Discovery.StartListener();
            }
            else session.ConfirmPendingLoad();
        }
    }
}
