using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(SceneSwitcher), "AppendSwitchToCmd")]
internal static class P_AppendSwitch
{
	private static void Prefix(SceneType sceneType, ref bool __state)
	{
		try
		{
			SceneSwitcher instance = SceneSwitcher.Instance;
			Log.Info("switch request " + sceneType.ToString() + " switching=" + (instance != null && instance.IsSwitching));
		}
		catch
		{
		}
	}
}
