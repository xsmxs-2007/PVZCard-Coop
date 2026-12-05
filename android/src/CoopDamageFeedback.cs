using System;
using Game.Cards;
using Game.UI;
using UnityEngine;

namespace PVZCard.Coop.Android;

internal static class CoopDamageFeedback
{
    // Same roster order and palette as the Windows damage numbers.
    private static readonly string[] Colors =
    {
        "#5CC7FF", "#FF9E47", "#8CEB73", "#FF7AB3", "#D9ADFF", "#FFD959", "#59E6D9", "#FF6B6B",
    };

    internal static string ColorAt(int index) => index < 0 ? "#D9E6FF" : Colors[index % Colors.Length];

    internal static void Show(Card card, int hp, int armour, string by)
    {
        if (!CoopSession.ShowDamage || !CoopSession.InBattle || CoopSession.LocalDead || CoopSession.LocalWon ||
            !CoopRuntime.IsConnected || string.IsNullOrEmpty(by) || by == CoopRoster.SelfId)
            return;

        try
        {
            var data = card.cardData;
            int amount = data.Health - Math.Clamp(hp, 0, data.MaxHealth);
            if (amount <= 0 && armour >= 0)
                amount = data.Defence - armour;
            if (amount <= 0 || card.driver?.BuffFloatTextAnchor is not { } anchor || anchor == null)
                return;

            var panel = SingletonBasePanel<FloatTextUI>.Instance;
            if (panel == null)
                return;

            int index = CoopRoster.PlayerIndex(by);
            Vector3 position = anchor.position + new Vector3(index % 2 == 0 ? 0.07f : -0.07f, 0.02f, 0f);
            panel.DisplaySingleText(position, $"<size=130%>{amount}</size>", ColorAt(index));
        }
        catch (Exception ex)
        {
            CoopPlugin.Logger.LogWarning($"[coop] teammate damage text: {ex.Message}");
        }
    }
}
