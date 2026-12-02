using System;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(OpponentAI), "ISpeak", new Type[] { typeof(OponentSpeakSequence) })]
internal static class P_SpeakSeq
{
	private static bool Prefix()
	{
		return !P_SpeakId.Skip();
	}
}
