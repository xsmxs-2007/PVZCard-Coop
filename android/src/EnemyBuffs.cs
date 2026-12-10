using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using Game.Cards;
using Game.Cards.Buff;

namespace PVZCard.Coop.Android;

/// <summary>
/// Guests report newly added layers. The host broadcasts the resulting buff state.
/// </summary>
internal static class EnemyBuffs
{
    private static readonly Dictionary<int, JsonNode> Pending = new();

    internal static bool Active => EnemySync.Active && CoopSession.SyncBuffs;

    internal static void Reset() => Pending.Clear();

    internal static void Forget(int id) => Pending.Remove(id);

    internal static int PriorLayer(CardSkillManager manager, string buffName)
    {
        if (CoopRuntime.Host != null || !Active || EnemySync.ApplyingBuffs || CoopSession.LocalDead || manager == null)
            return -1;
        var skill = CardSkillManager.GetSkillSO(buffName);
        var skills = manager.GetSkillDic();
        if (skill != null && skills != null && skills.ContainsKey(skill.SkillType))
            return skills[skill.SkillType]?.TryCast<CardBuff>()?.Layer ?? 0;
        return 0;
    }

    internal static void ReportAdded(CardBuff? buff, int previous)
    {
        if (previous < 0 || !Active || EnemySync.ApplyingBuffs || CoopSession.LocalDead ||
            buff == null || !buff.IsDebuff || buff.SkillSO == null ||
            !EnemySync.TryGetId(buff.card, out int id))
            return;

        int added = buff.Layer - previous;
        if (added <= 0)
            return;

        string name = buff.SkillSO.name;
        bool sent = CoopRuntime.Send("enemyBuffs", new JsonObject
        {
            ["battleId"] = CoopSession.BattleId,
            ["id"] = id,
            ["buffs"] = new JsonArray(new JsonObject { ["n"] = name, ["l"] = added }),
        });
        CoopDiag.Line("buffIntent", $"id={id} {name} +{added} sent={sent}");
    }

    private static Buff_Ice? FindIce(CardSkillManager manager)
    {
        try
        {
            var dict = manager.GetSkillDic();
            if (dict == null)
                return null;

            foreach (var kv in dict)
            {
                var ice = kv.Value?.TryCast<Buff_Ice>();
                if (ice != null)
                    return ice;
            }
        }
        catch
        {
            // fall through
        }

        return null;
    }

    /// <summary>PC ApplyBuffs: drop debuffs the sender no longer has, then set/add the listed ones.</summary>
    internal static void OnEnemyBuffs(JsonNode? data)
    {
        try
        {
            int id = data?["id"]?.GetValue<int>() ?? 0;
            int battleId = data?["battleId"]?.GetValue<int>() ?? CoopSession.BattleId;
            if (id <= 0 || battleId != CoopSession.BattleId || EnemySync.IsGone(id) ||
                !CoopSession.SyncHp || !CoopSession.SyncBuffs)
                return;

            if (data?["buffs"] is not JsonArray buffs)
                return;
            bool keepMissing = CoopSession.LeakLocal && EnemySync.HostEscaped(id);
            // Windows disposes the card's skills when it despawns from the host's board.
            // An empty state for that card should leave the guest's active effects alone.
            if (keepMissing && buffs.Count == 0)
                return;

            if (!EnemySync.TryGetCard(id, out var card) || card == null || card.cardData == null)
            {
                Pending[id] = data!;
                return;
            }
            if (!card.cardData.IsEnemy) return;

            int ice = data?["ice"]?.GetValue<int>() ?? -1;

            Apply(card, buffs, ice, keepMissing);
            CoopPlugin.Logger.LogInfo($"[coop] applied enemyBuffs id={id} n={(buffs?.Count ?? 0)} ice={ice}");
            CoopDiag.Line("buffs", $"id={id} n={buffs?.Count ?? 0} ice={ice}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] apply enemyBuffs failed: {e.Message}");
        }
    }

    internal static void ApplyPending(int id)
    {
        if (Pending.Remove(id, out var data))
            OnEnemyBuffs(data);
    }

    private static void Apply(Card card, JsonArray buffs, int ice, bool keepMissing)
    {
        var manager = card.SkillManager;
        if (manager == null)
            return;

        EnemySync.ApplyingBuffs = true;
        try
        {
            var dict = manager.GetSkillDic();
            if (dict == null)
                return;

            if (!keepMissing)
            {
                var wanted = new HashSet<string>(StringComparer.Ordinal);
                foreach (var node in buffs)
                    if (node?["n"]?.GetValue<string>() is { Length: > 0 } name)
                        wanted.Add(name);

                var remove = new List<Il2CppSystem.Type>();
                foreach (var kv in dict)
                {
                    var buff = kv.Value?.TryCast<CardBuff>();
                    if (buff != null && (buff.IsDebuff || IsPower(buff)) && buff.SkillSO != null && !wanted.Contains(buff.SkillSO.name))
                        remove.Add(kv.Key);
                }
                foreach (var type in remove)
                    manager.RemoveSkill(type);
            }

            foreach (var node in buffs)
            {
                string? name = node?["n"]?.GetValue<string>();
                int layer = node?["l"]?.GetValue<int>() ?? 0;
                if (string.IsNullOrEmpty(name))
                    continue;

                var skill = CardSkillManager.GetSkillSO(name);
                if (skill == null)
                    continue;

                if (dict.ContainsKey(skill.SkillType))
                {
                    var existing = dict[skill.SkillType]?.TryCast<CardBuff>();
                    if (existing == null || existing.Layer == layer)
                        continue;
                    if (existing.IsDebuff || IsPower(existing))
                        existing.Layer = layer;
                    else if (existing.TryCast<Buff_Buffer>() != null)
                        existing.Layer = Math.Min(existing.Layer, layer);
                    else
                        existing.Layer = Math.Max(existing.Layer, layer);
                }
                else
                {
                    var added = manager.AddCardBuff(name, Math.Max(1, layer));
                    if (added != null && added.Layer != layer)
                        added.Layer = Math.Clamp(layer, 0, added.MaxLayer);
                }
            }

            if (ice > 0)
            {
                var iceBuff = FindIce(manager);
                if (iceBuff != null)
                    iceBuff.Threshold = ice;
            }
        }
        finally
        {
            EnemySync.ApplyingBuffs = false;
        }
    }

    private static bool IsPower(CardBuff buff) => buff.TryCast<Buff_Power>() != null || buff.TryCast<Buff_TempPower>() != null;
}
