#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using Game.Cards;
using Game.Scene.Battle;
using UnityEngine;
#if PVZCOOP_ANDROID
using System.Text.Json;
using PVZCard.Coop.Android;
#else
using Newtonsoft.Json;
#endif

namespace PVZCard.Coop;

internal sealed class TeamMember(string id, bool onMap, bool fighting, bool dead, bool won)
{
    internal readonly string Id = id;
    internal readonly bool OnMap = onMap, Fighting = fighting, Dead = dead, Won = won;
}

internal sealed class TeamRequest
{
    public string action = "", target = "", transaction = "";
    public int battle, choice, revision;
    public TeamCard? card;
}

internal sealed class CardTrade
{
    public string id = "", first = "", second = "";
    public TeamCard? left, right;
    public int revision;
    public bool acceptedLeft, acceptedRight;
    internal bool Staging => acceptedLeft && acceptedRight;
    internal bool Includes(string id) => first == id || second == id;
}

internal sealed class TeamState
{
    public int battle;
    public CardTrade? trade;
    public Dictionary<string, string> completed = new();
    public Dictionary<string, int> energy = new();
    public Dictionary<string, int> votes = new();
    public int[] relics = new int[3];
    public bool voting;
    public int winner;
}

// Only the room owner adjudicates requests. TeamState is sent reliably after each decision.
internal static partial class TeamPlay
{
    internal const int Trade = 1, Ghost = 2, Relics = 4;
    internal static readonly string[] RuleNames = { "卡牌交易", "幽灵模式", "团队遗物" };
    internal static readonly string[] RelicNames = { "晨光露珠", "三叶书签", "金盏花盆" };
    internal static readonly string[] RelicEffects = { "开战时多获得 1 阳光", "开战时额外抽 1 张牌", "开战时多获得 10 金币" };
    internal static readonly string[] Gifts = { "赠送 1 阳光", "全场友方获得 2 护甲", "额外抽 1 张牌" };
    internal static int Rules;
    internal static TeamState State { get; private set; } = new();
    internal static bool Enabled(int flag) => (Rules & flag) != 0;
    internal static bool BlocksMap => State.trade != null || State.voting || rewardDue;
    internal static int Energy => State.energy.TryGetValue(Self, out int energy) ? energy : 0;
    internal static int[] SavedRelics => (int[])State.relics.Clone();

    private static bool rewardDue, wonBattle;
    private static int lastEnergyTurn, bonusBattle;
    private static float tradeDeadline, nextCheck;
    private static readonly HashSet<string> staged = new();
    private static readonly Queue<TeamRequest> requests = new();
    private static readonly Queue<int> incomingGifts = new();
    private static readonly HashSet<string> receivedGifts = new();

#if PVZCOOP_ANDROID
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    internal static string Encode<T>(T value) => JsonSerializer.Serialize(value, Json);
    private static T? Decode<T>(string value) => JsonSerializer.Deserialize<T>(value, Json);
#else
    internal static string Encode<T>(T value) => JsonConvert.SerializeObject(value);
    private static T? Decode<T>(string value) => JsonConvert.DeserializeObject<T>(value);
#endif

    internal static void Reset(int[]? relics = null)
    {
        FinishSwap(false);
        currentTrade = consent = "";
        wasVoting = false;
        State = new TeamState();
        if (relics is { Length: 3 } && relics.All(count => count is >= 0 and <= 100))
            State.relics = (int[])relics.Clone();
        rewardDue = wonBattle = false;
        lastEnergyTurn = bonusBattle = -1;
        nextCheck = 0;
        staged.Clear();
        requests.Clear();
        incomingGifts.Clear();
        receivedGifts.Clear();
        TeamMenu.Close();
    }

    internal static void Travel(int battle, bool elite = false)
    {
        if (State.battle == battle) return;
        currentTrade = consent = "";
        wasVoting = false;
        FinishSwap(false);
        State.battle = battle;
        State.energy.Clear();
        State.trade = null;
        State.votes.Clear();
        State.voting = false;
        wonBattle = false;
        rewardDue = elite && Enabled(Relics);
        lastEnergyTurn = -1;
        receivedGifts.Clear();
        incomingGifts.Clear();
        requests.Clear();
        TeamMenu.Close();
    }

    internal static void Send(string action, string target = "", int choice = 0, TeamCard? card = null)
    {
        var trade = State.trade;
        var command = new TeamRequest
        {
            action = action, target = target, choice = choice, battle = State.battle,
            transaction = trade?.id ?? "", revision = trade?.revision ?? 0, card = card
        };
        if (action == "confirm" && trade != null)
            consent = Encode(new { trade.id, trade.revision, trade.left, trade.right });
        if (action is "cancel" or "offer") consent = "";
        if (Owner) requests.Enqueue(command);
        else SendRemote(Encode(command));
    }

    internal static void Receive(string sender, string payload)
    {
        if (!Owner || Rules == 0 || payload.Length > 32768) return;
        var request = Decode<TeamRequest>(payload);
        if (request != null) Handle(sender, request);
    }

    private static void Handle(string sender, TeamRequest request)
    {
        if (!Running || request.battle != State.battle) return;
        var members = Members();
        var actor = members.Find(p => p.Id == sender);
        if (actor == null) return;
        var target = members.Find(p => p.Id == request.target && p != actor);
        var trade = State.trade;
        switch (request.action)
        {
            case "vote" when State.voting && actor.OnMap && request.choice is >= 0 and < 3:
                State.votes[sender] = request.choice;
                ResolveRelic(members);
                Publish();
                return;
            case "gift" when Enabled(Ghost) && actor is { Dead: true, Fighting: true } && target is { Fighting: true, Dead: false, Won: false }
                && request.choice is >= 0 and < 3 && State.energy.TryGetValue(sender, out int energy):
                int cost = request.choice + 1;
                if (energy < cost) return;
                State.energy[sender] -= cost;
                string receipt = Guid.NewGuid().ToString("N");
                if (target.Id == Self) ReceiveGift(State.battle, receipt, request.choice);
                else SendGift(target.Id, State.battle, receipt, request.choice);
                Publish();
                return;
            case "invite" when Enabled(Trade) && !BlocksMap && !Saving && actor.OnMap && target is { OnMap: true }:
                State.trade = new CardTrade { first = sender, second = target.Id, id = Guid.NewGuid().ToString("N") };
                staged.Clear();
                tradeDeadline = Time.unscaledTime + 90;
                Publish();
                return;
        }

        if (trade == null || !trade.Includes(sender) || trade.id != request.transaction) return;
        bool first = sender == trade.first;
        switch (request.action)
        {
            case "cancel" when !trade.Staging:
            case "failed" when trade.Staging:
                EndTrade(false);
                return;
            case "offer" when !trade.Staging && actor.OnMap && request.card?.Valid() == true:
                if (first) trade.left = request.card;
                else trade.right = request.card;
                trade.revision++;
                trade.acceptedLeft = trade.acceptedRight = false;
                break;
            case "confirm" when !trade.Staging && actor.OnMap && request.revision == trade.revision &&
                trade.left != null && trade.right != null:
                if (first) trade.acceptedLeft = true;
                else trade.acceptedRight = true;
                break;
            case "applied" when trade.Staging:
                staged.Add(sender);
                if (staged.Count == 2) EndTrade(true);
                return;
            default: return;
        }
        tradeDeadline = Time.unscaledTime + (trade.Staging ? 10 : 90);
        Publish();
    }

    private static void EndTrade(bool success)
    {
        var trade = State.trade!;
        if (success)
        {
            State.completed[trade.first] = State.completed[trade.second] = trade.id;
            InvalidateAutoSave();
        }
        State.trade = null;
        Publish();
    }

    private static void ResolveRelic(List<TeamMember> members)
    {
        if (members.Count == 0 || members.Any(p => !State.votes.ContainsKey(p.Id))) return;
        int result = members.GroupBy(p => State.votes[p.Id])
            .OrderByDescending(group => group.Count())
            .ThenByDescending(group => group.Key == State.votes[Self])
            .ThenBy(group => group.Key).First().Key;
        State.winner = result;
        State.relics[result]++;
        State.voting = false;
        InvalidateAutoSave();
    }

    internal static void TickHost(int turn)
    {
        if (!Running || Rules == 0) return;
        while (requests.Count != 0) Handle(Self, requests.Dequeue());
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + .2f;
        var members = Members();
        if (State.trade is { } trade && (Time.unscaledTime >= tradeDeadline ||
            members.Count(p => trade.Includes(p.Id) && p.OnMap) != 2))
            EndTrade(false);

        if (rewardDue)
        {
            wonBattle |= members.Any(p => p.Won);
            if (wonBattle && members.Count > 0 && members.All(p => p.OnMap))
            {
                rewardDue = false;
                State.voting = true;
                Publish();
            }
        }
        if (State.voting)
        {
            bool removed = false;
            foreach (var voter in State.votes.Keys.ToArray())
                if (!members.Any(member => member.Id == voter)) removed |= State.votes.Remove(voter);
            ResolveRelic(members);
            if (removed || !State.voting) Publish();
        }
        if (!Enabled(Ghost) || !members.Any(p => p.Fighting && !p.Dead && !p.Won)) return;
        bool changed = false;
        foreach (var player in members.Where(p => p.Dead && p.Fighting))
        {
            if (!State.energy.TryGetValue(player.Id, out int balance)) State.energy[player.Id] = 1;
            else if (turn > lastEnergyTurn) State.energy[player.Id] = Math.Min(6, balance + 1);
            else continue;
            changed = true;
        }
        lastEnergyTurn = Math.Max(lastEnergyTurn, turn);
        if (changed) Publish();
    }

    internal static void ReceiveGift(int battle, string receipt, int choice)
    {
        if (Enabled(Ghost) && battle == State.battle && choice is >= 0 and < 3 && receivedGifts.Add(receipt))
            incomingGifts.Enqueue(choice);
    }

    internal static void ApplyBenefits(bool ready)
    {
        if (!ready || State.battle <= 0 || (bonusBattle == State.battle && incomingGifts.Count == 0)) return;
        var manager = BaseMonoManager<BattleManager>.Instance;
        if (manager == null || manager.DeckMgr == null) return;
        if (bonusBattle != State.battle)
        {
            bonusBattle = State.battle;
            if (Enabled(Relics))
            {
                var levels = State.relics;
                if (levels[0] > 0) manager.AddSunCount(levels[0]);
                for (int i = 0; i < levels[1]; i++) manager.DeckMgr.DrawSingleCard();
                if (levels[2] > 0) BaseMonoManager<RogueManager>.Instance.GetPlayer().data.Money += levels[2] * 10;
            }
        }
        while (incomingGifts.Count > 0)
        {
            int choice = incomingGifts.Dequeue();
            if (choice == 0) manager.AddSunCount(1);
            if (choice == 1)
            {
                foreach (var grid in BaseMonoManager<GridManager>.Instance.grids)
                {
                    var unit = grid?.GetCardDriver();
                    if (unit != null && !unit.IsDead && unit.Card?.cardData is { IsFriendly: true } data)
                        data.Defence += 2;
                }
            }
            if (choice == 2) manager.DeckMgr.DrawSingleCard();
            Notice("幽灵支援 · " + Gifts[choice]);
        }
    }

    private static string currentTrade = "", consent = "";
    private static bool wasVoting;
    private static CardData? original;
    private static int originalSlot;

    // A peer can miss the final confirmation and resume after the host has already travelled.
    internal static string LastExchange(string id) =>
        State.completed.TryGetValue(id, out var tradeId) ? tradeId : "";

    internal static void ResumeExchange(string? id)
    {
        if (original != null && currentTrade != "" && id == currentTrade)
            FinishSwap(true);
    }

    internal static void Sync() => BroadcastState(Encode(State));

    private static void Publish()
    {
        BroadcastState(Encode(State));
        UpdateLocal();
    }

    internal static void ReceiveState(string payload)
    {
        if (Owner || payload.Length > 98304 || Decode<TeamState>(payload) is not { } state ||
            state.battle != State.battle || state.relics is not { Length: 3 } ||
            state.relics.Any(level => level is < 0 or > 100) || state.winner is < 0 or > 2 ||
            state.completed == null || state.energy == null || state.votes == null) return;
        State = state;
        UpdateLocal();
    }

    private static void UpdateLocal()
    {
        if (State.voting && !wasVoting) TeamMenu.OpenVote();
        if (wasVoting && !State.voting)
        {
            TeamMenu.Close();
            Notice("全队获得「" + RelicNames[State.winner] + "」");
        }
        wasVoting = State.voting;
        var trade = State.trade;
        if (currentTrade != "" && trade?.id != currentTrade)
        {
            bool success = State.completed.TryGetValue(Self, out string? id) && id == currentTrade;
            FinishSwap(success);
            TeamMenu.Close();
            Notice(success ? "卡牌交换完成" : "交易已取消");
            currentTrade = "";
        }
        if (trade == null || !trade.Includes(Self)) return;
        if (currentTrade != trade.id)
        {
            currentTrade = trade.id;
            consent = "";
            TeamMenu.OpenTrade();
        }
        if (!trade.Staging || original != null) return;
        var mine = trade.first == Self ? trade.left! : trade.right!;
        var theirs = trade.first == Self ? trade.right! : trade.left!;
        try
        {
            var inventory = TeamCard.Inventory;
            if (inventory == null || consent != Encode(new { trade.id, trade.revision, trade.left, trade.right }) ||
                !theirs.Valid() || Encode(TeamCard.Capture(mine.slot)) != Encode(mine))
            {
                Send("failed");
                return;
            }
            var incoming = theirs.Restore();
            originalSlot = mine.slot;
            original = inventory.CardList[originalSlot];
            inventory.CardList[originalSlot] = incoming;
            inventory.OnInventoryChange?.Invoke(inventory.CardList);
            Send("applied");
        }
        catch (Exception) { Send("failed"); }
    }

    private static void FinishSwap(bool success)
    {
        if (!success && original != null && TeamCard.Inventory is { } inventory && originalSlot < inventory.CardList.Count)
        {
            inventory.CardList[originalSlot] = original;
            inventory.OnInventoryChange?.Invoke(inventory.CardList);
        }
        original = null;
    }
}
