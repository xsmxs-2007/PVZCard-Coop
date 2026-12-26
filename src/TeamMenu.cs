#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Cards;
using UnityEngine;

namespace PVZCard.Coop;

internal sealed class TeamOption(string title, string description, Action click, bool selected = false, Sprite? art = null)
{
    internal readonly string Title = title;
    internal readonly string Description = description;
    internal readonly Action Click = click;
    internal readonly bool Selected = selected;
    internal readonly Sprite? Art = art;
}

internal sealed class TeamPage
{
    internal string Title = "", Hint = "", Accept = "", Cancel = "返回";
    internal Action? Confirm;
    internal Action Back = TeamMenu.Close;
    internal readonly List<TeamOption> Options = new();
    internal bool Paged;
    internal int Page, Pages;
}

internal static class TeamMenu
{
    private enum View { None, Trade, Pick, Support, Relics, Vote }
    private static View view;
    private static string recipient = "";
    private static int page;
    private const int PageSize = 4;
    private static readonly List<TeamCard> available = new();
    private static readonly CardType[] RelicArt = { CardType.Sunflower, CardType.SanYeCao, CardType.Marigold };
    private static readonly CardType[] SupportArt = { CardType.SunShroom, CardType.SunArmor, CardType.Refresh };
    internal static bool Visible => view != View.None;
    internal static void CheckSupport(bool dead)
    {
        if (view == View.Support && !dead) Close();
    }
    internal static void Close()
    {
        view = View.None;
        available.Clear();
    }

    internal static void OpenTrade() => view = View.Trade;
    internal static void OpenVote() => view = View.Vote;
    internal static void ShowRelics() => view = View.Relics;

    internal static void Support(string target)
    {
        recipient = target;
        view = View.Support;
    }

    internal static void PageBy(int delta) =>
        page = Mathf.Clamp(page + delta, 0, Math.Max(0, (available.Count - 1) / PageSize));

    private static void Pick()
    {
        available.Clear();
        int count = TeamCard.Inventory?.CardList?.Count ?? 0;
        for (int index = 0; index < count; index++)
            if (TeamCard.Capture(index) is { } card) available.Add(card);
        page = 0;
        view = View.Pick;
    }

    internal static TeamPage Build()
    {
        var result = new TeamPage();
        var state = TeamPlay.State;
        if (view == View.Support)
        {
            result.Title = "幽灵支援 · " + TeamPlay.PlayerName(recipient);
            result.Hint = $"幽灵能量  {TeamPlay.Energy} / 6     每回合恢复 1 点";
            string[] details = { "1 点能量", "2 点能量", "3 点能量" };
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                result.Options.Add(new TeamOption(TeamPlay.Gifts[i], details[i], () =>
                {
                    if (TeamPlay.Energy <= index) { TeamPlay.Notice("幽灵能量不足"); return; }
                    TeamPlay.Send("gift", recipient, index);
                    Close();
                }, TeamPlay.Energy > i, Art(SupportArt[i])));
            }
        }
        else if (view is View.Relics or View.Vote)
        {
            bool vote = view == View.Vote;
            result.Title = vote ? "选择团队遗物" : "团队遗物";
            result.Hint = vote ? $"已投票 {state.votes.Count} 人    全员投票后结算，平票优先房主" : "全队共享，重复获得可叠加";
            if (vote) result.Cancel = "稍后投票";
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                bool mine = vote && state.votes.TryGetValue(TeamPlay.Self, out int pick) && pick == i;
                string suffix = vote ? $"   {state.votes.Values.Count(v => v == index)} 票" : $"   × {state.relics[i]}";
                result.Options.Add(new TeamOption(TeamPlay.RelicNames[i] + suffix, TeamPlay.RelicEffects[i],
                    () => { if (vote) TeamPlay.Send("vote", choice: index); }, vote ? mine : state.relics[i] > 0, Art(RelicArt[i])));
            }
        }
        else if (view == View.Pick)
        {
            result.Title = "选一张交换的卡牌";
            result.Paged = true;
            result.Page = page + 1;
            result.Pages = Math.Max(1, (available.Count + PageSize - 1) / PageSize);
            result.Hint = available.Count == 0 ? "卡组中暂无可交易的卡牌" : "仅展示可交易的友方卡牌，绘画卡和状态牌无法交易";
            result.Back = OpenTrade;
            foreach (var card in available.Skip(page * PageSize).Take(PageSize))
                result.Options.Add(new TeamOption(card.Caption, card.Stats, () =>
                {
                    TeamPlay.Send("offer", card: card);
                    OpenTrade();
                }, false, Art(card)));
        }
        else if (state.trade is { } trade)
        {
            bool first = trade.first == TeamPlay.Self;
            var mine = first ? trade.left : trade.right;
            var theirs = first ? trade.right : trade.left;
            bool ready = first ? trade.acceptedLeft : trade.acceptedRight;
            bool otherReady = first ? trade.acceptedRight : trade.acceptedLeft;
            result.Title = "卡牌交易 · " + TeamPlay.PlayerName(first ? trade.second : trade.first);
            result.Hint = trade.Staging ? "正在核对双方卡组" : ready ? "已确认，等待队友确认" :
                otherReady ? "队友已确认，请核对卡牌" : "双方各选一张，改牌后需要重新确认";
            result.Options.Add(new TeamOption("我方 · " + (mine?.Caption ?? "点击选牌"), mine?.Stats ?? "从自己的卡组中选择",
                () => { if (!trade.Staging) Pick(); }, true, Art(mine)));
            result.Options.Add(new TeamOption("对方 · " + (theirs?.Caption ?? "等待选牌"), theirs?.Stats ?? "等待队友选择",
                () => { }, false, Art(theirs)));
            result.Cancel = trade.Staging ? "" : "取消交易";
            result.Back = () => { if (!trade.Staging) TeamPlay.Send("cancel"); };
            result.Accept = ready ? "已确认" : "确认交换";
            if (mine != null && theirs != null && !ready)
                result.Confirm = () => TeamPlay.Send("confirm");
        }
        return result;
    }

    private static Sprite? Art(TeamCard? card) =>
        card == null ? null : Art((CardType)card.type);

    private static Sprite? Art(CardType type) =>
        ConfigLoader.CardConfigsDic.TryGetValue(type, out var cfg) ? cfg.CardArt : null;
}
