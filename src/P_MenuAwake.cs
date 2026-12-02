using System;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(MainMenuPanel), "Awake")]
internal static class P_MenuAwake
{
	private static void Postfix(MainMenuPanel __instance)
	{
		try
		{
			CoopMenuButton.Install(__instance);
		}
		catch (Exception ex)
		{
			Log.Error("install menu button: " + ex);
		}
	}
}
