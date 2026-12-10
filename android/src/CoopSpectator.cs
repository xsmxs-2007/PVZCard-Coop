using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using PVZCard.Coop;
using UnityEngine;

namespace PVZCard.Coop.Android;

internal static class CoopSpectator
{
    internal const int MaxCards = 160;
    private const string InputHandle = "CoopSpectator";
    private const float Timeout = 4f;
    private const float PublishInterval = .1f;
    private static readonly Dictionary<string, SpectatorCardInspection.Follower> Followers = new();
    private static readonly List<string> Expired = new();
    private static string? _target;
    private static int _battle, _stream, _sequence, _published, _lastFollowCard;
    private static float _nextFollow, _receivedAt, _nextPublish;
    internal static float BlendDuration { get; private set; } = .05f;

    internal static bool Visible => _target != null;
    internal static string TargetName { get; private set; } = "";
    internal static View? Latest { get; private set; }

    internal sealed class Pose
    {
        public float x { get; init; }
        public float y { get; init; }
        public float z { get; init; }
        public float qx { get; init; }
        public float qy { get; init; }
        public float qz { get; init; }
        public float qw { get; init; }
        public float sx { get; init; }
        public float sy { get; init; }
        public float sz { get; init; }
        internal Vector3 Position => new(x, y, z);
        internal Quaternion Rotation => new(qx, qy, qz, qw);
        internal Vector3 Scale => new(sx, sy, sz);
        internal bool PositionValid => Position.sqrMagnitude < 1000000f;
        internal bool RotationValid => qx * qx + qy * qy + qz * qz + qw * qw is > .9f and < 1.1f;
        internal bool CardValid => PositionValid && RotationValid && Scale.sqrMagnitude < 10000f;
    }

    internal sealed class Card
    {
        public string? name { get; init; }
        public int id { get; init; }
        public int layer { get; init; }
        public int type { get; init; }
        public int faction { get; init; }
        public int maxHp { get; init; }
        public int hp { get; init; }
        public int armor { get; init; }
        public int attack { get; init; }
        public int multiplier { get; init; }
        public int sun { get; init; }
        public bool outline { get; init; }
        public Pose? pose { get; init; }
    }

    internal sealed class View
    {
        public Pose? camera { get; init; }
        public bool orthographic { get; init; }
        public bool ready { get; init; }
        public bool executing { get; init; }
        public float fov { get; init; }
        public float zoom { get; init; }
        public int turn { get; init; }
        public int san { get; init; }
        public int maxSan { get; init; }
        public int money { get; init; }
        public int deck { get; init; }
        public int sun { get; init; }
        public int maxSun { get; init; }
        public int draw { get; init; }
        public int discard { get; init; }
        public List<Card?>? cards { get; init; }
    }

    private static bool InBattle => CoopRuntime.IsConnected && CoopSession.RunActive && CoopSession.InBattle &&
        CoopSession.BattleId > 0 && SceneSwitcher.Instance is { IsSwitching: false, CurrentSceneType: SceneType.Battle };

    internal static bool CanWatch(CoopPlayer player) => InBattle && player.Id != CoopRoster.SelfId &&
        player.Connected && player.InBattle && player.BattleId == CoopSession.BattleId && !player.Dead && !player.Won;

    internal static void Open(CoopPlayer player)
    {
        if (Visible || !CanWatch(player))
            return;

        MyInput.Handle(InputHandle);
        _target = player.Id;
        TargetName = player.Name;
        _battle = player.BattleId;
        _stream++;
        _sequence = 0;
        BlendDuration = .05f;
        _receivedAt = Time.unscaledTime;
        _nextFollow = 0f;
        CoopPlugin.Logger.LogInfo($"[coop] spectator following {player.Id} battle={_battle}");
    }

    internal static void Close()
    {
        if (_target == null)
            return;

        Send("watchStop");
        _target = null;
        TargetName = "";
        Latest = null;
        try
        {
            CoopSpectatorPresentation.Clear();
        }
        finally
        {
            MyInput.ReturnHandle(InputHandle);
        }
        CoopPlugin.Logger.LogInfo("[coop] spectator closed");
    }

    internal static void Tick()
    {
        if (_target == null)
            return;
        if (!InBattle || _battle != CoopSession.BattleId || CoopSession.Executing ||
            !CoopRoster.CanWatchBattlePlayer(_target, _battle))
        {
            Close();
            return;
        }

        float now = Time.unscaledTime;
        if (now - _receivedAt > Timeout)
        {
            Close();
            CoopUi.ShowNotice("暂未收到队友战场状态", 4f);
            return;
        }
        int card = CoopSpectatorPresentation.InspectedCard;
        if (now >= _nextFollow || card != _lastFollowCard && now >= _nextFollow - .9f)
        {
            _nextFollow = now + 1f;
            _lastFollowCard = card;
            Send("watchFollow");
        }
    }

    internal static void LateTick()
    {
        float now = Time.unscaledTime;
        if (Followers.Count != 0)
        {
            if (!InBattle || CoopSession.LocalDead || CoopSession.LocalWon)
                Followers.Clear();
            else if (now >= _nextPublish)
            {
                _nextPublish = now + PublishInterval;
                Publish(now);
            }
        }
        if (Latest is { } view)
            CoopSpectatorPresentation.Update(view, now);
    }

    private static void Publish(float now)
    {
        Expired.Clear();
        foreach (var (id, follower) in Followers)
            if (follower.Expires <= now || follower.Battle != CoopSession.BattleId ||
                !CoopRoster.CanWatchBattlePlayer(id, follower.Battle, asViewer: true))
                Expired.Add(id);
        foreach (var id in Expired)
            Followers.Remove(id);
        if (Followers.Count == 0 || CoopSpectatorPresentation.Sample() is not { } state)
            return;

        int sequence = ++_published;
        foreach (var (id, follower) in Followers)
            CoopRuntime.Send("watchState", new JsonObject
            {
                ["to"] = id, ["battle"] = follower.Battle, ["stream"] = follower.Stream,
                ["sequence"] = sequence, ["state"] = JsonSerializer.SerializeToNode(state),
                ["description"] = JsonSerializer.SerializeToNode(CoopSpectatorPresentation.DescribeCard(follower.DescriptionDue(now))),
            });
    }

    internal static void OnFollow(string type, JsonNode? data)
    {
        if (!InBattle || !Matches(data?["to"], CoopRoster.SelfId) ||
            !Matches(data?["battle"], CoopSession.BattleId) ||
            data?["from"] is not JsonValue sender || !sender.TryGetValue<string>(out var from) ||
            string.IsNullOrEmpty(from) || from == CoopRoster.SelfId ||
            data["stream"] is not JsonValue value || !value.TryGetValue<int>(out int stream) || stream <= 0)
            return;
        if (type == "watchStop")
        {
            if (Followers.TryGetValue(from, out var follower) && follower.Stream == stream)
                Followers.Remove(from);
        }
        else if (CoopRoster.CanWatchBattlePlayer(from, CoopSession.BattleId, asViewer: true) &&
                 !CoopSession.LocalDead && !CoopSession.LocalWon)
        {
            if (!Followers.TryGetValue(from, out var follower) || follower.Stream != stream || follower.Battle != CoopSession.BattleId)
                Followers[from] = follower = new SpectatorCardInspection.Follower(CoopSession.BattleId, stream);
            follower.Refresh(Time.unscaledTime + Timeout, data["inspect"] is JsonValue inspector && inspector.TryGetValue<int>(out int card) ? card : 0);
        }
    }

    private static void Send(string type) => CoopRuntime.Send(type, new JsonObject
    {
        ["to"] = _target,
        ["battle"] = _battle,
        ["stream"] = _stream,
        ["inspect"] = CoopSpectatorPresentation.InspectedCard,
    });

    internal static void OnState(JsonNode? data)
    {
        if (_target == null || !InBattle || data is not JsonObject payload ||
            !Matches(payload["from"], _target) || !Matches(payload["to"], CoopRoster.SelfId) ||
            !Matches(payload["battle"], _battle) || !Matches(payload["stream"], _stream) ||
            payload["sequence"] is not JsonValue counter || !counter.TryGetValue<int>(out int sequence) || sequence <= _sequence ||
            payload["state"] is not JsonObject frame || frame["cards"] is not JsonArray { Count: <= MaxCards })
            return;

        try
        {
            var view = frame.Deserialize<View>();
            if (view?.camera is not { PositionValid: true, RotationValid: true } ||
                (view.orthographic ? view.zoom is <= 0f or > 500f : view.fov is <= 0f or >= 179f))
                return;
            if (_sequence == 0)
                CoopPlugin.Logger.LogInfo($"[coop] spectator first state cards={view.cards?.Count ?? 0}");
            float now = Time.unscaledTime;
            if (_sequence > 0)
                BlendDuration = Mathf.Lerp(BlendDuration, Mathf.Clamp(now - _receivedAt, .033f, .18f), .25f);
            _sequence = sequence;
            _receivedAt = now;
            Latest = view;
            if (payload["description"] is JsonObject description)
                CoopSpectatorPresentation.ReceiveDescription(description.Deserialize<SpectatorCardInspection.Details>());
        }
        catch (JsonException)
        {
            // A malformed frame does not replace the last usable view.
        }
    }

    private static bool Matches<T>(JsonNode? node, T expected) => node is JsonValue value &&
        value.TryGetValue<T>(out var actual) && EqualityComparer<T>.Default.Equals(actual, expected);
}
