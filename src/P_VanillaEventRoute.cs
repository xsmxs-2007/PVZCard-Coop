using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(ChapterThreeEventBridge), nameof(ChapterThreeEventBridge.ReplaceCurrentNode))]
internal static class P_VanillaEventRoute
{
    private static bool Prefix(int __0) => !CoopSession.I.VoteVanillaEventRoute(__0);
}
