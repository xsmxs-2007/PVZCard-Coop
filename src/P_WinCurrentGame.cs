using System;
using Game.Scene.Battle;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(GameProgressManager), "WinCurrentGame")]
internal static class P_WinCurrentGame
{
	private static bool Prefix()
	{
		try
		{
			CoopSession i = CoopSession.I;
			if (!i.RunActive || !i.InBattle)
			{
				return true;
			}
			if (i.LocalDead && !i.ForceWinGate)
			{
				i.ReportDownedHostWavesFinished();
				return false;
			}
			if (!i.CfgAutoWinAll && !i.ForceWinGate)
			{
				i.OnWinDeferred();
				return false;
			}
			i.OnLocalWin();
			if (i.IsHost)
			{
				i.MaybeAllWon();
			}
		}
		catch (Exception ex)
		{
			Log.Error("win gate: " + ex);
		}
		return true;
	}

	private static void Postfix(bool __runOriginal)
	{
		try
		{
			CoopSession i = CoopSession.I;
			if (__runOriginal && !i.PendingWin)
			{
				i.OnLocalWin();
			}
		}
		catch (Exception ex)
		{
			Log.Error("win patch: " + ex);
		}
	}
}
