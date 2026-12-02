using System;
using Game.Cards.Buff;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(Buff_Ice), "OnLayerChange")]
internal static class P_IceLayerChange
{
	private static bool Prefix(Buff_Ice __instance, int newVal)
	{
		try
		{
			if (__instance == null)
			{
				return false;
			}
			if (!SharedEnemies.BuffsOn || !SharedEnemies.TryGetIdOf(__instance.card, out _))
			{
				return true;
			}
			if (SharedEnemies.ApplyingRemote)
			{
				return false;
			}
			if (!CoopSession.I.IsHost)
			{
				return false;
			}
			if (newVal < __instance.Threshold || __instance.card.SkillManager.IsContainsSkill(typeof(Buff_Freeze)))
			{
				return false;
			}
			__instance.Freeze();
			int inc = CoopSession.I.CfgFreezeGrowth ? Mathf.Max(1, SharedEnemies.PlayerCount) : 1;
			GameManager.Instance.WaitToNextFrame(delegate
			{
				__instance.Threshold += inc;
				__instance.Layer = 0;
			});
			Log.Info("freeze: next threshold +" + inc + " (players=" + SharedEnemies.PlayerCount + ")");
		}
		catch (Exception ex)
		{
			Log.Error("ice layer change: " + ex.Message);
		}
		return false;
	}
}
