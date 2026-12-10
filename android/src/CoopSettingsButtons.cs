using System;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PVZCard.Coop.Android;

[HarmonyPatch(typeof(SettingPanel), nameof(SettingPanel.OpenSetting))]
internal static class CoopSettingsButtons
{
    private static void Postfix(SettingPanel __instance)
    {
        try
        {
            RefreshButtons(__instance);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] settings buttons unavailable: {e.Message}");
        }
    }

    private static void RefreshButtons(SettingPanel panel)
    {
        var template = panel.backtoMenuButton;
        if (template == null || template.GetComponent<RectTransform>() is not { } source || source.parent == null)
            return;

        float row = source.rect.height + 12f;
        var restart = panel.SLbutton?.GetComponent<RectTransform>();
        if (restart != null && restart.parent == source.parent)
            row = Mathf.Max(row, Mathf.Abs(restart.anchoredPosition.y - source.anchoredPosition.y));

        bool canSave = CoopRuntime.Host is { Running: true } && CoopSession.RunActive;
        SetButton(source, "CoopSaveGameButton", "保存游戏", row * 2f, canSave, () =>
        {
            if (CoopRuntime.Host is not { Running: true } host)
                return;
            panel.CloseSetting();
            host.RequestCheckpoint();
        });
        SetButton(source, "CoopLobbySettingsButton", "联机大厅", row * (canSave ? 3f : 2f),
            CoopRuntime.IsConnected || CoopSession.RunActive, () =>
            {
                panel.CloseSetting();
                CoopUi.OpenLobby();
            });
    }

    private static void SetButton(RectTransform source, string name, string title, float offset, bool show, Action onClick)
    {
        var existing = source.parent.Find(name);
        if (existing == null && !show)
            return;

        var clone = existing == null ? UnityEngine.Object.Instantiate(source.gameObject, source.parent) : existing.gameObject;
        if (existing == null)
        {
            var button = clone.GetComponentInChildren<Button>(true);
            if (button == null)
            {
                UnityEngine.Object.Destroy(clone);
                return;
            }
            clone.name = name;
            foreach (var label in clone.GetComponentsInChildren<TMP_Text>(true))
                label.text = title;
            foreach (var label in clone.GetComponentsInChildren<Text>(true))
                label.text = title;
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(onClick);
            button.interactable = true;
        }
        clone.GetComponent<RectTransform>().anchoredPosition = source.anchoredPosition + Vector2.up * offset;
        clone.SetActive(show);
    }
}
