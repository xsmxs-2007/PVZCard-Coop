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
}
