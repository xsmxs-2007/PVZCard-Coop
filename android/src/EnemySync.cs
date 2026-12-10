using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Nodes;
using Game.Cards;
using Game.Scene.Battle;
using UnityEngine;

namespace PVZCard.Coop.Android;

/// <summary>
/// Guest-side port of PVZCard.Coop.SharedEnemies, trimmed to what works without reflection:
/// initial enemies get 500000+i, spawned children get parent*10+seq (PC uses the same ids).
/// Buffered wave cards need reflection into EnemyGenerator.cardBuffer, which IL2CPP does not
/// allow, so those ids are left untagged here (their hp is buffered until they are tagged).
/// </summary>
internal static class EnemySync
{
    private const int InitialBase = 500000;

    private static readonly Dictionary<Card, int> IdOf = new();
    private static readonly Dictionary<int, Card> ById = new();
    private static readonly Dictionary<int, int> MaxHpById = new();
    private static readonly Dictionary<IntPtr, AttackData> RemoteLethalHits = new();
    private static readonly Dictionary<CardData, int> DataOf = new();
    private static readonly Dictionary<int, int> PendingHp = new();
    private static readonly Dictionary<int, int> PendingDef = new();
    private static readonly Dictionary<int, (int max, int atk)> PendingMax = new();
    private static readonly Dictionary<int, int> ChildSeq = new();
    private static readonly HashSet<int> Gone = new();
    private static readonly HashSet<int> HostEscapes = new();
    private readonly record struct Hit(int Sequence, int Health, int Armour);
    private static readonly Dictionary<int, List<Hit>> Unconfirmed = new();
    private static int _hitSequence;
    // once an enemy is dead on this side we refuse positive hp for it: a late packet from the
    // other player's still-running simulation used to "revive" corpses (hp 0 -> 6 -> 0 ...).
    private static readonly HashSet<int> Dead = new();
    private static float _lastDeadLogAt;

    /// <summary>Total hp this player removed from shared enemies (sent as damage{total}).</summary>
    internal static long LocalDamage;

    private static bool _applying;
    private static int _initialCounter;
    private static int _lastDeathId = -1;
    private static float _lastDeathAt = -10f;
    private static float _lastLogAt = -10f;
    private static float _lastPendingLogAt = -10f;

    internal static int PlayerCount { get; set; } = 1;

    internal static bool Active => CoopRuntime.IsConnected && CoopSession.InBattle && CoopSession.SyncHp;

    internal static void DiscardPredictions() => Unconfirmed.Clear();

    /// <summary>Shared enemy id of a card, if this side tagged it.</summary>
    internal static bool TryGetId(Card card, out int id)
    {
        id = 0;
        return card != null && IdOf.TryGetValue(card, out id);
    }

    /// <summary>Card behind a shared enemy id, if it exists on this board.</summary>
    internal static bool TryGetCard(int id, out Card? card)
    {
        card = null;
        return ById.TryGetValue(id, out card) && card != null;
    }

    internal static IEnumerable<KeyValuePair<int, Card>> TrackedCards => ById;

    internal static bool ApplyingRemote => _applying;

    internal static bool IsGone(int id) => Gone.Contains(id);

    internal static bool HostEscaped(int id) => HostEscapes.Contains(id);

    internal static bool ConsumeRemoteLethalHit(AttackData attack) =>
        attack != null && RemoteLethalHits.Remove(attack.Pointer);

    internal static void OnCharm(CardData data)
    {
        if (!Active || !data.IsEnemy || CoopRuntime.Host is not { } host ||
            !DataOf.TryGetValue(data, out int id)) return;
        host.PublishCharm(id, data);
    }

    internal static (long Remaining, long Capacity) BattleHealth()
    {
        long remaining = 0;
        long capacity = 0;
        foreach (var entry in MaxHpById)
            capacity += entry.Value;
        foreach (var card in ById.Values)
            if (card?.cardData is { } data)
                remaining += Math.Max(0, data.Health);
        return (remaining, capacity);
    }

    /// <summary>Set while we are applying a remote buff list, so we do not echo it back.</summary>
    internal static bool ApplyingBuffs;

    // ---------------------------------------------------------------- battle lifecycle

    internal static void ResetBattle(int playerCount, string reason)
    {
        IdOf.Clear();
        ById.Clear();
        MaxHpById.Clear();
        RemoteLethalHits.Clear();
        DataOf.Clear();
        PendingHp.Clear();
        PendingDef.Clear();
        PendingMax.Clear();
        ChildSeq.Clear();
        Gone.Clear();
        HostEscapes.Clear();
        Dead.Clear();
        DiscardPredictions();
        _hitSequence = 0;
        PendingWave.Clear();
        UntaggedEnemies.Clear();
        _enqueueWave = 0;
        _initialCounter = 0;
        _waveCounter = 0;
        _waveLogged = 0;
        _waveBadRead = 0;
        _lastDeathId = -1;
        _lastDeathAt = -10f;
        LocalDamage = 0;
        PlayerCount = Math.Max(1, playerCount);
        EnemyBuffs.Reset();
        PirateBoss.Reset();
        CoopPlugin.Logger.LogInfo(
            $"[coop] enemy sync reset ({reason}) players={PlayerCount} hpMult={HpMultiplier():F2} atkMult={AtkMultiplier():F2}");
    }

    internal static void Clear(string reason)
    {
        IdOf.Clear();
        ById.Clear();
        MaxHpById.Clear();
        RemoteLethalHits.Clear();
        DataOf.Clear();
        PendingHp.Clear();
        PendingDef.Clear();
        PendingMax.Clear();
        ChildSeq.Clear();
        Gone.Clear();
        HostEscapes.Clear();
        Dead.Clear();
        DiscardPredictions();
        PendingWave.Clear();
        UntaggedEnemies.Clear();
        _enqueueWave = 0;
        _waveCounter = 0;
        _waveLogged = 0;
        _waveBadRead = 0;
        EnemyBuffs.Reset();
        PirateBoss.Reset();
        CoopPlugin.Logger.LogInfo($"[coop] enemy sync cleared ({reason})");
    }

    private static float HpMultiplier() =>
        1f + CoopPlugin.Settings.MonsterHpPerPlayer * (PlayerCount - 1);

    private static float AtkMultiplier() =>
        1f + CoopPlugin.Settings.MonsterAtkPerPlayer * (PlayerCount - 1);

    private static int ScaleHealth(int hp) =>
        PlayerCount <= 1 ? hp : Mathf.CeilToInt(hp * HpMultiplier());

    private static int ScaleAttack(int atk) =>
        PlayerCount <= 1 ? atk : Mathf.CeilToInt(atk * AtkMultiplier());

    // ---------------------------------------------------------------- tagging

    /// <summary>Called after EnemyGenerator.GenerateEnemyByAccurateCardSet: tag the battle's initial board.</summary>
    private static int _waveCounter;
    private static int _waveLogged;
    private static int _waveBadRead;

    /// <summary>EnqueueData order is the host's wave order; cols let us rebuild id=100000+wave*100+col.</summary>
    private static int _enqueueWave;
    private static readonly Queue<(int wave, int col)> PendingWave = new();
    private static readonly List<Card> UntaggedEnemies = new();

    /// <summary>EnemyGenerator.EnqueueData postfix: remember this wave's column list.</summary>
    internal static void OnEnqueueData(Il2CppSystem.Collections.Generic.List<BattleConfig.CardSet>? datas)
    {
        if (!Active || datas == null || datas.Count == 0)
            return;

        int wave = _enqueueWave++;
        var cols = new StringBuilder();
        var types = new StringBuilder();
        for (int i = 0; i < datas.Count; i++)
        {
            try
            {
                int col = datas[i].col;
                PendingWave.Enqueue((wave, col));
                cols.Append(col).Append(' ');
                types.Append($"{col}:{datas[i].type} ");
            }
            catch (Exception e)
            {
                CoopPlugin.Logger.LogWarning($"[coop] enqueue read failed: {e.Message}");
                break;
            }
        }

        if (CoopPlugin.Settings.SyncWaveEnemies)
        {
            CoopPlugin.Logger.LogInfo($"[coop] wave enqueued wave={wave} cols=[{cols.ToString().Trim()}] pending={PendingWave.Count}");
            CoopPlugin.Logger.LogInfo($"[coop] wave input wave={wave} [{types.ToString().Trim()}]");
        }
    }

    /// <summary>Assign a wave id to an enemy card by its grid column, using the earliest matching wave.</summary>
    internal static bool TryTagWave(Card card)
    {
        if (!CoopPlugin.Settings.SyncWaveEnemies || card == null || IdOf.ContainsKey(card))
            return false;

        int col = ColumnOf(card);
        if (col < 0)
        {
            if (!UntaggedEnemies.Contains(card))
                UntaggedEnemies.Add(card);
            return false;
        }

        return TryTagWaveWithCol(card, col);
    }

    private static bool TryTagWaveWithCol(Card card, int col)
    {
        int foundWave = -1;
        var rest = new List<(int wave, int col)>(PendingWave.Count);
        while (PendingWave.Count > 0)
        {
            var e = PendingWave.Dequeue();
            if (foundWave < 0 && e.col == col)
            {
                foundWave = e.wave;
                continue; // consumed
            }
            rest.Add(e);
        }
        foreach (var e in rest)
            PendingWave.Enqueue(e);

        if (foundWave < 0)
            return false;

        int id = 100000 + foundWave * 100 + col;
        if (IdOf.ContainsValue(id))
            return false;

        Tag(card, id);
        if (_waveLogged < 8)
        {
            _waveLogged++;
            CoopPlugin.Logger.LogInfo($"[coop] wave tag col={col} wave={foundWave} id={id}");
        }

        UntaggedEnemies.Remove(card);
        return true;
    }

    /// <summary>Retry cards whose grid was not ready when they spawned.</summary>
    internal static void ResolveUntagged()
    {
        if (UntaggedEnemies.Count == 0)
            return;

        for (int i = UntaggedEnemies.Count - 1; i >= 0; i--)
        {
            var card = UntaggedEnemies[i];
            if (card == null)
            {
                UntaggedEnemies.RemoveAt(i);
                continue;
            }

            int col = ColumnOf(card);
            if (col < 0)
                continue;

            UntaggedEnemies.RemoveAt(i);
            TryTagWaveWithCol(card, col);
        }
    }

    private static int ColumnOf(Card card)
    {
        try
        {
            var drv = FindDriver(card);
            if (drv == null)
                return -1;
            var grid = drv.TargetGrid;
            return grid == null ? -1 : grid.Col;
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>
    /// PC tags buffered wave cards at EnqueueData time as 100000 + wave*100 + col, where col is
    /// CardSet.col - the cardBuffer key. cardBuffer is private and IL2CPP does not expose it, but
    /// GetNextList() pops the same (col, card) pairs and RefreshNextList() passes them to
    /// ShowNextIndicator, so tag them there with the same numbering. Gated behind SyncWaveEnemies
    /// until the candidate ids are seen to match the host's log.
    /// </summary>
    internal static void TagWave(Il2CppSystem.Collections.Generic.List<Il2CppSystem.ValueTuple<int, Card>>? datas)
    {
        if (!Active || datas == null)
            return;

        int wave = _waveCounter++;
        int tagged = 0;

        for (int i = 0; i < datas.Count; i++)
        {
            try
            {
                var entry = datas[i];
                var card = entry.Item2;
                if (card == null)
                    continue;

                // The interop ValueTuple indexer has been observed to hand back garbage for Item1
                // on this build, so only trust it inside a sane column range.
                int col = entry.Item1;
                if (col < 0 || col > 12)
                {
                    if (_waveBadRead++ < 3)
                        CoopPlugin.Logger.LogWarning($"[coop] wave tuple unreadable (col={col}) - wave tagging skipped for this list");
                    continue;
                }

                int id = 100000 + wave * 100 + col;
                if (CoopPlugin.Settings.SyncWaveEnemies && _waveLogged < 6)
                {
                    _waveLogged++;
                    CoopPlugin.Logger.LogInfo($"[coop] wave card candidate id={id} col={col} sync=True");
                }

                if (!CoopPlugin.Settings.SyncWaveEnemies || IdOf.ContainsKey(card))
                    continue;

                Tag(card, id);
                tagged++;
            }
            catch (Exception e)
            {
                CoopPlugin.Logger.LogWarning($"[coop] wave tagging failed: {e.Message}");
                break;
            }
        }

        if (tagged > 0)
            CoopPlugin.Logger.LogInfo($"[coop] tagged {tagged} wave enemies (wave {wave})");
    }

    internal static void TagInitial()
    {
        if (!Active)
            return;

        try
        {
            var gm = BaseMonoManager<GridManager>.Instance;
            if (gm == null || gm.grids == null)
            {
                CoopPlugin.Logger.LogWarning("[coop] tag initial skipped: GridManager not ready");
                return;
            }

            int tagged = 0;
            foreach (var grid in gm.grids)
            {
                if (grid == null)
                    continue;

                CardDriver driver;
                try
                {
                    driver = grid.GetCardDriver();
                }
                catch
                {
                    continue;
                }

                var card = driver?.Card;
                if (card == null || card.cardData == null || !card.cardData.IsEnemy)
                    continue;
                if (IdOf.ContainsKey(card))
                    continue;

                Tag(card, InitialBase + _initialCounter++);
                tagged++;
            }

            CoopPlugin.Logger.LogInfo($"[coop] tagged {tagged} initial enemies (counter={_initialCounter})");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] tag initial failed: {e.Message}");
        }
    }

    /// <summary>Called from the Card.SetDriver postfix: PC tags cards that spawn from a dying parent.</summary>
    internal static void OnCardSpawned(Card card)
    {
        if (!Active || _applying || WaveSpawn.Applying || card == null || card.cardData == null)
            return;

        try
        {
            if (!card.cardData.IsEnemy || IdOf.ContainsKey(card))
                return;

            int captainId = PirateBoss.CaptainId(card);
            if (captainId > 0)
            {
                Tag(card, captainId);
                return;
            }

            bool boss = (int)card.cardData.CardType >= 5000;
            int parent = -1;

            if (boss && _lastDeathId > 0 && Time.realtimeSinceStartup - _lastDeathAt <= 3f)
                parent = _lastDeathId;

            if (parent < 0 && _lastDeathId > 0 && Time.realtimeSinceStartup - _lastDeathAt <= 1.5f)
                parent = _lastDeathId;

            if (parent < 0)
            {
                // ordinary wave spawn: id comes from (wave, column), same scheme as the PC host
                TryTagWave(card);
                return;
            }

            ChildSeq.TryGetValue(parent, out var seq);
            seq++;
            if (seq > 9)
                return;
            ChildSeq[parent] = seq;

            int id = parent * 10 + seq;
            if (!ById.ContainsKey(id))
                Tag(card, id, childOf: parent);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] tag spawn failed: {e.Message}");
        }
    }

    internal static void Tag(Card card, int id, int childOf = -1)
    {
        var data = card.cardData;
        if (data == null)
            return;
        if (CoopRuntime.Host != null && PirateBoss.CaptainId(card) is > 0 and var captain)
            id = captain;

        if (ById.TryGetValue(id, out var old) && old != null && old != card &&
            old.cardData != null && old.cardData.Health > 0)
        {
            CoopPlugin.Logger.LogInfo($"[coop] enemy id collision id={id}, keeping the existing card");
            return;
        }

        IdOf[card] = id;
        ById[id] = card;
        DataOf[data] = id;
        PirateBoss.Register(card, id);

        if (PlayerCount > 1)
        {
            _applying = true;
            try
            {
                data.MaxHealth = ScaleHealth(data.MaxHealth);
                data.Health = data.MaxHealth;
                data.ActualDamage = ScaleAttack(data.ActualDamage);
            }
            catch (Exception e)
            {
                CoopPlugin.Logger.LogWarning($"[coop] enemy scale failed id={id}: {e.Message}");
            }
            finally
            {
                _applying = false;
            }
        }

        // Host-tagged stats win over our local roll (see OnEnemyMax).
        if (PendingMax.TryGetValue(id, out var pm))
        {
            PendingMax.Remove(id);
            ApplyMax(card, pm.max, pm.atk);
        }
        MaxHpById[id] = data.MaxHealth;
        EnemyBuffs.ApplyPending(id);

        CoopPlugin.Logger.LogInfo(
            $"[coop] enemy tagged id={id}{(childOf >= 0 ? $" parent={childOf}" : "")} type={data.CardType} " +
            $"hp={data.Health}/{data.MaxHealth} atk={data.ActualDamage}");

        if (PendingHp.Remove(id, out var pending))
        {
            int pendingDef = PendingDef.Remove(id, out var d) ? d : -1;
            ApplyHp(card, pending, pendingDef);
        }
        CoopRuntime.Host?.PublishEnemy(card, id);
    }

    // ---------------------------------------------------------------- outbound

    internal static void OnHealthChanged(CardData data, int oldHp, int newHp)
    {
        if (!Active || _applying || ApplyingBuffs || CoopSession.LocalDead || data == null || newHp == oldHp || !data.IsEnemy)
            return;

        try
        {
            if (!DataOf.TryGetValue(data, out var id))
                return;
            if (newHp <= 0 && Dead.Contains(id)) return;

            if (newHp < oldHp)
                LocalDamage += oldHp - newHp;

            if (newHp <= 0)
                NoteDeath(id);

            if (CoopRuntime.Host is { } host)
                host.PublishVitals(id, data.Health, data.Defence);
            else
                SendHit(id, newHp - oldHp, 0);

            var now = Time.realtimeSinceStartup;
            if ((newHp <= 0 || CoopPlugin.Settings.VerboseEnemyLog) && now - _lastLogAt > 0.5f)
            {
                _lastLogAt = now;
                CoopPlugin.Logger.LogInfo($"[coop] shared hp local id={id} {oldHp}->{newHp}");
            }
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] hp hook failed: {e.Message}");
        }
    }

    internal static void OnDefenceChanged(CardData data, int oldDef, int newDef)
    {
        if (!Active || _applying || ApplyingBuffs || CoopSession.LocalDead || data == null || newDef == oldDef || !data.IsEnemy)
            return;

        try
        {
            if (!DataOf.TryGetValue(data, out var id))
                return;
            if (CoopRuntime.Host is { } host)
                host.PublishVitals(id, data.Health, data.Defence);
            else
                SendHit(id, 0, newDef - oldDef);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] defence hook failed: {e.Message}");
        }
    }

    private static void SendHit(int id, int health, int armour)
    {
        int sequence = ++_hitSequence;
        if (!CoopRuntime.Send("enemyHit", new JsonObject
        {
            ["battleId"] = CoopSession.BattleId,
            ["id"] = id,
            ["hit"] = new JsonObject
            {
                ["sequence"] = sequence,
                ["health"] = health,
                ["armour"] = armour,
            },
        }))
            return;
        if (!Unconfirmed.TryGetValue(id, out var pending))
            Unconfirmed[id] = pending = new List<Hit>();
        pending.Add(new Hit(sequence, health, armour));
    }

    private static void NoteDeath(int id)
    {
        if (id <= 0)
            return;

        Dead.Add(id);
        PirateBoss.NoteDeath(id);
        _lastDeathId = id;
        _lastDeathAt = Time.realtimeSinceStartup;
    }

    // ---------------------------------------------------------------- inbound

    /// <summary>
    /// Host is authoritative for enemy stats: it tags the enemy and sends enemyMax{id,max,atk}
    /// right away. Adopting those values keeps poison/bleed-style effects (which scale off max hp
    /// and attack) identical on both sides; without it the guest kept its own locally rolled stats
    /// and every damage-over-time tick drifted.
    /// </summary>
    internal static void OnEnemyMax(JsonNode data)
    {
        try
        {
            int id = data["id"]?.GetValue<int>() ?? 0;
            int max = data["max"]?.GetValue<int>() ?? -1;
            int atk = data["atk"]?.GetValue<int>() ?? -1;
            int battleId = data["battleId"]?.GetValue<int>() ?? CoopSession.BattleId;
            if (id <= 0 || max < 0 || battleId != CoopSession.BattleId || !CoopSession.SyncHp)
                return;

            if (ById.TryGetValue(id, out var card) && card != null && card.cardData != null)
                ApplyMax(card, max, atk);
            else
            {
                PendingMax[id] = (max, atk);
                PirateBoss.OnCaptainSpawn(id, max, max, atk);
                var now = Time.realtimeSinceStartup;
                if (now - _lastPendingLogAt > 2f)
                {
                    _lastPendingLogAt = now;
                    CoopPlugin.Logger.LogInfo($"[coop] enemyMax pending id={id} max={max} atk={atk}");
                }
            }
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] enemyMax parse failed: {e.Message}");
        }
    }

    /// <summary>
    /// Register a card that the host spawned: the host already applied the per-player scaling, so we
    /// take its hp/max/atk verbatim instead of scaling again.
    /// </summary>
    internal static void TagHostCard(Card card, int id, int hp, int max, int atk, int def)
    {
        var data = card.cardData;
        if (data == null)
            return;

        IdOf[card] = id;
        ById[id] = card;
        DataOf[data] = id;
        PirateBoss.Register(card, id);

        ApplyHostStats(card, hp, max, atk);
        if (PendingMax.Remove(id, out var stats))
            ApplyMax(card, stats.max, stats.atk);
        MaxHpById[id] = data.MaxHealth;
        if (PendingHp.Remove(id, out var latestHp))
            hp = latestHp;
        if (PendingDef.Remove(id, out var latestDef))
            def = latestDef;
        ApplyHp(card, hp, def);
        EnemyBuffs.ApplyPending(id);

        CoopPlugin.Logger.LogInfo(
            $"[coop] host enemy tagged id={id} type={data.CardType} hp={data.Health}/{data.MaxHealth} atk={data.ActualDamage}");
    }

    /// <summary>Adopt the host's hp/max/atk on an already created card (no per-player scaling).</summary>
    internal static void ApplyHostStats(Card card, int hp, int max, int atk)
    {
        var data = card.cardData;
        if (data is not { IsEnemy: true })
            return;

        _applying = true;
        try
        {
            if (max > 0)
                data.MaxHealth = max;
            if (atk >= 0)
                data.ActualDamage = atk;
            if (hp >= 0)
                data.Health = max > 0 ? Mathf.Clamp(hp, 0, max) : hp;
        }
        finally
        {
            _applying = false;
        }
    }
    internal static void ApplyMax(Card card, int max, int atk)
    {
        var data = card.cardData;
        if (data is not { IsEnemy: true })
            return;

        _applying = true;
        try
        {
            if (max > 0)
            {
                data.MaxHealth = max;
                if (IdOf.TryGetValue(card, out var id))
                    MaxHpById[id] = max;
                if (data.Health > max)
                    data.Health = max;
            }
            if (atk >= 0)
                data.ActualDamage = atk;

            CoopPlugin.Logger.LogInfo($"[coop] enemyMax applied id={data.CardType} max={data.MaxHealth} atk={data.ActualDamage}");
        }
        finally
        {
            _applying = false;
        }
    }

    internal static void OnEnemyHp(JsonNode data)
    {
        try
        {
            int id = data["id"]?.GetValue<int>() ?? 0;
            int hp = data["hp"]?.GetValue<int>() ?? 0;
            int def = data["def"]?.GetValue<int>() ?? -1;
            string by = data["by"]?.GetValue<string>() ?? "";

            if (id <= 0 || data["battleId"]?.GetValue<int>() != CoopSession.BattleId || !CoopSession.SyncHp)
                return;

            if (Gone.Contains(id))
                return;

            ById.TryGetValue(id, out var card);
            if (Unconfirmed.TryGetValue(id, out var pending))
            {
                if (by == CoopRoster.SelfId)
                {
                    int ack = data["ack"]?.GetValue<int>() ?? 0;
                    pending.RemoveAll(hit => hit.Sequence <= ack);
                }
                int max = card?.cardData?.MaxHealth ?? int.MaxValue;
                foreach (var hit in pending)
                {
                    if (hp <= 0)
                        break;
                    long nextArmour = (long)def + hit.Armour;
                    hp = (int)Math.Clamp(hp + (long)hit.Health + Math.Min(0L, nextArmour), 0, max);
                    def = (int)Math.Clamp(nextArmour, 0, int.MaxValue);
                }
                if (pending.Count == 0)
                    Unconfirmed.Remove(id);
            }

            if (Dead.Contains(id) && hp > 0)
            {
                var nowDead = Time.realtimeSinceStartup;
                if (nowDead - _lastDeadLogAt > 2f)
                {
                    _lastDeadLogAt = nowDead;
                    CoopPlugin.Logger.LogInfo($"[coop] hp {hp} ignored for dead enemy id={id}");
                }
                return;
            }

            if (card == null || card.cardData == null)
            {
                PendingHp[id] = hp;
                if (def >= 0)
                    PendingDef[id] = def;

                var now = Time.realtimeSinceStartup;
                if (now - _lastPendingLogAt > 2f)
                {
                    _lastPendingLogAt = now;
                    CoopPlugin.Logger.LogInfo($"[coop] enemyHp pending id={id} hp={hp} (not tagged on this board)");
                }
                return;
            }

            CoopPlugin.Logger.LogInfo(
                $"[coop] enemyHp remote id={id} hp={hp} def={def} by={by} (local before={card.cardData.Health})");
            if (!card.cardData.IsEnemy) return;
            CoopDamageFeedback.Show(card, hp, def, by);
            ApplyHp(card, hp, def);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] enemyHp parse failed: {e.Message}");
        }
    }

    /// <summary>
    /// PC P_DestroySelf: CardDriver.DestroySelf fires both when an enemy dies and when a live enemy
    /// reaches the house. The live case is an "escape" - the host must know, otherwise one side still
    /// has an enemy the other side already lost (and late hp messages resurrect it).
    /// Bosses (CardType >= 5000) reaching the house end the battle for that player.
    /// </summary>
    internal static void OnCardDestroyed(Card? card)
    {
        try
        {
            if (!CoopSession.RunActive || !CoopSession.InBattle || _applying ||
                card == null || card.cardData == null || !card.cardData.IsEnemy || card.cardData.Health <= 0)
                return;
            if (!IdOf.TryGetValue(card, out var id))
                return;

            bool boss = card.cardData.CardType >= CardType.Boss1;
            Forget(id, card);

            if (boss)
            {
                CoopRuntime.Host?.PublishEscape(id, card.cardData, notify: false);
                CoopPlugin.Logger.LogWarning($"[coop] boss reached the house id={id} -> local battle lost");
                CoopSession.ReportLocalDeath("boss escaped");
                return;
            }

            if (CoopRuntime.Host is { } host)
                host.PublishEscape(id, card.cardData);
            else
                CoopRuntime.Send("escaped", new JsonObject { ["id"] = id });
            CoopPlugin.Logger.LogInfo($"[coop] enemy escaped id={id}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] escaped hook failed: {e.Message}");
        }
    }

    /// <summary>With local leaks enabled the host list only describes its own board.</summary>
    internal static void OnEscapedIds(JsonNode? data)
    {
        try
        {
            if (!CoopSession.InBattle || data?["ids"] is not JsonArray ids)
                return;

            int removed = 0;
            foreach (var node in ids)
            {
                if (node == null || !int.TryParse(node.ToJsonString(), out var id) || id <= 0)
                    continue;

                if (CoopSession.LeakLocal)
                {
                    HostEscapes.Add(id);
                    continue;
                }

                if (!Gone.Add(id))
                    continue;

                if (ById.TryGetValue(id, out var card) && card != null)
                {
                    if (card.cardData is not { IsEnemy: true }) continue;
                    Forget(id, card);
                    var driver = FindDriver(card);
                    if (driver != null && !driver.IsDead)
                        driver.StartDriverCoroutine(driver.DestroySelf(false));
                    removed++;
                }
                ClearPending(id);
            }

            CoopPlugin.Logger.LogInfo($"[coop] escapedIds synced (removed={removed})");
            CoopDiag.Line("escapedIds", $"removed={removed}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] escapedIds parse failed: {e.Message}");
        }
    }

    private static void Forget(int id, Card card)
    {
        IdOf.Remove(card);
        if (card.cardData != null)
            DataOf.Remove(card.cardData);
        ById.Remove(id);
        ClearPending(id);
        Gone.Add(id);
    }

    private static void ClearPending(int id)
    {
        PendingHp.Remove(id);
        PendingDef.Remove(id);
        PendingMax.Remove(id);
        Unconfirmed.Remove(id);
        EnemyBuffs.Forget(id);
    }

    /// <summary>
    /// PC sends hpSnapshot{hp:{"500001":12,...}} to a peer that just (re)joined mid-battle, so the
    /// newcomer does not see every enemy at full health. Unknown ids are cached like a normal enemyHp.
    /// </summary>
    internal static void OnHpSnapshot(JsonNode? data)
    {
        try
        {
            var hp = data?["hp"] as JsonObject;
            if (hp == null)
                return;

            int applied = 0, pending = 0;
            foreach (var pair in hp)
            {
                if (!int.TryParse(pair.Key, out var id) || id <= 0)
                    continue;

                var value = pair.Value?.GetValue<int>() ?? 0;
                if (ById.TryGetValue(id, out var card) && card != null && card.cardData != null)
                {
                    ApplyHp(card, value, -1);
                    applied++;
                }
                else
                {
                    PendingHp[id] = value;
                    pending++;
                }
            }

            CoopPlugin.Logger.LogInfo($"[coop] hp snapshot: applied={applied} pending={pending}");
            CoopDiag.Line("snapshot", $"hp applied={applied} pending={pending}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] hpSnapshot parse failed: {e.Message}");
        }
    }

    /// <summary>resyncData carries hp as an array of {id, hp} pairs.</summary>
    internal static void ApplyHpPairs(JsonArray? pairs)
    {
        if (pairs == null)
            return;

        int applied = 0;
        foreach (var node in pairs)
        {
            if (node == null)
                continue;

            int id = node["id"]?.GetValue<int>() ?? 0;
            int hp = node["hp"]?.GetValue<int>() ?? 0;
            if (id <= 0 || Gone.Contains(id))
                continue;

            PirateBoss.AcceptState(id, node["pirate"]);
            if (ById.TryGetValue(id, out var card) && card != null && card.cardData != null)
            {
                ApplyHp(card, hp, node["def"]?.GetValue<int>() ?? -1);
                applied++;
            }
            else
            {
                PendingHp[id] = hp;
                if (node["def"]?.GetValue<int>() is int def && def >= 0)
                    PendingDef[id] = def;
                PirateBoss.OnCaptainSpawn(id, hp);
            }
            if (node["buffs"] is JsonArray)
                EnemyBuffs.OnEnemyBuffs(node);
        }

        CoopPlugin.Logger.LogInfo($"[coop] resync hp applied={applied} of {pairs.Count}");
        CoopDiag.Line("resync", $"hp applied={applied} total={pairs.Count}");
    }

    private static void ApplyHp(Card card, int hp, int def)
    {
        var data = card.cardData;
        if (data is not { IsEnemy: true })
            return;

        if (IdOf.TryGetValue(card, out var goneCheck) && Gone.Contains(goneCheck))
        {
            CoopPlugin.Logger.LogInfo($"[coop] hp ignored for escaped enemy id={goneCheck}");
            return;
        }

        _applying = true;
        try
        {
            if (def >= 0 && data.Defence != def)
                data.Defence = def;

            if (hp <= 0)
            {
                if (IdOf.TryGetValue(card, out var id))
                    NoteDeath(id);

                if (PirateBoss.IsSharedShip(card))
                {
                    PirateBoss.RequestShipDeath(card);
                }
                else
                {
                    Kill(card);
                    if (data.Health > 0)
                        data.Health = 0;
                }
            }
            else
            {
                int clamped = Math.Max(0, Math.Min(hp, data.MaxHealth));
                if (data.Health != clamped)
                    data.Health = clamped;
            }
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] apply hp failed: {e.Message}");
        }
        finally
        {
            _applying = false;
        }
    }

    internal static void ApplyHostHit(Card card, int hp, int defence, string from)
    {
        CoopDamageFeedback.Show(card, hp, defence, from);
        ApplyHp(card, hp, defence);
    }

    /// <summary>PC reads Card.driver by reflection; on IL2CPP that field is private, so scan instead.</summary>
    internal static void Kill(Card card)
    {
        try
        {
            var driver = card.driver ?? FindDriver(card);
            if (driver == null)
            {
                CoopPlugin.Logger.LogWarning("[coop] kill skipped: driver not found (will be zeroed only)");
                return;
            }
            if (driver.IsDead)
                return;

            int damage = Math.Max(1, card.cardData != null ? card.cardData.Health : 1);
            var attack = new AttackData
            {
                Damage = damage,
                attackType = AttackType.Skill,
                IgnoreArmor = true,
            };
            // HurtCoroutine can yield until after ApplyHp has released its remote-write guard.
            RemoteLethalHits[attack.Pointer] = attack;
            driver.Hurt(attack);
            CoopPlugin.Logger.LogInfo($"[coop] force kill by hurt dmg={damage}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] force kill failed: {e.Message}");
        }
    }

    private static CardDriver? FindDriver(Card card)
    {
        try
        {
            var all = UnityEngine.Object.FindObjectsOfType<CardDriver>();
            if (all == null)
                return null;

            foreach (var driver in all)
            {
                if (driver == null)
                    continue;
                var c = driver.Card;
                if (c == null)
                    continue;
                if (c.Pointer == card.Pointer)
                    return driver;
            }
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogDebug($"[coop] find driver failed: {e.Message}");
        }

        return null;
    }
}
