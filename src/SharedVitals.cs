using System;
using System.Collections.Generic;
using Game.Cards;
using Newtonsoft.Json.Linq;

namespace PVZCard.Coop;

public static partial class SharedEnemies
{
    private sealed class Hit
    {
        public int sequence;
        public int health;
        public int armour;

        public void Apply(ref int hp, ref int defence, int maxHp)
        {
            if (hp <= 0) return;
            long nextArmour = (long)defence + armour;
            // Two simultaneous blows can use the same last point of armour on different boards.
            long nextHealth = hp + (long)health + Math.Min(0L, nextArmour);
            hp = (int)Math.Max(0L, Math.Min(maxHp, nextHealth));
            defence = (int)Math.Max(0L, Math.Min(int.MaxValue, nextArmour));
        }
    }

    private static readonly Dictionary<int, List<Hit>> Unconfirmed = new();
    private static readonly Dictionary<int, List<(Hit hit, string player)>> BeforeSpawn = new();
    private static readonly HashSet<int> LocalEscapes = new();
    private static readonly Dictionary<int, (int Health, int Defence, int MaxHealth)> CharmedVitals = new();
    private static int nextSequence;

    private static void ResetVitals()
    {
        Unconfirmed.Clear();
        BeforeSpawn.Clear();
        LocalEscapes.Clear();
        CharmedVitals.Clear();
        nextSequence = 0;
    }

    internal static void DiscardPredictions() => Unconfirmed.Clear();

    internal static void OnCharm(CardData data)
    {
        if (!Active || !CoopSession.I.IsHost || !data.IsEnemy || !DataOf.TryGetValue(data, out var card) ||
            !TryGetIdOf(card, out int id)) return;
        CharmedVitals[id] = (data.Health, data.Defence, data.MaxHealth);
    }

    private static void ReportChange(int id, CardData data, int health, int armour)
    {
        var session = CoopSession.I;
        if (session.IsHost)
        {
            BroadcastVitals(id, data.Health, data.Defence, CoopConfig.Current.id, 0);
            return;
        }
        if (session.Link?.Connected != true || session.Reconnecting) return;
        var hit = new Hit { sequence = ++nextSequence, health = health, armour = armour };
        if (!Unconfirmed.TryGetValue(id, out var pending))
            Unconfirmed[id] = pending = new List<Hit>();
        pending.Add(hit);
        session.Link.Send(Env.Make("enemyHit", new { battleId = session.CurrentBattleId, id, hit }));
    }

    internal static void ReceiveHit(JObject message, string player)
    {
        if (message?.Value<int?>("battleId") != CoopSession.I.CurrentBattleId || !Active) return;
        var hit = message["hit"]?.ToObject<Hit>();
        int id = message.Value<int>("id");
        if (id <= 0 || hit == null || hit.sequence <= 0) return;
        if (CharmedVitals.TryGetValue(id, out var detached))
        {
            int hp = detached.Health, defence = detached.Defence;
            hit.Apply(ref hp, ref defence, detached.MaxHealth);
            CharmedVitals[id] = (hp, defence, detached.MaxHealth);
            BroadcastVitals(id, hp, defence, player, hit.sequence);
        }
        else if (ById.TryGetValue(id, out var card) && card?.cardData is { IsEnemy: true })
            CommitHit(id, card, hit, player);
        else
        {
            if (!BeforeSpawn.TryGetValue(id, out var pending))
                BeforeSpawn[id] = pending = new List<(Hit, string)>();
            pending.Add((hit, player));
        }
    }

    private static void CommitHit(int id, Card card, Hit hit, string player)
    {
        var data = card.cardData;
        int hp = data.Health, defence = data.Defence;
        hit.Apply(ref hp, ref defence, data.MaxHealth);
        ApplyHp(card, hp, player, defence);
        BroadcastVitals(id, hp, defence, player, hit.sequence);
    }

    private static void BroadcastVitals(int id, int hp, int def, string by, int ack)
    {
        var session = CoopSession.I;
        session.Server?.Broadcast(Env.Make("enemyHp", new { battleId = session.CurrentBattleId, id, hp, def, by, ack }));
    }

    internal static void ReceiveVitals(JObject message)
    {
        if (message?.Value<int?>("battleId") != CoopSession.I.CurrentBattleId) return;
        int id = message.Value<int>("id"), hp = message.Value<int>("hp"), def = message.Value<int>("def");
        string by = message.Value<string>("by");
        if (Unconfirmed.TryGetValue(id, out var pending))
        {
            if (by == CoopConfig.Current.id)
            {
                int ack = message.Value<int>("ack");
                pending.RemoveAll(hit => hit.sequence <= ack);
            }
            int max = ById.TryGetValue(id, out var card) ? card.cardData.MaxHealth : int.MaxValue;
            foreach (var hit in pending)
                hit.Apply(ref hp, ref def, max);
            if (pending.Count == 0) Unconfirmed.Remove(id);
        }
        ApplyRemoteHp(id, hp, by, def);
    }

    internal static List<CoopSession.HpEntry> SnapshotVitals()
    {
        var snapshot = new List<CoopSession.HpEntry>();
        foreach (var pair in ById)
        {
            var data = pair.Value?.cardData;
            if (data is not { IsEnemy: true }) continue;
            snapshot.Add(new CoopSession.HpEntry {
                id = pair.Key, hp = data.Health, def = data.Defence,
                buffs = BuildBuffs(pair.Value), ice = BuildIceThreshold(pair.Value),
                pirate = pair.Key == pirateShipId ? pirateState : null
            });
        }
        foreach (var pair in CharmedVitals)
            snapshot.Add(new CoopSession.HpEntry { id = pair.Key, hp = pair.Value.Health, def = pair.Value.Defence });
        return snapshot;
    }
}
