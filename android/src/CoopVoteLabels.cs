using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;

namespace PVZCard.Coop.Android;

/// <summary>
/// PC parity: while the map is open, draw each player's vote directly above the voted node
/// (PC CoopUI.SyncVoteLabels: clone the node's TMP label, place it over the sprite, text = names).
/// </summary>
internal static class CoopVoteLabels
{
    private static readonly Dictionary<int, GameObject> Labels = new();
    private static float _next;

    internal static void Tick()
    {
        try
        {
            if (!CoopSession.RunActive || CoopSession.InBattle || !CoopUi.MapAnnotationsVisible)
            {
                Clear();
                return;
            }

            if (Time.unscaledTime < _next)
                return;
            _next = Time.unscaledTime + 0.25f;

            var rogue = CoopMap.Rogue;
            var map = rogue?.mapManager?.GetMap();
            if (map == null)
            {
                Clear();
                return;
            }

            var layers = map.GetLayerList();
            if (layers == null || layers.Count == 0)
                return;

            // key = layer*1000+node -> colored names
            var votes = new Dictionary<int, List<string>>();
            var players = CoopRoster.Snapshot();
            for (int index = 0; index < players.Count; index++)
            {
                var p = players[index];
                if (!p.Connected || p.VoteLayer < 0)
                    continue;
                int key = p.VoteLayer * 1000 + p.VoteNode;
                if (!votes.TryGetValue(key, out var list))
                    votes[key] = list = new List<string>();
                list.Add($"<color={CoopDamageFeedback.ColorAt(index)}>{CoopInspection.SafeName(p.Name)}</color>");
            }

            if (votes.Count == 0)
            {
                Clear();
                return;
            }

            var seen = new HashSet<int>();
            foreach (var ent in UnityEngine.Object.FindObjectsOfType<Game.Scene.OverWorld.MapNodeEntity>())
            {
                if (ent == null)
                    continue;
                var node = ent.GetMapNode();
                if (node == null || node.Layer == null)
                    continue;

                int layer = layers.IndexOf(node.Layer);
                if (layer < 0)
                    continue;

                int key = layer * 1000 + node.NodeIndex;
                if (!votes.TryGetValue(key, out var names))
                    continue;

                seen.Add(key);
                var label = EnsureLabel(ent, key);
                if (label == null)
                    continue;

                var text = label.GetComponent<TMP_Text>();
                if (text != null)
                    text.text = JoinNames(names);
                label.SetActive(true);
            }

            // drop labels for nodes nobody votes for anymore
            var dead = new List<int>();
            foreach (var kv in Labels)
            {
                if (kv.Value == null || !seen.Contains(kv.Key))
                {
                    if (kv.Value != null)
                        UnityEngine.Object.Destroy(kv.Value);
                    dead.Add(kv.Key);
                }
            }
            foreach (var k in dead)
                Labels.Remove(k);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] vote labels failed: {e.Message}");
        }
    }

    private static string JoinNames(List<string> names)
    {
        var sb = new StringBuilder();
        int n = Math.Min(3, names.Count);
        for (int i = 0; i < n; i++)
        {
            if (i > 0)
                sb.Append(' ');
            sb.Append(names[i]);
        }
        if (names.Count > n)
            sb.Append(" <color=#cccccc>+").Append(names.Count - n).Append("</color>");
        return sb.ToString();
    }

    private static GameObject? EnsureLabel(Game.Scene.OverWorld.MapNodeEntity ent, int key)
    {
        if (Labels.TryGetValue(key, out var existing) && existing != null)
        {
            if (existing.transform.parent == ent.transform) return existing;
            UnityEngine.Object.Destroy(existing);
        }

        var src = ent.GetComponentInChildren<TMP_Text>(true);
        if (src == null)
            return null;

        var go = new GameObject("CoopVoteLabel");
        go.transform.SetParent(ent.transform, false);
        var text = go.AddComponent<TextMeshPro>();
        go.transform.localPosition = Vector3.zero;
        go.transform.rotation = src.transform.rotation;
        go.transform.localScale = src.transform.localScale;

        var sprite = ent.GetComponentInChildren<SpriteRenderer>();
        float y = sprite != null ? sprite.bounds.max.y + 0.05f : ent.transform.position.y + 0.08f;
        go.transform.position = new Vector3(ent.transform.position.x, y, ent.transform.position.z - 0.08f);

        var mr = go.GetComponent<MeshRenderer>();
        if (mr != null)
            mr.sortingOrder = 100;

        if (text != null)
        {
            text.font = CoopUi.FontAsset() ?? src.font;
            text.fontSize = src.fontSize * .8f;
            text.fontSharedMaterial = src.fontSharedMaterial;
            text.rectTransform.sizeDelta = src.rectTransform.sizeDelta;
            text.richText = true;
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = false;
        }

        Labels[key] = go;
        return go;
    }

    internal static void Clear()
    {
        if (Labels.Count == 0)
            return;
        foreach (var kv in Labels)
        {
            if (kv.Value != null)
                UnityEngine.Object.Destroy(kv.Value);
        }
        Labels.Clear();
    }
}
