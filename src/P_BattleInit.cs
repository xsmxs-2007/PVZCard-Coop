using System;
using Game.Scene.Battle;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(SceneBattle), "Init")]
internal static class P_BattleInit
{
	private static void Postfix(BattleConfig config)
	{
		try
		{
			CoopSession.I.OnBattleSceneInit(config);
		}
		catch (Exception ex)
		{
			Log.Error("battle init patch: " + ex);
		}
	}
}
