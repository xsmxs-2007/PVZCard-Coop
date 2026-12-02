using Game.Cards.Buff;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(CardSkillManager), nameof(CardSkillManager.AddCardBuff))]
internal static class P_AddCardBuff
{
    private static void Prefix(CardSkillManager __instance, string buffName, out int __state)
    {
        __state = 0;
        if (!SharedEnemies.BuffsOn || SharedEnemies.ApplyingRemote) return;
        var skill = CardSkillManager.GetSkillSO(buffName);
        if (skill != null && __instance.GetSkillDic().TryGetValue(skill.SkillType, out var previous) && previous is CardBuff buff)
            __state = buff.Layer;
    }

    private static void Postfix(CardBuff __result, int __state)
    {
        var session = CoopSession.I;
        if (__result == null || !__result.IsDebuff || !SharedEnemies.BuffsOn || SharedEnemies.ApplyingRemote ||
            !SharedEnemies.TryGetIdOf(__result.card, out int id)) return;
        if (session.IsHost)
        {
            // The game sets the initial layer before registering the ice threshold listener.
            if (__state == 0 && __result is Buff_Ice ice && ice.Layer >= ice.Threshold)
                ice.OnLayerChange(ice, 0, ice.Layer);
            SharedEnemies.MarkDirty(__result.card);
            return;
        }
        int added = __result.Layer - __state;
        if (added > 0 && !session.Reconnecting)
            session.Link?.Send(Env.Make("enemyBuffs", new {
                battleId = session.CurrentBattleId, id,
                buffs = new[] { new SharedEnemies.BuffEntry { n = __result.SkillSO.name, l = added } }
            }));
    }
}
