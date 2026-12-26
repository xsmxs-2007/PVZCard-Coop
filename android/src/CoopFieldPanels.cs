using System.Collections.Generic;
using Game;
using Game.Scene.Battle;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PVZCard.Coop.Android;

internal static partial class CoopUi
{
    private const float TeamWidth = 358f;
    private static readonly Vector2 TeamHome = new(22f, -323f);
    private static RectTransform? _teamPanel, _teamGrip, _turnStrip;
    private static TextMeshProUGUI? _teamToggle, _turnText;
    private static GameObject? _turnCancel;
    private static bool _teamFolded;
    private static float _teamZoom = 1f;
    private static readonly List<TeamRow> TeamRows = new();
    private static List<CoopPlayer> _fieldPlayers = new();

    private sealed record TeamRow(Image Background, Image Swatch, GameObject Marker, TextMeshProUGUI Name,
        TextMeshProUGUI Status, TextMeshProUGUI San, TextMeshProUGUI Money, TextMeshProUGUI Deck, TextMeshProUGUI Relics,
        TextMeshProUGUI Watch, TextMeshProUGUI Support);

    private static bool NativeModalOpen => CoopInspection.IsOpen ||
        SingletonBasePanel<SettingPanel>.TryGetInstance(out var settings) && settings.IsVisible ||
        SingletonBasePanel<UICardDisplayManager>.TryGetInstance(out var cards) && cards.IsVisible ||
        SingletonBasePanel<DrawBroadPanel>.TryGetInstance(out var drawing) && drawing.IsVisible;

    private static bool CanShowField => CoopSession.RunActive && _panel is { activeSelf: false } && !NativeModalOpen &&
        !LeaveConfirmOpen && !CoopSpectator.Visible &&
        SceneSwitcher.Instance is { IsSwitching: false, CurrentSceneType: SceneType.Battle or SceneType.OverWorld };

    internal static bool MapAnnotationsVisible => CanShowField && !TeamMenu.Visible &&
        SceneSwitcher.Instance is { IsSwitching: false, CurrentSceneType: SceneType.OverWorld };

    private static void BuildTeamPanel()
    {
        var shell = Img("FieldTeam", _root!.transform, FieldBackground(PanelBg), TeamHome.x, -TeamHome.y, TeamWidth, 58f);
        _teamPanel = shell.GetComponent<RectTransform>();
        _teamGrip = Rect("TeamHeader", shell.transform, 10, 3, 209, 46);
        Heading("TeamTitle", _teamGrip, "联机队伍", 28, 7, 1, 198, 44);
        Btn("TeamSmaller", shell.transform, "−", 223, 9, 34, 34, () => ResizeTeam(-.1f), BtnAlt);
        Btn("TeamLarger", shell.transform, "+", 263, 9, 34, 34, () => ResizeTeam(.1f), BtnAlt);
        _teamToggle = Btn("TeamFold", shell.transform, "−", 304, 9, 43, 34, () =>
        {
            _teamFolded = !_teamFolded;
            RefreshTeamPanel(CoopRoster.Snapshot());
        }, BtnAlt);
        Rule(shell.transform, 15, 50, TeamWidth - 30);
        for (int index = 0; index < 8; index++)
        {
            int slot = index;
            var row = Img($"FieldPlayer{index}", shell.transform, Inset, 11, 56 + index * 90, TeamWidth - 22, 86);
            var marker = Img("LocalPlayer", row.transform, Green, 6, 8, 3, 70);
            var swatch = Img("PlayerColor", row.transform, Color.white, 16, 11, 14, 14).GetComponent<Image>();
            var name = Heading("Name", row.transform, "", 21, 36, 1, 198, 29);
            name.overflowMode = TextOverflowModes.Ellipsis;
            var state = Txt("State", row.transform, "", 17, 234, 1, 86, 29, Green, TextAlignmentOptions.MidlineRight);
            var san = Txt("San", row.transform, "", 17, 16, 28, 145, 20, Dim, TextAlignmentOptions.MidlineLeft);
            var money = Txt("Money", row.transform, "", 17, 160, 28, 160, 20, CoopUiSkin.Coin, TextAlignmentOptions.MidlineRight);
            var deck = Btn("Deck", row.transform, "卡组", 16, 49, 145, 33, () => InspectFieldPlayer(slot, false), BtnAlt);
            var relics = Btn("Relics", row.transform, "遗物", 171, 49, 149, 33, () => InspectFieldPlayer(slot, true), BtnAlt);
            var watch = Btn("Watch", row.transform, "观战", 224, 49, 96, 33, () => WatchFieldPlayer(slot));
            watch.transform.parent.gameObject.SetActive(false);
            var support = Btn("Support", row.transform, "支援", 258, 49, 62, 33, () =>
            {
                if (slot < _fieldPlayers.Count) TeamMenu.Support(_fieldPlayers[slot].Id);
            });
            support.transform.parent.gameObject.SetActive(false);
            TeamRows.Add(new TeamRow(row.GetComponent<Image>(), swatch, marker, name, state, san, money, deck, relics, watch, support));
        }
        shell.SetActive(false);
    }

    private static void RefreshTeamPanel(List<CoopPlayer> players)
    {
        if (_teamPanel == null)
            return;
        _fieldPlayers = players;
        bool show = CanShowField && CoopSession.ShowPanels && players.Count > 0;
        _teamPanel.gameObject.SetActive(show);
        if (!show)
            return;
        _teamToggle!.text = _teamFolded ? "+" : "−";
        int count = _teamFolded ? 0 : Mathf.Min(TeamRows.Count, players.Count);
        bool canInspect = CoopInspection.CanOpen && !CoopInspection.IsPending;
        for (int index = 0; index < TeamRows.Count; index++)
        {
            var row = TeamRows[index];
            row.Background.gameObject.SetActive(index < count);
            if (index >= count)
                continue;
            var player = players[index];
            bool local = player.Id == CoopRoster.SelfId;
            CoopUiSkin.Apply(row.Background, local ? BarBg : Inset);
            row.Marker.SetActive(local);
            if (ColorUtility.TryParseHtmlString(CoopDamageFeedback.ColorAt(index), out var color))
            {
                row.Swatch.color = color;
                row.Marker.GetComponent<Image>().color = color;
            }
            row.Name.text = CoopInspection.SafeName(player.Name);
            row.Status.text = FieldStatus(player);
            row.Status.color = !player.Connected || player.Dead ? CoopUiSkin.Danger : Green;
            row.San.text = player.MaxSan > 0 ? $"SAN {Mathf.Max(0, player.San)}/{player.MaxSan}" : "SAN —";
            row.San.color = player.Dead || player.MaxSan > 0 && player.San <= 5 ? CoopUiSkin.Danger : Dim;
            row.Money.text = $"金币 {player.Money}";
            Color buttonColor = canInspect && player.Connected ? BtnAlt : BtnOff;
            SetButtonColor(row.Deck, buttonColor);
            SetButtonColor(row.Relics, buttonColor);
            bool battle = CoopSession.InBattle && SceneSwitcher.Instance.CurrentSceneType == SceneType.Battle;
            bool onMap = SceneSwitcher.Instance.CurrentSceneType == SceneType.OverWorld &&
                !(SingletonBasePanel<GameEventPanel>.TryGetInstance(out var panel) && panel.IsVisible);
            bool canWatch = battle && CoopSpectator.CanWatch(player);
            bool support = battle && CoopSession.LocalDead && !local && TeamPlay.Enabled(TeamPlay.Ghost) &&
                player.Connected && !player.Dead && !player.Won && player.InBattle;
            bool trade = onMap && !local && player.Connected && TeamPlay.Enabled(TeamPlay.Trade) && !TeamPlay.BlocksMap;
            bool relics = onMap && local && TeamPlay.Enabled(TeamPlay.Relics);
            bool action = canWatch || trade || relics;
            row.Watch.text = trade ? "交易" : relics ? TeamPlay.State.voting ? "投票" : "团队遗物" : "观战";
            row.Watch.transform.parent.gameObject.SetActive(action);
            row.Support.transform.parent.gameObject.SetActive(support);
            float width = support ? 72 : action ? 96 : 147;
            var deckRect = row.Deck.transform.parent.GetComponent<RectTransform>();
            deckRect.sizeDelta = new Vector2(width, 33);
            var relicRect = row.Relics.transform.parent.GetComponent<RectTransform>();
            relicRect.anchoredPosition = new Vector2(22 + width, -49);
            relicRect.sizeDelta = new Vector2(width, 33);
            var actionRect = row.Watch.transform.parent.GetComponent<RectTransform>();
            actionRect.anchoredPosition = new Vector2(support ? 172 : 224, -49);
            actionRect.sizeDelta = new Vector2(support ? 78 : 96, 33);
        }
        _teamPanel.sizeDelta = new Vector2(TeamWidth, 58 + 90 * count);
        ApplyWindowZoom(_teamPanel, _teamZoom);
    }

    private static void InspectFieldPlayer(int slot, bool relics)
    {
        if (slot < _fieldPlayers.Count)
            CoopInspection.Inspect(_fieldPlayers[slot], relics);
    }

    private static void WatchFieldPlayer(int slot)
    {
        if (slot >= _fieldPlayers.Count) return;
        var player = _fieldPlayers[slot];
        if (SceneSwitcher.Instance.CurrentSceneType == SceneType.Battle) CoopSpectator.Open(player);
        else if (player.Id == CoopRoster.SelfId)
        {
            if (TeamPlay.State.voting) TeamMenu.OpenVote();
            else TeamMenu.ShowRelics();
        }
        else if (!TeamPlay.BlocksMap) TeamPlay.Send("invite", player.Id);
    }

    private static string FieldStatus(CoopPlayer player)
    {
        if (!player.Connected) return "离线";
        if (CoopSession.InBattle && player.Dead) return "阵亡";
        if (CoopSession.InBattle && player.Won && player.BattleId == CoopSession.BattleId) return "等待结算";
        if (CoopSession.InBattle && CoopSession.PlayerReadyForTurn(player.Id)) return "已结束";
        if (!CoopSession.InBattle && player.VoteLayer >= 0) return "已投票";
        return "";
    }

    private static void ResizeTeam(float delta)
    {
        _teamZoom = Mathf.Clamp(_teamZoom + delta, .80f, 1.3f);
        ApplyWindowZoom(_teamPanel!, _teamZoom);
    }

    private static void BuildTurnStrip()
    {
        var strip = Img("TurnStrip", _root!.transform, Inset, 0, 0, 442, 45);
        _turnStrip = strip.GetComponent<RectTransform>();
        _turnStrip.anchorMin = _turnStrip.anchorMax = _turnStrip.pivot = new Vector2(.5f, 1);
        _turnStrip.anchoredPosition = new Vector2(0, -18);
        _turnText = Heading("TurnText", strip.transform, "", 22, 4, 0, 434, 44, TextAlignmentOptions.Center);
        _turnCancel = Btn("UndoTurn", strip.transform, "撤回回合准备", 0, 51, 234, 38, CoopSession.CancelReady, BtnAlt)
            .transform.parent.gameObject;
        Btn("Resync", strip.transform, "立即同步", 244, 51, 198, 38, () => CoopSession.RequestResync("manual"), BtnAlt);
        strip.SetActive(false);
    }

    private static Color FieldBackground(Color tint) => new(tint.r, tint.g, tint.b, .3f);

    private static void RefreshTurnStrip(List<CoopPlayer> players)
    {
        if (_turnStrip == null)
            return;
        bool show = CanShowField && CoopRuntime.IsConnected && CoopSession.InBattle &&
            SceneSwitcher.Instance.CurrentSceneType == SceneType.Battle;
        _turnStrip.gameObject.SetActive(show);
        if (!show)
            return;
        int active = 0, ready = 0;
        foreach (var player in players)
        {
            if (!player.Connected || player.Dead || player.Won)
                continue;
            active++;
            if (CoopSession.PlayerReadyForTurn(player.Id)) ready++;
        }
        string turnSpeed = CoopBattleSpeed.ActiveScale is { } scale ? $"  ·  {scale:0.##}×" : "";
        _turnText!.text = CoopSession.LocalDead && TeamPlay.Enabled(TeamPlay.Ghost) ? $"幽灵能量 {TeamPlay.Energy}/6 · 点击队友支援"
            : CoopSession.LocalDead ? "已阵亡 · 等待队友过关"
            : CoopSession.LocalWon ? "等待全队结算"
            : MyInput.CurrentHandleName == "ExecuteBattle" ? "僵尸回合"
            : CoopSession.SyncTurn ? $"第 {CoopSession.LocalTurn + 1} 回合  ·  已结束 {ready}/{active}{turnSpeed}"
            : $"第 {CoopSession.LocalTurn + 1} 回合{turnSpeed}";
        _turnText.color = CoopSession.LocalDead ? CoopUiSkin.Danger : Cream;
        _turnCancel!.SetActive(CoopSession.CanCancelReady);
    }

    private static void HideFieldPanels()
    {
        _teamPanel?.gameObject.SetActive(false);
        _turnStrip?.gameObject.SetActive(false);
        _battleReport?.gameObject.SetActive(false);
    }

    private static void UpdateShortcuts()
    {
        if (TeamMenu.Visible && _panel is { activeSelf: false })
        {
            if (Input.GetKeyDown(KeyCode.Escape)) TeamMenu.Build().Back();
            return;
        }
        if (NativeModalOpen || _keyboard != null)
            return;
        if (CoopSpectator.Visible)
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.F8))
                CoopSpectator.Close();
            return;
        }
        if (LeaveConfirmOpen)
        {
            if (Input.GetKeyDown(KeyCode.Escape))
                CloseLeaveConfirm();
            return;
        }
        if (Input.GetKeyDown(KeyCode.F8))
        {
            if (_panel is { activeSelf: true }) SetVisible(false);
            else OpenLobby();
        }
        if (Input.GetKeyDown(KeyCode.F4))
        {
            StopDrag();
            if (_panel != null) _panel.GetComponent<RectTransform>().anchoredPosition = Vector2.zero;
            _teamFolded = false;
            _teamZoom = 1f;
            _teamPanel!.anchoredPosition = TeamHome;
            _teamPanel.localScale = Vector3.one;
            ResetBattleReport();
            _nextRefresh = 0f;
        }
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (_help is { activeSelf: true } && _panel is { activeSelf: true }) HideHelp();
            else if (_panel is { activeSelf: true }) SetVisible(false);
            else CoopPaint.StopTool();
        }
        if (CanShowField && CoopSession.InBattle && Input.GetKeyDown(KeyCode.Space) && MyInput.IsEnabled)
        {
            if (CoopSession.CanCancelReady)
                CoopSession.CancelReady();
            else
            {
                var manager = BaseMonoManager<BattleManager>.Instance;
                if (manager != null && manager.CanEndMyTurn) manager.EndMyTurn();
            }
        }
    }

    private static void UpdateDrag()
    {
        if (LeaveConfirmOpen || CoopSpectator.Visible)
            return;
        if (!Input.GetMouseButton(0) || NativeModalOpen || _dragWindow != null && !_dragWindow.gameObject.activeInHierarchy)
        {
            StopDrag();
            return;
        }
        var point = (Vector2)Input.mousePosition;
        var canvas = _root!.GetComponent<RectTransform>();
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, point, null, out var local))
            return;

        if (_dragWindow == null && Input.GetMouseButtonDown(0) && !IsOverClickable(point))
        {
            if (_panel is { activeSelf: true } && _help is not { activeSelf: true } && Hit(_lobbyGrip, point))
                _dragWindow = _panel.GetComponent<RectTransform>();
            else if (MyInput.IsEnabled)
            {
                if (Hit(_battleReportGrip, point)) _dragWindow = _battleReport;
                else if (Hit(_teamGrip, point)) _dragWindow = _teamPanel;
                if (_dragWindow != null)
                {
                    MyInput.Handle("CoopPanelDrag");
                    _dragOwnsInput = true;
                }
            }
            if (_dragWindow != null)
                _dragOffset = local - _dragWindow.anchoredPosition;
        }
        if (_dragWindow != null)
        {
            if (_dragWindow == _battleReport)
                _reportMoved = true;
            _dragWindow.anchoredPosition = local - _dragOffset;
            ClampWindow(_dragWindow);
        }
    }

    private static bool Hit(RectTransform? target, Vector2 point) => target != null && target.gameObject.activeInHierarchy &&
        RectTransformUtility.RectangleContainsScreenPoint(target, point, null);

    private static void StopDrag()
    {
        _dragWindow = null;
        if (_dragOwnsInput)
        {
            _dragOwnsInput = false;
            MyInput.ReturnHandle("CoopPanelDrag");
        }
    }

    private static void ClampWindow(RectTransform window)
    {
        Vector2 area = _root!.GetComponent<RectTransform>().rect.size;
        Vector2 size = Vector2.Scale(window.rect.size, window.localScale);
        Vector2 anchor = Vector2.Scale(area, window.anchorMin);
        Vector2 low = Vector2.Scale(size, window.pivot) - anchor;
        Vector2 high = area - anchor - Vector2.Scale(size, Vector2.one - window.pivot);
        var position = window.anchoredPosition;
        window.anchoredPosition = new Vector2(Mathf.Clamp(position.x, low.x, Mathf.Max(low.x, high.x)),
            Mathf.Clamp(position.y, low.y, Mathf.Max(low.y, high.y)));
    }

    private static void ApplyWindowZoom(RectTransform window, float preferred)
    {
        Vector2 available = _root!.GetComponent<RectTransform>().rect.size;
        Vector2 size = window.rect.size;
        float scale = Mathf.Min(preferred, Mathf.Min(available.x / size.x, available.y / size.y));
        window.localScale = new Vector3(scale, scale, 1f);
        ClampWindow(window);
    }
}
