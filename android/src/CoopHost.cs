using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Game.Scene.OverWorld;
using UnityEngine;

namespace PVZCard.Coop.Android;

// The local player uses the same session bridge as remote guests. Only this object
// advances the room, map votes and turn quorum. Its state lives on Unity's main thread.
internal sealed partial class CoopHost : IDisposable
{
    private const int MaxPlayers = 8;

    private sealed class Member(string id, string name, string identity, string token)
    {
        internal string Id = id, Name = name, Identity = identity, Token = token;
        internal string[] ProfileKeys = CoopPlayerProfile.Keys(new[] { identity });
        internal CoopLanServer.Peer? Peer;
        internal bool Host, Ready, Busy, EventOpen, Entered, Dead, Won, MobileWaves, PirateSummons;
        internal bool CoopHeartbeat;
        internal bool LawnEvents, VanillaRoute, TeamFeatures;
        internal float LastCoopMessage;
        internal int Scene = (int)SceneType.Start;
        internal int San, MaxSan, Money, Damage, HitSequence;
        internal int Layer = -1, Node = -1;
        internal bool Connected => Host || Peer is { Closed: false };
    }

    private readonly CoopConfig _config;
    private readonly CoopLanServer _server;
    private readonly UdpClient _beacon;
    private readonly Member _owner;
    private readonly List<Member> _members = new();
    private readonly HashSet<string> _readyForTurn = new();
    private readonly string _room;
    private float _beaconAt, _nextRoomHeartbeat, _nextTravelAt;
    private float _nextCoopHeartbeat, _nextRoomUpdate;
    private bool _roomDirty;
    private int _battle, _turn, _seed;
    private int _hostWavesFinishedBattle;
    private bool _disposed, _resultsReleased;
    private JsonObject? _travel;
    private string _event = "";
    private bool _toStore;

    internal bool Running => _seed != 0;
    internal bool SupportsLawnEvents => CoopLawnEventBridge.Available &&
        _members.All(member => member.Host || member.LawnEvents);
    internal string Endpoint { get; }
    private bool RoomReady => !Running && !CheckpointBusy && _members.All(p => p.Connected && (p.Host || p.Ready));
    internal bool CanStart => RoomReady && _members.Count > 1;
    internal bool CanInviteP2p => Running ? _members.Any(p => !p.Connected) : _members.Count < MaxPlayers;
    internal bool HasLivingTeammate => Connected.Any(p => !p.Host && p.Entered && !p.Dead && !p.Won);
    internal void AttachP2p(System.IO.Stream stream) => _server.Attach(new CoopFrameChannel(stream));

    internal CoopHost(CoopConfig config)
    {
        TeamPlay.Rules = 0;
        TeamPlay.Reset();
        _config = config;
        _room = config.Name + " 的房间";
        var profile = config.Profile;
        _owner = new Member(config.PlayerId, profile.Name, profile.Id, "")
        {
            Host = true, Ready = true,
            ProfileKeys = CoopPlayerProfile.Keys(new[] { profile.Id, config.PlayerId }, profile.Aliases),
        };
        _members.Add(_owner);
        Endpoint = LocalEndpoint(config.Port);
        _beacon = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        try
        {
            _server = new CoopLanServer(config.Port, Receive, Disconnected);
        }
        catch
        {
            _beacon.Dispose();
            throw;
        }
    }

    internal void Open()
    {
        ReadCheckpoints();
        DeliverLocal("welcome", Welcome(_owner, false));
        PublishRoom();
        CoopPlugin.Logger.LogInfo($"[coop] Android room listening at {Endpoint}");
    }

    internal void Tick()
    {
        if (_disposed)
            return;
        float now = Time.realtimeSinceStartup;
        if (now >= _nextCoopHeartbeat)
        {
            _nextCoopHeartbeat = now + 4f;
            foreach (var member in Connected.Where(member => !member.Host && member.CoopHeartbeat).ToArray())
            {
                if (member.Peer is not { } peer) continue;
                if (now - member.LastCoopMessage > 24f) peer.Dispose();
                else Send(peer, "coopPing", null);
            }
        }
        if (_roomDirty && now >= _nextRoomUpdate) PublishRoom();
        if (now >= _nextRoomHeartbeat)
        {
            _nextRoomHeartbeat = now + 20;
            Broadcast("room", RoomState(), false);
        }
        if (now >= _beaconAt)
        {
            _beaconAt = now + 1.2f;
            var packet = JsonSerializer.SerializeToUtf8Bytes(new
            {
                app = "pvzcoop", room = _room, host = _owner.Id, hostName = _owner.Name,
                port = _config.Port, count = _members.Count(p => p.Connected), max = MaxPlayers,
                state = Running ? "run" : "lobby"
            });
            try { _beacon.Send(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, 47777)); }
            catch (SocketException e) { CoopPlugin.Logger.LogDebug($"[coop] LAN beacon: {e.Message}"); }
        }
        TeamPlay.TickHost(_turn);
        TickCheckpoint(now);
        TickExit(now);
        if (_disposed) return;
        TickEnemies(now);
        CheckVanillaEventRoute();
        CheckVotes();
    }

    internal void StartRun(string? name)
    {
        if (!CanStart)
        {
            CoopUi.Toast("等待队友加入并准备");
            return;
        }
        name = name?.Trim() ?? "";
        if (!ValidSaveName(name))
        {
            CoopUi.Toast("请输入有效的存档名称");
            return;
        }
        if (_checkpoints.Any(slot => string.Equals(slot.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            CoopUi.Toast("存档名称已存在，请换一个名称");
            return;
        }
        _activeSlot = (Guid.NewGuid().ToString("N"), name);
        BeginRun(System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, int.MaxValue), new JsonObject());
    }

    private void BeginRun(int seed, JsonObject args, SaveData? localSave = null)
    {
        _seed = seed;
        _battle = _turn = 0;
        _travel = null;
        ResetBattle();
        foreach (var member in _members)
        {
            member.Scene = (int)SceneType.Start;
            member.Ready = member.Host;
        }
        args["seed"] = seed;
        if (localSave != null)
            CoopCheckpoint.StageLocalRestore(localSave);
        Broadcast("startRun", args, true);
        PublishRoom();
    }

    private JsonObject RoomState() => new()
    {
        ["room"] = _room,
        ["waveHostFinishedBattle"] = _hostWavesFinishedBattle,
        ["players"] = JsonSerializer.SerializeToNode(_members.Select(p => new
        {
            id = p.Id, name = p.Name, host = p.Host, ready = p.Ready, connected = p.Connected,
            scene = p.Scene, busy = p.Busy, eventOpen = p.EventOpen, inBattle = p.Entered && p.Scene == (int)SceneType.Battle,
            battleId = _battle, dead = p.Dead, won = p.Won, san = p.San, maxSan = p.MaxSan,
            money = p.Money, damage = p.Damage, voteLayer = p.Layer, voteNode = p.Node
        })),
        ["hpScale"] = _config.MonsterHpPerPlayer,
        ["atkScale"] = _config.MonsterAtkPerPlayer,
        ["cfg"] = new JsonObject
        {
            ["teamRules"] = TeamPlay.Rules,
            ["hp"] = true, ["buffs"] = true, ["turn"] = true, ["panels"] = true,
            ["dmg"] = true, ["leak"] = true, ["autowin"] = false,
        }
    };

    private JsonObject Welcome(Member member, bool rejoining)
    {
        var state = RoomState();
        state["selfId"] = member.Id;
        state["token"] = member.Token;
        state["canCancelTurn"] = true;
        state["androidHost"] = true;
        state["pirateSync"] = true;
        state["pirateSummons"] = member.PirateSummons;
        state["mobileWaves"] = member.MobileWaves;
        state["ver"] = CoopClient.ProtocolVersion;
        state["rejoining"] = rejoining;
        return state;
    }

    private void Receive(CoopLanServer.Peer peer, string type, JsonNode? payload)
    {
        if (_disposed || peer.Finishing)
            return;
        var member = _members.Find(p => p.Peer == peer);
        if (member == null)
        {
            if (type == "hello" && payload is JsonObject hello)
                Join(peer, hello);
            else
                peer.Dispose();
            return;
        }
        if (payload is JsonObject data)
            Handle(member, type, data);
    }

    private void Join(CoopLanServer.Peer peer, JsonObject hello)
    {
        if (Read(hello, "ver", "") != CoopClient.ProtocolVersion)
        {
            Reject(peer, "notice", new JsonObject { ["text"] = $"联机协议需为 {CoopClient.ProtocolVersion}" });
            return;
        }
        if (TeamPlay.Rules != 0 && !Read(hello, "teamFeaturesV1", false))
        {
            Reject(peer, "notice", new JsonObject { ["text"] = "房间启用了扩展玩法，请更新联机插件" });
            return;
        }
        if (Read(hello, "rejoin", false))
        {
            string token = Read(hello, "token", "");
            var previous = _members.Find(p => !p.Host && p.Id == Read(hello, "id", "") && p.Token == token && token != "");
            if (previous == null || Running && !Read(hello, "liveRejoin", true))
            {
                Reject(peer, "resumeDenied", null);
                return;
            }
            var oldPeer = previous.Peer;
            previous.Peer = peer;
            if (oldPeer != peer) oldPeer?.Dispose();
            previous.MobileWaves = Read(hello, "mobileWaves", false);
            previous.PirateSummons = Read(hello, "pirateSummons", false);
            previous.CoopHeartbeat = Read(hello, "coopHeartbeat", false);
            previous.LawnEvents = Read(hello, "lawnEventsV1", false);
            previous.TeamFeatures = Read(hello, "teamFeaturesV1", false);
            previous.VanillaRoute = Read(hello, "vanillaRouteV1", false);
            previous.LastCoopMessage = Time.realtimeSinceStartup;
            peer.Accepted();
            Send(peer, "welcome", Welcome(previous, true));
            if (Running)
            {
                var resume = _travel?.DeepClone().AsObject() ?? new JsonObject();
                resume["seed"] = _seed;
                resume["completedTrade"] = TeamPlay.LastExchange(previous.Id);
                resume["mapIndex"] = CoopMap.Rogue?.CurrentMapIndex ?? 0;
                Send(peer, "resume", resume);
                if (TeamPlay.Rules != 0)
                    Send(peer, "teamState", new JsonObject { ["payload"] = TeamPlay.Encode(TeamPlay.State) });
                if (CoopSession.EventRoute is { Result: >= 0 } route)
                    Send(peer, VanillaEventRoute.ResultMessage, VanillaEventRouteResult(route));
                Send(peer, "resyncData", Resync());
                if (_preview != null)
                    Send(peer, "wavePreview", _preview);
                SendPirateSummons(previous);
                if (previous.MobileWaves)
                    SendWaveSnapshot(peer);
            }
            else
                Send(peer, "resumeLobby", null);
            PublishRoom();
            return;
        }
        if (Running || CheckpointBusy || _members.Count >= MaxPlayers)
        {
            Reject(peer, "notice", new JsonObject { ["text"] = Running ? "本局已经开始" : CheckpointBusy ? "正在核对存档" : "房间已满" });
            return;
        }
        string name = Read(hello, "name", "").Trim();
        if (name.Length == 0) name = "玩家";
        if (name.Length > 16) name = name[..16];
        string legacy = Read(hello, "checkpointIdentity", "");
        var aliases = (hello["profileAliases"] as JsonArray)?.OfType<JsonValue>()
            .Select(value => value.TryGetValue<string>(out var key) ? key : "").Take(24).ToArray();
        var keys = CoopPlayerProfile.Keys(new[] { CoopPlayerProfile.Uuid(Read(hello, "profileId", "")), legacy }, aliases);
        string identity = keys.FirstOrDefault() ?? "";
        if (identity.Length != 0 && _members.Any(p => p.Identity == identity))
        {
            Reject(peer, "notice", new JsonObject { ["text"] = "这个玩家已在房间中" });
            return;
        }
        var member = new Member(Guid.NewGuid().ToString("N")[..8], name, identity, Guid.NewGuid().ToString("N"))
        {
            Peer = peer,
            ProfileKeys = keys,
            MobileWaves = Read(hello, "mobileWaves", false),
            PirateSummons = Read(hello, "pirateSummons", false),
            CoopHeartbeat = Read(hello, "coopHeartbeat", false),
            LawnEvents = Read(hello, "lawnEventsV1", false),
            VanillaRoute = Read(hello, "vanillaRouteV1", false),
            TeamFeatures = Read(hello, "teamFeaturesV1", false),
            LastCoopMessage = Time.realtimeSinceStartup,
        };
        peer.Accepted();
        _members.Add(member);
        Send(peer, "welcome", Welcome(member, false));
        PublishRoom();
    }

    internal void OnLocalMessage(string type, JsonObject data) => Handle(_owner, type, data);

    private void Handle(Member member, string type, JsonObject data)
    {
        member.LastCoopMessage = Time.realtimeSinceStartup;
        switch (type)
        {
            case "teamAction" when Running:
                TeamPlay.Receive(member.Id, Read(data, "payload", ""));
                return;
            case "scene":
                member.Scene = Read(data, "scene", (int)SceneType.Start);
                member.Busy = Read(data, "busy", false);
                member.EventOpen = Read(data, "eventOpen", false);
                break;
            case "leave" when !member.Host:
                if (member.Peer is { } leaving)
                {
                    leaving.Dispose();
                    _members.Remove(member);
                    OnMembersChanged();
                }
                return;
            case "ready" when !Running:
                member.Ready = member.Host || Read(data, "ready", false);
                break;
            case "san" when Running:
                member.San = Read(data, "san", 0);
                member.MaxSan = Read(data, "maxSan", 0);
                member.Money = Read(data, "money", 0);
                break;
            case "damage" when Running:
                member.Damage = Read(data, "total", 0);
                break;
            case VanillaEventRoute.VoteMessage when Running && CoopSession.EventRoute is { } route &&
                Read(data, "battleId", 0) == route.BattleId:
                route.Vote(member.Id, Read(data, "choice", -1));
                CheckVanillaEventRoute();
                return;
            case "vote" when Running && _saving == null && IsOnMap(member):
                member.Layer = Read(data, "layer", -1);
                member.Node = Read(data, "node", -1);
                break;
            case "battleEntered" when Running && InCurrentBattle(data):
                member.Entered = true;
                CheckTurn();
                break;
            case "turnReady" when Running && InCurrentBattle(data) && member.Entered && !member.Dead && !member.Won:
                if (Read(data, "turn", -1) != _turn)
                    return;
                _readyForTurn.Add(member.Id);
                Broadcast("turnState", TurnState(), true);
                CheckTurn();
                return;
            case "turnCancel" when Running && InCurrentBattle(data) && Read(data, "turn", -1) == _turn:
                _readyForTurn.Remove(member.Id);
                Deliver(member, "turnCancelAck", new JsonObject { ["battleId"] = _battle, ["turn"] = _turn, ["ready"] = false });
                Broadcast("turnState", TurnState(), true);
                return;
            case "battleWon" when Running && InCurrentBattle(data):
                member.Won = true;
                member.Dead = false;
                _readyForTurn.Remove(member.Id);
                Broadcast("someoneWon", new JsonObject { ["battleId"] = _battle, ["id"] = member.Id }, true);
                CheckResults();
                CheckTurn();
                break;
            case "battleDead" when Running && InCurrentBattle(data):
                member.Dead = true;
                _readyForTurn.Remove(member.Id);
                if (member.Host && Connected.Any(p => !p.Dead && !p.Won))
                    Broadcast("hostDown", new JsonObject { ["battleId"] = _battle }, false);
                CheckResults();
                CheckTurn();
                break;
            case "resync" when Running:
                Deliver(member, "resyncData", Resync());
                if (_preview != null && !member.Host)
                    Deliver(member, "wavePreview", _preview);
                if (member.MobileWaves && member.Peer is { } peer)
                    SendWaveSnapshot(peer);
                SendPirateSummons(member);
                return;
            case "enemyHit" when Running && !member.Host && member.Entered && !member.Dead && !member.Won && InCurrentBattle(data):
                ReceiveEnemyHit(member, data);
                return;
            case "enemyBuffs" when Running && !member.Host && member.Entered && !member.Dead && !member.Won && InCurrentBattle(data):
                ReceiveEnemyBuffs(data);
                return;
            case "pirateHurt" when Running && !member.Host && member.Entered && !member.Dead && !member.Won && InCurrentBattle(data):
                PirateBoss.ReceiveHostHit(Read(data, "id", 0), Read(data, "damage", 0));
                return;
            case "bufferUsed" when Running && member.Entered && !member.Dead && !member.Won:
                if (member.Host)
                    Broadcast(type, data, false);
                else if (EnemySync.TryGetCard(Read(data, "id", 0), out _))
                    Broadcast(type, data, true);
                return;
            case "nodeReplaced" when Running && member.Entered && !member.Dead && !member.Won:
                if (member.Host)
                    Broadcast(type, data, false);
                else
                    CoopBattle.OnNodeReplaced(data);
                return;
            case "checkpointAck" when Running && !member.Host:
            case "checkpointCheckAck" when !Running && !member.Host:
                OnCheckpointAck(member, data, type == "checkpointCheckAck");
                return;
            case "deckReq":
                Relay(member, type, data, "target");
                return;
            case "deckData":
                Relay(member, type, data, "to");
                return;
            case "watchFollow":
            case "watchStop":
            case "watchState":
                if (!Running || !member.Entered || Read(data, "battle", 0) != _battle ||
                    type == "watchState" && (member.Dead || member.Won ||
                        (data["state"] is not JsonObject state || state["cards"] is not JsonArray { Count: <= CoopSpectator.MaxCards })))
                    return;
                Relay(member, type, data, "to");
                return;
            default:
                return;
        }
        if (type is "scene" or "san" or "damage") _roomDirty = true;
        else PublishRoom();
    }

    private void Relay(Member from, string type, JsonObject data, string target)
    {
        var to = _members.Find(p => p.Connected && p.Id == Read(data, target, ""));
        if (to == null || to == from)
            return;
        if (type.StartsWith("watch", StringComparison.Ordinal) && !to.Entered)
            return;
        data["from"] = from.Id;
        if (type == "deckData")
            data["id"] = from.Id;
        Deliver(to, type, data);
    }

    private bool InCurrentBattle(JsonObject data) => _battle > 0 && Read(data, "battleId", 0) == _battle;
    private static bool IsOnMap(Member p) => p.Scene == (int)SceneType.OverWorld &&
        !TeamPlay.BlocksMap && !p.EventOpen && !p.Busy && CoopSession.EventRoute is not { Applied: false };
    private IEnumerable<Member> Connected => _members.Where(p => p.Connected);

    private void CheckVotes()
    {
        if (!Running || _saving != null || _afterExitSave != null || Time.realtimeSinceStartup < _nextTravelAt ||
            _owner.Layer < 0 || _owner.Node < 0 ||
            Connected.Any(p => !IsOnMap(p) || p.Layer != _owner.Layer || p.Node != _owner.Node))
            return;
        if (SceneSwitcher.Instance is not { IsSwitching: false, CurrentSceneType: SceneType.OverWorld } ||
            CoopMap.Rogue is not { } rogue)
            return;
        if (SaveBeforeTravel()) return;
        var layers = rogue.mapManager?.GetMap()?.GetLayerList();
        int layer = _owner.Layer, index = _owner.Node;
        MapNode? node = layers != null && layer < layers.Count ? layers[layer].GetNodeByNodeIndex(index) : null;
        ResetBattle();
        if (node == null || node.IsVisited || !node.IsSelectable)
        {
            PublishRoom();
            return;
        }
        _event = "";
        _toStore = false;
        CoopSession.LastBattleConfig = "";
        _nextTravelAt = Time.realtimeSinceStartup + 2;
        _turn = 0;
        _travel = new JsonObject
        {
            ["layer"] = layer, ["node"] = index, ["mapIndex"] = rogue.CurrentMapIndex,
            ["battleId"] = ++_battle, ["travelSerial"] = _battle,
            ["battleSeed"] = System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, int.MaxValue),
            ["players"] = Connected.Count()
        };
        TeamPlay.Travel(_battle, node.nodeType is MapNodeType.HardFight or MapNodeType.Boss);
        DeliverLocal("travel", _travel);
        _travel["config"] = CoopSession.LastBattleConfig;
        _travel["event"] = _event;
        if (_event == VanillaEventRoute.EventId && _members.All(member => member.Host || member.VanillaRoute))
        {
            CoopSession.EventRoute = new VanillaEventRoute(_battle) { TravelApplied = true };
            _travel["vanillaRoute"] = true;
        }
        _travel["toStore"] = _toStore;
        Broadcast("travel", _travel, false);
        PublishRoom();
    }

    private void CheckVanillaEventRoute()
    {
        if (!Running || CoopSession.EventRoute is not { } route ||
            !route.Resolve(Connected.Select(member => member.Id), _owner.Id))
            return;
        route.ApplyResult();
        Broadcast(VanillaEventRoute.ResultMessage, VanillaEventRouteResult(route), false);
        CoopPlugin.Logger.LogInfo($"[coop] vanilla signpost route resolved battle={route.BattleId} choice={route.Result}");
    }

    private static JsonObject VanillaEventRouteResult(VanillaEventRoute route) =>
        new() { ["battleId"] = route.BattleId, ["choice"] = route.Result };

    internal void CaptureEvent(string id) { if (CoopMap.ApplyingTravel) _event = id; }
    internal void CaptureEventRoute(bool toStore) { if (CoopMap.ApplyingTravel) _toStore = toStore; }

    private void ResetBattle()
    {
        _resultsReleased = false;
        _hostWavesFinishedBattle = 0;
        _readyForTurn.Clear();
        ResetEnemyAuthority();
        foreach (var p in _members)
        {
            p.Layer = p.Node = -1;
            p.Entered = p.Dead = p.Won = false;
            p.Damage = p.HitSequence = 0;
        }
    }

    private JsonObject TurnState() => new()
    {
        ["battleId"] = _battle, ["turn"] = _turn,
        ["throughTurn"] = _turn - 1,
        ["resultsReleased"] = _resultsReleased,
        ["ready"] = JsonSerializer.SerializeToNode(_readyForTurn)
    };

    private JsonObject Resync()
    {
        var data = TurnState();
        data["scene"] = _owner.Scene;
        data["players"] = RoomState()["players"]?.DeepClone();
        data["waveHostFinishedBattle"] = _hostWavesFinishedBattle;
        data["hp"] = EnemySnapshot();
        return data;
    }

    internal void SyncBattleNow()
    {
        if (!Running || _battle <= 0) return;
        Broadcast("resyncData", Resync(), true);
        foreach (var member in Connected.Where(member => !member.Host && member.MobileWaves))
            if (member.Peer is { } peer) SendWaveSnapshot(peer);
        CheckTurn();
        CheckResults();
    }

    private void CheckTurn()
    {
        if (!Running || _battle <= 0 || _resultsReleased)
            return;
        var fighting = Connected.Where(p => !p.Dead && !p.Won).ToList();
        if (fighting.Count == 0 || fighting.Any(p => !p.Entered || !_readyForTurn.Contains(p.Id)))
            return;
        var turn = new JsonObject { ["battleId"] = _battle, ["turn"] = _turn };
        _turn++;
        _readyForTurn.Clear();
        Broadcast("turnExecute", turn, true);
        Broadcast("turnState", TurnState(), true);
    }

    private void CheckResults()
    {
        if (_resultsReleased || !Running)
            return;
        if (Connected.All(p => p.Dead))
        {
            _seed = 0;
            ResetBattle();
            Broadcast("runOver", new JsonObject { ["reason"] = "all_dead" }, true);
        }
        else if (Connected.Any(p => p.Won) && (CoopSession.LastBattleConfig == "boss_1" || Connected.All(p => p.Won || p.Dead)))
        {
            _resultsReleased = true;
            Broadcast("allWon", new JsonObject { ["battleId"] = _battle }, true);
        }
    }

    internal void ReportDownedHostWavesFinished(int battleId)
    {
        if (!Running || _battle <= 0 || battleId != _battle || !_owner.Dead || _hostWavesFinishedBattle == _battle)
            return;
        _hostWavesFinishedBattle = _battle;
        PublishRoom();
        CoopPlugin.Logger.LogInfo($"[coop] downed host finished native waves for battle {_battle}");
    }

    private void Disconnected(CoopLanServer.Peer peer)
    {
        if (_disposed)
            return;
        var member = _members.Find(p => p.Peer == peer);
        if (member == null)
            return;
        member.Peer = null;
        if (!Running)
            _members.Remove(member);
        OnMembersChanged();
    }

    private void OnMembersChanged()
    {
        if (_saving is { Restore: not null })
            CancelCheckpoint("队员状态已变动，请重新点继续游戏");
        else if (_saving != null)
            RequeueCheckpoint();
        _readyForTurn.IntersectWith(Connected.Select(p => p.Id));
        CheckTurn();
        CheckResults();
        PublishRoom();
    }

    private void PublishRoom()
    {
        _roomDirty = false;
        _nextRoomUpdate = Time.realtimeSinceStartup + .12f;
        _nextRoomHeartbeat = Time.realtimeSinceStartup + 20f;
        Broadcast("room", RoomState(), true);
    }

    private void Deliver(Member member, string type, JsonObject? payload)
    {
        if (member.Host)
            DeliverLocal(type, payload);
        else if (member.Peer is { } peer)
            Send(peer, type, payload);
    }

    private static void DeliverLocal(string type, JsonObject? payload) => CoopRuntime.Bridge?.OnMessage(type, payload);

    private void Broadcast(string type, JsonObject? payload, bool local)
    {
        if (_members.Any(member => member.Peer is { Closed: false }))
        {
            var frame = Encode(type, payload);
            foreach (var member in _members)
                member.Peer?.Send(frame);
        }
        if (local)
            DeliverLocal(type, payload);
    }

    private static CoopFrame Encode(string type, JsonObject? payload) =>
        CoopFrame.Encode(JsonSerializer.Serialize(new { t = type, d = payload }));

    private static void Send(CoopLanServer.Peer peer, string type, JsonObject? data)
    {
        string? route = data != null && CoopMessagePump.IsReplaceableSnapshot(type, data["description"] is JsonObject)
            ? CoopMessagePump.SnapshotRoute(Read(data, "from", ""), Read(data, "to", ""))
            : null;
        peer.Send(Encode(type, data), route);
    }

    private static void Reject(CoopLanServer.Peer peer, string type, JsonObject? data) =>
        peer.Finish(Encode(type, data));

    internal static T Read<T>(JsonObject data, string key, T fallback) =>
        data[key] is JsonValue value && value.TryGetValue<T>(out var parsed) && parsed is not null ? parsed : fallback;

    private static string LocalEndpoint(int port)
    {
        try
        {
            var ips = NetworkInterface.GetAllNetworkInterfaces()
                .Where(i => i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .OrderByDescending(i => i.Name.StartsWith("wlan", StringComparison.Ordinal))
                .SelectMany(i => i.GetIPProperties().UnicastAddresses)
                .Select(i => i.Address)
                .Where(a => !IPAddress.IsLoopback(a) && !a.IsIPv6LinkLocal && !a.IsIPv6Multicast);
            return ips.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).FirstOrDefault() is { } address
                ? address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]:{port}" : $"{address}:{port}"
                : $"本机端口 {port}";
        }
        catch { return $"本机端口 {port}"; }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (Running)
            foreach (var member in Connected.Where(p => !p.Host))
                member.Peer!.Finish(Encode("runOver", new JsonObject { ["reason"] = "host_left" }));
        _server.Dispose();
        _beacon.Dispose();
    }
}
