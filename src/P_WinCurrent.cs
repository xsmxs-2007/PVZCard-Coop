using Game.Scene.Battle;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(GameProgressManager), "WinCurrentGame")]
internal static class P_WinCurrent
{
	private static void Prefix()
	{
		Log.Info("WinCurrentGame called");
		CoopSession.I.LastWinCurrentAt = Time.realtimeSinceStartup;
	}
}
