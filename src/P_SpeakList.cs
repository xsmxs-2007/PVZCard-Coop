using System;
using System.Collections.Generic;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(OpponentAI), "ISpeak", new Type[] { typeof(List<string>) })]
internal static class P_SpeakList
{
	private static bool Prefix()
	{
		return !P_SpeakId.Skip();
	}
}
