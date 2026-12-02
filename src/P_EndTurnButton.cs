using Game.Scene.Battle;
using HarmonyLib;
using TMPro;
using UnityEngine.UI;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(SceneBattle), "RefreshEndTurnButton")]
internal static class P_EndTurnButton
{
    private static Button button;
    private static TMP_Text label;
    private static string original;

    private static void Postfix(Button ___endTurnButton)
    {
        if (___endTurnButton == null) return;
        if (button != ___endTurnButton)
        {
            RestoreCaption();
            button = ___endTurnButton;
            label = button.GetComponentInChildren<TMP_Text>(true);
        }
        var session = CoopSession.I;
        if (!session.LocalReady || !session.InBattle || !session.RunActive || !session.CfgSyncTurn)
        {
            RestoreCaption();
            return;
        }
        bool canCancel = session.CanCancelTurn;
        button.interactable &= canCancel && !session.CancelPending && !CoopUI.BlocksInput;
        if (label == null) return;
        original ??= label.text;
        label.text = session.CancelPending ? "正在取消" : canCancel ? "取消准备" : "已准备";
    }

    private static void RestoreCaption()
    {
        if (original != null && label != null) label.text = original;
        original = null;
    }
}
