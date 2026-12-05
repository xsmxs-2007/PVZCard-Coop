using System.Collections;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop.Android;

internal static class BattleDialogue
{
    internal static bool Active => CoopSession.RunActive &&
        (CoopSession.InBattle || SceneSwitcher.Instance?.CurrentSceneType == SceneType.Battle);

    internal static bool Skip => Active && CoopSession.SkipBattleDialogue;

    internal static IEnumerator Empty() { yield break; }

    internal static IEnumerator AdvanceWithTouch(OpponentAI speaker, Il2CppSystem.Collections.IEnumerator sentence)
    {
        try
        {
            while (sentence.MoveNext())
            {
                var wait = sentence.Current;
                // In 0.4.3 the native sentence first yields its initial delay, then yields null
                // each frame while waiting for a mouse click. Only add touch input to that loop.
                if (wait == null && Input.touchCount > 0 && Input.GetTouch(0).phase == TouchPhase.Began &&
                    !Input.GetMouseButtonDown(0) &&
                    speaker != null && speaker.dialogUI is { } dialog && dialog != null)
                {
                    if (!dialog.IsTypewriterShowing())
                    {
                        CoopDiag.Line("dialogue", "advanced with touch");
                        yield break;
                    }

                    dialog.SkipTypewriter();
                }

                yield return wait;
            }
        }
        finally
        {
            sentence.TryCast<Il2CppSystem.IDisposable>()?.Dispose();
        }
    }
}

[HarmonyPatch(typeof(OpponentAI), nameof(OpponentAI.SpeakCoroutine))]
internal static class SkipBattleDialoguePatch
{
    [HarmonyPrefix]
    private static bool Prefix(ref Il2CppSystem.Collections.IEnumerator __result)
    {
        if (!BattleDialogue.Skip)
            return true;

        __result = BattleDialogue.Empty().WrapToIl2Cpp();
        CoopDiag.Line("dialogue", "skipped per room setting");
        return false;
    }
}

[HarmonyPatch(typeof(OpponentAI), nameof(OpponentAI.SpeakSentence))]
internal static class BattleDialogueTouchPatch
{
    [HarmonyPostfix]
    private static void Postfix(OpponentAI __instance, ref Il2CppSystem.Collections.IEnumerator __result)
    {
        if (BattleDialogue.Active && __result != null)
        {
            __result = BattleDialogue.AdvanceWithTouch(__instance, __result).WrapToIl2Cpp();
            CoopDiag.Line("dialogue", "touch enabled for sentence");
        }
    }
}

[HarmonyPatch(typeof(OpponentAI), nameof(OpponentAI.PlayNonBlockingDialogue))]
internal static class SkipNonBlockingBattleDialoguePatch
{
    [HarmonyPrefix]
    private static bool Prefix(ref bool __result)
    {
        if (!BattleDialogue.Skip)
            return true;

        __result = false;
        return false;
    }
}
