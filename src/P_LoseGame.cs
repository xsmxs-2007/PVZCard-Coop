using System;
using Game;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(RogueManager), "LoseGame")]
internal static class P_LoseGame
{
	private static bool Prefix()
	{
		CoopSession i = CoopSession.I;
		if (!i.RunActive)
		{
			return true;
		}
		try
		{
			i.OnLocalDeath();
		}
		catch (Exception ex)
		{
			Log.Error("lose game patch: " + ex);
		}
		if (i.AllPlayersDead())
		{
			Log.Info("all players dead -> end run");
			return true;
		}
		return false;
	}
}
