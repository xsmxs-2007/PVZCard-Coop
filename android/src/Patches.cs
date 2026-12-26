using System;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using Game.Cards;
using Game.Cards.Buff;
using Game.Scene.Battle;
using HarmonyLib;

namespace PVZCard.Coop.Android;

/// <summary>
/// Swallow the local EndMyTurn while co-op is connected: the host arbitrates the turn and
/// answers with turnExecute, which re-enters EndMyTurn with a bypass flag.
/// </summary>
[HarmonyPatch(typeof(BattleManager), nameof(BattleManager.EndMyTurn))]
internal static class BattleManagerEndMyTurnPatch
{
    [HarmonyPrefix]
    private static bool Prefix() => CoopSession.OnLocalEndTurn();
}

/// <summary>
/// The game (or a card effect) may end the turn the hard way. PC patches EndMyTurnForce too,
/// so mirror it: our own host-driven execution sets Executing and passes straight through.
/// </summary>
[HarmonyPatch(typeof(BattleManager), nameof(BattleManager.EndMyTurnForce))]
internal static class BattleManagerEndMyTurnForcePatch
{
    [HarmonyPrefix]
    private static bool Prefix() => CoopSession.OnLocalEndMyTurnForce();
}

/// <summary>Grey out the end-turn button while we wait for the host's turnExecute.</summary>
[HarmonyPatch(typeof(BattleManager), "get_CanEndMyTurn")]
internal static class BattleManagerCanEndMyTurnPatch
{
    [HarmonyPostfix]
    private static void Postfix(ref bool __result) => CoopSession.OnCanEndMyTurnPostfix(ref __result);
}

/// <summary>
/// Publish the native preview after it has laid out the authoritative cards by column.
/// </summary>
[HarmonyPatch(typeof(EnemyGenerator), nameof(EnemyGenerator.ShowNextIndicator))]
internal static class EnemyGeneratorShowNextPatch
{
    [HarmonyPrefix]
    private static bool Prefix(EnemyGenerator __instance, out int __state)
    {
        __state = CoopRuntime.Host == null ? -1 : __instance.indicatorUI?.rectParent?.childCount ?? -1;
        return !WaveSpawn.SuppressLocalWaves;
    }

    [HarmonyPostfix]
    private static void Postfix(EnemyGenerator __instance, int __state,
        Il2CppSystem.Collections.Generic.List<Il2CppSystem.ValueTuple<int, Game.Cards.Card>> datas)
    {
        try
        {
            if (CoopRuntime.Host is { } host)
                host.PublishPreview(__instance.indicatorUI, __state);
            else if (!WaveSpawn.SuppressLocalWaves)
                EnemySync.TagWave(datas);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] wave hook failed: {e.Message}");
        }
    }
}

/// <summary>
/// PC P_BuffLayer: freeze/slow lives on a buff whose Layer decreases when a plant eats it.
/// Report the new layer so the other board shows the same number (and drops the buff at 0).
/// </summary>
[HarmonyPatch(typeof(CardSkillManager), nameof(CardSkillManager.AddCardBuff))]
internal static class AddEnemyBuffPatch
{
    [HarmonyPrefix]
    private static void Prefix(CardSkillManager __instance, string buffName, out int __state)
    {
        __state = -1;
        try
        {
            __state = EnemyBuffs.PriorLayer(__instance, buffName);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] read buff layer failed: {e.Message}");
        }
    }

    [HarmonyPostfix]
    private static void Postfix(CardBuff __result, int __state)
    {
        try
        {
            EnemyBuffs.ReportAdded(__result, __state);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] buff intent failed: {e.Message}");
        }
    }
}

[HarmonyPatch(typeof(Buff_Ice), nameof(Buff_Ice.OnLayerChange))]
internal static class GuestIceLayerPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Buff_Ice __instance)
        => CoopRuntime.Host != null || !CoopSession.RunActive || !CoopSession.InBattle || !CoopSession.SyncHp ||
           !CoopSession.SyncBuffs || !EnemySync.TryGetId(__instance.card, out _);
}

[HarmonyPatch(typeof(CardBuff), "set_Layer")]
internal static class CardBuffLayerPatch
{
    [HarmonyPrefix]
    private static void Prefix(CardBuff __instance, out int __state)
    {
        __state = __instance != null ? __instance.Layer : -1;
    }

    [HarmonyPostfix]
    private static void Postfix(CardBuff __instance, int __state)
    {
        try
        {
            CoopBattle.OnBuffLayerChanged(__instance, __state);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] buff layer hook failed: {e.Message}");
        }
    }
}

/// <summary>
/// PC P_ReplaceNextWave: ReplaceNextWaveCard(int col, CardType type) swaps one pending wave card
/// for another. Both sides roll their own replacement, so report the column the host/guest picked
/// and let the other side repeat it (nodeReplaced), otherwise wave N differs between boards.
/// </summary>
[HarmonyPatch(typeof(EnemyGenerator), nameof(EnemyGenerator.ReplaceNextWaveCard))]
internal static class EnemyGeneratorReplaceNextWavePatch
{
    [HarmonyPrefix]
    private static bool Prefix(EnemyGenerator __instance, int col, CardType type, ref bool __result)
    {
        if (!WaveSpawn.SuppressLocalWaves && !PirateBoss.QueueHostCaptain(col, type) &&
            !PirateBoss.QueueSoloCaptain(__instance, col, type))
            return true;

        // Guests follow the host. Local captain replacements wait for native wave placement to finish.
        __result = true;
        return false;
    }

    [HarmonyPostfix]
    private static void Postfix(int col, CardType type, bool __result)
    {
        try
        {
            if (__result)
                CoopBattle.OnReplaceNextWave(col, (int)type);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] replace next wave hook failed: {e.Message}");
        }
    }
}

/// <summary>
/// PC P_NextSeed: while a co-op battle runs, the enemy wave RNG must come from the host's battle
/// seed instead of our own run, otherwise the two sides field different waves and the shared enemy
/// ids (100000 + wave*100 + col) can never line up.
/// Only the battle_spawn stream is redirected; card_reward/store/chest_reward stay local for now
/// (PC additionally XORs those with the player id so different players draw different rewards).
/// </summary>
[HarmonyPatch(typeof(Game.RunSeedManager), nameof(Game.RunSeedManager.NextSeed))]
internal static class RunSeedManagerNextSeedPatch
{
    [HarmonyPrefix]
    private static bool Prefix(string streamKey, ref int __result)
    {
        try
        {
            if (streamKey == "battle_spawn")
            {
                int counter = CoopSession.BattleSpawnCounter;
                bool stream = CoopSession.ShouldStreamBattleSeed;
                if (stream)
                {
                    __result = CoopSession.NextBattleStreamSeed();
                    CoopPlugin.Logger.LogInfo($"[coop] nextseed spawn counter={counter} battle={CoopSession.BattleId} seed={CoopSession.BattleSeed} -> {__result} (streamed)");
                    return false;
                }
                CoopPlugin.Logger.LogInfo($"[coop] nextseed spawn inBattle={CoopSession.InBattle} battle={CoopSession.BattleId} seed={CoopSession.BattleSeed} -> passthrough");
            }
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] NextSeed hook failed: {e.Message}");
        }

        return true;
    }
}

/// <summary>
/// PC P_EndMyTurnKey: BattleManager's FSM transitions StateDefault/StateObserve/StateDisplay ->
/// StateBattle on the condition "CanEndMyTurn &amp;&amp; PlayerInput.EndMyTurn". That read happens inside
/// fsm.Update(), so blocking BattleManager.EndMyTurn alone is not enough: on the guest the press
/// still flipped the FSM into StateBattle, the local turn ran on its own, and the host's turnExecute
/// then arrived while the FSM was busy -> the guest sat there with a grey button forever
/// (log: "turnExecute deferred 10.0s (fsm busy)").
/// Suppress the input flag in battle; the only legal way into StateBattle is
/// EndMyTurnForce() when the host tells us to execute the turn.
/// </summary>
[HarmonyPatch(typeof(PlayerInput), "get_EndMyTurn")]
internal static class PlayerInputEndMyTurnPatch
{
    [HarmonyPostfix]
    private static void Postfix(ref bool __result)
    {
        try
        {
            if (CoopSession.RunActive && CoopSession.InBattle && CoopRuntime.IsConnected)
                __result = false;
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] EndMyTurnKey patch failed: {e.Message}");
        }
    }
}

/// <summary>Cheap per-frame hook: drains work posted by the network thread.</summary>
[HarmonyPatch(typeof(BattleManager), "Update")]
internal static class BattleManagerUpdatePatch
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        MainThreadPump.Drain();
        PirateBoss.ApplySoloCaptain();
        // CoopTicker is the primary tick source; this is the fallback for menus/battles
        // where the injected MonoBehaviour failed to register.
        if (!CoopSession.TickerActive)
            CoopSession.Tick();
        CoopUi.Tick(); // no-op if the ticker already ticked this frame
    }
}

/// <summary>Announce to the host that we are in the battle, so it may start collecting turn readies.</summary>
[HarmonyPatch(typeof(SceneBattle), nameof(SceneBattle.Init))]
internal static class SceneBattleInitPatch
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        PirateBoss.ClearSoloCaptain();
        CoopSession.OnBattleSceneInit();
    }
}

/// <summary>
/// We cleared the battle: tell the host (battleWon) so it can finish the battle for everyone.
/// PC uses the same OnGameWin entry (P_OnGameWin) plus its deferred-win path.
/// </summary>
[HarmonyPatch(typeof(GameProgressManager), nameof(GameProgressManager.WinCurrentGame))]
internal static class GameProgressWinPatch
{
    [HarmonyPrefix]
    private static bool Prefix() => CoopSession.OnWinRequested();
}

[HarmonyPatch(typeof(Game.RogueManager), nameof(Game.RogueManager.LoseGame))]
internal static class RogueManagerLoseGamePatch
{
    [HarmonyPrefix]
    private static bool Prefix()
    {
        if (!CoopSession.RunActive || !CoopSession.InBattle)
            return true;
        CoopSession.OnLocalDeath();
        return false;
    }
}

[HarmonyPatch(typeof(SaveUtils), nameof(SaveUtils.GetFilePath))]
internal static class CoopSavePathPatch
{
    // SaveCurrent takes native Nullable<T> arguments, which this IL2CPP hook backend cannot marshal.
    // Redirect the run save at the filename boundary to preserve the solo slot.
    [HarmonyPrefix]
    private static void Prefix(ref string fileName)
    {
        if (fileName == "saveName" && CoopSession.ProtectSoloSave)
            fileName = CoopCheckpoint.NativeSlot ?? "saveName.coop.android";
    }
}

[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.ClearCurrent))]
internal static class SaveManagerClearPatch
{
    [HarmonyPrefix]
    private static bool Prefix() => !CoopSession.ProtectSoloSave;
}

/// <summary>
/// The game has just generated a map with its own seed. Re-init it with the seed derived from
/// the host's run seed, so both boards are identical (PC patch P_LoadNewMap).
/// </summary>
[HarmonyPatch(typeof(Game.RogueManager), nameof(Game.RogueManager.LoadNewMap))]
internal static class RogueManagerLoadNewMapPatch
{
    [HarmonyPrefix]
    private static void Prefix(int index) => CoopMap.PendingIndex = index;

    [HarmonyPostfix]
    private static void Postfix(Game.RogueManager __instance, int index) => CoopSession.OnMapLoaded(__instance, index);
}

// ---------------------------------------------------------------- map seed override

/// <summary>
/// Anchor on the real map builder. The board only needs the host's seed before MapManager builds
/// it, so overriding InitMap's seed covers every path that creates a map (fresh run from the menu,
/// resume, scene reload) even when RogueManager.LoadNewMap is bypassed or inlined away.
/// </summary>
[HarmonyPatch]
internal static class MapManagerInitMapPatch
{
    private static System.Reflection.MethodBase TargetMethod()
    {
        foreach (var m in HarmonyLib.AccessTools.GetDeclaredMethods(typeof(MapManager)))
        {
            if (m.Name != "InitMap")
                continue;

            var ps = m.GetParameters();
            if (ps.Length == 3 &&
                ps[0].ParameterType == typeof(int) &&
                ps[2].ParameterType == typeof(bool))
                return m;
        }

        throw new MissingMethodException("MapManager.InitMap(int, roomConfigs, bool) not found");
    }

    [HarmonyPrefix]
    private static void Prefix(ref int seed)
    {
        try
        {
            if (!CoopSession.RunActive || CoopSession.RunSeed == 0)
                return;

            var rogue = CoopMap.Rogue;
            if (rogue == null)
                return;

            var index = CoopMap.PendingIndex >= 0
                ? CoopMap.PendingIndex
                : System.Math.Max(0, rogue.CurrentMapIndex);
            var expected = CoopSeed.MapSeed(CoopSession.RunSeed, index);
            if (seed == expected)
                return;

            CoopPlugin.Logger.LogInfo($"[coop] InitMap seed override {seed} -> {expected} (mapIndex={index})");
            seed = expected;
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] InitMap prefix failed: {e.Message}");
        }
    }
}

// ---------------------------------------------------------------- map voting

/// <summary>
/// PC P_MapNodeClick: a guest clicking a node does not walk there by itself, it votes.
/// The host collects every vote and broadcasts travel once all players agree.
/// </summary>
[HarmonyPatch(typeof(Game.Scene.OverWorld.MapNodeEntity), "OnPointerClick")]
internal static class MapNodeClickPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Game.Scene.OverWorld.MapNodeEntity __instance)
    {
        try
        {
            if (!CoopSession.RunActive)
                return true;
            if (!CoopRuntime.IsConnected || TeamMenu.Visible || CoopPaint.BlocksMapClick)
                return false;

            var node = __instance.GetMapNode();
            if (node == null || !node.IsSelectable || node.IsVisited)
                return false;

            var rogue = CoopMap.Rogue;
            var map = rogue?.mapManager?.GetMap();
            if (map == null)
                return false;

            int layer = map.GetLayerList().IndexOf(node.Layer);
            if (layer < 0)
                return false;

            CoopSession.RequestVote(layer, node.NodeIndex);
            return false;
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] map node vote failed: {e.Message}");
            return !CoopSession.RunActive;
        }
    }
}

// ---------------------------------------------------------------- shared enemy hp

/// <summary>PC P_InitialEnemies: tag the board right after the game generates it.</summary>
[HarmonyPatch(typeof(EnemyGenerator), nameof(EnemyGenerator.GenerateEnemyByAccurateCardSet))]
internal static class EnemyGeneratorInitialPatch
{
    [HarmonyPostfix]
    private static void Postfix() => EnemySync.TagInitial();
}

/// <summary>PC P_CardSetDriver: cards spawned from a dying parent get parent*10+seq.</summary>
[HarmonyPatch(typeof(Card), "SetDriver")]
internal static class CardSetDriverPatch
{
    [HarmonyPostfix]
    private static void Postfix(Card __instance)
    {
        if (!CoopSpectatorPresentation.CreatingCard)
            EnemySync.OnCardSpawned(__instance);
    }
}

/// <summary>
/// PC P_DestroySelf: an enemy that is removed while still alive reached the house, which is an
/// "escape" the other side has to hear about (otherwise it keeps an enemy that no longer exists,
/// and late hp messages bring it back). Bosses ending the run locally are handled in EnemySync.
/// </summary>
[HarmonyPatch(typeof(CardDriver), "DestroySelf")]
internal static class CardDriverDestroySelfPatch
{
    [HarmonyPrefix]
    private static bool Prefix(CardDriver __instance, ref Il2CppSystem.Collections.IEnumerator __result)
    {
        try
        {
            if (__instance == null || __instance.IsDead)
                return true;

            var card = __instance.Card;
            if (card?.cardData is { IsEnemy: true, Health: > 0 } data && data.CardType >= CardType.Boss1 &&
                EnemySync.Active && EnemySync.TryGetId(card, out _) && CoopRuntime.Host?.HasLivingTeammate == true)
            {
                if (!CoopSession.LocalDead) CoopSession.ReportLocalDeath("boss reached the host house");
                __result = KeepBossCard().WrapToIl2Cpp();
                return false;
            }
            EnemySync.OnCardDestroyed(card);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] escaped patch failed: {e.Message}");
        }
        return true;
    }

    private static System.Collections.IEnumerator KeepBossCard() { yield break; }
}

/// <summary>Remote lethal hits run the native death path after displaying the teammate's number.</summary>
[HarmonyPatch(typeof(CardDriver), "DisplayHurtFloatTexts", typeof(AttackData), typeof(int), typeof(int))]
internal static class RemoteHurtFloatTextsPatch
{
    private static bool Prefix(AttackData __0) => !EnemySync.ConsumeRemoteLethalHit(__0);
}

[HarmonyPatch(typeof(CardData), "set_IsEnemy")]
internal static class CardCharmPatch
{
    private static void Prefix(CardData __instance, bool __0)
    {
        if (!__0) EnemySync.OnCharm(__instance);
    }
}

/// <summary>PC P_HealthSet: report every enemy hp write, guarded against remote echo.</summary>
[HarmonyPatch(typeof(CardData), "set_Health")]
internal static class CardDataHealthSetPatch
{
    [HarmonyPrefix]
    private static void Prefix(CardData __instance, ref int __state)
    {
        try
        {
            __state = __instance.Health;
        }
        catch
        {
            __state = 0;
        }
    }

    [HarmonyPostfix]
    private static void Postfix(CardData __instance, int __state)
    {
        try
        {
            EnemySync.OnHealthChanged(__instance, __state, __instance.Health);
        }
        catch (System.Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] health sync failed: {e.Message}");
        }
    }
}

/// <summary>PC P_DefenceSet: defence is synced alongside hp.</summary>
[HarmonyPatch(typeof(CardData), "set_Defence")]
internal static class CardDataDefenceSetPatch
{
    [HarmonyPrefix]
    private static void Prefix(CardData __instance, ref int __state)
    {
        try
        {
            __state = __instance.Defence;
        }
        catch
        {
            __state = 0;
        }
    }

    [HarmonyPostfix]
    private static void Postfix(CardData __instance, int __state)
    {
        try
        {
            EnemySync.OnDefenceChanged(__instance, __state, __instance.Defence);
        }
        catch (System.Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] defence sync failed: {e.Message}");
        }
    }
}

/// <summary>
/// Tag the native enemy buffer on the host using the same IDs as the PC plugin.
/// </summary>
[HarmonyPatch(typeof(EnemyGenerator), "EnqueueData")]
internal static class EnemyGeneratorEnqueuePatch
{
    /// <summary>
    /// Skip local wave generation when the host is sending placed wave cards.
    /// </summary>
    [HarmonyPrefix]
    private static bool Prefix()
    {
        try
        {
            return !WaveSpawn.SuppressLocalWaves;
        }
        catch
        {
            return true;
        }
    }

    [HarmonyPostfix]
    private static void Postfix(EnemyGenerator __instance, Il2CppSystem.Collections.Generic.List<BattleConfig.CardSet> datas)
    {
        try
        {
            if (CoopRuntime.Host is { } host)
                host.TagBufferedWaves(__instance);
            else
                EnemySync.OnEnqueueData(datas);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] enqueue hook failed: {e.Message}");
        }
    }
}

// ---------------------------------------------------------------- host-authoritative battle config / event

/// <summary>
/// PC P_GetNextBattleConfig: the host already rolled the BattleConfig for this node and sends its
/// name with travel. Returning that exact asset keeps both battlefields identical; without it each
/// side rolls its own variant and the enemy waves differ.
/// </summary>
[HarmonyPatch(typeof(Game.RogueManager), nameof(Game.RogueManager.GetNextBattleConfig))]
internal static class RogueManagerNextBattleConfigPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Game.RogueManager __instance, BattleType type, ref BattleConfig __result)
    {
        try
        {
            if (!CoopSession.RunActive || string.IsNullOrEmpty(CoopSession.PendingBattleConfig))
                return true;

            var name = CoopSession.PendingBattleConfig;
            var cfg = ConfigLoader.GetBattleConfig(name);
            if (cfg == null)
                return true;

            cfg.battleType = type;
            __result = cfg;
            CoopSession.PendingBattleConfig = "";
            CoopSession.LastBattleConfig = cfg.name;
            try { __instance.FightCount += 1; } catch { /* optional */ }
            try { __instance.SetLastBattleConfig(cfg); } catch { /* optional in the PC patch too */ }
            CoopDiag.Line("battlecfg", $"forced {name} type={type}");
            CoopPlugin.Logger.LogInfo($"[coop] battle config forced from host: {name}");
            return false;
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] battle config override failed: {e.Message}");
            return true;
        }
    }

    private static void Postfix(BattleConfig __result)
    {
        if (CoopRuntime.Host != null && CoopMap.ApplyingTravel && __result != null)
            CoopSession.LastBattleConfig = __result.name;
    }
}

[HarmonyPatch(typeof(Game.RogueManager), nameof(Game.RogueManager.ShouldRedirectEventNodeToStore))]
internal static class EventStoreRedirectPatch
{
    [HarmonyPrefix]
    private static bool Prefix(ref bool __result)
    {
        if (!CoopSession.RunActive || !CoopMap.ApplyingTravel || CoopSession.PendingEventToStore is not bool toStore)
            return true;

        __result = toStore;
        CoopDiag.Line("event", $"host redirect to store={toStore}");
        return false;
    }

    private static void Postfix(bool __result) => CoopRuntime.Host?.CaptureEventRoute(__result);
}

[HarmonyPatch(typeof(GameEventPanel), nameof(GameEventPanel.Display), typeof(Game.GameEvent.LuaGameEventData))]
internal static class HostLuaEventPatch
{
    private static void Postfix(Game.GameEvent.LuaGameEventData __0)
    {
        if (__0 != null)
            CoopRuntime.Host?.CaptureEvent(__0.EventId);
    }
}

/// <summary>Open the host's Lua event with the guest's normal player context.</summary>
[HarmonyPatch(typeof(GameEventMgr), nameof(GameEventMgr.TryDisplayRandomEventFromLua))]
internal static class GameEventMgrForceEventPatch
{
    [HarmonyPrefix]
    private static bool Prefix(GameEventMgr __instance, int layerId, ref bool __result)
    {
        if (!CoopSession.RunActive)
            return true;

        var id = CoopSession.PendingEventId;
        bool mayDraw = CoopRuntime.Host?.SupportsLawnEvents == true;
        if (CoopMap.ApplyingTravel && (mayDraw || CoopLawnEventBridge.IsLawnEvent(id)) &&
            CoopLawnEventBridge.TryOpen(__instance, id, mayDraw, CoopSession.BattleId, CoopSession.BattleSeed))
        {
            CoopSession.PendingEventId = "";
            __result = true;
            return false;
        }
        if (string.IsNullOrEmpty(id))
            return true;
        CoopSession.PendingEventId = "";

        try
        {
            __result = __instance.DebugDisplayEventById(id, layerId);
            __instance.IsDebugEvent = false;
            if (__result)
                __instance._shownLuaEventIds?.Add(id);

            CoopDiag.Line("event", $"forced {id} ok={__result}");
            CoopPlugin.Logger.LogInfo($"[coop] event forced from host: {id} ok={__result}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] event override failed: {e.Message}");
        }

        return !__result;
    }
}

[HarmonyPatch(typeof(MainMenuPanel), "Awake")]
internal static class MainMenuAwakePatch
{
    [HarmonyPrefix]
    private static void Prefix() => CoopSession.OnMainMenuAwake();

    [HarmonyPostfix]
    private static void Postfix(MainMenuPanel __instance)
    {
        try
        {
            CoopMenuButton.Install(__instance);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] menu button failed: {e.Message}");
        }
    }
}

[HarmonyPatch(typeof(SpriteButton), "OnPointerClick")]
internal static class SpriteButtonClickPatch
{
    [HarmonyPostfix]
    private static void Postfix(SpriteButton __instance)
    {
        try
        {
            if (CoopMenuButton.IsLobbyButton(__instance))
            {
                CoopUi.OpenLobby();
            }
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] menu click failed: {e.Message}");
        }
    }
}
/// <summary>
/// Diagnostics: log every RunSeedManager.Init so we can see when the derived seed base changes
/// (map reseed / LoadNewMap both re-init it on each side).
/// </summary>
[HarmonyPatch(typeof(Game.RunSeedManager), nameof(Game.RunSeedManager.Init))]
internal static class RunSeedManagerInitPatch
{
    [HarmonyPostfix]
    private static void Postfix(int baseSeed, Game.RunRandomSaveData? saveData)
    {
        try
        {
            if (CoopSession.RunActive || CoopRuntime.IsConnected)
            {
                CoopPlugin.Logger.LogInfo($"[coop] runseed init base={baseSeed} save={(saveData == null ? "null" : "yes")}");
            }
        }
        catch
        {
        }
    }
}
/// <summary>
/// Diagnostics: RunSeedManager.CreateRandom is what EnemyGenerator.RollSpawn calls; if the
/// NextSeed hook never logs, the call is being inlined on IL2CPP and the seed patch is a no-op.
/// </summary>
[HarmonyPatch(typeof(Game.RunSeedManager), nameof(Game.RunSeedManager.CreateRandom))]
internal static class RunSeedManagerCreateRandomPatch
{
    [HarmonyPostfix]
    private static void Postfix(string streamKey)
    {
        try
        {
            if (CoopSession.RunActive)
            {
                CoopPlugin.Logger.LogInfo($"[coop] createRandom key={streamKey} inBattle={CoopSession.InBattle} battle={CoopSession.BattleId} seed={CoopSession.BattleSeed}");
            }
        }
        catch
        {
        }
    }
}

[HarmonyPatch(typeof(GameSceneManager), nameof(GameSceneManager.LoadScene), typeof(string), typeof(bool))]
internal static class SaveBeforeMenuPatch
{
    private static bool Prefix(string __0, bool __1)
    {
        if (__0 != "Menu" || CoopRuntime.Host is not { Running: true } host || !CoopSession.RunActive)
            return true;
        host.RequestExit(() => GameSceneManager.LoadScene(__0, __1));
        return false;
    }
}
