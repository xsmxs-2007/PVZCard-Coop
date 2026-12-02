using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(SaveManager), "ClearCurrent")]
internal static class P_ClearCurrent
{
	private static bool Prefix()
	{
		return !CoopSession.I.RunActive;
	}
}
