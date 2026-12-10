#nullable enable
using System;
using System.Collections.Generic;
using Game;
using Game.Cards;
using HarmonyLib;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;
#if PVZCOOP_ANDROID
using NativeMessages = Il2CppSystem.Collections.Generic.List<DescriberMessage>;
using PVZCard.Coop.Android;
#else
using NativeMessages = System.Collections.Generic.List<DescriberMessage>;
#endif

namespace PVZCard.Coop;

internal sealed class SpectatorCardInspection
{
    private const int MaxRows = 32;
    private const int MaxText = 4096;
    private const int MaxPreviews = 8;

    public sealed class Row
    {
        public string? content { get; set; }
        public string? background { get; set; }
        public float alpha { get; set; }
        public int alignment { get; set; }
        public int? previewType { get; set; }
        public int previewFaction { get; set; }
    }

    public sealed class Details
    {
        public int id { get; set; }
        public List<Row>? rows { get; set; }
    }

    internal sealed class Follower(int battle, int stream)
    {
        internal int Battle { get; } = battle;
        internal int Stream { get; } = stream;
        internal float Expires { get; private set; }
        private int cardId;
        private float nextDescription;

        internal void Refresh(float expires, int requestedCard)
        {
            Expires = expires;
            if (cardId != requestedCard) nextDescription = 0;
            cardId = requestedCard;
        }

        internal int DescriptionDue(float now)
        {
            if (cardId == 0 || now < nextDescription) return 0;
            nextDescription = now + .7f;
            return cardId;
        }
    }

    private DescriptionWindow? window;
    private CardDriver? selected;
    private Details? received;
    private bool needsRefresh;

    internal int CardId { get; private set; }

    internal void Select(int id, CardDriver? driver)
    {
        if (CardId == id && selected == driver) return;
        if (selected != null && selected.CardView != null) selected.CardView.ShowMaxHealth = false;
        if (window != null) window.Hide();
        CardId = id;
        selected = driver;
        received = null;
        needsRefresh = driver != null;
        if (driver != null && driver.CardView != null) driver.CardView.ShowMaxHealth = true;
    }

    internal static bool Hits(CardView view, Ray ray, out float depth)
    {
        depth = 0;
        var face = view.cardFront;
        if (face == null || !face.enabled || !face.gameObject.activeInHierarchy || face.sprite == null) return false;
        var transform = face.transform;
        if (!new Plane(transform.forward, transform.position).Raycast(ray, out depth)) return false;
        var local = transform.InverseTransformPoint(ray.GetPoint(depth));
        var bounds = face.sprite.bounds;
        return Mathf.Abs(local.x - bounds.center.x) <= bounds.extents.x &&
            Mathf.Abs(local.y - bounds.center.y) <= bounds.extents.y;
    }

    internal static Details? Capture(int id, CardDriver? driver)
    {
        if (id == 0 || driver == null || driver.Card == null) return null;
        var rows = new List<Row>();
        int previews = 0;
        foreach (var message in driver.GetMessage())
        {
            if (message == null) continue;
            var preview = message.CardData?.cardData;
            if (preview != null && previews++ >= MaxPreviews) continue;
            rows.Add(new Row
            {
                content = Limit(message.Content, MaxText), background = Limit(message.BackGroundColorStr, 20),
                alpha = message.TextAlpha, alignment = (int)message.alignmentOption,
                previewType = preview == null ? null : (int)preview.CardType,
                previewFaction = preview == null ? 0 : (int)preview.Faction
            });
            if (rows.Count == MaxRows) break;
        }
        return new Details { id = id, rows = rows };
    }

    internal void Receive(Details? details)
    {
        if (details?.id != CardId || details?.rows is not { Count: > 0 and <= MaxRows } rows || SameRows(received?.rows, rows)) return;
        received = details;
        needsRefresh = true;
    }

    internal void Render(Camera camera)
    {
        if (selected == null || selected.CardView == null || !SingletonBasePanel<Describer>.TryGetInstance(out var describer)) return;
        var card = selected.CardView.transform;
        var cardInfo = selected.GetComponent<CardInfo>();
        var offset = card.right * .12f + (cardInfo == null ? Vector3.zero : cardInfo.offset);
        var point = camera.WorldToScreenPoint(card.position + offset);
        if (point.z <= 0)
        {
            if (window != null) window.Hide();
            needsRefresh = true;
            return;
        }
        if (window == null)
        {
            window = describer.CreateDescriptionWindow();
            if (window == null) return;
            needsRefresh = true;
        }
        if (needsRefresh)
        {
            var messages = received?.rows is { } rows ? BuildMessages(rows) : selected.GetMessage();
            if (messages.Count == 0) messages = selected.GetMessage();
            if (window.gameObject.activeSelf) window.ShowImmediately(messages);
            else window.Show(messages);
            needsRefresh = false;
        }
        window.SetPos(card, offset);
    }

    internal void Clear()
    {
        Select(0, null);
        if (window != null) Object.Destroy(window.gameObject);
        window = null;
    }

    private static NativeMessages BuildMessages(List<Row> rows)
    {
        var messages = new NativeMessages();
        int previews = 0;
        foreach (var row in rows)
        {
            if (row == null) continue;
            Card? preview = null;
            if (row.previewType is { } type && previews < MaxPreviews &&
                Enum.IsDefined(typeof(CardFaction), row.previewFaction) &&
                ConfigLoader.CardConfigsDic.TryGetValue((CardType)type, out var config))
            {
                preview = CardFactory.CreateCard(config, (CardFaction)row.previewFaction);
                previews++;
            }
            if (preview == null && string.IsNullOrEmpty(row.content)) continue;
            var alignment = Enum.IsDefined(typeof(TextAlignmentOptions), row.alignment)
                ? (TextAlignmentOptions)row.alignment : TextAlignmentOptions.TopLeft;
            float alpha = float.IsNaN(row.alpha) ? 1 : Mathf.Clamp01(row.alpha);
            messages.Add(new DescriberMessage(preview, Limit(row.content, MaxText), Limit(row.background, 20), alpha, alignment));
        }
        return messages;
    }

    private static string Limit(string? value, int length) => value == null ? "" : value.Length <= length ? value : value.Substring(0, length);

    private static bool SameRows(List<Row>? before, List<Row> after)
    {
        if (before?.Count != after.Count) return false;
        for (int i = 0; i < after.Count; i++)
        {
            var a = before[i]; var b = after[i];
            if (a == null || b == null || a.content != b.content || a.background != b.background || !a.alpha.Equals(b.alpha) ||
                a.alignment != b.alignment || a.previewType != b.previewType || a.previewFaction != b.previewFaction) return false;
        }
        return true;
    }
}

[HarmonyPatch(typeof(CardInfoChecker), "Update")]
internal static class SpectatorCardInfoCheckerPatch
{
    private static bool Prefix(CardInfoChecker __instance)
    {
        if (!CoopSpectator.Visible) return true;
        __instance.OnCardExit(null);
        return false;
    }
}
