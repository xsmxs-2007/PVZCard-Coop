using System;
using System.Collections.Generic;
using System.Text;
using Game;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PVZCard.Coop.Android;

/// <summary>
/// 手机端联机窗口，布局对齐 PC 端「局域网联机」：标题栏 / 玩家名 / 本机地址+玩家ID /
/// 创建房间·刷新列表·直接连接 / 自动发现房间列表 / 当前房间与玩家 / 准备·断开 /
/// 房间规则 / 状态栏；
/// 房间发现走 UDP 47777 监听（<see cref="CoopDiscovery"/>）。
/// </summary>
internal static partial class CoopUi
{
    private static GameObject? _root;
    private static GameObject? _panel;
    private static GameObject? _chip;
    private static GameObject? _banner;
    private static float _bannerUntil;

    private static TextMeshProUGUI? _bannerText;

    private static readonly List<(RectTransform rect, Action action)> Clicks = new();

    private static TMP_FontAsset? _font;
    private static bool _fontBroken;
    private static bool _fontsLogged;
    private static readonly List<(TextMeshProUGUI label, int baseSize)> FontTargets = new();
    private static float _nextRefresh;
    private static float _toastUntil;
    private static TouchScreenKeyboard? _keyboard;
    private static EditField _editing;
    private static bool _built;
    private static int _lastFrame = -1;

    private static readonly Color PanelBg = CoopUiSkin.Stone;
    private static readonly Color BarBg = CoopUiSkin.Header;
    private static readonly Color BtnBg = CoopUiSkin.Green;
    private static readonly Color BtnAlt = CoopUiSkin.Neutral;
    private static readonly Color BtnOff = CoopUiSkin.Disabled;
    private static readonly Color Inset = CoopUiSkin.Inset;
    private static readonly Color Cream = CoopUiSkin.Cream;
    private static readonly Color Green = CoopUiSkin.Moss;
    private static readonly Color Dim = CoopUiSkin.Muted;
    private static readonly Color Faint = CoopUiSkin.ColorFromRgb(153, 155, 181);

    private static GameObject? _help;
    private static RectTransform? _dragWindow;
    private static bool _dragOwnsInput;
    private static bool _lobbyOwnsInput;
    private static Vector2 _dragOffset;

    internal static void Tick()
    {
        if (Time.frameCount == _lastFrame)
            return;
        _lastFrame = Time.frameCount;

        if (!_built)
        {
            if (CoopRuntime.Bridge == null)
                return; // hooks off: stay away from Unity types

            _built = true;
            try
            {
                SetGameOrientation();
                Build();
                CoopDiscovery.Start();
            }
            catch (Exception e)
            {
                CoopPlugin.Logger.LogWarning($"[coop] ui build failed: {e}");
                return;
            }
        }

        try
        {
            CoopInspection.Tick();
            UpdateSpectator();
            UpdateShortcuts();
            _chip?.SetActive(_panel is { activeSelf: false } && !NativeModalOpen && !LeaveConfirmOpen && !CoopSpectator.Visible);
            if (NativeModalOpen || LeaveConfirmOpen || CoopSpectator.Visible || _panel is { activeSelf: true })
            {
                HideFieldPanels();
            }

            if (Time.unscaledTime >= _nextRefresh)
            {
                _nextRefresh = Time.unscaledTime + 0.25f;
                Refresh();
            }

            HandleTaps();
            UpdatePaintToolbar();
            UpdateReconnectPanel();
            UpdateDrag();
            CoopVoteLabels.Tick();
            PollKeyboard();

            if (_banner != null && _banner.activeSelf && Time.unscaledTime > _bannerUntil)
                _banner.SetActive(false);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] ui tick failed: {e.Message}");
        }
    }

    // ---------------------------------------------------------------- build

    private static void Build()
    {
        _root = new GameObject("PVZCardCoopUi");
        UnityEngine.Object.DontDestroyOnLoad(_root);

        var canvas = _root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;

        var scaler = _root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        _root.AddComponent<GraphicRaycaster>();

        BuildLobby();

        _chip = Img("Chip", _root.transform, BtnAlt, 24f, 24f, 120f, 44f);
        Heading("ChipLabel", _chip.transform, "联机", 22, 0f, 0f, 120f, 44f, TextAlignmentOptions.Center);
        Clicks.Add((_chip.GetComponent<RectTransform>(), OpenLobby));
        _chip.SetActive(false);

        BuildTeamPanel();
        BuildTurnStrip();

        BuildBattleReport();

        _banner = Img("Banner", _root.transform, new Color(0.05f, 0.06f, 0.05f, 0.92f), 0f, 0f, 1120f, 64f);
        var br = _banner.GetComponent<RectTransform>();
        br.anchorMin = br.anchorMax = new Vector2(0.5f, 1f);
        br.pivot = new Vector2(0.5f, 1f);
        br.anchoredPosition = new Vector2(0f, -150f);
        _bannerText = Txt("BannerText", _banner.transform, "", 24, 0f, 0f, 1096f, 64f,
            new Color(1f, 0.9f, 0.55f), TextAlignmentOptions.Center);
        _banner.SetActive(false);

        BuildHelp();
        BuildPaintToolbar();
        BuildReconnectPanel();
        BuildLeaveConfirm();
        BuildSpectator();

        // PC parity: the window starts closed; the "局域网联机" stone-tablet button opens it.
        SetVisible(false);
    }

    private static void BuildHelp()
    {
        var panel = _panel!;
        _help = Img("Help", panel.transform, PanelBg, (LobbyWidth - 800f) / 2f, 113f, 800f, 430f);
        var help = _help;
        Img("HelpBar", help.transform, BarBg, 0f, 0f, 800f, 50f);
        Txt("HelpTitle", help.transform, "联机说明", 24, 18f, 9f, 300f, 32f, Green,
            TextAlignmentOptions.MidlineLeft);
        Btn("HelpClose", help.transform, "×", 738f, 10f, 44f, 30f, HideHelp, BtnAlt);
        Txt("HelpBody", help.transform,
            "1. PC 端打开「局域网联机」，点「创建房间」\n" +
            "2. 手机在「附近房间」里加入，也可以切到「地址加入」输入房主地址\n" +
            "3. 加入后点「准备」，房主点「开始游戏」\n" +
            "4. 开局后地图、回合、敌人血量和异常状态会自动同步\n" +
            "\n" +
            "· 两端游戏使用 0.4.3，PC 联机插件推荐 2.6.3\n" +
            "· 手机与 PC 需在同一局域网，发现房间走 UDP 47777 广播\n" +
            "· 连不上时检查 PC 防火墙是否放行 pvzcard.exe 的 47778",
            20, 22f, 66f, 756f, 300f, new Color(0.85f, 0.9f, 0.86f), TextAlignmentOptions.TopLeft);
        Btn("HelpOk", help.transform, "知道了", 330f, 372f, 140f, 38f, HideHelp);
        help.SetActive(false);
    }

    private static void ChangeFontScale(float delta)
    {
        var cfg = CoopPlugin.Settings;
        cfg.UiFontScale = Mathf.Clamp(cfg.UiFontScale + delta, 0.8f, 1.6f);
        cfg.Save();
        ApplyFontScale();
        Toast($"字号 {Mathf.RoundToInt(cfg.UiFontScale * 100f)}%");
    }

    private static void ApplyFontScale()
    {
        var scale = CoopPlugin.Settings.UiFontScale;
        foreach (var (label, baseSize) in FontTargets)
        {
            if (label != null)
                label.fontSize = Mathf.Max(10, Mathf.Round(baseSize * scale));
        }
    }

    internal static void ShowHelp()
    {
        _help?.SetActive(true);
    }

    internal static void HideHelp()
    {
        _help?.SetActive(false);
    }

    internal static void OpenLobby()
    {
        if (NativeModalOpen)
            return;
        SetVisible(true);

        var cfg = CoopPlugin.Settings;
        if (!cfg.IntroShown && _help != null)
        {
            cfg.IntroShown = true;
            cfg.Save();
            ShowHelp();
        }
    }

    private static void SetVisible(bool visible)
    {
        if (_panel == null || _panel.activeSelf == visible && _lobbyBackdrop?.activeSelf == visible)
            return;
        StopDrag();
        if (visible)
        {
            CoopInspection.Close();
            CoopPaint.StopTool();
            MyInput.Handle("CoopLobby");
            _lobbyOwnsInput = true;
        }
        else if (_lobbyOwnsInput)
        {
            MyInput.ReturnHandle("CoopLobby");
            _lobbyOwnsInput = false;
        }
        _lobbyBackdrop?.SetActive(visible);
        _panel.SetActive(visible);
        _chip?.SetActive(!visible);
        _nextRefresh = 0f;
    }

    internal static void ReleaseOverlayInput()
    {
        CoopSpectator.Close();
        CloseLeaveConfirm();
        CoopInspection.Close();
        StopDrag();
        CoopPaint.StopTool();
        if (_panel is { activeSelf: true })
            SetVisible(false);
    }

    // ---------------------------------------------------------------- primitives

    private static RectTransform Rect(string name, Transform parent, float x, float y, float w, float h)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(w, h);
        return rt;
    }

    private static GameObject Img(string name, Transform parent, Color color, float x, float y, float w, float h)
    {
        var rt = Rect(name, parent, x, y, w, h);
        var img = rt.gameObject.AddComponent<Image>();
        CoopUiSkin.Apply(img, color);
        img.raycastTarget = true; // block game UI underneath
        return rt.gameObject;
    }

    private static TextMeshProUGUI Txt(string name, Transform parent, string text, int size, float x, float y,
        float w, float h, Color? color = null, TextAlignmentOptions align = TextAlignmentOptions.TopLeft)
    {
        var rt = Rect(name, parent, x, y, w, h);
        var label = rt.gameObject.AddComponent<TextMeshProUGUI>();
        var font = FontAsset();
        if (font != null)
            label.font = font;
        label.fontSize = Mathf.Max(10, Mathf.Round(size * CoopPlugin.Settings.UiFontScale));
        FontTargets.Add((label, size));
        label.text = text;
        label.alignment = align;
        label.color = color ?? Cream;
        label.richText = true;
        label.raycastTarget = false;
        return label;
    }

    private static TextMeshProUGUI Btn(string name, Transform parent, string label, float x, float y, float w,
        float h, Action onClick, Color? bg = null)
    {
        var go = Img(name, parent, bg ?? BtnBg, x, y, w, h);
        var text = Txt("Label", go.transform, label, 22, 0f, 0f, w, h, null, TextAlignmentOptions.Center);
        var rt = text.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        Clicks.Add((go.GetComponent<RectTransform>(), onClick));
        return text;
    }

    // ---------------------------------------------------------------- font

    internal static TMP_FontAsset? FontAsset()
    {
        if (_font != null)
            return _font;
        if (_fontBroken)
            return null;

        // 0) fonts the game already has loaded that can render CJK; UiFont config picks by
        //    case-insensitive name substring, otherwise fall back to the scene font.
        var cjk = new List<TMP_FontAsset>();
        try
        {
            var all = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            if (all != null)
            {
                foreach (var f in all)
                {
                    if (f == null)
                        continue;
                    bool ok;
                    try
                    {
                        ok = f.HasCharacter('联') && f.HasCharacter('机');
                    }
                    catch
                    {
                        ok = false;
                    }

                    if (!ok)
                        continue;
                    bool dup = false;
                    foreach (var seen in cjk)
                    {
                        if (seen.name == f.name)
                        {
                            dup = true;
                            break;
                        }
                    }

                    if (!dup)
                        cjk.Add(f);
                }
            }
        }
        catch
        {
            // ignore
        }

        if (!_fontsLogged)
        {
            _fontsLogged = true;
            var names = new StringBuilder();
            foreach (var f in cjk)
            {
                if (names.Length > 0)
                    names.Append(", ");
                names.Append(f.name);
            }

            CoopPlugin.Logger.LogInfo($"[coop] cjk fonts ({cjk.Count}): {names}");
        }

        var sysCfg = CoopPlugin.Settings.UiFontSystem;
        if (!string.IsNullOrEmpty(sysCfg))
        {
            foreach (var rawFamily in sysCfg.Split(','))
            {
                var family = rawFamily.Trim();
                if (family.Length == 0)
                {
                    continue;
                }

                try
                {
                    var made = TMP_FontAsset.CreateFontAsset(family, "Regular", 48);
                    if (made != null && made.HasCharacter('联') && made.HasCharacter('机'))
                    {
                        _font = made;
                        CoopPlugin.Logger.LogInfo($"[coop] ui font: system '{family}'");
                        return _font;
                    }

                    CoopPlugin.Logger.LogWarning($"[coop] system font '{family}' lacks CJK");
                }
                catch (Exception e)
                {
                    CoopPlugin.Logger.LogWarning($"[coop] system font '{family}' failed: {e.Message}");
                }
            }
        }
        var fontCfg = CoopPlugin.Settings;
        if (!string.IsNullOrEmpty(fontCfg.UiFont))
        {
            foreach (var f in cjk)
            {
                if (f.name.IndexOf(fontCfg.UiFont, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _font = f;
                    CoopPlugin.Logger.LogInfo($"[coop] ui font: config '{_font.name}'");
                    return _font;
                }
            }

            CoopPlugin.Logger.LogWarning($"[coop] ui font '{fontCfg.UiFont}' not found among cjk fonts, using default pick");
        }

        if (FindWindowsTypeface() is { } desktopFont)
        {
            _font = desktopFont;
            CoopPlugin.Logger.LogInfo($"[coop] ui font: PC '{desktopFont.name}'");
            return _font;
        }

        // 1) the font the game itself is rendering Chinese with right now
        try
        {
            var texts = Resources.FindObjectsOfTypeAll<TextMeshProUGUI>();
            if (texts != null)
            {
                foreach (var t in texts)
                {
                    if (t == null || t.font == null || string.IsNullOrEmpty(t.text) || !HasCjk(t.text))
                        continue;
                    _font = t.font;
                    CoopPlugin.Logger.LogInfo($"[coop] ui font: scene '{_font.name}'");
                    return _font;
                }
            }
        }
        catch
        {
            // fall through
        }

        // 2) any loaded TMP font asset with Chinese glyphs
        try
        {
            var assets = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            if (assets != null)
            {
                foreach (var f in assets)
                {
                    if (f == null)
                        continue;
                    try
                    {
                        if (!f.HasCharacter('联') || !f.HasCharacter('机'))
                            continue;
                    }
                    catch
                    {
                        continue;
                    }

                    _font = f;
                    CoopPlugin.Logger.LogInfo($"[coop] ui font: asset '{_font.name}'");
                    return _font;
                }

                if (assets.Length > 0 && assets[0] != null)
                {
                    _font = assets[0];
                    CoopPlugin.Logger.LogWarning($"[coop] ui font: fallback '{_font.name}'");
                    return _font;
                }
            }
        }
        catch
        {
            // fall through
        }

        try
        {
            _font = TMP_Settings.defaultFontAsset;
        }
        catch
        {
            // ignore
        }

        if (_font == null)
        {
            _fontBroken = true;
            CoopPlugin.Logger.LogWarning("[coop] no TMP font asset found, overlay text may be invisible");
        }

        return _font;
    }

    private static TMP_FontAsset? FindWindowsTypeface()
    {
        // Windows CoopSkin uses this Unity Font from the game's menu caption. Both 0.4.3 builds ship the same source file.
        const string sourceName = "XiaolaiMonoSC-Regular";
        try
        {
            foreach (var candidate in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                if (candidate != null && candidate.name == sourceName + " SDF" && HasOverlayGlyphs(candidate))
                    return candidate;

            foreach (var source in Resources.FindObjectsOfTypeAll<Font>())
            {
                if (source == null || source.name != sourceName)
                    continue;
                var font = TMP_FontAsset.CreateFontAsset(source);
                if (font != null && HasOverlayGlyphs(font))
                    return font;
                if (font != null)
                    UnityEngine.Object.Destroy(font);
            }
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] PC typeface unavailable: {e.Message}");
        }
        return null;
    }

    private static bool HasOverlayGlyphs(TMP_FontAsset font)
    {
        foreach (char glyph in "联机大厅队伍卡组遗物战斗统计回合金币投票")
            if (!font.HasCharacter(glyph, false, true))
                return false;
        return true;
    }

    private static bool HasCjk(string s)
    {
        foreach (var c in s)
            if (c >= '\u4E00' && c <= '\u9FFF')
                return true;
        return false;
    }

    // ---------------------------------------------------------------- refresh

    private static void Refresh()
    {
        var players = CoopRoster.Snapshot();
        PositionLobbyChip();
        RefreshLobby(players);
        RefreshTeamPanel(players);
        RefreshTurnStrip(players);
        RefreshVoteTally(players);
        RefreshBattleReport(players);
    }

    private static void PositionLobbyChip()
    {
        if (_chip == null)
            return;
        var rect = _chip.GetComponent<RectTransform>();
        var scene = SceneSwitcher.Instance?.CurrentSceneType;
        if (CoopSession.RunActive && scene == SceneType.OverWorld)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
            rect.anchoredPosition = new Vector2(-22, -17);
        }
        else
        {
            float anchorX = CoopSession.RunActive && scene == SceneType.Battle ? .5f : 0f;
            rect.anchorMin = rect.anchorMax = new Vector2(anchorX, 1f);
            rect.pivot = new Vector2(0, 1f);
            rect.anchoredPosition = new Vector2(anchorX > 0f ? 232 : 24, -18);
        }
    }

    internal static void Toast(string message, float seconds = 3f)
    {
        if (_toast == null)
            return;
        _toast.text = message;
        _toastUntil = Time.unscaledTime + seconds;
    }

    internal static void ShowNotice(string message, float seconds = 10f)
    {
        if (_banner == null || _bannerText == null)
        {
            CoopPlugin.Logger.LogWarning($"[coop] notice (no ui yet): {message}");
            return;
        }

        _bannerText.text = message;
        _banner.SetActive(true);
        _bannerUntil = Time.unscaledTime + seconds;
    }

    // ---------------------------------------------------------------- input

    private static bool IsOverClickable(Vector2 point)
    {
        for (var i = Clicks.Count - 1; i >= 0; i--)
        {
            var rect = Clicks[i].Item1;
            if (rect == null || !rect.gameObject.activeInHierarchy)
                continue;
            if (RectTransformUtility.RectangleContainsScreenPoint(rect, point, null))
                return true;
        }

        return false;
    }

    private static void HandleTaps()
    {
        if (NativeModalOpen || !Input.GetMouseButtonDown(0))
            return;

        var point = (Vector2)Input.mousePosition;
        for (var i = Clicks.Count - 1; i >= 0; i--)
        {
            var (rect, action) = Clicks[i];
            if (rect == null || !rect.gameObject.activeInHierarchy)
                continue;
            if (CoopSpectator.Visible)
            {
                if (!rect.IsChildOf(_watchRoot!.transform))
                    continue;
            }
            else if (LeaveConfirmOpen)
            {
                if (!rect.IsChildOf(_leaveConfirm!.transform))
                    continue;
            }
            else
            {
                if (_panel is { activeSelf: true } && !rect.IsChildOf(_panel.transform))
                    continue;
                if (_help is { activeSelf: true } && !rect.IsChildOf(_help.transform))
                    continue;
            }
            if (!RectTransformUtility.RectangleContainsScreenPoint(rect, point, null))
                continue;

            try
            {
                action();
            }
            catch (Exception e)
            {
                CoopPlugin.Logger.LogWarning($"[coop] ui action failed: {e.Message}");
            }

            return; // one element per tap
        }
    }

    private enum EditField { Name, Address, Port, SaveName }

    private static void BeginEdit(EditField field)
    {
        _saveNameEditorHost = field == EditField.SaveName ? CoopRuntime.Host : null;
        var cfg = CoopPlugin.Settings;
        string value = field switch
        {
            EditField.Name => cfg.Name,
            EditField.Address => cfg.Host,
            EditField.SaveName => _newSaveName,
            _ => cfg.Port.ToString(),
        };
        int limit = field switch
        {
            EditField.Name => 16, EditField.Port => 5, EditField.SaveName => CoopHost.MaxSaveNameLength, _ => 64
        };
        try
        {
            _editing = field;
            _keyboard = TouchScreenKeyboard.Open(value,
                field == EditField.Port ? TouchScreenKeyboardType.NumberPad : TouchScreenKeyboardType.Default,
                false, false, false, false, "", limit);
        }
        catch (Exception e)
        {
            _saveNameEditorHost = null;
            CoopPlugin.Logger.LogWarning($"[coop] keyboard failed: {e.Message}");
            Toast("无法调起键盘");
        }
    }

    private static void PollKeyboard()
    {
        var kb = _keyboard;
        if (kb == null || kb.status is not (TouchScreenKeyboard.Status.Done or TouchScreenKeyboard.Status.Canceled))
            return;
        _keyboard = null;
        var saveNameHost = _saveNameEditorHost;
        _saveNameEditorHost = null;
        if (kb.status != TouchScreenKeyboard.Status.Done)
            return;
        string text = (kb.text ?? "").Trim();
        if (_editing == EditField.SaveName)
        {
            if (ReferenceEquals(CoopRuntime.Host, saveNameHost) && saveNameHost is { Running: false } && !ContinueSave)
            {
                _newSaveName = text;
                _nextRefresh = 0f;
            }
            return;
        }
        if (text.Length == 0)
            return;

        var cfg = CoopPlugin.Settings;
        if (_editing == EditField.Name)
            cfg.Name = text.Length > 16 ? text[..16] : text;
        else if (_editing == EditField.Port)
        {
            if (!int.TryParse(text, out int port) || port is <= 0 or > 65535)
            {
                Toast("端口不合法");
                return;
            }
            cfg.Port = port;
        }
        else
        {
            int colon = text.LastIndexOf(':');
            if (colon > 0 && (colon == text.IndexOf(':') || text[colon - 1] == ']'))
            {
                if (!int.TryParse(text[(colon + 1)..], out int port) || port is <= 0 or > 65535)
                {
                    Toast("端口不合法");
                    return;
                }
                cfg.Port = port;
                text = text[..colon];
            }
            cfg.Host = text.Trim('[', ']');
        }
        cfg.Save();
        _nextRefresh = 0f;
    }

    private static void SetGameOrientation()
    {
        if (!OperatingSystem.IsAndroid() && !OperatingSystem.IsLinux()) return;
        AndroidJavaClass? unity = null, orientation = null;
        AndroidJavaObject? activity = null;
        try
        {
            unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            orientation = new AndroidJavaClass("android.content.pm.ActivityInfo");
            activity?.Call("setRequestedOrientation", orientation.GetStatic<int>("SCREEN_ORIENTATION_SENSOR_LANDSCAPE"));
        }
        catch (Exception e) { CoopPlugin.Logger.LogWarning($"[coop] landscape orientation: {e.Message}"); }
        finally
        {
            activity?.Dispose();
            orientation?.Dispose();
            unity?.Dispose();
        }
    }

    private static void OnConnect()
    {
        if (CoopRuntime.IsConnected || CoopSession.RunActive)
            return;

        if (string.IsNullOrWhiteSpace(CoopPlugin.Settings.Host))
        {
            Toast("请填写房主地址");
            return;
        }
        CoopPlugin.Settings.ConnectOnStartup = true;
        CoopPlugin.Settings.Save();
        CoopPlugin.RestartClient();
        Toast("连接中…");
    }

    private static void OnReady()
    {
        if (CoopRuntime.Host is { } host)
        {
            if (!host.Running)
                StartSelectedGame(host);
            return;
        }
        if (CoopSession.RunActive)
            return;
        if (!CoopRuntime.IsConnected)
        {
            Toast("还没连上房主");
            return;
        }

        var ready = !CoopRoster.LocalReady();
        var ok = CoopRuntime.Send("ready", new System.Text.Json.Nodes.JsonObject { ["ready"] = ready });
        Toast(ok ? (ready ? "已准备" : "已取消准备") : "发送失败");
    }
}
