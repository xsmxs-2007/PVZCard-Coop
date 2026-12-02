using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(SaveManager), "SaveCurrent")]
internal static class P_SaveCurrent
{
	private static bool Prefix()
	{
		if (!CoopSession.I.ForceSave)
		{
			return !CoopSession.I.RunActive;
		}
		return true;
	}
}
