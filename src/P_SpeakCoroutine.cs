using System.Collections;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(OpponentAI), "Speak")]
internal static class P_SpeakCoroutine
{
	private static bool Prefix(ref IEnumerator __result)
	{
		if (!P_SpeakId.Skip())
		{
			return true;
		}
		__result = Empty();
		return false;
	}

	private static IEnumerator Empty()
	{
		yield break;
	}
}
