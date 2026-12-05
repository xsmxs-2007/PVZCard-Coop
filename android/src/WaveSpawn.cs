using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Game;
using Game.Cards;
using Game.Scene;
using Game.Scene.Battle;
using Game.UI;
using UnityEngine;

namespace PVZCard.Coop.Android;

/// <summary>
/// Guest side of host-authoritative wave sync.
///
/// The Windows host sends a wave card after placing it on the board. The guest uses its id and
/// stats so both sides refer to the same enemy. Creation is paced like the game's own spawner
/// (one card per ~0.3s) because CardFactory.CreateCardAtReadyGrid only has a few ready slots; a card
/// that finds no slot is retried later instead of being dropped.
/// </summary>
internal static class WaveSpawn
{
    private sealed class Pending
    {
        public int Id, Col, Type, Hp, Max, Atk, Def;
        public Card? Card;
        public int Retries;
    }

    private static readonly List<Pending> Queue = new();
    // Host frames can arrive during the local scene switch, before SceneBattle.Init has made
    // CoopSession.InBattle true. Keep those frames instead of silently dropping the whole wave.
    private static readonly List<Pending> Staged = new();
    private sealed record Preview(CardType Type, PreviewStats? Stats);
    private sealed record PreviewStats(int Hp, int Max, int Attack, int Armour, int Multiplier, int Sun, CardFaction Faction);
    private static Dictionary<int, Preview>? _stagedPreview;
    private static NextTurnEnemyIndicatorUI? _hostIndicator;
    private static float _nextPreviewTry;
    private static readonly HashSet<int> Placed = new();
    private static float _nextTry;
    private static float _waitForPlacementUntil;
    private static int _replays;
    private static int _placed;

    internal static bool Applying;

    /// <summary>Should the game's own random wave generation be blocked?</summary>
    internal static bool SuppressLocalWaves =>
        CoopRuntime.Host == null && CoopSession.RunActive && CoopSession.HostWaves && CoopSession.SyncHp &&
        CoopSession.BattleId > 0 && CoopPlugin.Settings.FollowHostWaves;

    internal static bool HasPending => Queue.Count > 0;
    internal static bool BlocksTurn => HasPending && Time.realtimeSinceStartup < _waitForPlacementUntil;

    /// <summary>Called when travel selects a new battle, before its scene exists.</summary>
    internal static void PrepareBattle()
    {
        // Any unconsumed packets at this point belong to the prior battle. New packets received
        // after travel are retained in Staged and transferred by Reset once the scene is ready.
        Staged.Clear();
        Queue.Clear();
        Placed.Clear();
        _stagedPreview = null;
        ClearPreview();
    }

    internal static void Reset()
    {
        Queue.Clear();
        Placed.Clear();
        _nextTry = 0f;
        _waitForPlacementUntil = 0f;
        _replays = 0;
        _placed = 0;
        Applying = false;

        if (Staged.Count > 0)
        {
            Queue.AddRange(Staged);
            _waitForPlacementUntil = Time.realtimeSinceStartup + 1.5f;
            Staged.Clear();
            CoopPlugin.Logger.LogInfo($"[coop] waveSpawn activated {Queue.Count} frames staged during scene load");
        }
    }

    internal static void OnWaveSpawn(JsonNode? data)
    {
        var cards = data?["cards"] as JsonArray;
        if (cards == null || cards.Count == 0)
            return;

        if (!SuppressLocalWaves)
            return;

        int messageBattle = ReadInt(data as JsonObject, "battleId");
        if (messageBattle != CoopSession.BattleId)
        {
            CoopPlugin.Logger.LogInfo($"[coop] waveSpawn ignored for stale battle {messageBattle} (current {CoopSession.BattleId})");
            return;
        }

        bool stage = !CoopSession.InBattle;
        _replays++;

        int added = 0;
        foreach (var node in cards)
        {
            if (node is not JsonObject o)
                continue;
            try
            {
                int id = ReadInt(o, "id");
                int col = ReadInt(o, "col");
                int type = ReadInt(o, "type");
                if (id <= 0 || col < 0 || type <= 0 || o["def"] == null)
                    continue;
                if (Enqueue(id, col, (CardType)type, ReadInt(o, "hp"), ReadInt(o, "max"), ReadInt(o, "atk"), ReadInt(o, "def")))
                    added++;
            }
            catch (Exception e)
            {
                CoopPlugin.Logger.LogWarning($"[coop] waveSpawn parse failed: {e.Message}");
            }
        }

        CoopPlugin.Logger.LogInfo(
            $"[coop] waveSpawn #{_replays} from host: cards={added} " +
            (stage ? $"staged={Staged.Count}" : $"queued={Queue.Count} placed={_placed}"));
    }

    internal static bool Enqueue(int id, int col, CardType type, int hp, int max, int atk, int def)
    {
        if (Placed.Contains(id) || EnemySync.IsGone(id) || Queue.Exists(q => q.Id == id) || Staged.Exists(q => q.Id == id))
            return false;
        bool stage = !CoopSession.InBattle;
        if (!stage && Queue.Count == 0)
            _waitForPlacementUntil = Time.realtimeSinceStartup + 1.5f;
        (stage ? Staged : Queue).Add(new Pending
        {
            Id = id, Col = col, Type = (int)type, Hp = hp, Max = max, Atk = atk, Def = def,
        });
        return true;
    }

    internal static void OnWavePreview(JsonNode? data)
    {
        if (!SuppressLocalWaves)
            return;

        try
        {
            var cards = data?["cards"] as JsonArray;
            int messageBattle = ReadInt(data as JsonObject, "battleId");
            if (cards == null || messageBattle > 0 && messageBattle != CoopSession.BattleId)
                return;

            var parsed = new Dictionary<int, Preview>();
            foreach (var node in cards)
            {
                if (node is not JsonObject o)
                    continue;
                if (o["col"] is not JsonValue column || !column.TryGetValue<int>(out int col) || col < 0 || col >= 32)
                    continue;
                var type = (CardType)ReadInt(o, "type");
                if ((int)type <= 0 || !Enum.IsDefined(type))
                    continue;
                if (type == CardType.PirateCaptain)
                    PirateBoss.SetCaptainColumn(col);
                // The native indicator displays the first entry in each column.
                parsed.TryAdd(col, new Preview(type, ReadPreviewStats(o)));
            }

            // Store the last complete host snapshot. Tick applies it as soon as both the generator
            // and its UI exist, including when the frame preceded SceneBattle.Init.
            _stagedPreview = parsed;
            _nextPreviewTry = 0f;
            CoopPlugin.Logger.LogInfo($"[coop] wavePreview received cards={parsed.Count} inBattle={CoopSession.InBattle}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] wavePreview failed: {e.Message}");
        }
    }

    /// <summary>Called every frame: one placement per 0.3s, retry when no ready slot.</summary>
    internal static void Tick(float now)
    {
        TryApplyPreview(now);

        if (!SuppressLocalWaves || !CoopSession.InBattle)
            return;

        if (Queue.Count == 0 || now < _nextTry)
            return;

        var p = Queue[0];
        if (EnemySync.IsGone(p.Id))
        {
            Queue.RemoveAt(0);
            return;
        }
        CardDriver? driver = null;
        try
        {
            p.Card ??= CardFactory.CreateCard((CardType)p.Type, true);
            if (p.Card == null)
            {
                Retry(p, now, $"create failed type={p.Type}");
                return;
            }
            var grid = BaseMonoManager<GridManager>.Instance;
            if (grid == null)
            {
                _nextTry = now + 0.5f;
                return;
            }
            // Match EnemyGenerator.GenerateEnemyCoroutine on PC. CreateCardAtReadyGrid picks
            // the current entry cell (and returns null while it is not ready), whereas forcing a
            // grid from a stale host row could throw/drop the card on Android.
            if (p.Col < 0 || p.Col >= grid.Width)
            {
                Retry(p, now, $"column {p.Col} outside local width {grid.Width}");
                return;
            }
            if (ClearFriendlyEntryOccupant(grid, p.Col))
            {
                // Match the PC coroutine: it removes a friendly card that is occupying the
                // entry row, then waits for its death animation before placing the enemy.
                _nextTry = now + 0.35f;
                return;
            }

            Applying = true;
            try
            {
                driver = CardFactory.CreateCardAtReadyGrid(p.Card, p.Col);
            }
            finally
            {
                Applying = false;
            }
            if (driver == null)
            {
                Retry(p, now, "entry cell unavailable");
                return;
            }
            if (p.Max > 0)
                EnemySync.TagHostCard(p.Card, p.Id, p.Hp, p.Max, p.Atk, p.Def);
            else
                EnemySync.Tag(p.Card, p.Id);
            Placed.Add(p.Id);
            Queue.RemoveAt(0);
            _placed++;
            _nextTry = now + 0.3f;
            CoopPlugin.Logger.LogInfo(
                $"[coop] waveSpawn placed id={p.Id} col={p.Col} hp={p.Hp}/{p.Max} atk={p.Atk}");
        }
        catch (Exception e)
        {
            // A switching scene / temporarily occupied entry grid must not permanently lose a
            // host enemy. Preserve and rotate the pending item so later columns may still land.
            Retry(p, now, e.Message);
        }
    }

    private static void Retry(Pending p, float now, string reason)
    {
        if (Queue.Count > 0 && ReferenceEquals(Queue[0], p))
        {
            Queue.RemoveAt(0);
            Queue.Add(p);
        }

        p.Retries++;
        _nextTry = now + 0.3f;
        if (p.Retries == 1 || p.Retries % 20 == 0)
            CoopPlugin.Logger.LogWarning(
                $"[coop] waveSpawn retry id={p.Id} try={p.Retries} queued={Queue.Count}: {reason}");
    }

    private static void ClearPreview()
    {
        if (_hostIndicator != null)
            _hostIndicator.Clear();
        _hostIndicator = null;
    }

    private static void TryApplyPreview(float now)
    {
        if (!SuppressLocalWaves)
        {
            _stagedPreview = null;
            ClearPreview();
            return;
        }
        if (!CoopSession.InBattle || _stagedPreview == null || now < _nextPreviewTry)
            return;
        _nextPreviewTry = now + .5f;

        try
        {
            var indicator = BaseMonoManager<EnemyGenerator>.Instance?.indicatorUI;
            var grid = BaseMonoManager<GridManager>.Instance;
            if (indicator == null || indicator.rectParent == null || grid == null)
                return;

            // This overload constructs the tuples within IL2CPP and uses the original indicator prefab.
            var cards = new Il2CppSystem.Collections.Generic.List<BattleConfig.CardSet>();
            var preview = _stagedPreview;
            foreach (var (column, entry) in preview)
                if (column < grid.Width)
                    cards.Add(new BattleConfig.CardSet { col = column, type = entry.Type });

            indicator.SetNextTurnEnemyCards(cards);
            _hostIndicator = indicator;
            ApplyPreviewStats(indicator, grid.Width, preview);
            _stagedPreview = null;
            CoopPlugin.Logger.LogInfo($"[coop] native wave preview applied cards={cards.Count}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] wavePreview deferred: {e.Message}");
        }
    }

    private static PreviewStats? ReadPreviewStats(JsonObject data)
    {
        if (data["max"] is not JsonValue maxValue || !maxValue.TryGetValue<int>(out int max) ||
            data["hp"] is not JsonValue hpValue || !hpValue.TryGetValue<int>(out int hp) ||
            data["atk"] is not JsonValue atkValue || !atkValue.TryGetValue<int>(out int attack) ||
            data["def"] is not JsonValue defValue || !defValue.TryGetValue<int>(out int armour) ||
            data["multiplier"] is not JsonValue multiplierValue || !multiplierValue.TryGetValue<int>(out int multiplier) ||
            data["sun"] is not JsonValue sunValue || !sunValue.TryGetValue<int>(out int sun) ||
            data["faction"] is not JsonValue factionValue || !factionValue.TryGetValue<int>(out int rawFaction) ||
            !Enum.IsDefined((CardFaction)rawFaction))
            return null;
        return new PreviewStats(hp, max, attack, armour, multiplier, sun, (CardFaction)rawFaction);
    }

    private static void ApplyPreviewStats(NextTurnEnemyIndicatorUI indicator, int width, Dictionary<int, Preview> preview)
    {
        // Show appends one child per occupied column, and a placeholder for empty columns
        // if the prefab exists. Children from Clear may still be awaiting Unity's Destroy.
        bool placeholders = indicator.OccupyCardPrefab != null;
        int slotCount = width;
        if (!placeholders)
        {
            slotCount = 0;
            foreach (int col in preview.Keys)
                if (col < width)
                    slotCount++;
        }
        var parent = indicator.rectParent;
        int index = parent.childCount - slotCount;
        if (index < 0)
            return;
        for (int col = 0; col < width; col++)
        {
            bool occupied = preview.TryGetValue(col, out var entry);
            if (!occupied && !placeholders)
                continue;
            var child = parent.GetChild(index++);
            if (entry?.Stats is not { } stats)
                continue;
            var driver = child.GetComponent<UICardDriver>();
            var card = driver?.card;
            if (card?.cardData is not { } data || data.CardType != entry.Type)
                continue;

            data.Faction = stats.Faction;
            data.MaxHealth = stats.Max;
            data.Health = stats.Hp;
            data.Defence = stats.Armour;
            data.ActualDamage = stats.Attack;
            data.ActualAttackMultiplier = stats.Multiplier;
            data.ActualSunCost = stats.Sun;
            driver!.Rebind(card);
        }
    }

    private static bool ClearFriendlyEntryOccupant(GridManager grid, int col)
    {
        try
        {
            var entry = grid.GetGrid(grid.Length - 1, col);
            var occupant = entry?.GetCardDriver();
            if (occupant == null || occupant.IsDead || occupant.Card?.cardData == null ||
                occupant.Card.cardData.IsEnemy)
                return false;

            occupant.StartDriverCoroutine(occupant.OnDeadCoroutine());
            CoopPlugin.Logger.LogInfo($"[coop] waveSpawn clearing friendly entry col={col}");
            return true;
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] waveSpawn entry check failed col={col}: {e.Message}");
            return false;
        }
    }

    private static int ReadInt(JsonObject? o, string key)
    {
        if (o == null)
            return 0;
        var node = o[key];
        if (node == null)
            return 0;
        try
        {
            return node.GetValue<int>();
        }
        catch
        {
            return 0;
        }
    }
}
