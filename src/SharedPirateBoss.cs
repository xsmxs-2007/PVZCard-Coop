using System;
using System.Collections;
using System.Collections.Generic;
using Game.Cards;
using Game.Cards.Skill;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace PVZCard.Coop;

public static partial class SharedEnemies
{
    public sealed class PirateState
    {
        public int revision;
        public int retreats;
        public int accumulated;
        public int threshold;
    }

    private static readonly Func<CS_PirateShip, int> GetPirateThreshold = AccessTools.MethodDelegate<Func<CS_PirateShip, int>>(
        AccessTools.PropertyGetter(typeof(CS_PirateShip), "HurtThreshold"));
    private static readonly Func<CS_PirateShip, int> GetPirateAccumulated = AccessTools.MethodDelegate<Func<CS_PirateShip, int>>(
        AccessTools.PropertyGetter(typeof(CS_PirateShip), "AccumulateHurtDanage"));
    private static readonly Func<CS_PirateShip, int> GetPirateThresholdIncrease = AccessTools.MethodDelegate<Func<CS_PirateShip, int>>(
        AccessTools.PropertyGetter(typeof(CS_PirateShip), "HurtThresholdUp"));
    private static readonly Action<CS_PirateShip, int> SetPirateThreshold = AccessTools.MethodDelegate<Action<CS_PirateShip, int>>(
        AccessTools.PropertySetter(typeof(CS_PirateShip), "HurtThreshold"));
    private static readonly Action<CS_PirateShip, int> SetPirateAccumulated = AccessTools.MethodDelegate<Action<CS_PirateShip, int>>(
        AccessTools.PropertySetter(typeof(CS_PirateShip), "AccumulateHurtDanage"));
    private static readonly Func<CS_PirateShip, AttackData, CardDriver, IEnumerator> PirateHurt =
        AccessTools.MethodDelegate<Func<CS_PirateShip, AttackData, CardDriver, IEnumerator>>(
            AccessTools.Method(typeof(CS_PirateShip), "OnHurt"));
    private static readonly Action<CS_PirateShip, CardDriver> RetreatPirate =
        AccessTools.MethodDelegate<Action<CS_PirateShip, CardDriver>>(AccessTools.Method(typeof(CS_PirateShip), "TriggerMove"));

    private static readonly Queue<int> PendingPirateHits = new();
    private static int pirateShipId, pirateStateId;
    private static int appliedPirateRevision, appliedPirateRetreats;
    private static int pirateThresholdIncrease;
    private static PirateState pirateState;

    private static bool PirateSyncEnabled => CoopSession.I.IsHost || CoopSession.I.HostSupportsPirateSync;

    private static void ResetPirateBoss()
    {
        pirateShipId = pirateStateId = 0;
        appliedPirateRevision = appliedPirateRetreats = 0;
        pirateThresholdIncrease = 0;
        pirateState = null;
        PendingPirateHits.Clear();
    }

    // Runtime children use suffixes 1–9. Phase two uses the ship's reserved suffix 0.
    private static int PirateCaptainId(Card card) =>
        PirateSyncEnabled && card.cardData.CardType == CardType.PirateCaptain ? pirateShipId * 10 : 0;

    private static void RegisterPirateShip(int id, Card card)
    {
        pirateShipId = id;
        if (!CoopSession.I.IsHost || !card.SkillManager.TryGetSkill<CS_PirateShip>(out var skill)) return;
        pirateThresholdIncrease = GetPirateThresholdIncrease(skill);
        pirateState = new PirateState { threshold = GetPirateThreshold(skill), accumulated = GetPirateAccumulated(skill) };
    }

    internal static bool IsSharedPirateShip(CardDriver driver) =>
        Active && PirateSyncEnabled && driver && driver.Card?.cardData?.CardType == CardType.PirateShip &&
        TryGetIdOf(driver.Card, out int id) && id == pirateShipId;

    internal static IEnumerator TrackPirateHit(CS_PirateShip skill, CardDriver driver, IEnumerator original)
    {
        int before = GetPirateThreshold(skill);
        try
        {
            while (original.MoveNext()) yield return original.Current;
        }
        finally { (original as IDisposable)?.Dispose(); }

        if (!IsSharedPirateShip(driver) || !CoopSession.I.IsHost) yield break;
        int threshold = GetPirateThreshold(skill);
        PublishPirateState(threshold, GetPirateAccumulated(skill), threshold != before);
    }

    private static void PublishPirateState(int threshold, int accumulated, bool retreated)
    {
        pirateState = new PirateState
        {
            revision = (pirateState?.revision ?? 0) + 1,
            retreats = (pirateState?.retreats ?? 0) + (retreated ? 1 : 0),
            threshold = threshold,
            accumulated = accumulated
        };
        var session = CoopSession.I;
        session.Server?.Broadcast(Env.Make("pirateState", new
        {
            battleId = session.CurrentBattleId, id = pirateShipId, state = pirateState
        }));
    }

    internal static void SendPirateHit(int damage)
    {
        var session = CoopSession.I;
        if (damage <= 0 || session.Reconnecting || session.Link?.Connected != true) return;
        session.Link.Send(Env.Make("pirateHurt", new { battleId = session.CurrentBattleId, id = pirateShipId, damage }));
    }

    internal static void ReceivePirateHit(JObject message)
    {
        if (!Active || message?.Value<int?>("battleId") != CoopSession.I.CurrentBattleId ||
            pirateShipId <= 0 || message.Value<int>("id") != pirateShipId) return;
        int damage = message.Value<int>("damage");
        if (damage <= 0 || !ById.TryGetValue(pirateShipId, out var ship) || ship.cardData.Health <= 0) return;
        if (PirateHostBoardLost) ApplyDetachedPirateHit(damage);
        else if (TryGetPirateOnBoard(pirateShipId, out var driver, out var skill))
            ReplayPirateHurt(driver, skill, damage);
        else PendingPirateHits.Enqueue(damage);
    }

    private static bool PirateHostBoardLost => CoopSession.I.LocalDead || LocalEscapes.Contains(pirateShipId);

    private static void ApplyDetachedPirateHit(int damage)
    {
        if (pirateState == null) return;
        // A lost host board has no driver to move. Keep the original skill's counter for living guests.
        int accumulated = (int)Math.Min(int.MaxValue, (long)pirateState.accumulated + damage);
        bool retreated = accumulated >= pirateState.threshold;
        PublishPirateState(pirateState.threshold + (retreated ? pirateThresholdIncrease : 0),
            retreated ? 0 : accumulated, retreated);
    }

    private static void ReplayPirateHurt(CardDriver driver, CS_PirateShip skill, int damage)
    {
        // Only the ship skill runs here. The existing enemyHit message applies HP and armour.
        driver.StartCoroutine(PirateHurt(skill, new AttackData { Damage = damage, attackType = AttackType.Skill }, driver));
    }

    internal static void ReceivePirateState(JObject message)
    {
        if (message?.Value<int?>("battleId") == CoopSession.I.CurrentBattleId)
            AcceptPirateState(message.Value<int>("id"), message["state"]?.ToObject<PirateState>());
    }

    internal static void AcceptPirateState(int id, PirateState state)
    {
        if (!Active || !PirateSyncEnabled || id <= 0 || state == null ||
            (pirateShipId != 0 && pirateShipId != id) || (pirateState?.revision ?? 0) >= state.revision) return;
        pirateStateId = id;
        pirateState = state;
        ApplyPirateState();
    }

    private static void TickPirateBoss()
    {
        if (!Active || !PirateSyncEnabled) return;
        if (!CoopSession.I.IsHost)
        {
            ApplyPirateState();
            return;
        }
        if (PendingPirateHits.Count == 0) return;
        if (PirateHostBoardLost)
        {
            while (PendingPirateHits.Count > 0) ApplyDetachedPirateHit(PendingPirateHits.Dequeue());
        }
        else if (TryGetPirateOnBoard(pirateShipId, out var driver, out var skill))
        {
            while (PendingPirateHits.Count > 0) ReplayPirateHurt(driver, skill, PendingPirateHits.Dequeue());
        }
    }

    private static void ApplyPirateState()
    {
        if (pirateState == null || appliedPirateRevision == pirateState.revision || pirateShipId != pirateStateId ||
            !TryGetPirateOnBoard(pirateShipId, out var driver, out var skill)) return;
        while (appliedPirateRetreats < pirateState.retreats)
        {
            RetreatPirate(skill, driver);
            appliedPirateRetreats++;
        }
        SetPirateThreshold(skill, pirateState.threshold);
        SetPirateAccumulated(skill, pirateState.accumulated);
        appliedPirateRevision = pirateState.revision;
    }

    private static bool TryGetPirateOnBoard(int id, out CardDriver driver, out CS_PirateShip skill)
    {
        driver = null;
        skill = null;
        if (!ById.TryGetValue(id, out var card) || card.cardData.Health <= 0 || LocalEscapes.Contains(id)) return false;
        driver = Reflect.GetField(card, "driver") as CardDriver;
        return driver && !driver.IsDead && driver.TargetGrid && driver.cardStateType == CardStateType.Battle &&
            card.SkillManager.TryGetSkill<CS_PirateShip>(out skill);
    }
}

[HarmonyPatch(typeof(CS_PirateShip), "OnHurt")]
internal static class P_PirateShipHurt
{
    private static bool Prefix(AttackData data, CardDriver driver, ref IEnumerator __result, out bool __state)
    {
        __state = SharedEnemies.IsSharedPirateShip(driver);
        if (!__state || CoopSession.I.IsHost) return true;
        SharedEnemies.SendPirateHit(data.Damage);
        __state = false;
        __result = NoLocalRetreat();
        return false;
    }

    private static void Postfix(CS_PirateShip __instance, CardDriver driver, bool __state, ref IEnumerator __result)
    {
        if (__state) __result = SharedEnemies.TrackPirateHit(__instance, driver, __result);
    }

    private static IEnumerator NoLocalRetreat() { yield break; }
}
