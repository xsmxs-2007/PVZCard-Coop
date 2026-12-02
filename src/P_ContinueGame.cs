using System;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(MainMenuPanel), "ContinueGame")]
internal static class P_ContinueGame
{
	private static bool Prefix()
	{
		try
		{
			if (CoopSession.I.Mode == CoopMode.None)
			{
				return true;
			}
			Log.Info("blocked ContinueGame while in a coop room");
			CoopUI.Notify("联机房间中不能继续单人存档，请等房主开始游戏（或先解散/退出房间）", new Color(1f, 0.72f, 0.45f), 6f);
			return false;
		}
		catch (Exception ex)
		{
			Log.Error("continue gate: " + ex);
			return true;
		}
	}
}
