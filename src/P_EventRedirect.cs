using Game;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(RogueManager), "ShouldRedirectEventNodeToStore")]
internal static class P_EventRedirect
{
	private static void Postfix(ref bool __result)
	{
		CoopSession i = CoopSession.I;
		if (i.RunActive)
		{
			if (i.IsClient)
			{
				__result = i.PendingEventToStore;
			}
			else
			{
				i.LastEventToStore = __result;
			}
		}
	}
}
