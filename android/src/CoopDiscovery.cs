using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;

namespace PVZCard.Coop.Android;

/// <summary>
/// PC 端每 ~1s 往 UDP 47777 广播 RoomInfo{app,room,host,hostName,ip,port,count,max,state}。
/// 手机只做监听，用来填「局域网房间（自动发现）」列表。
/// </summary>
internal static class CoopDiscovery
{
    internal sealed class Room
    {
        public string Name = "";
        public string HostName = "";
        public string Host = "";
        public int Port;
        public int Count;
        public int Max;
        public string State = "lobby";
        public long SeenAt;
    }

    private const int Port = 47777;
    private const int StaleSeconds = 6;

    private static UdpClient? _udp;
    private static Thread? _thread;
    private static volatile bool _running;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Room> Rooms = new();

    internal static void Start()
    {
        if (_running)
            return;

        try
        {
            var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
            _udp = udp;
            _running = true;
            _thread = new Thread(Loop) { IsBackground = true, Name = "PVZCoopDiscovery" };
            _thread.Start();
            CoopPlugin.Logger.LogInfo($"[coop] discovery listening on udp {Port}");
        }
        catch (Exception e)
        {
            _running = false;
            CoopPlugin.Logger.LogWarning($"[coop] discovery unavailable: {e.Message}");
        }
    }

    private static void Loop()
    {
        var any = new IPEndPoint(IPAddress.Any, 0);
        while (_running)
        {
            try
            {
                byte[] data = _udp!.Receive(ref any);
                Parse(Encoding.UTF8.GetString(data), any.Address.ToString());
            }
            catch (Exception e)
            {
                if (!_running)
                    break;
                CoopPlugin.Logger.LogDebug($"[coop] discovery recv: {e.Message}");
                Thread.Sleep(300);
            }
        }
    }

    private static void Parse(string json, string remoteIp)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject node)
                return;
            if (node["app"]?.GetValue<string>() != "pvzcoop")
                return;

            int port = node["port"]?.GetValue<int>() ?? 0;
            if (port <= 0 || port > 65535)
                return;

            string host = remoteIp;
            var room = new Room
            {
                Name = node["room"]?.GetValue<string>() ?? "",
                HostName = node["hostName"]?.GetValue<string>() ?? "",
                Host = host,
                Port = port,
                Count = node["count"]?.GetValue<int>() ?? 1,
                Max = node["max"]?.GetValue<int>() ?? 8,
                State = node["state"]?.GetValue<string>() ?? "lobby",
                SeenAt = Stopwatch.GetTimestamp(),
            };

            lock (Gate)
            {
                string key = host + ":" + port;
                bool isNew = !Rooms.ContainsKey(key);
                Rooms[key] = room;
                if (isNew)
                    CoopPlugin.Logger.LogInfo($"[coop] room discovered: '{room.HostName}' {host}:{port} {room.Count}/{room.Max}");
            }
        }
        catch
        {
            // 不是我们的包，忽略
        }
    }

    internal static List<Room> Snapshot()
    {
        var list = new List<Room>();
        long cutoff = Stopwatch.GetTimestamp() - StaleSeconds * Stopwatch.Frequency;
        lock (Gate)
        {
            var dead = new List<string>();
            foreach (var kv in Rooms)
            {
                if (kv.Value.SeenAt < cutoff)
                    dead.Add(kv.Key);
            }

            foreach (var k in dead)
                Rooms.Remove(k);

            foreach (var kv in Rooms)
            {
                var r = kv.Value;
                list.Add(new Room
                {
                    Name = r.Name,
                    HostName = r.HostName,
                    Host = r.Host,
                    Port = r.Port,
                    Count = r.Count,
                    Max = r.Max,
                    State = r.State,
                    SeenAt = r.SeenAt,
                });
            }
        }

        list.Sort((a, b) => string.CompareOrdinal(a.HostName + a.Host, b.HostName + b.Host));
        return list;
    }

    internal static void Stop()
    {
        _running = false;
        try
        {
            _udp?.Close();
        }
        catch
        {
            // ignore
        }

        _udp = null;
        _thread = null;
    }
}
