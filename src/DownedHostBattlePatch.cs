using System.Collections;
using Game.Cards;
using Game.Scene.Battle.GameState;
using HarmonyLib;
#if PVZCOOP_ANDROID
using BepInEx.Unity.IL2CPP.Utils.Collections;
using PVZCard.Coop.Android;
using GameEnumerator = Il2CppSystem.Collections.IEnumerator;
#else
using System;
using GameEnumerator = System.Collections.IEnumerator;
#endif

namespace PVZCard.Coop;

[HarmonyPatch(typeof(StateBattle), "ExecuteOneCardSkill")]
internal static class DownedHostBattlePatch
{
#if PVZCOOP_ANDROID
    private static bool HostingBattle => CoopRuntime.Host != null && CoopSession.RunActive && CoopSession.InBattle;
    private static bool Downed => CoopSession.LocalDead;
#else
    private static bool HostingBattle => CoopSession.I.IsHost && CoopSession.I.RunActive && CoopSession.I.InBattle;
    private static bool Downed => CoopSession.I.LocalDead;
#endif

    private static void Postfix(CardDriver __0, ref GameEnumerator __result)
    {
        if (!HostingBattle || __result == null || __0?.Card?.cardData is not { IsFriendly: true }) return;

        // Commands are queued before the zombie phase. Check again when a friendly card is about to act.
#if PVZCOOP_ANDROID
        __result = WhileAlive(__result).WrapToIl2Cpp();
#else
        __result = WhileAlive(__result);
#endif
    }

    private static IEnumerator WhileAlive(GameEnumerator original)
    {
        try
        {
            if (Downed) yield break;
            while (original.MoveNext()) yield return original.Current;
        }
        finally
        {
#if PVZCOOP_ANDROID
            original.TryCast<Il2CppSystem.IDisposable>()?.Dispose();
#else
            (original as IDisposable)?.Dispose();
#endif
        }
    }
}
