using System.Collections.Generic;
using System.Linq;
using Game.Cards;
using HarmonyLib;

namespace PVZCard.Coop;

public static partial class SharedEnemies
{
    private static readonly HashSet<int> MobileWaveCandidates = new();
    private static readonly HashSet<int> MobileWavesSent = new();

    private static object MobileWaveCard(int id)
    {
        if (!ById.TryGetValue(id, out var card) ||
            !(Reflect.GetField(card, "driver") is CardDriver driver) || !driver || driver.IsDead ||
            driver.TargetGrid == null || card.cardData.Health <= 0 || LocalEscapes.Contains(id))
            return null;

        var data = card.cardData;
        return new
        {
            id, col = driver.TargetGrid.Col, type = (int)data.CardType,
            hp = data.Health, max = data.MaxHealth, atk = data.ActualDamage, def = data.Defence
        };
    }

    private static void TickMobileWaves()
    {
        if (!Active || MobileWaveCandidates.Count == MobileWavesSent.Count) return;
        var session = CoopSession.I;
        var mobilePeers = session.Server?.Peers.Where(peer => peer.MobileWaves && peer.Alive && !string.IsNullOrEmpty(peer.Id)).ToArray();
        if (mobilePeers == null || mobilePeers.Length == 0) return;

        var cards = new List<object>();
        foreach (int id in MobileWaveCandidates)
        {
            if (MobileWavesSent.Contains(id)) continue;
            var card = MobileWaveCard(id);
            if (card == null) continue;
            cards.Add(card);
            MobileWavesSent.Add(id);
        }
        if (cards.Count == 0) return;
        var message = Env.Make("waveSpawn", new { battleId = session.CurrentBattleId, cards });
        foreach (var peer in mobilePeers) peer.Send(message);
        Log.Info("mobile wave: sent " + cards.Count + " enemies for battle " + session.CurrentBattleId);
    }

    internal static void SendMobileWaveSnapshot(Peer peer)
    {
        var cards = MobileWaveCandidates.Select(MobileWaveCard).Where(card => card != null).ToArray();
        if (cards.Length > 0)
            peer.Send(Env.Make("waveSpawn", new { battleId = CoopSession.I.CurrentBattleId, cards }));
    }
}

[HarmonyPatch(typeof(EnemyGenerator), nameof(EnemyGenerator.ShowNextIndicator))]
internal static class P_MobileWavePreview
{
    private static void Postfix(List<(int, Card)> datas)
    {
        var session = CoopSession.I;
        if (!session.IsHost || !SharedEnemies.Active || session.Server == null) return;
        var peers = session.Server.Peers.Where(peer => peer.MobileWaves && peer.Alive && !string.IsNullOrEmpty(peer.Id)).ToArray();
        if (peers.Length == 0) return;

        var cards = (datas ?? new List<(int, Card)>())
            .Where(entry => entry.Item2?.cardData?.IsEnemy == true)
            .Select(entry => PreviewCard(entry.Item1, entry.Item2.cardData)).ToArray();
        var message = Env.Make("wavePreview", new { battleId = session.CurrentBattleId, cards });
        foreach (var peer in peers) peer.Send(message);
    }

    private static object PreviewCard(int col, CardData data) => new
            {
                col, type = (int)data.CardType, name = data.CardName,
                hp = data.Health, max = data.MaxHealth, atk = data.AttackDamage, def = data.Defence,
                multiplier = data.AttackMultiplier, sun = data.SunCost, faction = (int)data.Faction
            };
}
