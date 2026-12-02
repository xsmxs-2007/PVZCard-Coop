using System;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(MainMenuPanel), "StartNewGame")]
internal static class P_StartNewGame
{
	private static bool Prefix()
	{
		try
		{
			if (CoopSession.I.Mode == CoopMode.None)
			{
				return true;
			}
			Log.Info("blocked StartNewGame while in a coop room");
			CoopUI.Notify("联机房间中请由房主点「开始游戏」；自己开单机局会导致不同步", new Color(1f, 0.72f, 0.45f), 6f);
			return false;
		}
		catch (Exception ex)
		{
			Log.Error("newgame gate: " + ex);
			return true;
		}
	}
}
