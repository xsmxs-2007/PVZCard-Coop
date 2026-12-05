using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Cards;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace PVZCard.Coop;

internal static class MobilePirateWaves
{
    private static readonly Dictionary<int, List<BattleConfig.CardSet>> Recipes = new();
    private static int appliedThrough = -1;

    internal static bool Active(CoopSession session) =>
        session.IsClient && session.MobileRoom && session.MobilePirateSummons &&
        session.RunActive && session.InBattle && session.LastBattleConfig == "beach_boss_fight";

    internal static void Reset()
    {
        Recipes.Clear();
        appliedThrough = -1;
    }

    internal static void Receive(CoopSession session, JToken payload)
    {
        if (!Active(session) || payload?["battleId"]?.Value<int>() != session.CurrentBattleId ||
            payload["waves"] is not JArray waves)
            return;
        foreach (var wave in waves.OfType<JObject>())
        {
            int turn = wave.Value<int?>("turn") ?? -1;
            if (turn <= appliedThrough || Recipes.ContainsKey(turn) ||
                wave["cards"] is not JArray { Count: <= 32 } entries)
                continue;
            var recipe = new List<BattleConfig.CardSet>(entries.Count);
            var columns = new HashSet<int>();
            foreach (var entry in entries.OfType<JObject>())
            {
                int col = entry.Value<int?>("col") ?? -1;
                var type = (CardType)(entry.Value<int?>("type") ?? 0);
                if (col is >= 0 and < 32 && (int)type > 0 && Enum.IsDefined(typeof(CardType), type) && columns.Add(col))
                    recipe.Add(new BattleConfig.CardSet { col = col, type = type });
            }
            if (recipe.Count == entries.Count)
                Recipes.Add(turn, recipe);
        }
    }

    internal static bool Contains(int turn) => Recipes.ContainsKey(turn);

    internal static bool TryUse(int turn, out List<BattleConfig.CardSet> recipe)
    {
        if (!Recipes.Remove(turn, out recipe))
            return false;
        appliedThrough = turn;
        Log.Info($"mobile pirate summons applied turn={turn} cards={recipe.Count}");
        return true;
    }

    internal static IEnumerator WaitForRecipe(CoopSession session, int turn, IEnumerator native)
    {
        int battle = session.CurrentBattleId;
        try
        {
            while (Active(session) && session.CurrentBattleId == battle && !Contains(turn))
            {
                // When the host's board has finished, it no longer runs the generator.
                // A surviving player must still be able to play their own battle.
                if (session.Players.Any(player => player.host && (player.dead || player.won)))
                    break;
                yield return null;
            }
            if (session.RunActive && session.InBattle && session.CurrentBattleId == battle)
                while (native.MoveNext())
                    yield return native.Current;
        }
        finally
        {
            (native as IDisposable)?.Dispose();
        }
    }
}

[HarmonyPatch(typeof(SpecialLevelDesign), "OnBattleEnd")]
internal static class P_WaitForMobilePirateWave
{
    private static readonly AccessTools.FieldRef<SpecialLevelDesign, AutoBattleConfigGenerator> Generator =
        AccessTools.FieldRefAccess<SpecialLevelDesign, AutoBattleConfigGenerator>("summonGenerator");
    private static readonly AccessTools.FieldRef<AutoBattleConfigGenerator, int> Turn =
        AccessTools.FieldRefAccess<AutoBattleConfigGenerator, int>("_turnIndex");

    private static void Postfix(SpecialLevelDesign __instance, ref IEnumerator __result)
    {
        var session = CoopSession.I;
        if (__result != null && MobilePirateWaves.Active(session) && Generator(__instance) is { } generator)
            __result = MobilePirateWaves.WaitForRecipe(session, Turn(generator), __result);
    }
}
