using Game.Scene.Battle;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(PlayerInput), "get_EndMyTurn")]
internal static class P_EndMyTurnKey
{
	private static void Postfix(ref bool __result)
	{
		CoopSession i = CoopSession.I;
		if (i.RunActive && i.InBattle && (i.CfgSyncTurn || i.LocalDead))
		{
			__result = false;
		}
	}
}
