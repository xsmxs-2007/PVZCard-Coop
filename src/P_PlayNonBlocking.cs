using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(OpponentAI), "PlayNonBlockingDialogue")]
internal static class P_PlayNonBlocking
{
	private static bool Prefix(ref bool __result)
	{
		if (!P_SpeakId.Skip())
		{
			return true;
		}
		__result = false;
		return false;
	}
}
