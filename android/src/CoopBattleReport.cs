using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using Game.Scene.Battle;
using TMPro;
using UnityEngine.UI;
using UnityEngine;

namespace PVZCard.Coop.Android;

internal static partial class CoopUi
{
    private const float ReportWidth = 380f;
    private static readonly Vector2 ReportHome = new(-22f, -142f);
    private static RectTransform? _battleReport;
    private static RectTransform? _battleReportBody;
    private static RectTransform? _battleReportGrip;
    private static TextMeshProUGUI? _battleReportToggle;
    private static TextMeshProUGUI? _battleHealth;
    private static RectTransform? _battleHealthFill;
    private static TextMeshProUGUI? _battleRankTitle;
    private static readonly List<(TextMeshProUGUI Name, TextMeshProUGUI Damage)> BattleRanks = new();
    private static float _reportScale = 1f;
    private static bool _reportOpen = true;
    private static bool _reportMoved;

    private static void BuildBattleReport()
    {
        var shell = Img("BattleReport", _root!.transform, FieldBackground(PanelBg), 0, 0, ReportWidth, 56f);
        _battleReport = shell.GetComponent<RectTransform>();
        _battleReport.anchorMin = _battleReport.anchorMax = _battleReport.pivot = Vector2.one;
        _battleReport.anchoredPosition = ReportHome;
        _battleReportGrip = Rect("ReportHeader", shell.transform, 10, 3, 210, 46);
        Heading("Title", _battleReportGrip, "战斗统计", 28, 7, 1, 203, 44);
        Btn("Smaller", shell.transform, "−", 245f, 9f, 34f, 34f, () => ResizeBattleReport(-0.1f), BtnAlt);
        Btn("Larger", shell.transform, "+", 285f, 9f, 34f, 34f, () => ResizeBattleReport(0.1f), BtnAlt);
        _battleReportToggle = Btn("Toggle", shell.transform, "−", 326f, 9f, 43f, 34f, () =>
        {
            _reportOpen = !_reportOpen;
            RefreshBattleReport(CoopRoster.Snapshot());
        }, BtnAlt);
        Rule(shell.transform, 15, 50, ReportWidth - 30);

        _battleReportBody = Rect("Body", shell.transform, 0f, 53f, ReportWidth, 0f);
        var body = _battleReportBody.gameObject;
        Img("Vitals", body.transform, Inset, 12, 4, 356, 73);
        _battleHealth = Txt("Health", body.transform, "", 22, 22f, 12f, 332f, 34f, null, TextAlignmentOptions.MidlineLeft);
        var bar = Img("HealthBar", body.transform, CoopUiSkin.ColorFromRgb(23, 23, 36), 22f, 53f, 336f, 12f);
        _battleHealthFill = Img("Fill", bar.transform, new Color(0.92f, 0.41f, 0.42f), 0f, 0f, 0f, 12f)
            .GetComponent<RectTransform>();

        _battleRankTitle = Txt("RankTitle", body.transform, "本场伤害排行", 20, 14f, 83f, 350f, 30f, Dim,
            TextAlignmentOptions.MidlineLeft);
        for (int index = 0; index < 8; index++)
        {
            var row = Img($"Rank{index}", body.transform, Inset, 12f, 118f + index * 32f, 356f, 29f);
            var name = Txt("Name", row.transform, "", 19, 6f, 0f, 242f, 29f, null, TextAlignmentOptions.MidlineLeft);
            name.overflowMode = TextOverflowModes.Ellipsis;
            var score = Txt("Damage", row.transform, "", 19, 248f, 0f, 102f, 29f, null, TextAlignmentOptions.MidlineRight);
            BattleRanks.Add((name, score));
        }

        _battleReport.gameObject.SetActive(false);
    }

    private static bool CanShowBattleReport() => CanShowField && CoopSession.ShowPanels && CoopSession.InBattle &&
        (CoopSession.ShowDamage || CoopSession.SyncHp) && SceneSwitcher.Instance.CurrentSceneType == SceneType.Battle;

    private static void RefreshBattleReport(List<CoopPlayer> players)
    {
        if (_battleReport == null || _battleReportBody == null)
            return;

        bool show = CanShowBattleReport();
        _battleReport.gameObject.SetActive(show);
        if (!show)
            return;

        if (!_reportMoved)
            _battleReport.anchoredPosition = DefaultBattleReportPosition();
        _battleReportToggle!.text = _reportOpen ? "−" : "+";
        _battleReportBody.gameObject.SetActive(_reportOpen);
        if (!_reportOpen)
        {
            _battleReport.sizeDelta = new Vector2(ReportWidth, 55f);
            ApplyWindowZoom(_battleReport, _reportScale);
            return;
        }

        var health = EnemySync.BattleHealth();
        bool showHealth = CoopSession.SyncHp && health.Capacity > 0;
        _battleHealth!.text = showHealth ? $"敌方剩余血量  {health.Remaining} / {health.Capacity}" : "敌方剩余血量  —";
        float fraction = showHealth ? Mathf.Clamp01((float)health.Remaining / health.Capacity) : 0f;
        _battleHealthFill!.sizeDelta = new Vector2(336f * fraction, 12f);

        var ranking = CoopSession.ShowDamage
            ? players.Select((player, index) => (player, index,
                damage: player.Id == CoopRoster.SelfId ? EnemySync.LocalDamage : Math.Max(0L, player.Damage)))
                .OrderByDescending(row => row.damage).Take(BattleRanks.Count).ToList()
            : null;
        int count = ranking?.Count ?? 0;
        _battleRankTitle!.gameObject.SetActive(ranking != null);
        for (int index = 0; index < BattleRanks.Count; index++)
        {
            var (name, damage) = BattleRanks[index];
            name.transform.parent.gameObject.SetActive(index < count);
            if (index >= count)
                continue;
            var entry = ranking![index];
            name.text = $"{index + 1}  <color={CoopDamageFeedback.ColorAt(entry.index)}>● {CoopInspection.SafeName(entry.player.Name)}</color>";
            damage.text = entry.damage.ToString();
        }
        float bodyHeight = ranking == null ? 82f : 123f + 32f * count;
        _battleReportBody.sizeDelta = new Vector2(ReportWidth, bodyHeight);
        _battleReport.sizeDelta = new Vector2(ReportWidth, 53f + bodyHeight);
        ApplyWindowZoom(_battleReport, _reportScale);
    }

    private static void ResizeBattleReport(float amount)
    {
        _reportScale = Mathf.Clamp(_reportScale + amount, 0.8f, 1.3f);
        ApplyWindowZoom(_battleReport!, _reportScale);
    }

    private static void ResetBattleReport()
    {
        _reportScale = 1f;
        _reportOpen = true;
        _reportMoved = false;
        _battleReport!.anchoredPosition = DefaultBattleReportPosition();
        _battleReport.localScale = Vector3.one;
        ClampWindow(_battleReport);
    }

    private static Vector2 DefaultBattleReportPosition()
    {
        var indicator = BaseMonoManager<EnemyGenerator>.Instance?.indicatorUI;
        var row = indicator != null ? indicator.rectParent : null;
        if (row == null || !row.gameObject.activeInHierarchy || row.childCount == 0)
            return ReportHome;

        var root = _root!.GetComponent<RectTransform>();
        var canvas = row.GetComponentInParent<Canvas>();
        var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        float y = ReportHome.y;
        for (int i = 0; i < row.childCount; i++)
        {
            var slot = row.GetChild(i).GetComponent<RectTransform>();
            if (slot == null || !slot.gameObject.activeInHierarchy)
                continue;
            var world = slot.TransformPoint(new Vector3(slot.rect.xMin, slot.rect.yMin, 0f));
            var screen = RectTransformUtility.WorldToScreenPoint(camera, world);
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, null, out var local))
                y = Mathf.Min(y, local.y - root.rect.yMax - 12f);
        }
        return new Vector2(ReportHome.x, y);
    }
}
