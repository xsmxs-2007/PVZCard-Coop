using System;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(SettingPanel), "SL")]
internal static class P_QuickRestart
{
	private static bool Prefix()
	{
		try
		{
			CoopSession i = CoopSession.I;
			if (i.Mode == CoopMode.None && !i.RunActive)
			{
				return true;
			}
			Log.Info("blocked quick restart in coop");
			CoopUI.Notify("联机中不能用「快速重开」（会让你和房主的进度错开）", new Color(1f, 0.72f, 0.45f), 5f);
			return false;
		}
		catch (Exception ex)
		{
			Log.Error("restart gate: " + ex);
			return true;
		}
	}
}
