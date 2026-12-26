using System;
using System.Text.Json.Nodes;
using Game;
using Game.Cards;
using Game.ITEM;
using Game.Scene.Battle;
using Game.UI;
using UnityEngine;

namespace PVZCard.Coop.Android;

/// <summary>Read-only inspection using the Windows deckReq and deckData messages.</summary>
internal static class CoopInspection
{
    private sealed record Request(string Id, string Name, bool Relics, SceneType Scene, float Deadline);

    private static Request? _pending;
    private static UICardDisplayManager? _view;
    private static SceneType _viewScene;

    internal static bool IsOpen => _view != null && _view.IsVisible;
    internal static bool IsPending => _pending != null;

    internal static bool IsAvailable => CoopSession.RunActive && CoopRuntime.IsConnected &&
        SceneSwitcher.Instance is { IsSwitching: false, CurrentSceneType: SceneType.Battle or SceneType.OverWorld };

    internal static bool CanOpen => IsAvailable && MyInput.IsEnabled && !IsOpen;

    internal static void Inspect(CoopPlayer player, bool relics)
    {
        if (!CanOpen || _pending != null || !player.Connected || string.IsNullOrEmpty(player.Id))
            return;

        var request = new Request(player.Id, SafeName(player.Name), relics,
            SceneSwitcher.Instance.CurrentSceneType, Time.unscaledTime + 6f);
        if (player.Id == CoopRoster.SelfId)
        {
            if (LocalSnapshot(relics) is { } snapshot)
                Show(request, snapshot);
            return;
        }

        if (!CoopRuntime.Send("deckReq", new JsonObject
        {
            ["target"] = player.Id,
            ["from"] = CoopRoster.SelfId,
            ["relicsOnly"] = relics,
        }))
        {
            CoopUi.ShowNotice("暂时无法读取队友数据", 3f);
            return;
        }

        _pending = request;
        CoopDiag.Line("inspect", $"requested id={player.Id} relics={relics}");
    }

    internal static void Tick()
    {
        if (_pending == null && _view == null)
            return;

        var scene = SceneSwitcher.Instance;
        if (_pending is { } request)
        {
            if (!CoopSession.RunActive || !CoopRuntime.IsConnected || scene == null ||
                scene.IsSwitching || scene.CurrentSceneType != request.Scene)
                _pending = null;
            else if (Time.unscaledTime >= request.Deadline)
            {
                _pending = null;
                CoopUi.ShowNotice("队友暂未响应查看请求", 3f);
            }
        }

        if (_view != null)
        {
            if (!_view.IsVisible)
                _view = null;
            else if (!CoopSession.RunActive || !CoopRuntime.IsConnected || scene == null ||
                scene.IsSwitching || scene.CurrentSceneType != _viewScene)
                Close();
        }
    }

    internal static void Close()
    {
        _pending = null;
        var view = _view;
        _view = null;
        if (view == null || !view.IsVisible)
            return;

        // Native card taps can open the recipe panel above the inspection window.
        if (SingletonBasePanel<MergeFormulaPanel>.TryGetInstance(out var formula) && formula.IsVisible)
            formula.Close();
        view.Exit();
    }

    internal static void OnData(JsonNode? data)
    {
        if (_pending is not { } request || data is not JsonObject reply ||
            reply["to"]?.GetValue<string>() != CoopRoster.SelfId ||
            reply["id"]?.GetValue<string>() != request.Id ||
            (reply["relicsOnly"]?.GetValue<bool>() ?? false) != request.Relics)
            return;

        _pending = null;
        if (!CanOpen || SceneSwitcher.Instance.CurrentSceneType != request.Scene || Time.unscaledTime >= request.Deadline)
            return;

        Show(request, reply);
    }

    private static void Show(Request request, JsonObject reply)
    {
        var panel = SingletonBasePanel<UICardDisplayManager>.Instance;
        if (panel == null || panel.IsVisible)
            return;

        if (request.Relics)
        {
            if (reply["relics"] is not JsonArray items)
            {
                CoopUi.ShowNotice("该队友的版本暂不支持查看遗物", 3f);
                return;
            }

            var relics = new Il2CppSystem.Collections.Generic.List<ItemType>();
            foreach (var item in items)
                if (item is JsonValue value && value.TryGetValue<int>(out int type) &&
                    ConfigLoader.ItemConfigsDic.ContainsKey((ItemType)type))
                    relics.Add((ItemType)type);
            string title = relics.Count == 0 ? $"{request.Name}暂无遗物" : $"{request.Name}的遗物 · {relics.Count} 件";
            panel.DisplayRelics(relics, UICardDisplayManager.SortType.Default, title);
            CoopDiag.Line("inspect", $"opened id={request.Id} relics={relics.Count}");
        }
        else
        {
            var cards = ReadDeck(reply["cards"] as JsonArray, reply["details"] as JsonArray);
            panel.Display(cards, UICardDisplayManager.SortType.Default, null, null, $"{request.Name}的卡组 · {cards.Count} 张");
            CoopDiag.Line("inspect", $"opened id={request.Id} cards={cards.Count}");
        }

        _view = panel;
        _viewScene = request.Scene;
    }

    internal static void OnRequest(JsonNode? data)
    {
        if (!CoopSession.RunActive || !CoopRuntime.IsConnected || data is not JsonObject request ||
            request["target"]?.GetValue<string>() != CoopRoster.SelfId ||
            request["from"]?.GetValue<string>() is not { Length: > 0 } recipient ||
            !CoopRoster.Snapshot().Exists(player => player.Connected && player.Id == recipient))
            return;

        bool relicsOnly = request["relicsOnly"]?.GetValue<bool>() == true;
        var reply = LocalSnapshot(relicsOnly);
        if (reply == null)
            return;

        reply["id"] = CoopRoster.SelfId;
        reply["name"] = CoopPlugin.Settings.Name;
        reply["to"] = recipient;
        if (request["saveRequest"] is JsonValue value && value.TryGetValue<string>(out var saveId) &&
            CoopCheckpoint.ValidId(saveId))
        {
            var player = CoopCheckpoint.CapturePlayer(saveId);
            if (player == null) return;
            reply["saveRequest"] = saveId;
            reply["playerJson"] = player;
        }
        if (CoopRuntime.Send("deckData", reply))
            CoopDiag.Line("inspect", $"replied to={recipient} relicsOnly={relicsOnly}");
    }

    private static JsonObject? LocalSnapshot(bool relicsOnly)
    {
        var player = CoopMap.Rogue?.player;
        if (player?.data == null)
            return null;

        var cards = new JsonArray();
        var details = new JsonArray();
        JsonArray? relics = null;
        if (relicsOnly)
        {
            relics = new JsonArray();
            if (player.ItemManager?.items is { } activeItems)
            {
                foreach (var item in activeItems)
                    if (item != null)
                        relics.Add((int)item.type);
            }
            else if (player.data.itemData is { } savedItems)
            {
                foreach (var item in savedItems)
                    relics.Add((int)item);
            }
        }
        else if (player.data.inventoryData is { } inventory)
        {
            foreach (var card in inventory)
            {
                if (card == null)
                    continue;
                cards.Add($"{card.CardName}|{(int)card.CardType}");
                details.Add(WriteCard(card));
            }
        }

        return new JsonObject
        {
            ["cards"] = cards,
            ["details"] = details,
            ["relicsOnly"] = relicsOnly,
            ["relics"] = relics,
        };
    }

    private static JsonObject WriteCard(CardData card)
    {
        var skills = new JsonArray();
        if (card.SkillEntries != null)
            foreach (var skill in card.SkillEntries)
                if (skill != null)
                    skills.Add(new JsonObject
                    {
                        ["soName"] = skill.soName, ["layer"] = skill.layer, ["isMergeable"] = skill.isMergeable,
                    });
        var grids = new JsonArray();
        if (card.plantableGridTypList != null)
            foreach (var grid in card.plantableGridTypList)
                grids.Add((int)grid);

        return new JsonObject
        {
            ["CardType"] = (int)card.CardType, ["CardName"] = card.CardName,
            ["CardRarity"] = (int)card.CardRarity, ["CardClass"] = (int)card.CardClass,
            ["Faction"] = (int)card.Faction, ["IsXCost"] = card.IsXCost,
            ["ActualSunCost"] = card.ActualSunCost, ["ActualDamage"] = card.ActualDamage,
            ["ActualAttackMultiplier"] = card.ActualAttackMultiplier, ["ActualAttackRange"] = card.ActualAttackRange,
            ["MaxHealth"] = card.MaxHealth, ["Health"] = card.Health, ["Defence"] = card.Defence,
            ["IsLakeSkilled"] = card.IsLakeSkilled, ["IsFireUpgraded"] = card.IsFireUpgraded,
            ["IsChristmasFused"] = card.IsChristmasFused, ["MustAttackEven0Damage"] = card.MustAttackEven0Damage,
            ["SkillEntries"] = skills, ["plantableGridTypList"] = grids,
        };
    }

    private static Il2CppSystem.Collections.Generic.List<Card> ReadDeck(JsonArray? entries, JsonArray? details)
    {
        var deck = new Il2CppSystem.Collections.Generic.List<Card>();
        int count = Math.Max(entries?.Count ?? 0, details?.Count ?? 0);
        for (int index = 0; index < count; index++)
        {
            var snapshot = index < (details?.Count ?? 0) ? details![index] as JsonObject : null;
            int type = Number(snapshot, "CardType", -1);
            if (type < 0 && index < (entries?.Count ?? 0) && entries![index] is JsonValue entry &&
                entry.TryGetValue<string>(out var text) && text.LastIndexOf('|') is int separator && separator >= 0 &&
                int.TryParse(text.AsSpan(separator + 1), out int parsed))
                type = parsed;
            if (type < 0)
                continue;

            if (!ConfigLoader.CardConfigsDic.TryGetValue((CardType)type, out var cfg) || cfg == null)
                continue;

            var data = new CardData(cfg);
            if (snapshot != null)
                ApplyCardDetails(data, snapshot);
            var card = CardFactory.CreateCard(data);
            if (card != null)
                deck.Add(card);
        }
        return deck;
    }

    private static void ApplyCardDetails(CardData card, JsonObject data)
    {
        if (data["CardName"] is JsonValue title && title.TryGetValue<string>(out var name) && !string.IsNullOrWhiteSpace(name))
            card.CardName = SafeName(name);
        card.CardRarity = (CardRarity)Number(data, "CardRarity", (int)card.CardRarity);
        card.IsXCost = Flag(data, "IsXCost", card.IsXCost);
        card.ActualSunCost = Number(data, "ActualSunCost", card.ActualSunCost);
        card.ActualDamage = Number(data, "ActualDamage", card.ActualDamage);
        card.ActualAttackMultiplier = Number(data, "ActualAttackMultiplier", card.ActualAttackMultiplier);
        card.ActualAttackRange = Number(data, "ActualAttackRange", card.ActualAttackRange);
        card.MaxHealth = Number(data, "MaxHealth", card.MaxHealth);
        card.Health = Number(data, "Health", card.MaxHealth);
        card.Defence = Number(data, "Defence", card.Defence);
        card.IsLakeSkilled = Flag(data, "IsLakeSkilled", card.IsLakeSkilled);
        card.IsFireUpgraded = Flag(data, "IsFireUpgraded", card.IsFireUpgraded);
        card.IsChristmasFused = Flag(data, "IsChristmasFused", card.IsChristmasFused);
        card.MustAttackEven0Damage = Flag(data, "MustAttackEven0Damage", card.MustAttackEven0Damage);

        if (data["plantableGridTypList"] is JsonArray grids)
        {
            var plantable = new Il2CppSystem.Collections.Generic.List<GridType>();
            foreach (var node in grids)
                if (node is JsonValue value && value.TryGetValue<int>(out int grid))
                    plantable.Add((GridType)grid);
            card.plantableGridTypList = plantable;
        }
        if (data["SkillEntries"] is JsonArray entries)
        {
            var skills = new Il2CppSystem.Collections.Generic.List<SkillEntryData>();
            foreach (var node in entries)
            {
                if (node is JsonObject skill && skill["soName"] is JsonValue value &&
                    value.TryGetValue<string>(out var skillName) && !string.IsNullOrEmpty(skillName) &&
                    ConfigLoader.SkillSODic.ContainsKey(skillName))
                    skills.Add(new SkillEntryData(skillName, Number(skill, "layer", 1), Flag(skill, "isMergeable", false)));
            }
            card.SkillEntries = skills;
        }
    }

    private static int Number(JsonObject? obj, string key, int fallback) =>
        obj?[key] is JsonValue value && value.TryGetValue<int>(out int number) ? number : fallback;

    private static bool Flag(JsonObject obj, string key, bool fallback) =>
        obj[key] is JsonValue value && value.TryGetValue<bool>(out bool flag) ? flag : fallback;

    internal static string SafeName(string name) => string.IsNullOrWhiteSpace(name)
        ? "玩家"
        : name.Replace('<', '＜').Replace('>', '＞');
}
