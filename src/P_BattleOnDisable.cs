using Game.Scene.Battle;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(BattleManager), "OnDisable")]
internal static class P_BattleOnDisable
{
	private static void Postfix()
	{
		Log.Info("BattleManager.OnDisable (listener removed)");
	}
}
