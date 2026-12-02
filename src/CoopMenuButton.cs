using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Events;

namespace PVZCard.Coop;

internal static class CoopMenuButton
{
    private const string MenuItemName = "CoopLanButton";

    internal static void Install(MainMenuPanel menu)
    {
        var first = menu.newGameButton?.transform;
        var second = menu.loadGameButton?.transform;
        var last = menu.QuitGameButton?.transform;
        if (first == null || second == null || last == null || last.parent.Find(MenuItemName) != null) return;

        var entry = Object.Instantiate(last.gameObject, last.parent);
        entry.name = MenuItemName;
        var click = entry.GetComponent<SpriteButton>();
        var caption = entry.GetComponentInChildren<TMP_Text>(true);
        if (click == null || caption == null)
        {
            Object.Destroy(entry);
            return;
        }
        var animation = entry.GetComponent<TransitionAnimator>();
        CoopSkin.UseGameFont(caption);
        if (animation != null) Object.Destroy(animation);
        click.OnClick.RemoveAllListeners();
        for (int i = 0; i < click.OnClick.GetPersistentEventCount(); i++)
            click.OnClick.SetPersistentListenerState(i, UnityEventCallState.Off);
        click.OnClick.AddListener(CoopUI.OpenLobby);
        click.UnLock();
        caption.text = "联机大厅";
        caption.fontSize *= .90f;

        var upper = first.localPosition;
        var lower = last.localPosition;
        Move(second, Vector3.Lerp(upper, lower, 1f / 3f));
        Move(entry.transform, Vector3.Lerp(upper, lower, 2f / 3f));
        entry.SetActive(true);
        Log.Info("联机大厅菜单入口已就绪");
    }

    private static void Move(Transform child, Vector3 position)
    {
        child.localPosition = position;
        var animation = child.GetComponent<TransitionAnimator>();
        if (animation != null)
            AccessTools.Field(typeof(TransitionAnimator), "originPosition")?.SetValue(animation, child.position);
    }
}
