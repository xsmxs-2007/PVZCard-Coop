using Game;
using HarmonyLib;

namespace PVZCard.Coop.Android;

/// <summary>
/// Keep personal streams separate for the lifetime of the co-op run, including a brief reconnect.
/// The battle deck uses the same seed derivation as the Windows host.
/// </summary>
[HarmonyPatch(typeof(RunSeedManager), nameof(RunSeedManager.NextSeed))]
internal static class RunSeedManagerNextSeedSaltPatch
{
    [HarmonyPostfix]
    private static void Postfix(string streamKey, ref int __result)
    {
        if (!CoopSession.RunActive ||
            streamKey is not ("battle_deck" or "initial_deck" or "deck" or "card_reward" or "store" or "chest_reward"))
            return;

        string id = CoopPlugin.Settings.PlayerId;
        uint playerSalt = 2166136261u;
        foreach (char character in id)
        {
            playerSalt = unchecked((playerSalt ^ character) * 16777619u);
        }

        __result = streamKey == "battle_deck"
            ? CoopSeed.StreamSeed(__result, unchecked((int)playerSalt))
            : __result ^ unchecked((int)playerSalt) ^ -1640531527;
    }
}
