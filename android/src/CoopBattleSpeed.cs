using System.Text.Json.Nodes;
using Game.Scene.Battle.GameState;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop.Android;

[HarmonyPatch(typeof(StateBattle), nameof(StateBattle.SetBattleTimeScale))]
internal static class CoopBattleSpeed
{
    private static bool _enabled;
    private static int _hostSetting;
    private static float? _localScale;

    internal static float? ActiveScale => CoopSession.RunActive && _enabled && _hostSetting > 0
        ? _hostSetting * .1f : null;

    internal static void ApplyRoom(JsonObject rules)
    {
        if (rules["spd"] is JsonValue mode && mode.TryGetValue<bool>(out var enabled))
            _enabled = enabled;
        if (rules["speed"] is JsonValue speed && speed.TryGetValue<int>(out var value))
            _hostSetting = value is > 0 and <= 100 ? value : 0;
        Apply();
    }

    internal static void Apply()
    {
        if (ActiveScale is not { } scale)
        {
            if (_localScale is { } previous)
            {
                StateBattle.BattleTimeScale = previous;
                _localScale = null;
                CoopPlugin.Logger.LogInfo($"[coop] local battle speed restored to {previous:0.##}x");
            }
            return;
        }

        _localScale ??= StateBattle.BattleTimeScale;
        if (!Mathf.Approximately(StateBattle.BattleTimeScale, scale))
        {
            StateBattle.BattleTimeScale = scale;
            CoopPlugin.Logger.LogInfo($"[coop] battle speed from host {scale:0.##}x");
        }
    }

    internal static void ClearRoom()
    {
        _enabled = false;
        _hostSetting = 0;
        Apply();
    }

    [HarmonyPrefix]
    private static void Prefix(ref float __0)
    {
        if (ActiveScale is not { } scale)
            return;

        // The native settings panel can save a personal preference without changing this run's speed.
        _localScale = Mathf.Max(.01f, __0);
        __0 = scale;
    }
}
