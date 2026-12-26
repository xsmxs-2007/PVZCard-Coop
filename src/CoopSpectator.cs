using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using UnityEngine;

namespace PVZCard.Coop;

internal static partial class CoopSpectator
{
    private const string InputHandle = "CoopSpectator";
    private const float StateInterval = .05f;
    private const float FollowInterval = 1f;
    private const float Timeout = 4f;
    private const int MaxCards = 160;
    private static readonly Dictionary<string, SpectatorCardInspection.Follower> followers = new();
    private static int stream, battle, sequence, lastFollowCard;
    private static float nextFollow, nextState, receivedAt;

    internal static string Target { get; private set; }
    internal static bool Visible => Target != null;
    internal static int ReceivedSequence { get; private set; }
    internal static BattleView Current { get; private set; }

    internal static bool Handles(string type) => type is "watchFollow" or "watchStop" or "watchState";

    private static bool InBattle(CoopSession session) =>
        session.RunActive && session.InBattle && session.LocalScene == SceneType.Battle &&
        !session.Reconnecting && !session.RunOverVisible;

    internal static bool CanWatch(CoopSession session, PlayerState player) =>
        InBattle(session) && !session.LocalBusy && session.CurrentBattleId > 0 &&
        player != null && !string.IsNullOrEmpty(player.id) && player.id != CoopConfig.Current.id &&
        player.connected && player.inBattle && player.battleId == session.CurrentBattleId && !player.dead && !player.won;

    internal static void Open(CoopSession session, PlayerState player)
    {
        if (!CanWatch(session, player) || (Target == player.id && battle == player.battleId)) return;
        Close();
        MyInput.Handle(InputHandle);
        Target = player.id;
        battle = player.battleId;
        stream++;
        ReceivedSequence = 0;
        nextFollow = 0;
        receivedAt = Time.unscaledTime;
    }

    internal static void Close()
    {
        if (!Visible) return;
        string previousTarget = Target;
        Target = null;
        Current = null;
        ReceivedSequence = 0;
        ClearPresentation();
        MyInput.ReturnHandle(InputHandle);
        var session = CoopSession.I;
        if (InBattle(session))
            Send(session, Env.Make("watchStop", new { to = previousTarget, battle, stream }));
    }

    internal static void Tick(CoopSession session)
    {
        if (!InBattle(session)) followers.Clear();
        if (!Visible) return;
        var player = session.Players.FirstOrDefault(p => p.id == Target);
        if (!CanWatch(session, player) || player.battleId != battle)
        {
            Close();
            return;
        }

        float now = Time.unscaledTime;
        if (now - receivedAt > Timeout)
        {
            Close();
            CoopUI.Notify("暂未收到队友战场状态，请确认双方已更新");
            return;
        }
    }

    internal static void LateTick()
    {
        var session = CoopSession.I;
        float now = Time.unscaledTime;
        if (followers.Count > 0 && now >= nextState && InBattle(session) &&
            !session.LocalBusy && !session.LocalDead && !session.LocalWon)
        {
            nextState = Mathf.Max(nextState + StateInterval, now);
            foreach (var id in followers.Where(follower => follower.Value.Expires <= now ||
                follower.Value.Battle != session.CurrentBattleId).Select(follower => follower.Key).ToArray())
                followers.Remove(id);
            if (followers.Count > 0)
            {
                var state = SamplePresentation(session);
                if (state != null)
                {
                    int frame = ++sequence;
                    foreach (var person in followers)
                        Send(session, Env.Make("watchState", new { to = person.Key, battle = session.CurrentBattleId,
                            stream = person.Value.Stream, sequence = frame, state,
                            description = DescribeCard(person.Value.DescriptionDue(now)) }));
                }
            }
        }
        if (!Visible) return;
        if (Current != null) UpdatePresentation(now);
        if (now >= nextFollow || lastFollowCard != inspection.CardId && now >= nextFollow - FollowInterval + .1f)
        {
            nextFollow = now + FollowInterval;
            lastFollowCard = inspection.CardId;
            Send(session, Env.Make("watchFollow", new { to = Target, battle, stream, inspect = inspection.CardId }));
        }
    }

    private static void Send(CoopSession session, Envelope message)
    {
        if (session.IsHost) Route(session, message, CoopConfig.Current.id);
        else if (CoopMessagePump.IsReplaceableSnapshot(message.t, message.d?["description"] is Newtonsoft.Json.Linq.JObject))
            session.Link?.SendSpectatorState(message);
        else session.Link?.Send(message);
    }

    internal static void Route(CoopSession session, Envelope message, string sender)
    {
        var target = message.d?.Value<string>("to");
        if (!session.RunActive || string.IsNullOrEmpty(target) || target == sender ||
            !session.Players.Any(p => p.connected && p.id == target && p.inBattle) ||
            !session.Players.Any(p => p.connected && p.id == sender && p.inBattle)) return;
        if (message.t == "watchState" && message.d["state"]?["cards"] is not Newtonsoft.Json.Linq.JArray { Count: <= MaxCards })
            return;
        message.d["from"] = sender;
        if (target == CoopConfig.Current.id)
        {
            Receive(session, message);
            return;
        }
        var peer = session.Server?.Peers.FirstOrDefault(candidate => candidate.Id == target);
        if (CoopMessagePump.IsReplaceableSnapshot(message.t, message.d?["description"] is Newtonsoft.Json.Linq.JObject))
            peer?.SendSpectatorState(message);
        else peer?.Send(message);
    }

    internal static void Receive(CoopSession session, Envelope message)
    {
        var payload = message.d;
        if (!InBattle(session) || payload?.Value<string>("to") != CoopConfig.Current.id) return;
        string sender = payload.Value<string>("from");
        if (string.IsNullOrEmpty(sender) || payload.Value<int>("battle") != session.CurrentBattleId) return;
        int requestedStream = payload.Value<int>("stream");
        if (message.t == "watchFollow")
        {
            if (!session.LocalBusy && CoopSession.BattleReady && !session.LocalDead && !session.LocalWon)
            {
                if (!followers.TryGetValue(sender, out var follower) || follower.Stream != requestedStream || follower.Battle != session.CurrentBattleId)
                    followers[sender] = follower = new SpectatorCardInspection.Follower(session.CurrentBattleId, requestedStream);
                follower.Refresh(Time.unscaledTime + Timeout, payload.Value<int?>("inspect") ?? 0);
            }
        }
        else if (message.t == "watchStop")
        {
            if (followers.TryGetValue(sender, out var follower) && follower.Stream == requestedStream)
                followers.Remove(sender);
        }
        else if (Visible && sender == Target && requestedStream == stream)
        {
            int received = payload.Value<int>("sequence");
            if (received <= ReceivedSequence) return;
            var state = payload["state"]?.ToObject<BattleView>();
            if (state?.cards == null || state.cards.Count > MaxCards) return;
            ReceivedSequence = received;
            receivedAt = Time.unscaledTime;
            Current = state;
            if (payload["description"] is Newtonsoft.Json.Linq.JObject description)
                inspection.Receive(description.ToObject<SpectatorCardInspection.Details>());
        }
    }
}
