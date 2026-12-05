using System;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PVZCard.Coop.Android;

[HarmonyPatch(typeof(SettingPanel), nameof(SettingPanel.OpenSetting))]
internal static class CoopSaveSettings
{
    private const string ButtonName = "CoopSaveGameButton";

    private static void Postfix(SettingPanel __instance)
    {
        try
        {
            RefreshButton(__instance);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] settings save button unavailable: {e.Message}");
        }
    }

    private static void RefreshButton(SettingPanel panel)
    {
        var template = panel.backtoMenuButton;
        if (template == null || template.GetComponent<RectTransform>() is not { } source || source.parent == null)
            return;

        var existing = source.parent.Find(ButtonName);
        bool show = CoopRuntime.Host is { Running: true } && CoopSession.RunActive;
        if (existing != null)
        {
            existing.gameObject.SetActive(show);
            return;
        }
        if (!show)
            return;

        var clone = UnityEngine.Object.Instantiate(template, source.parent);
        clone.name = ButtonName;
        var button = clone.GetComponentInChildren<Button>(true);
        var rect = clone.GetComponent<RectTransform>();
        if (button == null || rect == null)
        {
            UnityEngine.Object.Destroy(clone);
            return;
        }

        float row = source.rect.height + 12f;
        var restart = panel.SLbutton?.GetComponent<RectTransform>();
        if (restart != null && restart.parent == source.parent)
            row = Mathf.Max(row, Mathf.Abs(restart.anchoredPosition.y - source.anchoredPosition.y));
        rect.anchoredPosition = source.anchoredPosition + Vector2.up * (row * 2f);
        foreach (var label in clone.GetComponentsInChildren<TMP_Text>(true))
            label.text = "保存游戏";
        foreach (var label in clone.GetComponentsInChildren<Text>(true))
            label.text = "保存游戏";
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener((Action)(() =>
        {
            if (CoopRuntime.Host is not { Running: true } host)
                return;
            panel.CloseSetting();
            host.RequestCheckpoint();
        }));
        button.interactable = true;
        clone.SetActive(true);
    }
}
