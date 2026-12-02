using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(SpriteButton), "OnPointerClick")]
internal static class P_SpriteButtonClick
{
	private static bool Prefix()
	{
		return !CoopUI.BlocksPointer;
	}
}
