#nullable enable
using System;
using System.Linq;
using Game;
using Game.Cards;
using Game.Scene.Battle;

namespace PVZCard.Coop;

// A portable snapshot of one inventory slot. Never deserialize game objects from a peer.
internal sealed class TeamCard
{
    public sealed class Skill
    {
        public string name = "";
        public int layer;
        public bool mergeable;
    }

    public int slot, type, rarity, cost, damage, multiplier, range, maxHp, hp, armor;
    public string name = "";
    public bool xCost, fire, lake, fused, attackAtZero;
    public int[] grids = Array.Empty<int>();
    public Skill[] skills = Array.Empty<Skill>();

    internal static CardInventory? Inventory => BaseMonoManager<RogueManager>.Instance?.GetPlayer()?.Inventory;

    internal static TeamCard? Capture(int index)
    {
        var deck = Inventory?.CardList;
        if (deck == null || index < 0 || index >= deck.Count) return null;
        var card = deck[index];
        if (card == null || card.HasCustomArt || !card.IsFriendly || card.CardClass == CardClass.Status)
            return null;
        var copy = new TeamCard
        {
            slot = index, type = (int)card.CardType, rarity = (int)card.CardRarity, name = card.CardName,
            cost = card.ActualSunCost, xCost = card.IsXCost, damage = card.ActualDamage,
            multiplier = card.ActualAttackMultiplier, range = card.ActualAttackRange,
            maxHp = card.MaxHealth, hp = card.Health, armor = card.Defence,
            fire = card.IsFireUpgraded, lake = card.IsLakeSkilled, fused = card.IsChristmasFused,
            attackAtZero = card.MustAttackEven0Damage
        };
        if (card.plantableGridTypList is { } tiles)
        {
            copy.grids = new int[tiles.Count];
            for (int i = 0; i < tiles.Count; i++) copy.grids[i] = (int)tiles[i];
        }
        if (card.SkillEntries is { } entries)
        {
            copy.skills = new Skill[entries.Count];
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry == null) return null;
                copy.skills[i] = new Skill { name = entry.soName, layer = entry.layer, mergeable = entry.isMergeable };
            }
        }
        return copy.Valid() ? copy : null;
    }

    internal bool Valid() =>
        slot >= 0 && name is { Length: > 0 and <= 80 } && grids is { Length: <= 32 } &&
        skills is { Length: <= 64 } && skills.All(s => s?.name is { Length: > 0 and <= 128 } &&
            ConfigLoader.SkillSODic.ContainsKey(s.name)) &&
        ConfigLoader.CardConfigsDic.TryGetValue((CardType)type, out var cfg) && cfg != null &&
        !cfg.IsBoss && cfg.CardClass != CardClass.Status && new CardData(cfg).IsFriendly;

    internal CardData Restore()
    {
        var card = new CardData(ConfigLoader.CardConfigsDic[(CardType)type])
        {
            CardName = name, CardRarity = (CardRarity)rarity, ActualSunCost = cost, IsXCost = xCost,
            ActualDamage = damage, ActualAttackMultiplier = multiplier, ActualAttackRange = range,
            MaxHealth = maxHp, Health = hp, Defence = armor, IsFireUpgraded = fire,
            IsLakeSkilled = lake, IsChristmasFused = fused, MustAttackEven0Damage = attackAtZero,
            plantableGridTypList = new(), SkillEntries = new()
        };
        foreach (int tile in grids) card.plantableGridTypList.Add((GridType)tile);
        foreach (var skill in skills)
            card.SkillEntries.Add(new SkillEntryData(skill.name, skill.layer, skill.mergeable));
        return card;
    }

    internal string Caption => name + (fire ? " · 强化" : "") + (lake ? " · 湖泊" : "") + (fused ? " · 融合" : "");
    internal string Stats => (xCost ? "X" : cost.ToString()) + " 阳光" +
        (maxHp > 0 ? $"    攻 {damage}    生命 {maxHp}    甲 {armor}" : "    技能") +
        (skills.Length > 0 ? $"    词条 {skills.Length}" : "");
}
