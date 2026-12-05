using System;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(SettingPanel), "OpenSetting")]
internal static class P_OpenSettingCoop
{
	private static void Postfix(SettingPanel __instance)
	{
		try
		{
			CoopSession i = CoopSession.I;
			UpdateSaveButton(__instance, i);
			if ((i.Mode == CoopMode.None && !i.RunActive) || __instance == null || __instance.SLbutton == null)
			{
				return;
			}
			GameObject sLbutton = __instance.SLbutton;
			if (!sLbutton.activeSelf)
			{
				sLbutton.SetActive(value: true);
			}
			Button button = sLbutton.GetComponent<Button>();
			if (button == null)
			{
				button = sLbutton.GetComponentInChildren<Button>(includeInactive: true);
			}
			if (button != null)
			{
				button.interactable = false;
				Graphic targetGraphic = button.targetGraphic;
				if (targetGraphic != null)
				{
					targetGraphic.color = new Color(0.75f, 0.75f, 0.75f, 0.45f);
				}
			}
			Text componentInChildren = sLbutton.GetComponentInChildren<Text>(includeInactive: true);
			if (componentInChildren != null && componentInChildren.text.IndexOf("禁用", StringComparison.Ordinal) < 0)
			{
				componentInChildren.text = "快速重开·禁用";
				componentInChildren.fontSize = Mathf.Max(14, Mathf.RoundToInt((float)componentInChildren.fontSize * 0.85f));
				componentInChildren.horizontalOverflow = HorizontalWrapMode.Overflow;
				componentInChildren.verticalOverflow = VerticalWrapMode.Overflow;
			}
			try
			{
				TextMeshProUGUI componentInChildren2 = sLbutton.GetComponentInChildren<TextMeshProUGUI>(includeInactive: true);
				if (componentInChildren2 != null && componentInChildren2.text.IndexOf("禁用", StringComparison.Ordinal) < 0)
				{
					componentInChildren2.text = "快速重开·禁用";
					componentInChildren2.fontSize = Mathf.Max(14f, componentInChildren2.fontSize * 0.85f);
					componentInChildren2.enableWordWrapping = false;
					componentInChildren2.overflowMode = TextOverflowModes.Overflow;
				}
			}
			catch
			{
			}
			Log.Info("quick restart button disabled for coop");
		}
		catch (Exception ex)
		{
			Log.Error("setting gate: " + ex.Message);
		}
	}

	private static void UpdateSaveButton(SettingPanel panel, CoopSession session)
	{
		if (panel == null || AccessTools.Field(typeof(SettingPanel), "backtoMenuButton")?.GetValue(panel) is not GameObject template ||
			template.transform.parent == null) return;
		const string name = "CoopSaveGameButton";
		var existing = template.transform.parent.Find(name);
		bool show = session.IsHost && session.RunActive && !session.RunStarting;
		if (!show)
		{
			if (existing != null) existing.gameObject.SetActive(false);
			return;
		}
		if (existing != null)
		{
			existing.gameObject.SetActive(true);
			return;
		}

		var clone = UnityEngine.Object.Instantiate(template, template.transform.parent);
		clone.name = name;
		var button = clone.GetComponentInChildren<Button>(true);
		if (button == null || clone.transform is not RectTransform rect || template.transform is not RectTransform source)
		{
			UnityEngine.Object.Destroy(clone);
			return;
		}
		float row = source.rect.height + 12f;
		if (panel.SLbutton != null && panel.SLbutton.transform is RectTransform restart && restart.parent == source.parent)
			row = Mathf.Max(row, Mathf.Abs(restart.anchoredPosition.y - source.anchoredPosition.y));
		rect.anchoredPosition = source.anchoredPosition + Vector2.up * (row * 2f);
		foreach (var label in clone.GetComponentsInChildren<TMP_Text>(true)) label.text = "保存游戏";
		foreach (var label in clone.GetComponentsInChildren<Text>(true)) label.text = "保存游戏";
		button.onClick = new Button.ButtonClickedEvent();
		button.onClick.AddListener(() =>
		{
			panel.CloseSetting();
			CoopSession.I.RequestSave();
		});
		button.interactable = true;
		clone.SetActive(true);
	}
}
