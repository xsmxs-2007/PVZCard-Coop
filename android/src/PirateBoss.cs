using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using Game.Cards;
using Game.Cards.Skill;
using Game.Scene.Battle;
using Game.UI;
using HarmonyLib;

namespace PVZCard.Coop.Android;

internal static class PirateBoss
{
    private readonly record struct State(int Revision, int Retreats, int Accumulated, int Threshold);

    private static int _shipId;
    private static int _stateId;
    private static State _state;
    private static int _appliedRevision;
    private static int _appliedRetreats;
    private static int _captainColumn = -1;
    private static bool _shipSunk, _shipDeathStarted;
    private static bool _captainPlaced;
    private static State _hostState;
    private static int _hostThresholdIncrease;
    private static int _replacementColumn = -1;
    private static Card? _hostCaptain;
    private static Card? _pendingShipDeath;
    private static (EnemyGenerator Generator, int Column)? _soloCaptain;
    private static readonly Queue<int> HostHits = new();

    private static bool Enabled =>
        CoopSession.RunActive && CoopSession.BattleId > 0 && CoopSession.SyncHp && CoopSession.HostPirateSync;

    internal static bool AwaitingCaptain =>
        Enabled && (CoopRuntime.Host != null || WaveSpawn.SuppressLocalWaves) && _shipSunk && !_captainPlaced;

    internal static void Reset()
    {
        _shipId = _stateId = _appliedRevision = _appliedRetreats = 0;
        _state = default;
        _captainColumn = -1;
        _shipSunk = _shipDeathStarted = _captainPlaced = false;
        _hostState = default;
        _hostThresholdIncrease = 0;
        _replacementColumn = -1;
        _hostCaptain = null;
        _pendingShipDeath = null;
        HostHits.Clear();
    }

    internal static void Register(Card card, int id)
    {
        if (!Enabled)
            return;

        if (card.cardData.CardType == CardType.PirateShip)
        {
            _shipId = id;
            if (CoopRuntime.Host != null && FindSkill(card) is { } skill)
                ReadHostCounters(skill);
        }
        else if (CoopRuntime.Host == null && card.cardData.CardType == CardType.PirateCaptain && id == _shipId * 10)
            _captainPlaced = true;
    }

    // Windows reserves suffix 0 for phase two. Other children of the ship use suffixes 1–9.
    internal static int CaptainId(Card card) =>
        Enabled && card.cardData.CardType == CardType.PirateCaptain ? _shipId * 10 : 0;

    internal static void NoteDeath(int id)
    {
        if (Enabled && id == _shipId)
            _shipSunk = true;
    }

    internal static void SetCaptainColumn(int col)
    {
        if (Enabled)
            _captainColumn = col;
    }

    // Windows 2.6.3 replaces the next-list slot directly. Its normal wave messages cover
    // buffered cards, while the captain announces its arrival with enemyMax or a resync entry.
    internal static void OnCaptainSpawn(int id, int hp, int max = -1, int atk = -1)
    {
        if (!Enabled || !WaveSpawn.SuppressLocalWaves || CoopSession.HostedOnAndroid ||
            _shipId <= 0 || id != _shipId * 10 || _captainPlaced)
            return;
        if (hp <= 0)
        {
            _captainPlaced = true;
            return;
        }

        int col = _captainColumn;
        if (col < 0)
        {
            var grid = BaseMonoManager<GridManager>.Instance;
            if (grid == null || grid.Width <= 0)
                return;
            int first = Math.Min(1, grid.Width - 1);
            int count = Math.Min(3, grid.Width) - first;
            col = first + CoopSeed.StreamSeed(CoopSession.BattleSeed, 3000 + (int)CardType.PirateCaptain) % count;
        }

        if (WaveSpawn.Enqueue(id, col, CardType.PirateCaptain, hp, max, atk, def: -1))
            CoopPlugin.Logger.LogInfo($"[coop] pirate captain queued id={id} col={col} hp={hp}");
    }

    internal static bool IsSharedShip(Card card) =>
        Enabled && _shipId > 0 && card?.cardData?.CardType == CardType.PirateShip &&
        EnemySync.TryGetId(card, out int id) && id == _shipId;

    internal static void ReportHit(int damage)
    {
        if (damage <= 0 || CoopSession.LocalDead || EnemySync.ApplyingRemote)
            return;
        if (CoopRuntime.Send("pirateHurt", new JsonObject
        {
            ["battleId"] = CoopSession.BattleId,
            ["id"] = _shipId,
            ["damage"] = damage,
        }))
            CoopDiag.Line("pirateHurt", $"id={_shipId} damage={damage}");
    }

    internal static void OnState(JsonNode? data)
    {
        if (data?["battleId"]?.GetValue<int>() == CoopSession.BattleId)
            AcceptState(data["id"]?.GetValue<int>() ?? 0, data["state"]);
    }

    internal static void AcceptState(int id, JsonNode? node)
    {
        if (!Enabled || id <= 0 || node is not JsonObject payload || (_shipId != 0 && _shipId != id))
            return;

        var state = new State(
            payload["revision"]?.GetValue<int>() ?? 0,
            payload["retreats"]?.GetValue<int>() ?? -1,
            payload["accumulated"]?.GetValue<int>() ?? -1,
            payload["threshold"]?.GetValue<int>() ?? 0);
        if (state.Revision <= _state.Revision || state.Retreats < _appliedRetreats ||
            state.Retreats > state.Revision || state.Accumulated < 0 || state.Threshold <= 0)
            return;

        _stateId = id;
        _state = state;
        ApplyPending();
    }

    internal static void ApplyPending()
    {
        ApplyShipDeath();
        if (CoopRuntime.Host != null)
        {
            ReplayPendingHostHits();
            InstallHostCaptain();
            return;
        }
        if (!Enabled || !CoopSession.InBattle || _appliedRevision >= _state.Revision ||
            _shipId != _stateId || !EnemySync.TryGetCard(_shipId, out var ship) || ship == null ||
            ship.cardData.Health <= 0 || ship.driver is not { } driver || driver == null ||
            driver.IsDead || driver.TargetGrid == null || driver.cardStateType != CardStateType.Battle)
            return;

        var skill = FindSkill(ship);
        if (skill == null)
            return;
        while (_appliedRetreats < _state.Retreats)
        {
            skill.TriggerMove(driver);
            _appliedRetreats++;
        }
        skill.HurtThreshold = _state.Threshold;
        skill.AccumulateHurtDanage = _state.Accumulated;
        _appliedRevision = _state.Revision;
        CoopPlugin.Logger.LogInfo(
            $"[coop] pirate state id={_shipId} revision={_appliedRevision} retreats={_appliedRetreats} " +
            $"threshold={_state.Threshold} accumulated={_state.Accumulated}");
    }

    internal static void RequestShipDeath(Card ship)
    {
        if (_shipDeathStarted)
            return;
        _pendingShipDeath = ship;
    }

    private static void ApplyShipDeath()
    {
        if (_pendingShipDeath is not { } ship || ship.driver is not { } driver || driver == null)
            return;
        if (driver.IsDead)
        {
            _shipDeathStarted = true;
            _pendingShipDeath = null;
            return;
        }
        // An ahead teammate can sink the ship while the local game is still showing its
        // preview or placing it. Only a placed battle driver can run the native death sequence.
        if (driver.TargetGrid == null || driver.cardStateType != CardStateType.Battle)
            return;
        _shipDeathStarted = true;
        _pendingShipDeath = null;
        EnemySync.Kill(ship);
    }

    private static CS_PirateShip? FindSkill(Card ship)
    {
        if (ship.SkillManager?.GetSkillDic() is not { } skills)
            return null;
        foreach (var entry in skills)
            if (entry.Value?.TryCast<CS_PirateShip>() is { } skill)
                return skill;
        return null;
    }

    private static void ReadHostCounters(CS_PirateShip skill)
    {
        _hostThresholdIncrease = skill.HurtThresholdUp;
        _hostState = _hostState with
        {
            Accumulated = skill.AccumulateHurtDanage,
            Threshold = skill.HurtThreshold,
        };
    }

    internal static JsonObject? HostSnapshot(int id)
    {
        if (id != _shipId || _hostState.Revision == 0)
            return null;
        return new JsonObject
        {
            ["revision"] = _hostState.Revision, ["retreats"] = _hostState.Retreats,
            ["threshold"] = _hostState.Threshold, ["accumulated"] = _hostState.Accumulated,
        };
    }

    private static void PublishHostCounters(int threshold, int accumulated, bool moved)
    {
        _hostState = new State(_hostState.Revision + 1, _hostState.Retreats + (moved ? 1 : 0), accumulated, threshold);
        if (HostSnapshot(_shipId) is { } state)
            CoopRuntime.Host?.PublishPirateState(_shipId, state);
        CoopPlugin.Logger.LogInfo($"[coop] host pirate id={_shipId} retreats={_hostState.Retreats} threshold={threshold} accumulated={accumulated}");
    }

    internal static IEnumerator TrackHostHit(CS_PirateShip skill, Card card, Il2CppSystem.Collections.IEnumerator native)
    {
        int before = skill.HurtThreshold;
        try
        {
            while (native.MoveNext())
                yield return native.Current;
        }
        finally
        {
            native.TryCast<Il2CppSystem.IDisposable>()?.Dispose();
        }
        if (CoopRuntime.Host != null && IsSharedShip(card))
        {
            _hostThresholdIncrease = skill.HurtThresholdUp;
            PublishHostCounters(skill.HurtThreshold, skill.AccumulateHurtDanage, skill.HurtThreshold != before);
        }
    }

    internal static void ReceiveHostHit(int id, int damage)
    {
        if (!Enabled || id <= 0 || id != _shipId || damage <= 0 || _shipSunk || HostHits.Count >= 64)
            return;
        HostHits.Enqueue(damage);
        ReplayPendingHostHits();
    }

    private static void ReplayPendingHostHits()
    {
        if (HostHits.Count == 0)
            return;
        if (_shipSunk)
        {
            HostHits.Clear();
            return;
        }
        if (CoopSession.LocalDead || EnemySync.IsGone(_shipId))
        {
            while (HostHits.TryDequeue(out int damage))
            {
                if (_hostState.Threshold <= 0)
                    continue;
                int total = (int)Math.Min(int.MaxValue, _hostState.Accumulated + (long)damage);
                bool moved = total >= _hostState.Threshold;
                PublishHostCounters(_hostState.Threshold + (moved ? _hostThresholdIncrease : 0),
                    moved ? 0 : total, moved);
            }
            return;
        }
        if (!EnemySync.TryGetCard(_shipId, out var ship) || ship == null || ship.cardData.Health <= 0 ||
            ship.driver is not { } driver || driver == null || driver.IsDead || driver.TargetGrid == null ||
            driver.cardStateType != CardStateType.Battle || FindSkill(ship) is not { } skill)
            return;
        while (HostHits.TryDequeue(out int damage))
        {
            // Replay only the native retreat skill. The normal hit packet owns HP and armour.
            var attack = new AttackData
            {
                Damage = Math.Min(damage, int.MaxValue - Math.Max(0, skill.AccumulateHurtDanage)),
                attackType = AttackType.Skill
            };
            driver.StartDriverCoroutine(skill.OnHurt(attack, driver));
        }
    }

    internal static bool QueueHostCaptain(int col, CardType type)
    {
        if (CoopRuntime.Host == null || !Enabled || _shipId <= 0 || type != CardType.PirateCaptain || col < 0)
            return false;
        if (_shipSunk && _hostCaptain == null)
            _replacementColumn = col;
        return true;
    }

    internal static bool QueueSoloCaptain(EnemyGenerator generator, int col, CardType type)
    {
        if (type != CardType.PirateCaptain || CoopSession.RunActive ||
            SceneSwitcher.Instance?.CurrentSceneType != SceneType.Battle ||
            BaseMonoManager<GridManager>.Instance is not { } grid || grid == null || col < 0 || col >= grid.Width)
            return false;

        _soloCaptain = (generator, col);
        return true;
    }

    internal static void ClearSoloCaptain() => _soloCaptain = null;

    internal static bool HasPendingSoloCaptain(EnemyGenerator generator) =>
        _soloCaptain is { } pending && pending.Generator == generator && !CoopSession.RunActive &&
        SceneSwitcher.Instance?.CurrentSceneType == SceneType.Battle;

    internal static void ApplySoloCaptain()
    {
        if (_soloCaptain is not { } pending)
            return;
        if (CoopSession.RunActive || SceneSwitcher.Instance?.CurrentSceneType != SceneType.Battle ||
            pending.Generator == null || pending.Generator != BaseMonoManager<EnemyGenerator>.Instance)
        {
            ClearSoloCaptain();
            return;
        }
        try
        {
            if (RebuildNextWave(pending.Generator, pending.Column) == null)
                return;
            ClearSoloCaptain();
            pending.Generator.ShowNextIndicator(pending.Generator.nextList);
        }
        catch (Exception e)
        {
            ClearSoloCaptain();
            CoopPlugin.Logger.LogWarning($"[coop] solo pirate captain replacement failed: {e.Message}");
        }
    }

    private static void InstallHostCaptain()
    {
        if (_hostCaptain != null && !_captainPlaced &&
            _hostCaptain.driver is { } driver && driver != null && driver.TargetGrid != null)
            _captainPlaced = true;
        if (_replacementColumn < 0 || _pendingShipDeath != null || !Enabled || !CoopSession.InBattle)
            return;

        var generator = BaseMonoManager<EnemyGenerator>.Instance;
        if (generator == null || RebuildNextWave(generator, _replacementColumn) is not { } captain)
            return;
        int column = _replacementColumn;
        _replacementColumn = -1;
        _hostCaptain = captain;
        EnemySync.Tag(captain, _shipId * 10);
        generator.ShowNextIndicator(generator.nextList);
        CoopPlugin.Logger.LogInfo($"[coop] host captain prepared id={_shipId * 10} col={column}");
    }

    private static Card? RebuildNextWave(EnemyGenerator generator, int column)
    {
        var grid = BaseMonoManager<GridManager>.Instance;
        var parent = generator.indicatorUI?.rectParent;
        if (grid == null || parent == null || generator.displayingNext || column >= grid.Width)
            return null;

        int expected = generator.nextList?.Count ?? 0;
        int visibleSlots = parent.childCount;
        if (visibleSlots != 0 && visibleSlots != grid.Width)
            return null;
        // Let GetNextList construct the native tuples. Reading or rewriting boxed tuples
        // with Card references through the Android interop can corrupt them.
        var readyCards = new Dictionary<int, Card>();
        if (visibleSlots > 0)
            for (int col = 0; col < visibleSlots; col++)
                if (parent.GetChild(col).GetComponent<UICardDriver>()?.card is { } card)
                    readyCards.Add(col, card);
        // A native list can contain empty entries that have no preview card.
        if (readyCards.Count > expected)
            return null;
        var captain = CardFactory.CreateCard(CardType.PirateCaptain, CardFactory.GetEncounterFaction(CardType.PirateCaptain));
        if (captain == null)
            return null;
        readyCards.TryGetValue(column, out var replaced);
        readyCards[column] = captain;
        var temporary = new Il2CppSystem.Collections.Generic.Dictionary<int, Il2CppSystem.Collections.Generic.LinkedList<Card>>();
        foreach (var (col, card) in readyCards)
        {
            var queue = new Il2CppSystem.Collections.Generic.LinkedList<Card>();
            queue.AddLast(card);
            temporary.Add(col, queue);
        }
        var futureWaves = generator.cardBuffer;
        try
        {
            generator.cardBuffer = temporary;
            generator.nextList = generator.GetNextList();
        }
        finally
        {
            generator.cardBuffer = futureWaves;
        }
        replaced?.SkillManager?.RemoveAllSkills();
        return captain;
    }
}

[HarmonyPatch(typeof(EnemyGenerator), nameof(EnemyGenerator.HasUpcomingEnemyCard))]
internal static class PirateCaptainUpcomingPatch
{
    private static void Postfix(EnemyGenerator __instance, ref bool __result)
    {
        // The game checks for victory in the same death event that queues the captain.
        __result |= PirateBoss.HasPendingSoloCaptain(__instance);
    }
}

[HarmonyPatch(typeof(CS_PirateShip), nameof(CS_PirateShip.OnHurt))]
internal static class PirateShipHurtPatch
{
    [HarmonyPrefix]
    private static bool Prefix(AttackData data, CardDriver driver, ref Il2CppSystem.Collections.IEnumerator __result)
    {
        if (CoopRuntime.Host != null || driver == null || !PirateBoss.IsSharedShip(driver.Card))
            return true;

        __result = NoLocalRetreat().WrapToIl2Cpp();
        PirateBoss.ReportHit(data.Damage);
        return false;
    }

    private static void Postfix(CS_PirateShip __instance, CardDriver driver, ref Il2CppSystem.Collections.IEnumerator __result)
    {
        if (CoopRuntime.Host != null && driver != null && PirateBoss.IsSharedShip(driver.Card) && __result != null)
            __result = PirateBoss.TrackHostHit(__instance, driver.Card, __result).WrapToIl2Cpp();
    }

    private static IEnumerator NoLocalRetreat() { yield break; }
}
