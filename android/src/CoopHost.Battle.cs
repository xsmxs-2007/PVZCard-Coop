using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Game.Cards;
using Game.Cards.Buff;
using Game.Scene.Battle;
using Game.UI;

namespace PVZCard.Coop.Android;

internal sealed partial class CoopHost
{
    private readonly record struct GuestHit(int Sequence, int Health, int Armour, string Player);
    private readonly record struct Vitals(int Health, int MaxHealth, int Defence, int Attack);
    private sealed record BuffState(JsonArray Layers, int Ice);
    private readonly Dictionary<int, List<GuestHit>> _beforeSpawn = new();
    private readonly Dictionary<int, Vitals> _hostEscapes = new();
    private readonly HashSet<int> _charmed = new();
    private readonly HashSet<int> _waveCards = new();
    private readonly HashSet<int> _sentWaves = new();
    private readonly Dictionary<int, BuffState> _lastBuffs = new();
    private readonly Dictionary<int, JsonObject> _pirateSummons = new();
    private JsonObject? _preview;
    private int _waveNumber, _pendingHits;
    private float _enemyTickAt;

    internal void AdjustMonsterScale(bool health, float step)
    {
        if (Running)
            return;
        if (health)
            _config.MonsterHpPerPlayer = Math.Clamp(_config.MonsterHpPerPlayer + step, 0f, 2f);
        else
            _config.MonsterAtkPerPlayer = Math.Clamp(_config.MonsterAtkPerPlayer + step, 0f, 1f);
        _config.Save();
        PublishRoom();
    }

    private void ResetEnemyAuthority()
    {
        _beforeSpawn.Clear();
        _hostEscapes.Clear();
        _charmed.Clear();
        _waveCards.Clear();
        _sentWaves.Clear();
        _lastBuffs.Clear();
        _pirateSummons.Clear();
        _preview = null;
        _waveNumber = _pendingHits = 0;
        _enemyTickAt = 0;
    }

    internal void PublishEnemy(Card card, int id)
    {
        if (!EnemySync.Active || card.cardData is not { } data)
            return;
        if (data.CardType == CardType.PirateCaptain)
            _waveCards.Add(id);
        Broadcast("enemyMax", new JsonObject
        {
            ["battleId"] = _battle, ["id"] = id, ["max"] = data.MaxHealth, ["atk"] = data.ActualDamage,
        }, false);
        PublishVitals(id, data.Health, data.Defence);
        if (_beforeSpawn.Remove(id, out var hits))
        {
            _pendingHits -= hits.Count;
            foreach (var hit in hits)
                CommitHit(card, id, hit);
        }
    }

    internal void PublishVitals(int id, int hp, int defence) =>
        PublishVitals(id, hp, defence, _owner.Id, 0);

    private void PublishVitals(int id, int hp, int defence, string player, int sequence) =>
        Broadcast("enemyHp", new JsonObject
        {
            ["battleId"] = _battle, ["id"] = id, ["hp"] = hp, ["def"] = defence,
            ["by"] = player, ["ack"] = sequence
        }, false);

    private void ReceiveEnemyHit(Member member, JsonObject message)
    {
        int id = Read(message, "id", 0);
        if (id <= 0 || message["hit"] is not JsonObject data)
            return;
        int sequence = Read(data, "sequence", 0);
        if (sequence <= member.HitSequence)
            return;
        member.HitSequence = sequence;
        var hit = new GuestHit(sequence, Read(data, "health", 0), Read(data, "armour", 0), member.Id);
        if (_hostEscapes.TryGetValue(id, out var escaped))
        {
            // Escaping applies to the host's board. Other boards keep fighting this same enemy.
            var result = ApplyHit(escaped, hit);
            _hostEscapes[id] = result;
            PublishVitals(id, result.Health, result.Defence, hit.Player, hit.Sequence);
        }
        else if (EnemySync.TryGetCard(id, out var card) && card != null)
            CommitHit(card, id, hit);
        else if (_pendingHits < 256 && !EnemySync.IsGone(id))
        {
            if (!_beforeSpawn.TryGetValue(id, out var hits))
                _beforeSpawn[id] = hits = new List<GuestHit>();
            hits.Add(hit);
            _pendingHits++;
        }
    }

    private void CommitHit(Card card, int id, GuestHit hit)
    {
        if (card.cardData is not { } data)
            return;
        var result = ApplyHit(ReadVitals(data), hit);
        if (data.Health > 0)
            EnemySync.ApplyHostHit(card, result.Health, result.Defence, hit.Player);
        PublishVitals(id, result.Health, result.Defence, hit.Player, hit.Sequence);
        if (_config.VerboseEnemyLog)
            CoopPlugin.Logger.LogInfo($"[coop] host hit id={id} hp={result.Health} def={result.Defence} ack={hit.Sequence}");
    }

    private static Vitals ReadVitals(CardData data) =>
        new(data.Health, data.MaxHealth, data.Defence, data.ActualDamage);

    private static Vitals ApplyHit(Vitals vitals, GuestHit hit)
    {
        if (vitals.Health <= 0)
            return vitals;
        long armour = vitals.Defence + (long)hit.Armour;
        return vitals with
        {
            Health = (int)Math.Clamp(vitals.Health + (long)hit.Health + Math.Min(0L, armour), 0, vitals.MaxHealth),
            Defence = (int)Math.Clamp(armour, 0, int.MaxValue),
        };
    }

    internal void PublishEscape(int id, CardData data, bool notify = true)
    {
        _hostEscapes[id] = ReadVitals(data);
        _lastBuffs.Remove(id);
        if (notify)
            Broadcast("escapedIds", EscapeSnapshot(), false);
    }

    internal void PublishCharm(int id, CardData data)
    {
        _charmed.Add(id);
        PublishEscape(id, data, notify: false);
    }

    private JsonObject EscapeSnapshot()
    {
        var ids = new JsonArray();
        foreach (int id in _hostEscapes.Keys)
            if (!_charmed.Contains(id)) ids.Add(id);
        return new JsonObject { ["ids"] = ids };
    }

    private JsonArray EnemySnapshot()
    {
        var result = new JsonArray();
        foreach (var (id, card) in EnemySync.TrackedCards)
        {
            if (card?.cardData is not { IsEnemy: true } data)
                continue;
            var buffs = ReadBuffs(card);
            result.Add(new JsonObject
            {
                ["id"] = id, ["hp"] = data.Health, ["def"] = data.Defence, ["max"] = data.MaxHealth,
                ["atk"] = data.ActualDamage, ["buffs"] = buffs.Layers, ["ice"] = buffs.Ice,
                ["pirate"] = PirateBoss.HostSnapshot(id),
            });
        }
        foreach (var (id, vitals) in _hostEscapes)
            result.Add(new JsonObject
            {
                ["id"] = id, ["hp"] = vitals.Health, ["def"] = vitals.Defence,
                ["max"] = vitals.MaxHealth, ["atk"] = vitals.Attack, ["pirate"] = PirateBoss.HostSnapshot(id),
            });
        return result;
    }

    // The generated IL2CPP binding exposes the same buffer the Windows plugin reads via reflection.
    internal void TagBufferedWaves(EnemyGenerator generator)
    {
        if (!EnemySync.Active || generator.cardBuffer is not { } buffer)
            return;
        int wave = _waveNumber++;
        foreach (var entry in buffer)
        {
            var card = entry.Value?.Last?.Value;
            if (card?.cardData is not { IsEnemy: true } || EnemySync.TryGetId(card, out _))
                continue;
            int id = 100000 + wave * 100 + entry.Key;
            EnemySync.Tag(card, id);
            if (EnemySync.TryGetId(card, out int tagged))
                _waveCards.Add(tagged);
        }
    }

    internal void PublishPreview(NextTurnEnemyIndicatorUI? indicator, int existingChildren)
    {
        if (!EnemySync.Active || indicator == null || indicator.rectParent == null || existingChildren < 0)
            return;
        var parent = indicator.rectParent;
        int added = parent.childCount - existingChildren;
        if (added > 0 && added != BaseMonoManager<GridManager>.Instance?.Width)
            return;
        var cards = new JsonArray();
        for (int col = 0; col < added; col++)
        {
            var driver = parent.GetChild(existingChildren + col).GetComponent<UICardDriver>();
            if (driver?.card?.cardData is not { IsEnemy: true } data)
                continue;
            cards.Add(new JsonObject
            {
                ["col"] = col, ["type"] = (int)data.CardType, ["name"] = data.CardName,
                ["hp"] = data.Health, ["max"] = data.MaxHealth, ["atk"] = data.AttackDamage,
                ["def"] = data.Defence, ["multiplier"] = data.AttackMultiplier, ["sun"] = data.SunCost,
                ["faction"] = (int)data.Faction,
            });
        }
        _preview = WaveMessage(cards);
        Broadcast("wavePreview", _preview, false);
    }

    private JsonObject WaveMessage(JsonArray cards) => new() { ["battleId"] = _battle, ["cards"] = cards };

    internal void PublishPirateSummon(int turn, Il2CppSystem.Collections.Generic.List<BattleConfig.CardSet>? cards)
    {
        if (_battle <= 0 || turn < 0 || _pirateSummons.ContainsKey(turn))
            return;
        var recipe = new JsonArray();
        if (cards != null)
            foreach (var card in cards)
                if (card != null)
                    recipe.Add(new JsonObject { ["col"] = card.col, ["type"] = (int)card.type });
        var wave = new JsonObject { ["turn"] = turn, ["cards"] = recipe };
        _pirateSummons.Add(turn, wave);
        string frame = Encode("pirateSummons", new JsonObject
        {
            ["battleId"] = _battle,
            ["waves"] = new JsonArray(wave.DeepClone()),
        });
        foreach (var member in _members)
            if (member.PirateSummons)
                member.Peer?.Send(frame);
        CoopPlugin.Logger.LogInfo($"[coop] pirate summons turn={turn} cards={recipe.Count}");
    }

    private void SendPirateSummons(Member member)
    {
        if (!member.PirateSummons || member.Peer is not { } peer || _pirateSummons.Count == 0)
            return;
        var waves = new JsonArray();
        foreach (var wave in _pirateSummons.Values)
            waves.Add(wave.DeepClone());
        Send(peer, "pirateSummons", new JsonObject { ["battleId"] = _battle, ["waves"] = waves });
    }

    internal void PublishPirateState(int id, JsonObject state) => Broadcast("pirateState", new JsonObject
    {
        ["battleId"] = _battle, ["id"] = id, ["state"] = state,
    }, false);

    private JsonObject? PlacedWave(int id)
    {
        if (!EnemySync.TryGetCard(id, out var card) || card?.cardData is not { Health: > 0 } data ||
            card.driver is not { } driver || driver == null || driver.IsDead || driver.TargetGrid == null)
            return null;
        return new JsonObject
        {
            ["id"] = id, ["col"] = driver.TargetGrid.Col, ["type"] = (int)data.CardType,
            ["hp"] = data.Health, ["max"] = data.MaxHealth, ["atk"] = data.ActualDamage, ["def"] = data.Defence,
        };
    }

    private void SendToMobileGuests(string type, JsonObject payload)
    {
        string frame = Encode(type, payload);
        foreach (var member in _members)
            if (member.MobileWaves)
                member.Peer?.Send(frame);
    }

    private void SendWaveSnapshot(CoopLanServer.Peer peer)
    {
        var cards = new JsonArray();
        foreach (int id in _waveCards)
            if (PlacedWave(id) is { } card)
                cards.Add(card);
        if (cards.Count != 0)
            Send(peer, "waveSpawn", WaveMessage(cards));
        if (_hostEscapes.Count != 0)
            Send(peer, "escapedIds", EscapeSnapshot());
    }

    private void TickEnemies(float now)
    {
        if (!EnemySync.Active || now < _enemyTickAt)
            return;
        _enemyTickAt = now + .2f;
        var waves = new JsonArray();
        foreach (int id in _waveCards)
            if (!_sentWaves.Contains(id) && PlacedWave(id) is { } wave)
            {
                waves.Add(wave);
                _sentWaves.Add(id);
            }
        if (waves.Count != 0)
            SendToMobileGuests("waveSpawn", WaveMessage(waves));

        foreach (var (id, card) in EnemySync.TrackedCards)
        {
            if (card?.cardData is not { IsEnemy: true, Health: > 0 })
                continue;
            var state = ReadBuffs(card);
            if (_lastBuffs.TryGetValue(id, out var before) &&
                before.Ice == state.Ice && JsonNode.DeepEquals(before.Layers, state.Layers))
                continue;
            _lastBuffs[id] = state;
            Broadcast("enemyBuffs", new JsonObject
            {
                ["battleId"] = _battle, ["id"] = id, ["buffs"] = state.Layers.DeepClone(), ["ice"] = state.Ice,
            }, false);
        }
    }

    private static BuffState ReadBuffs(Card card)
    {
        var layers = new JsonArray();
        int ice = -1;
        if (card.SkillManager?.GetSkillDic() is { } skills)
            foreach (var entry in skills)
            {
                var buff = entry.Value?.TryCast<CardBuff>();
                if (buff?.SkillSO == null || buff.Layer < 0)
                    continue;
                layers.Add(new JsonObject { ["n"] = buff.SkillSO.name, ["l"] = buff.Layer });
                if (buff.TryCast<Buff_Ice>() is { } chill)
                    ice = chill.Threshold;
            }
        return new BuffState(layers, ice);
    }

    private static void ReceiveEnemyBuffs(JsonObject data)
    {
        if (!EnemySync.TryGetCard(Read(data, "id", 0), out var card) ||
            card?.cardData is not { IsEnemy: true, Health: > 0 } || card.SkillManager is not { } manager ||
            manager.GetSkillDic() is not { } skills || data["buffs"] is not JsonArray { Count: <= 32 } entries)
            return;
        foreach (var entry in entries)
        {
            if (entry is not JsonObject item || Read(item, "n", "") is not { Length: > 0 and <= 80 } name ||
                CardSkillManager.GetSkillSO(name) is not { } skill)
                continue;
            int layers = Read(item, "l", 0);
            if (skills.ContainsKey(skill.SkillType))
            {
                var buff = skills[skill.SkillType]?.TryCast<CardBuff>();
                if (buff == null)
                    continue;
                if ((buff.TryCast<Buff_Power>() != null || buff.TryCast<Buff_TempPower>() != null) && layers < 0)
                    buff.Layer = (int)Math.Max(0, buff.Layer + (long)layers);
                else if (buff.TryCast<Buff_Buffer>() != null)
                    buff.Layer = Math.Clamp(layers, 0, buff.Layer);
                else if (layers > 0 && buff.IsDebuff && buff.IsAbleToAdd())
                    buff.Layer = (int)Math.Min(buff.Layer + (long)layers, buff.MaxLayer);
            }
            else if (layers is > 0 and <= 999)
                manager.AddCardBuff(name, layers);
        }
    }
}
