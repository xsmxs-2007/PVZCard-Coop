using System.Reflection;
using HarmonyLib;
using CardSets = Il2CppSystem.Collections.Generic.List<BattleConfig.CardSet>;

namespace PVZCard.Coop.Android;

[HarmonyPatch]
internal static class PirateSummonRecipePatch
{
    private static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(AutoBattleConfigGenerator), nameof(AutoBattleConfigGenerator.GetNext), [typeof(int)]);

    [HarmonyPostfix]
    private static void Postfix(int turnIndex, CardSets? __result)
    {
        if (CoopRuntime.Host is { } host && CoopSession.InBattle &&
            CoopSession.LastBattleConfig == "beach_boss_fight")
            host.PublishPirateSummon(turnIndex, __result);
    }
}
