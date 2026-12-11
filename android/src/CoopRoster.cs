using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace PVZCard.Coop.Android;

/// <summary>One row of the host's player list (welcome / room broadcast).</summary>
internal sealed class CoopPlayer
{
    internal string Id = "";
    internal string Name = "?";
    internal bool Host;
    internal bool Ready;
    internal bool Connected = true;
    internal bool InBattle;
    internal bool Dead;
    internal bool Won;
    internal int BattleId;
    internal int San;
    internal int MaxSan;
    internal int Money;
    internal int Damage;
    internal int VoteLayer = -1;
    internal int VoteNode = -1;
}

/// <summary>
/// Latest roster the host told us about. Written from the network thread (welcome / room),
/// read from the Unity main thread by the overlay, so every access goes through the lock.
/// </summary>
internal static class CoopRoster
{
    private static readonly object Gate = new();
    private static readonly List<CoopPlayer> Players = new();

    internal static string SelfId = "";
    internal static string Room = "";
    internal static string HostVer = "";
    private static int? HostWavesFinishedBattle;

    internal static List<CoopPlayer> Snapshot()
    {
        lock (Gate)
        {
            var copy = new List<CoopPlayer>(Players.Count);
            foreach (var p in Players)
            {
                copy.Add(new CoopPlayer
                {
                    Id = p.Id,
                    Name = p.Name,
                    Host = p.Host,
                    Ready = p.Ready,
                    Connected = p.Connected,
                    InBattle = p.InBattle,
                    Dead = p.Dead,
                    Won = p.Won,
                    BattleId = p.BattleId,
                    San = p.San,
                    MaxSan = p.MaxSan,
                    Money = p.Money,
                    Damage = p.Damage,
                    VoteLayer = p.VoteLayer,
                    VoteNode = p.VoteNode,
                });
            }
            return copy;
        }
    }

    internal static bool LocalReady()
    {
        lock (Gate)
        {
            foreach (var p in Players)
                if (p.Id == SelfId)
                    return p.Ready;
            return false;
        }
    }

    internal static bool CanWatchBattlePlayer(string id, int battle, bool asViewer = false)
    {
        lock (Gate)
            return Players.Exists(player => player.Id == id && player.Connected && player.InBattle &&
                player.BattleId == battle && (asViewer || !player.Dead && !player.Won));
    }

    internal static int PlayerIndex(string id)
    {
        lock (Gate)
            return Players.FindIndex(player => player.Id == id);
    }

    internal static bool EveryoneEntered(int battleId)
    {
        lock (Gate)
        {
            foreach (var player in Players)
                if (player.Connected && !player.Dead && !player.Won &&
                    (!player.InBattle || player.BattleId != battleId))
                    return false;
            return true;
        }
    }

    internal static bool TeammateWon(int battleId)
    {
        lock (Gate)
        {
            foreach (var player in Players)
                if (player.Id != SelfId && player.Connected && player.Won && player.BattleId == battleId)
                    return true;
        }
        return false;
    }

    internal static bool WaveHostFinished(int battleId)
    {
        lock (Gate)
        {
            if (HostWavesFinishedBattle == battleId) return true;
            foreach (var player in Players)
                if (player.Host && player.BattleId == battleId)
                    return player.Won || (!HostWavesFinishedBattle.HasValue && player.Dead);
            return false;
        }
    }

    internal static bool HostDead(int battleId)
    {
        lock (Gate)
            return Players.Exists(p => p.Host && p.Dead && p.BattleId == battleId);
    }

    internal static bool AllTeammatesDead(int battleId)
    {
        lock (Gate)
        {
            if (SelfId.Length == 0 || battleId <= 0 || Players.Count < 2)
                return false;

            foreach (var player in Players)
                if (player.Id != SelfId && (player.BattleId != battleId || !player.Dead))
                    return false;
            return true;
        }
    }

    internal static void ApplyWelcome(JsonNode? data)
    {
        if (data is not JsonObject o)
            return;

        lock (Gate)
        {
            SelfId = ReadString(o["selfId"]);
            Room = ReadString(o["room"]);
            HostVer = ReadString(o["ver"]);
            HostWavesFinishedBattle = o["waveHostFinishedBattle"] == null ? null : ReadInt(o["waveHostFinishedBattle"]);
            ReadPlayers(o["players"] as JsonArray);
        }
    }

    internal static void ApplyRoom(JsonNode? data)
    {
        if (data is not JsonObject o)
            return;

        lock (Gate)
        {
            var room = ReadString(o["room"]);
            if (room.Length > 0)
                Room = room;
            if (o["waveHostFinishedBattle"] != null)
                HostWavesFinishedBattle = ReadInt(o["waveHostFinishedBattle"]);
            ReadPlayers(o["players"] as JsonArray);
        }
    }

    internal static void Clear()
    {
        lock (Gate)
        {
            Players.Clear();
            HostWavesFinishedBattle = null;
            SelfId = Room = HostVer = "";
        }
    }

    /// <summary>Live SAN/money update (the host broadcasts san{id,san,maxSan,money} each second).</summary>
    internal static void ApplySan(JsonNode? data)
    {
        if (data is not JsonObject o)
            return;

        var id = ReadString(o["id"]);
        var san = ReadInt(o["san"]);
        var maxSan = ReadInt(o["maxSan"]);
        var money = ReadInt(o["money"]);

        lock (Gate)
        {
            foreach (var p in Players)
            {
                if (id.Length > 0 ? p.Id != id : p.Id != SelfId)
                    continue;
                p.San = san;
                if (maxSan > 0)
                    p.MaxSan = maxSan;
                p.Money = money;
                return;
            }
        }
    }

    private static void ReadPlayers(JsonArray? array)
    {
        if (array == null || array.Count == 0)
            return;

        Players.Clear();
        foreach (var node in array)
        {
            if (node is not JsonObject o)
                continue;

            Players.Add(new CoopPlayer
            {
                Id = ReadString(o["id"]),
                Name = ReadString(o["name"]),
                Host = ReadBool(o["host"]),
                Ready = ReadBool(o["ready"]),
                Connected = o["connected"] == null || ReadBool(o["connected"]),
                InBattle = ReadBool(o["inBattle"]),
                Dead = ReadBool(o["dead"]),
                Won = ReadBool(o["won"]),
                BattleId = ReadInt(o["battleId"]),
                San = ReadInt(o["san"]),
                MaxSan = ReadInt(o["maxSan"]),
                Money = ReadInt(o["money"]),
                Damage = ReadInt(o["damage"]),
                VoteLayer = o["voteLayer"] == null ? -1 : ReadInt(o["voteLayer"]),
                VoteNode = o["voteNode"] == null ? -1 : ReadInt(o["voteNode"]),
            });
        }
    }

    private static string ReadString(JsonNode? node)
    {
        try { return node?.GetValue<string>() ?? ""; }
        catch { return ""; }
    }

    private static bool ReadBool(JsonNode? node)
    {
        try { return node?.GetValue<bool>() ?? false; }
        catch { return false; }
    }

    private static int ReadInt(JsonNode? node)
    {
        try { return node?.GetValue<int>() ?? 0; }
        catch { return 0; }
    }
}
