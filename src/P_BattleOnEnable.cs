using Game.Scene.Battle;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(BattleManager), "OnEnable")]
internal static class P_BattleOnEnable
{
	private static void Postfix()
	{
		Log.Info("BattleManager.OnEnable (listener added)");
	}
}
