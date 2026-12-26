using System;
using System.Collections.Generic;
using Game;
using UnityEngine;
using UnityEngine.UI;
using static PVZCard.Coop.CoopSkin;

namespace PVZCard.Coop;

public static partial class CoopUI
{
    private static readonly List<Rect> HitAreas = new();
    private static readonly List<RectTransform> Blockers = new();
    private static readonly PanelLayout Team = new();
    private static readonly PanelLayout Report = new();
    private static readonly PanelLayout Lobby = new();
    private static PanelLayout capturedPanel;
    private static Canvas blockerCanvas;
    private static float scale = 1;
    private static string notice;
    private static Color noticeColor;
    private static float noticeEnds;
    private static float nextErrorLog;
    private static bool lobbyOpen;

    public static bool LobbyOpen
    {
        get => lobbyOpen;
        set
        {
            if (lobbyOpen == value) return;
            lobbyOpen = value;
            if (value)
            {
                CoopSpectator.Close();
                CloseDeckWindow();
                directIP ??= CoopConfig.Current.lastIp;
                CoopSession.I.Discovery.StartListener();
            }
            else
            {
                CloseProfilePicker();
                confirmLeave = false;
                p2pPanel = false;
                if (CoopSession.I.HasPendingLoad) CoopSession.I.CancelPendingLoad();
            }
        }
    }

    private static bool SettingsOpen => SingletonBasePanel<SettingPanel>.TryGetInstance(out var settings) && settings.IsVisible;
    private static bool NativeModalOpen => SettingsOpen ||
        (SingletonBasePanel<UICardDisplayManager>.TryGetInstance(out var cards) && cards.IsVisible) ||
        (SingletonBasePanel<DrawBroadPanel>.TryGetInstance(out var drawing) && drawing.IsVisible);
    public static bool BlocksInput => TeamMenu.Visible || NativeModalOpen || CoopSpectator.Visible || LobbyOpen ||
        CoopSession.I.Reconnecting || CoopSession.I.RunOverVisible;
    internal static bool BlocksPointer
    {
        get => BlocksInput || PointerOverPanels;
    }

    internal static bool PointerOverPanels
    {
        get
        {
            if (capturedPanel != null) return true;
            var point = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y) / scale;
            foreach (var rect in HitAreas)
                if (rect.Contains(point)) return true;
            return false;
        }
    }

    private static float Width => Screen.width / scale;
    private static float Height => Screen.height / scale;
    internal static void CapturePointer(Rect rect)
    {
        if (Event.current.type == EventType.Repaint) HitAreas.Add(rect);
    }

    public static void OpenLobby() => LobbyOpen = true;

    public static void Notify(string message, Color? tint = null, float seconds = 3)
    {
        notice = message;
        noticeColor = tint ?? Cream;
        noticeEnds = Time.unscaledTime + seconds;
    }

    public static void Update(float dt)
    {
        var session = CoopSession.I;
        if (NativeModalOpen) CoopSpectator.Close();
        else CoopSpectator.Tick(session);
        if (coopDeck != null && !coopDeck.IsVisible) coopDeck = null;
        if (requestedDeck != null && Time.unscaledTime >= deckDeadline)
        {
            requestedDeck = null;
            Notify("队友暂未回复，可重新点击卡组");
        }
        if (NativeModalOpen)
        {
            if (!SettingsOpen && coopDeck != null && Input.GetKeyDown(KeyCode.Escape)) CloseDeckWindow();
            return;
        }
        if (TeamMenu.Visible && !LobbyOpen)
        {
            if (Input.GetKeyDown(KeyCode.Escape)) TeamMenu.Build().Back();
            return;
        }
        if (Input.GetKeyDown(KeyCode.F8)) LobbyOpen = !LobbyOpen;
        if (Input.GetKeyDown(KeyCode.F4))
        {
            Team.Reset();
            Report.Reset();
            Lobby.Reset();
            capturedPanel = null;
            if (session.RunActive || LobbyOpen) Notify("已恢复默认面板布局");
        }
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (CoopSpectator.Visible) CoopSpectator.Close();
            else if (p2pPanel) p2pPanel = false;
            else if (session.HasPendingLoad) session.CancelPendingLoad();
            else if (confirmLeave) confirmLeave = false;
            else if (requestedDeck != null) CloseDeckWindow();
            else if (LobbyOpen) LobbyOpen = false;
            else if (CoopPaint.PaintingBlock) CoopPaint.Current = CoopPaint.Tool.None;
        }
        if (!Input.GetMouseButton(0)) capturedPanel = null;
        if (!BlocksInput && !session.LocalBusy && session.LocalScene == SceneType.Battle &&
            session.RunActive && Input.GetKeyDown(KeyCode.Space))
            session.ToggleTurnReady();
    }

    public static void OnGUI()
    {
        var matrix = GUI.matrix;
        var depth = GUI.depth;
        bool repaint = Event.current.type == EventType.Repaint;
        try
        {
            scale = Mathf.Max(.35f, Mathf.Min(Screen.width / 1220f, Screen.height / 740f));
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            GUI.depth = -100;
            if (repaint) HitAreas.Clear();
            if (NativeModalOpen) return;
            var session = CoopSession.I;
            var inMap = session.RunActive && session.LocalScene == SceneType.OverWorld &&
                !session.LocalBusy && !session.LocalEventOpen;
            bool battle = session.RunActive && session.InBattle && session.LocalScene == SceneType.Battle;
            if (inMap && !BlocksInput)
            {
                DrawMapTools(session);
                CoopPaint.Draw();
            }
            bool interactive = GUI.enabled;
            try
            {
                GUI.enabled = interactive && !BlocksInput;
                if ((inMap || battle) && session.CfgShowPanels)
                {
                    CoopSkin.FrameOpacity = .3f;
                    try
                    {
                        DrawTeam(session, interactive && !LobbyOpen && !session.Reconnecting && !session.RunOverVisible);
                        if (battle && !CoopSpectator.Visible) DrawBattleReport(session);
                    }
                    finally { CoopSkin.FrameOpacity = 1f; }
                }
                if (battle)
                {
                    if (CoopSpectator.Visible) DrawSpectatorStatus(session);
                    else DrawTurnStatus(session);
                }
            }
            finally { GUI.enabled = interactive; }
            if (inMap && !BlocksInput) DrawVoteMarkers();
            if (TeamMenu.Visible && !LobbyOpen && !session.Reconnecting && (battle || inMap)) DrawTeamMenu();
            if (LobbyOpen && !p2pPanel) DrawLobby(session);
            if ((session.Reconnecting || session.RunOverVisible) && !p2pPanel) DrawConnectionStatus(session);
            if (p2pPanel && (LobbyOpen || session.Reconnecting)) DrawP2pPanel(session);
            if (Time.unscaledTime < noticeEnds)
            {
                var toast = new Rect((Width - 550) / 2, 12, 550, 38);
                Frame(toast, Surface.Inset);
                Label(toast, notice, 15, noticeColor, TextAnchor.MiddleCenter);
            }
        }
        catch (Exception error)
        {
            if (Time.unscaledTime > nextErrorLog)
            {
                Log.Error("联机界面: " + error);
                nextErrorLog = Time.unscaledTime + 3;
            }
        }
        finally
        {
            GUI.matrix = matrix;
            GUI.depth = depth;
            if (repaint) SyncBlockers();
        }
    }

    private static void SyncBlockers()
    {
        if (NativeModalOpen)
        {
            if (blockerCanvas != null) blockerCanvas.enabled = false;
            return;
        }
        bool modal = BlocksInput;
        int count = modal ? 1 : HitAreas.Count;
        if (count == 0)
        {
            if (blockerCanvas != null) blockerCanvas.enabled = false;
            return;
        }
        if (blockerCanvas == null)
        {
            var root = new GameObject("Coop Pointer Overlay", typeof(Canvas), typeof(GraphicRaycaster));
            UnityEngine.Object.DontDestroyOnLoad(root);
            blockerCanvas = root.GetComponent<Canvas>();
            blockerCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            blockerCanvas.sortingOrder = 32000;
        }
        blockerCanvas.enabled = true;
        for (int index = 0; index < count; index++)
        {
            if (index == Blockers.Count)
            {
                var target = new GameObject("Pointer Shield", typeof(Image)).GetComponent<Image>();
                target.transform.SetParent(blockerCanvas.transform, false);
                target.color = Color.clear;
                var transform = target.rectTransform;
                transform.anchorMin = transform.anchorMax = transform.pivot = new Vector2(0, 1);
                Blockers.Add(transform);
            }
            var shield = Blockers[index];
            shield.gameObject.SetActive(true);
            var rect = modal ? new Rect(0, 0, Width, Height) : HitAreas[index];
            shield.anchoredPosition = new Vector2(rect.x, -rect.y) * scale;
            shield.sizeDelta = rect.size * scale;
        }
        for (int index = count; index < Blockers.Count; index++) Blockers[index].gameObject.SetActive(false);
    }

    private static Rect Centered(float w, float h) => new((Width - w) / 2, (Height - h) / 2, w, h);

    private static void Shade() => Fill(new Rect(0, 0, Width, Height), new Color(.08f, .08f, .13f, .60f));

    private static void PanelShell(Rect box, string title, bool small = false)
    {
        if (!small) Frame(new Rect(box.x + 4, box.y + 7, box.width, box.height), Surface.Inset);
        Frame(box, Surface.Stone);
        float padding = small ? 13 : 26;
        float height = small ? 38 : 59;
        var titleArea = new Rect(box.x + padding, box.y + 3, box.width - padding - 58, height);
        Outlined(titleArea, title, small ? 20 : 32, align: TextAnchor.MiddleLeft);
        if (box.height > 42)
            Fill(new Rect(box.x + padding, box.y + height, box.width - padding * 2, 1), new Color(1, 1, 1, .22f));
    }

    private static string Short(string text, int max) =>
        string.IsNullOrEmpty(text) ? "" : text.Length > max ? text.Substring(0, max - 1) + "…" : text;

    private sealed class PanelLayout
    {
        private Vector2? position;
        private float width;
        private Vector2 offset;
        private bool stretching;
        private bool folded;

        public void Reset() { position = null; width = 0; folded = false; }

        public Rect Draw(Rect defaults, string title, float minWidth, float maxWidth, bool foldable, out Matrix4x4 previous)
        {
            previous = GUI.matrix;
            var pointer = Event.current.mousePosition;
            float w = width > 0 ? width : defaults.width;
            var xy = position ?? defaults.position;
            if (foldable) maxWidth = Mathf.Min(maxWidth, defaults.width * (Height - 10) / defaults.height);
            if (capturedPanel == this)
            {
                if (stretching) w = width = Mathf.Clamp(pointer.x - xy.x + offset.x, minWidth, maxWidth);
                else xy = pointer - offset;
            }
            w = Mathf.Clamp(w, minWidth, maxWidth);
            float zoom = w / defaults.width;
            var height = folded ? 42 : defaults.height;
            float screenHeight = height * zoom;
            var box = new Rect(Mathf.Clamp(xy.x, 4, Width - w - 4), Mathf.Clamp(xy.y, 4, Height - screenHeight - 4),
                defaults.width, height);
            if (capturedPanel == this || position.HasValue) position = box.position;
            CapturePointer(new Rect(box.x, box.y, w, screenHeight));
            GUIUtility.ScaleAroundPivot(new Vector2(zoom, zoom), box.position);
            PanelShell(box, title, foldable);

            var toggle = new Rect(box.xMax - 38, box.y + 9, 26, foldable ? 24 : 35);
            if (foldable && Button(toggle, folded ? "+" : "−", size: 16)) folded = !folded;
            var grip = new Rect(box.xMax - 23, box.yMax - 20, 17, 14);
            if (foldable && !folded)
            {
                Fill(new Rect(grip.x + 7, grip.y + 6, 8, 2), Moss);
                Fill(new Rect(grip.x + 3, grip.y + 10, 12, 2), Moss);
            }
            if (GUI.enabled && Event.current.type == EventType.MouseDown && Event.current.button == 0)
            {
                Vector2 local = box.position + (pointer - box.position) / zoom;
                bool onGrip = foldable && !folded && grip.Contains(local);
                bool onHeader = new Rect(box.x + 5, box.y + 4, box.width - 62, foldable ? 38 : 56).Contains(local);
                if (onGrip || onHeader)
                {
                    capturedPanel = this;
                    stretching = onGrip;
                    offset = onGrip ? new Vector2(box.x + w - pointer.x, 0) : pointer - box.position;
                    position = box.position;
                    Event.current.Use();
                }
            }
            return folded ? Rect.zero : box;
        }
    }
}
