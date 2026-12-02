using Game.Scene.Battle;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(BattleManager), "OnGameWin")]
internal static class P_OnGameWin
{
	private static void Prefix(BattleManager __instance)
	{
		try
		{
			CoopSession.I.WinChainStarted = true;
			Log.Info("OnGameWin coroutine start");
		}
		catch
		{
		}
	}
}
