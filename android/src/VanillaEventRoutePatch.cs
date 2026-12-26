using HarmonyLib;

namespace PVZCard.Coop.Android;

[HarmonyPatch(typeof(ChapterThreeEventBridge), nameof(ChapterThreeEventBridge.ReplaceCurrentNode))]
internal static class VanillaEventRoutePatch
{
    private static bool Prefix(int __0) => !CoopSession.VoteVanillaEventRoute(__0);
}
