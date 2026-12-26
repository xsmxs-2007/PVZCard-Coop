using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using Game.Cards;
using Game.ITEM;
using Game.Scene.OverWorld;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using static PVZCard.Coop.CoopSkin;

namespace PVZCard.Coop;

public static partial class CoopUI
{
    private static readonly System.Reflection.FieldInfo NodeFrame = AccessTools.Field(typeof(MapNodeEntity), "meshRenderer");
    private static readonly System.Reflection.FieldInfo ButtonRestScale = AccessTools.Field(typeof(ButtonScale), "baseScale");
    private static readonly Dictionary<(int Layer, int Node), Renderer> VoteNodes = new();
    private static readonly List<(string Name, Color Color, float Width)> voteNames = new(CoopSession.MaxPlayers);
    private static readonly List<(int Start, int End, float Width)> voteRows = new(CoopSession.MaxPlayers);
    private static float refreshMapAt;
    private static TMP_Text mapCaption;
    private static RectTransform mapSettingsButton;
    private static Vector3 mapSettingsRestScale;
    private static float nextToolbarLookup;
    private static string requestedDeck;
    private static string requestedDeckName;
    private static float deckDeadline;
    private static UICardDisplayManager coopDeck;
    private static bool requestedRelics;

    private static void Swatch(Rect marker, Color color)
    {
        Fill(marker, Dark);
        Fill(new Rect(marker.x + 2, marker.y + 2, marker.width - 4, marker.height - 4), color);
        Fill(new Rect(marker.x + 3, marker.y + 3, marker.width - 6, 2), new Color(1, 1, 1, .32f));
    }

    private static string PlayerStatus(CoopSession session, PlayerState player)
    {
        if (!player.connected) return "离线";
        if (player.dead) return "阵亡";
        if (session.InBattle && player.won && player.battleId == session.CurrentBattleId) return "等待结算";
        if (session.InBattle && (session.ReadyIds.Contains(player.id) ||
            (player == session.LocalPlayer && session.LocalReady))) return "已结束";
        if (!session.InBattle && player.voteNode >= 0) return "已投票";
        return "";
    }

    private static void DrawTeam(CoopSession session, bool canReturnFromSpectating)
    {
        if (session.Players.Count == 0) return;
        var localPlayer = session.LocalPlayer;
        bool spectating = CoopSpectator.Visible;
        var box = Team.Draw(new Rect(15, 199, 256, session.Players.Count * 62 + 57),
            "联机队伍", 223, 363, true, out var previous);
        try
        {
            if (box.width <= 0) return;
            for (int index = 0; index < session.Players.Count; index++)
            {
                var player = session.Players[index];
                var card = new Rect(box.x + 8, box.y + 43 + index * 62, box.width - 16, 59);
                bool selected = spectating ? player.id == CoopSpectator.Target : player == localPlayer;
                Frame(card, selected ? Surface.Header : Surface.Inset);
                if (selected) Fill(new Rect(card.x + 4, card.y + 8, 2, card.height - 16), ColorUtil.Of(index));
                Swatch(new Rect(card.x + 10, card.y + 8, 12, 12), ColorUtil.Of(index));
                var state = PlayerStatus(session, player);
                float nameWidth = card.width - (string.IsNullOrEmpty(state) ? 40 : 92);
                Outlined(new Rect(card.x + 29, card.y, nameWidth, 25),
                    Short(player.name, Mathf.Max(3, Mathf.FloorToInt(nameWidth / 16))), 16, align: TextAnchor.MiddleLeft);
                if (!string.IsNullOrEmpty(state))
                    Label(new Rect(card.xMax - 58, card.y, 50, 25), state, 12,
                        player.dead || !player.connected ? Danger : Moss, TextAnchor.MiddleRight);
                string san = player.maxSan > 0 ? $"{Mathf.Max(0, player.san)}/{player.maxSan}" : "—";
                Label(new Rect(card.x + 10, card.y + 25, 104, 13), $"SAN {san}", 13,
                    player.dead || (player.maxSan > 0 && player.san <= 5) ? Danger : Muted);
                Label(new Rect(card.x + 125, card.y + 25, 97, 13), $"金币 {player.money}", 13, Coin, TextAnchor.MiddleRight);
                float y = card.y + 39;
                if (Button(new Rect(card.x + 8, y, 70, 18), "卡组", Surface.Neutral, player.connected, 13))
                    RequestDeck(session, player);
                if (Button(new Rect(card.x + 85, y, 70, 18), "遗物", Surface.Neutral, player.connected, 13))
                    RequestInspection(session, player, true);
                var action = new Rect(card.x + 162, y, 70, 18);
                if (!session.InBattle && player == localPlayer && TeamPlay.Enabled(TeamPlay.Relics))
                {
                    bool vote = TeamPlay.State.voting;
                    if (Button(action, vote ? "投票" : "团队遗物", vote ? Surface.Gold : Surface.Green, size: 13))
                    {
                        if (vote) TeamMenu.OpenVote();
                        else TeamMenu.ShowRelics();
                    }
                }
                else if (!session.InBattle && player != localPlayer && TeamPlay.Enabled(TeamPlay.Trade))
                {
                    if (Button(action, "交易", Surface.Green, player.connected && !TeamPlay.BlocksMap, 13))
                        TeamPlay.Send("invite", player.id);
                }
                else if (spectating && player == localPlayer)
                {
                    bool enabled = GUI.enabled;
                    GUI.enabled = canReturnFromSpectating;
                    try
                    {
                        if (Button(action, "返回", Surface.Gold, size: 13)) CoopSpectator.Close();
                    }
                    finally { GUI.enabled = enabled; }
                }
                else if (session.InBattle && session.LocalScene == SceneType.Battle && player != localPlayer)
                {
                    bool watch = CoopSpectator.CanWatch(session, player);
                    if (session.LocalDead && TeamPlay.Enabled(TeamPlay.Ghost))
                    {
                        action.width = 33;
                        if (Button(new Rect(action.x + 36, y, 34, 18), "支援", Surface.Gold,
                            player.connected && !player.dead && !player.won && player.inBattle, 12))
                            TeamMenu.Support(player.id);
                    }
                    if (Button(action, "观战", Surface.Green, watch, 12)) CoopSpectator.Open(session, player);
                }
            }
        }
        finally { GUI.matrix = previous; }
    }

    private static void DrawBattleReport(CoopSession session)
    {
        var box = Report.Draw(new Rect(Width - 260, 188, 245, session.Players.Count * 24 + 141),
            "战斗统计", 213, 364, true, out var previous);
        try
        {
            if (box.width <= 0) return;
            int hp = SharedEnemies.CurrentHp(), maxHp = SharedEnemies.BattleMaxHp;
            var area = new Rect(box.x + 11, box.y + 45, box.width - 22, 50);
            Frame(area, Surface.Inset);
            Label(new Rect(area.x + 8, area.y + 2, 94, 25), "敌方剩余血量", 14, Muted, bold: true);
            Label(new Rect(area.x + 104, area.y + 2, area.width - 112, 25),
                maxHp <= 0 ? "—" : $"{hp} / {maxHp}", 16, Cream, TextAnchor.MiddleRight, true);
            Meter(new Rect(area.x + 7, area.y + 28, area.width - 14, 16),
                maxHp > 0 ? (float)hp / maxHp : 0, new Color32(234, 104, 108, 255));

            var ranking = session.Players.OrderByDescending(player => player.damage);
            Label(new Rect(area.x, area.yMax + 3, area.width, 25), "本场伤害排行", 15, Cream, bold: true);
            int rank = 0;
            foreach (var player in ranking)
            {
                float y = area.yMax + 30 + rank * 24;
                Frame(new Rect(area.x, y, area.width, 22), Surface.Inset);
                Label(new Rect(area.x + 6, y, 23, 22), $"{++rank}", 14, rank == 1 ? Coin : Muted);
                Swatch(new Rect(area.x + 25, y + 5, 12, 12), ColorUtil.Of(session.Players.IndexOf(player)));
                Label(new Rect(area.x + 43, y, area.width - 114, 22), Short(player.name, 6), 14);
                Label(new Rect(area.xMax - 68, y, 60, 22), player.damage.ToString(), 14, Cream, TextAnchor.MiddleRight, true);
            }
        }
        finally { GUI.matrix = previous; }
    }

    private static void DrawSpectatorStatus(CoopSession session)
    {
        if (Event.current.type != EventType.Repaint || CoopSpectator.Current is not { } view) return;
        var strip = new Rect((Width - 320) / 2, 12, 320, 36);
        string name = session.Players.Find(player => player.id == CoopSpectator.Target)?.name;
        CapturePointer(strip);
        Frame(strip, Surface.Inset);
        Label(strip, $"观战 · {Short(name, 12)} · 第 {view.turn + 1} 回合", 17, Cream, TextAnchor.MiddleCenter);
    }

    private static void DrawTurnStatus(CoopSession session)
    {
        int active = 0, ready = 0;
        foreach (var player in session.Players)
        {
            if (!player.connected || player.dead || player.won) continue;
            active++;
            if (session.ReadyIds.Contains(player.id) || (player == session.LocalPlayer && session.LocalReady))
                ready++;
        }
        string status = session.LocalDead && TeamPlay.Enabled(TeamPlay.Ghost) ? $"幽灵能量 {TeamPlay.Energy}/6 · 点击队友支援"
            : session.LocalDead ? "已阵亡 · 等待队友过关后复活"
            : session.LocalWon ? "等待全队结算"
            : session.Executing ? "僵尸回合"
            : session.CfgSyncTurn ? $"第 {session.LocalTurn + 1} 回合  ·  已结束 {ready}/{active}"
            : $"第 {session.LocalTurn + 1} 回合";
        var strip = new Rect((Width - 310) / 2, 12, 310, 35);
        Frame(strip, Surface.Inset);
        Outlined(strip, status, 18, session.LocalDead ? Danger : Cream);
        if ((session.IsClient || session.IsHost) && !session.Reconnecting && !session.LocalDead && !session.LocalWon)
        {
            var sync = new Rect(strip.center.x - 90, strip.yMax + 4, 180, 30);
            CapturePointer(sync);
            if (Button(sync, "立即同步", size: 14)) session.RequestResync();
        }
    }

    private static void RequestDeck(CoopSession session, PlayerState player) => RequestInspection(session, player, false);

    private static void RequestInspection(CoopSession session, PlayerState player, bool relics)
    {
        if (requestedDeck != null || NativeModalOpen) return;
        requestedDeck = player.id;
        requestedDeckName = player.name;
        requestedRelics = relics;
        deckDeadline = Time.unscaledTime + 6;
        if (player.id == CoopConfig.Current.id)
        {
            if (relics)
            {
                OpenNativeRelics(CoopSession.LocalRelics());
                return;
            }
            var inventory = BaseMonoManager<RogueManager>.Instance?.player?.data?.inventoryData;
            OpenNativeDeck(inventory?.Where(card => card != null).Select(card => card.ShallowClone()));
            return;
        }
        Notify($"正在读取{player.name}的{(relics ? "遗物" : "卡组")}…");
        session.RequestDeck(player.id, relics);
    }

    internal static void OpenDeckWindow(string id, List<string> cards, JToken details, JToken relics = null)
    {
        if (requestedDeck == null || id != requestedDeck) return;
        if (NativeModalOpen || CoopSpectator.Visible || !CoopSession.I.RunActive)
        {
            requestedDeck = null;
            return;
        }
        if (requestedRelics)
        {
            if (relics is JArray items) OpenNativeRelics(items.ToObject<List<ItemType>>());
            else
            {
                requestedDeck = null;
                Notify("该队友的版本暂不支持查看遗物");
            }
            return;
        }
        List<CardData> data = null;
        if (details is JArray snapshots)
        {
            try
            {
                data = snapshots.ToObject<List<CardData>>();
                foreach (var card in data)
                    if (card != null) card.CustomArtPngData = null;
            }
            catch (Exception ex)
            {
                Log.Error("deck snapshot: " + ex.Message);
                data = null;
            }
        }
        if (data == null)
        {
            data = new List<CardData>();
            foreach (string entry in cards ?? Enumerable.Empty<string>())
            {
                int separator = entry?.LastIndexOf('|') ?? -1;
                if (separator >= 0 && int.TryParse(entry.Substring(separator + 1), out int type) &&
                    ConfigLoader.CardConfigsDic.TryGetValue((CardType)type, out var config))
                    data.Add(new CardData(config));
            }
        }
        OpenNativeDeck(data);
    }

    public static void CloseDeckWindow()
    {
        requestedDeck = null;
        if (coopDeck != null && coopDeck.IsVisible) coopDeck.Exit();
        coopDeck = null;
    }

    private static void OpenNativeDeck(IEnumerable<CardData> data)
    {
        requestedDeck = null;
        var panel = SingletonBasePanel<UICardDisplayManager>.Instance;
        if (!panel)
        {
            Notify("暂时无法打开卡组");
            return;
        }
        var deck = new List<Card>();
        foreach (var card in data ?? Enumerable.Empty<CardData>())
        {
            if (card != null && ConfigLoader.CardConfigsDic.ContainsKey(card.CardType))
                deck.Add(CardFactory.CreateCard(card));
        }
        string owner = (requestedDeckName ?? "玩家").Replace('<', '＜').Replace('>', '＞');
        panel.Display(deck, UICardDisplayManager.SortType.Default, null, null, $"{owner}的卡组 · {deck.Count} 张");
        coopDeck = panel;
        noticeEnds = 0;
        SyncBlockers();
    }

    private static void OpenNativeRelics(List<ItemType> items)
    {
        requestedDeck = null;
        var panel = SingletonBasePanel<UICardDisplayManager>.Instance;
        if (!panel)
        {
            Notify("暂时无法打开遗物");
            return;
        }
        items.RemoveAll(item => !ConfigLoader.ItemConfigsDic.ContainsKey(item));
        string owner = (requestedDeckName ?? "玩家").Replace('<', '＜').Replace('>', '＞');
        panel.DisplayRelics(items, UICardDisplayManager.SortType.Default,
            items.Count == 0 ? $"{owner}暂无遗物" : $"{owner}的遗物 · {items.Count} 件");
        coopDeck = panel;
        noticeEnds = 0;
        SyncBlockers();
    }

    private static void DrawConnectionStatus(CoopSession session)
    {
        Shade();
        bool repairingP2p = session.Reconnecting && session.UsingP2p;
        var box = Centered(488, repairingP2p ? 204 : 152);
        PanelShell(box, session.Reconnecting ? "与房主断开" : session.RunOverText);
        Label(new Rect(box.x + 18, box.y + 65, box.width - 36, 60), session.Reconnecting
            ? $"正在自动重连 · 第 {Mathf.Max(1, session.ReconnectAttempts)} 次" : "正在返回主菜单…",
            17, session.Reconnecting ? Coin : Cream, TextAnchor.MiddleCenter);
        if (repairingP2p && Button(new Rect(box.center.x - 90, box.yMax - 54, 180, 38), "重新配对"))
            p2pPanel = true;
    }

    private static void DrawMapTools(CoopSession session)
    {
        var panel = MapToolbarRect();
        CapturePointer(panel);
        if (CoopPaint.Enabled)
        {
            ToggleTool(new Rect(panel.x, panel.y, 99, panel.height), "画笔", CoopPaint.Tool.Pen);
            ToggleTool(new Rect(panel.x + 105, panel.y, 99, panel.height), "橡皮", CoopPaint.Tool.Eraser);
            if (Button(new Rect(panel.x + 210, panel.y, 99, panel.height), "清空", Surface.MapTool,
                CoopPaint.StrokeCount > 0, 23))
                CoopPaint.ClearAll(true);
        }
        int voters = 0, online = 0;
        foreach (var player in session.Players)
        {
            if (!player.connected) continue;
            online++;
            if (player.voteLayer >= 0) voters++;
        }
        var tally = new Rect(panel.xMax - 135, panel.y + 4, 135, panel.height - 8);
        Frame(tally, Surface.Inset);
        Outlined(tally, $"投票 {voters}/{online}", 19);
    }

    private static Rect MapToolbarRect()
    {
        float width = CoopPaint.Enabled ? 451 : 135;
        if (!mapSettingsButton && Time.unscaledTime >= nextToolbarLookup)
        {
            nextToolbarLookup = Time.unscaledTime + .5f;
            mapSettingsButton = GameObject.Find("UI_TestPanel/Setting")?.GetComponent<RectTransform>();
            if (mapSettingsButton)
            {
                var animation = mapSettingsButton.GetComponent<ButtonScale>();
                mapSettingsRestScale = animation && ButtonRestScale?.GetValue(animation) is Vector3 restScale
                    ? restScale : mapSettingsButton.localScale;
                UseMapButton(mapSettingsButton.GetComponent<UnityEngine.UI.Image>()?.sprite);
                UseGameFont(mapSettingsButton.GetComponentInChildren<TMP_Text>());
            }
        }
        if (!mapSettingsButton) return new Rect((Width - width) / 2, 5, width, 46);
        var canvas = mapSettingsButton.GetComponentInParent<Canvas>();
        var camera = canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        // Keep the live layout and canvas scale while excluding the settings button's hover animation.
        var layout = Matrix4x4.TRS(mapSettingsButton.localPosition, mapSettingsButton.localRotation, mapSettingsRestScale);
        if (mapSettingsButton.parent) layout = mapSettingsButton.parent.localToWorldMatrix * layout;
        var native = mapSettingsButton.rect;
        var top = RectTransformUtility.WorldToScreenPoint(camera, layout.MultiplyPoint3x4(new Vector3(native.xMax, native.yMax)));
        var bottom = RectTransformUtility.WorldToScreenPoint(camera, layout.MultiplyPoint3x4(new Vector3(native.xMax, native.yMin)));
        var x = Mathf.Min(top.x / scale + 6, Width - width - 4);
        return new Rect(x, (Screen.height - top.y) / scale, width, (top.y - bottom.y) / scale);
    }

    private static void ToggleTool(Rect rect, string text, CoopPaint.Tool tool)
    {
        var selected = CoopPaint.Current == tool;
        if (Button(rect, text, selected ? Surface.MapSelected : Surface.MapTool, size: 23))
            CoopPaint.Current = selected ? CoopPaint.Tool.None : tool;
    }

    public static void SyncVoteLabels()
    {
        var session = CoopSession.I;
        if (!session.RunActive || session.LocalScene != SceneType.OverWorld)
        {
            if (VoteNodes.Count > 0) ClearVoteLabels();
            return;
        }
        if (Time.unscaledTime < refreshMapAt) return;
        refreshMapAt = Time.unscaledTime + .35f;
        var layers = BaseMonoManager<RogueManager>.Instance?.mapManager?.GetMap()?.GetLayerList();
        VoteNodes.Clear();
        if (layers == null) return;
        var entities = UnityEngine.Object.FindObjectsByType<MapNodeEntity>(FindObjectsSortMode.None);
        if (!mapCaption && entities.Length > 0)
        {
            mapCaption = entities[0].GetComponentInChildren<TMP_Text>(true);
            UseGameFont(mapCaption);
        }
        foreach (var entity in entities)
        {
            var node = entity.GetMapNode();
            if (node == null || !node.IsSelectable || node.IsVisited) continue;
            var frame = NodeFrame?.GetValue(entity) as Renderer;
            if (!frame) frame = entity.GetComponentInChildren<SpriteRenderer>();
            if (frame) VoteNodes[(layers.IndexOf(node.Layer), node.NodeIndex)] = frame;
        }
    }

    public static void ClearVoteLabels()
    {
        VoteNodes.Clear();
        mapCaption = null;
        refreshMapAt = 0;
    }

    private static void DrawVoteMarkers()
    {
        if (Event.current.type != EventType.Repaint) return;
        var cam = Camera.main;
        if (cam == null) return;
        var session = CoopSession.I;
        foreach (var pair in VoteNodes)
        {
            var frame = pair.Value;
            if (!frame || !frame.isVisible) continue;
            var node = ProjectNodeFrame(cam, frame);
            if (node.height <= 0 || !node.Overlaps(new Rect(0, 0, Width, Height))) continue;
            int fontSize = Mathf.Clamp(Mathf.RoundToInt(node.height * .44f), 13, 36);
            float gap = fontSize * .39f, rowHeight = fontSize * 1.36f;
            float available = Width - 8, rowWidth = 0, groupWidth = 0;
            int start = 0;
            voteNames.Clear();
            voteRows.Clear();
            for (int index = 0; index < session.Players.Count; index++)
            {
                var player = session.Players[index];
                if (!player.connected || (player.voteLayer, player.voteNode) != pair.Key) continue;
                float width = VoteNameWidth(player.name, fontSize);
                if (voteNames.Count > start && rowWidth + gap + width > available)
                {
                    voteRows.Add((start, voteNames.Count, rowWidth));
                    start = voteNames.Count;
                    rowWidth = 0;
                }
                if (voteNames.Count > start) rowWidth += gap;
                rowWidth += width;
                groupWidth = Mathf.Max(groupWidth, rowWidth);
                voteNames.Add((player.name, ColorUtil.Of(index), width));
            }
            if (voteNames.Count == 0) continue;
            voteRows.Add((start, voteNames.Count, rowWidth));
            float height = voteRows.Count * rowHeight;
            var group = new Rect(Mathf.Clamp(node.center.x - groupWidth / 2, 4, Width - groupWidth - 4),
                Mathf.Clamp(node.yMax - rowHeight * .44f, 4, Height - height - 4), groupWidth, height);
            float y = group.y;
            foreach (var row in voteRows)
            {
                float x = group.center.x - row.Width / 2;
                for (int i = row.Start; i < row.End; i++)
                {
                    var name = voteNames[i];
                    DrawVoteName(new Rect(x, y, name.Width, rowHeight), name.Name, fontSize, name.Color);
                    x += name.Width + gap;
                }
                y += rowHeight;
            }
        }
    }

    private static Rect ProjectNodeFrame(Camera camera, Renderer frame)
    {
        // Use the actual tile corners so the baseline and font follow the map camera.
        var bounds = frame.localBounds;
        var matrix = frame.localToWorldMatrix;
        var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? bounds.min.x : bounds.max.x,
                (i & 2) == 0 ? bounds.min.y : bounds.max.y, (i & 4) == 0 ? bounds.min.z : bounds.max.z);
            var screen = camera.WorldToScreenPoint(matrix.MultiplyPoint3x4(corner));
            if (screen.z <= 0) return default;
            var point = new Vector2(screen.x, Screen.height - screen.y) / scale;
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

}
