using System;
using System.Text.Json.Nodes;
using Game.Cards;
using Game.Cards.Buff;
using UnityEngine;
using HarmonyLib;

namespace PVZCard.Coop.Android;

/// <summary>
/// Battle-side consistency pieces that are not about enemy hp: wave card replacement
/// (PC P_ReplaceNextWave / nodeReplaced). Everything here runs on the Unity main thread.
/// </summary>
internal static class CoopBattle
{
    // Echo guard: the side that triggered the replacement has already done it locally, so a
    // broadcast that comes back to us must not replace the same slot twice.
    private static int _lastCol = -1;
    private static int _lastType = -1;
    private static float _lastAt;

    internal static void NoteLocalReplacement(int col, int type)
    {
        _lastCol = col;
        _lastType = type;
        _lastAt = Time.realtimeSinceStartup;
    }

    /// <summary>Local ReplaceNextWaveCard succeeded - tell the host so it mirrors the swap.</summary>
    internal static void OnReplaceNextWave(int col, int type)
    {
        try
        {
            if (!CoopSession.RunActive || !CoopSession.InBattle || !CoopRuntime.IsConnected ||
                WaveSpawn.SuppressLocalWaves || col < 0)
                return;

            NoteLocalReplacement(col, type);
            bool sent = CoopRuntime.Send("nodeReplaced", new JsonObject { ["col"] = col, ["type"] = type });
            CoopPlugin.Logger.LogInfo($"[coop] nodeReplaced col={col} type={type} sent={sent}");
            CoopDiag.Line("nodeReplaced", $"col={col} type={type} sent={sent}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] replace report failed: {e.Message}");
        }
    }

    /// <summary>Host replaced a wave card: replace the same column here (PC ApplyRemoteNodeReplacement).</summary>
    internal static void OnNodeReplaced(JsonNode? data)
    {
        try
        {
            if (data == null)
                return;

            int col = data["col"]?.GetValue<int>() ?? -1;
            int type = data["type"]?.GetValue<int>() ?? -1;
            if (col < 0 || type < 0)
                return;

            if (WaveSpawn.SuppressLocalWaves)
            {
                if ((CardType)type == CardType.PirateCaptain)
                    PirateBoss.SetCaptainColumn(col);
                return;
            }

            if (col == _lastCol && type == _lastType && Time.realtimeSinceStartup - _lastAt < 5f)
            {
                CoopPlugin.Logger.LogInfo($"[coop] skip duplicate node replace col={col} type={type}");
                return;
            }

            var generator = BaseMonoManager<EnemyGenerator>.Instance;
            if (generator == null)
            {
                CoopPlugin.Logger.LogWarning($"[coop] nodeReplaced col={col}: no EnemyGenerator instance");
                return;
            }

            generator.ReplaceNextWaveCard(col, (CardType)type);
            NoteLocalReplacement(col, type);
            CoopPlugin.Logger.LogInfo($"[coop] applied node replace col={col} type={type}");
            CoopDiag.Line("nodeReplaced", $"applied col={col} type={type}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] apply node replace failed: {e.Message}");
        }
    }

    // ---------------------------------------------------------------- buff layers (freeze/slow)

    private static bool _applyingBuff;

    private static bool IsBufferBuff(CardBuff buff)
    {
        try
        {
            return buff.TryCast<Buff_Buffer>() != null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>PC P_BuffLayer: a buffer buff lost a layer (freeze eaten by a plant), tell the peers.</summary>
    internal static void OnBuffLayerChanged(CardBuff buff, int oldLayer)
    {
        try
        {
            if (_applyingBuff || EnemySync.ApplyingBuffs || buff == null || !EnemySync.Active)
                return;

            int layer = buff.Layer;
            if (oldLayer <= layer)
                return;

            var card = buff.card;
            if (!EnemySync.TryGetId(card, out int id))
                return;

            if (buff.TryCast<Buff_Power>() != null || buff.TryCast<Buff_TempPower>() != null)
            {
                if (CoopRuntime.Host == null && CoopSession.SyncBuffs && card.cardData.IsEnemy && buff.SkillSO != null)
                    CoopRuntime.Send("enemyBuffs", new JsonObject
                    {
                        ["battleId"] = CoopSession.BattleId, ["id"] = id,
                        ["buffs"] = new JsonArray(new JsonObject { ["n"] = buff.SkillSO.name, ["l"] = layer - oldLayer }),
                    });
                return;
            }
            if (!IsBufferBuff(buff)) return;

            layer = Mathf.Max(0, layer);
            bool sent = CoopRuntime.Send("bufferUsed", new JsonObject { ["id"] = id, ["layer"] = layer });
            CoopPlugin.Logger.LogInfo($"[coop] bufferUsed id={id} -> {layer} sent={sent}");
            CoopDiag.Line("bufferUsed", $"id={id} layer={layer} sent={sent}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] buffer report failed: {e.Message}");
        }
    }

    /// <summary>PC ApplyBufferUsed: shrink (or drop) the same enemy's buffer layer here.</summary>
    internal static void OnBufferUsed(JsonNode? data)
    {
        try
        {
            if (data == null)
                return;

            int id = data["id"]?.GetValue<int>() ?? 0;
            int layer = data["layer"]?.GetValue<int>() ?? -1;
            if (id <= 0 || layer < 0)
                return;

            if (!EnemySync.TryGetCard(id, out var card) || card == null)
                return;

            var manager = card.SkillManager;
            if (manager == null)
                return;

            layer = Mathf.Max(0, layer);
            _applyingBuff = true;
            try
            {
                Il2CppSystem.Type? hitType = null;
                CardBuff? hit = null;
                foreach (var pair in manager.GetSkillDic())
                {
                    if (pair.Value?.TryCast<CardBuff>() is { } buff && IsBufferBuff(buff))
                    {
                        hitType = pair.Key;
                        hit = buff;
                        break;
                    }
                }

                if (hit == null || hitType == null || hit.Layer <= layer)
                    return;

                if (layer <= 0)
                    manager.RemoveSkill(hitType);
                else
                    hit.Layer = layer;

                CoopPlugin.Logger.LogInfo($"[coop] applied bufferUsed id={id} -> {layer}");
                CoopDiag.Line("bufferUsed", $"applied id={id} layer={layer}");
            }
            finally
            {
                _applyingBuff = false;
            }
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] apply bufferUsed failed: {e.Message}");
        }
    }
}
