using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(SceneStart), "OnEnter")]
internal static class P_SceneStart
{
	private static bool Prefix()
	{
		if ((CoopConfig.Current.skipIntro || CoopSession.I.ResumeFlow) && CoopSession.I.RunActive)
		{
			CoopSession.I.SkipIntroPending = true;
			Log.Info("skip intro requested (deferred)");
			return false;
		}
		return true;
	}
}
