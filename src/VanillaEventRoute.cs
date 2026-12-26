using System.Collections.Generic;
using System.Linq;

namespace PVZCard.Coop;

internal sealed class VanillaEventRoute(int battleId)
{
    internal const string EventId = "third_chapter_snow_covered_signpost";
    internal const string VoteMessage = "vanillaRouteVote";
    internal const string ResultMessage = "vanillaRouteResult";

    private readonly Dictionary<string, int> votes = new();
    internal int BattleId { get; } = battleId;
    internal int Result { get; private set; } = -1;
    internal bool TravelApplied { get; set; }
    internal bool Applying { get; private set; }
    internal bool Applied { get; private set; }

    internal void Vote(string player, int choice)
    {
        if (Result < 0 && choice is >= 0 and <= 2)
            votes[player] = choice;
    }

    internal bool Resolve(IEnumerable<string> connected, string host)
    {
        if (Result >= 0)
            return false;
        var players = connected.ToArray();
        if (players.Length == 0 || players.Any(player => !votes.ContainsKey(player)))
            return false;

        int hostChoice = votes[host];
        Result = players.GroupBy(player => votes[player])
            .OrderByDescending(choice => choice.Count())
            .ThenByDescending(choice => choice.Key == hostChoice)
            .ThenBy(choice => choice.Key)
            .First().Key;
        return true;
    }

    internal void ReceiveResult(int choice)
    {
        if (Result < 0 && choice is >= 0 and <= 2)
            Result = choice;
        ApplyResult();
    }

    internal void ApplyResult()
    {
        if (!TravelApplied || Result < 0 || Applied || Applying)
            return;
        Applying = true;
        try
        {
            Applied = ChapterThreeEventBridge.ReplaceCurrentNode(Result);
            if (Applied && SingletonBasePanel<GameEventPanel>.HasInstance)
                SingletonBasePanel<GameEventPanel>.Instance.ClosePanel();
        }
        finally
        {
            Applying = false;
        }
    }
}
