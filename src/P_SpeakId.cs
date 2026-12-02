using System;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(OpponentAI), "ISpeak", new Type[] { typeof(string) })]
internal static class P_SpeakId
{
	private static bool Prefix()
	{
		return !Skip();
	}

	internal static bool Skip()
	{
		try
		{
			CoopSession i = CoopSession.I;
			return i.RunActive && i.InBattle && i.CfgSkipDialogue;
		}
		catch
		{
			return false;
		}
	}
}
