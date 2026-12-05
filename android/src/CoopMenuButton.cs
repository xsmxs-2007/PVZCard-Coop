using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;

namespace PVZCard.Coop.Android;

/// <summary>
/// Mirrors the PC mod's CoopMenuButton: clone the stone-tablet "quit" button, reuse its sprite
/// and click plumbing, and make it open the co-op window. Positions are rearranged so the four
/// buttons (new game / continue / LAN / quit) stay evenly spaced.
/// </summary>
internal static class CoopMenuButton
{
    private static readonly List<GameObject> Created = new();
    private static bool _captured;
    private static Vector3 _newGame;
    private static Vector3 _load;
    private static Vector3 _quit;

    internal static void Install(MainMenuPanel? panel)
    {
        if (panel == null || panel.QuitGameButton == null)
        {
            return;
        }

        foreach (var old in Created)
        {
            if (old != null)
            {
                UnityEngine.Object.Destroy(old);
            }
        }

        Created.Clear();

        var quit = panel.QuitGameButton.transform;
        if (!_captured)
        {
            _captured = true;
            _newGame = panel.newGameButton != null ? panel.newGameButton.transform.localPosition : Vector3.zero;
            _load = panel.loadGameButton != null ? panel.loadGameButton.transform.localPosition : Vector3.zero;
            _quit = quit.localPosition;
        }

        float top = panel.newGameButton != null ? _newGame.y : _quit.y;
        float dir = Mathf.Approximately(top - _quit.y, 0f) ? 1f : Mathf.Sign(top - _quit.y);
        float step = Mathf.Abs(top - _quit.y) / 2f;
        if (step < 0.01f)
        {
            step = 0.26f;
        }

        float gap = step * 0.74f;
        float x = _quit.x;
        float z = quit.localPosition.z;

        if (panel.newGameButton != null)
        {
            SetPos(panel.newGameButton.transform, top, x, z);
        }

        if (panel.loadGameButton != null)
        {
            SetPos(panel.loadGameButton.transform, top - dir * gap, x, z);
        }

        SetPos(quit, top - dir * gap * 3f, x, z);

        GameObject go;
        try
        {
            go = UnityEngine.Object.Instantiate(quit.gameObject, quit.parent);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogError($"[coop] instantiate menu button failed: {e.Message}");
            return;
        }

        go.name = "CoopLanButton";
        var t = go.transform;
        t.localPosition = new Vector3(x, top - dir * gap * 2f, z);
        t.localRotation = quit.localRotation;
        t.localScale = quit.localScale;
        go.SetActive(true);

        var animators = new List<MonoBehaviour>();
        foreach (var mb in go.GetComponents<MonoBehaviour>())
        {
            if (mb != null && mb.GetType().Name == "TransitionAnimator")
            {
                animators.Add(mb);
            }
        }

        foreach (var mb in animators)
        {
            UnityEngine.Object.Destroy(mb);
        }

        var sb = go.GetComponent<SpriteButton>();
        if (sb != null)
        {
            // The clone inherits "quit game" listeners; drop them and let SpriteButtonClickPatch
            // open the co-op window instead (managed delegates cannot cross into il2cpp here).
            sb.OnClick.RemoveAllListeners();
            sb.UnLock();
        }

        var label = go.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            label.text = "局域网联机";
            if (label.fontSize > 0f)
            {
                label.fontSize *= 0.9f;
            }
        }

        Created.Add(go);
        CoopPlugin.Logger.LogInfo($"[coop] menu button installed y={t.localPosition.y:F3} top={top:F3} gap={gap:F3} label={(label != null)} button={(sb != null)}");
    }

    private static void SetPos(Transform? t, float y, float x, float z)
    {
        if (t != null)
        {
            t.localPosition = new Vector3(x, y, z);
        }
    }

    internal static bool IsLobbyButton(SpriteButton? sb)
    {
        return sb != null && sb.gameObject != null && sb.gameObject.name == "CoopLanButton";
    }
}
