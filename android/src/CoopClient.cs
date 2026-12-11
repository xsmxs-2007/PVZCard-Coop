using System;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using BepInEx;

namespace PVZCard.Coop.Android;

/// <summary>
/// Minimal client-side session: connect, hello/welcome handshake, keep the link alive,
/// log every inbound message. Game hooks (turns, shared HP, map) are layered on top later.
/// </summary>
public sealed class CoopClient
{
    private const int ConnectTimeoutMs = 8_000;
    internal const string ProtocolVersion = "2.3.0";

    private sealed record Seat(string Host, int Port, string Id, string Token);
    private Seat? _seat;

    private readonly CoopConfig _cfg;
    private readonly string _host;
    private readonly int _port;
    private readonly string _name;
    private readonly Thread _thread;
    private readonly Stream? _p2p;
    private volatile bool _stop;
    private FrameChannel? _channel;
    private volatile bool _connected;
    private volatile bool _connecting;

    public bool Connected => _connected && !_stop;
    internal bool Connecting => _connecting && !_stop;
    internal bool UsesP2p => _p2p != null;

    public CoopClient(CoopConfig cfg) : this(cfg, null) { }

    internal CoopClient(CoopConfig cfg, CoopClient? previous, Stream? p2p = null)
    {
        _cfg = cfg;
        _p2p = p2p;
        _host = p2p != null ? "P2P" : cfg.Host;
        _port = p2p != null ? 0 : cfg.Port;
        _name = cfg.Name;
        if (previous != null && Volatile.Read(ref previous._seat) is { } seat && seat.Port == _port &&
            string.Equals(seat.Host, _host, StringComparison.OrdinalIgnoreCase))
            _seat = seat;
        _thread = new Thread(Run) { IsBackground = true, Name = "pvzcoop-net" };
    }

    public void Start() => _thread.Start();

    public void Stop()
    {
        _stop = true;
        try { _channel?.Dispose(); } catch { /* ignore */ }
        _p2p?.Dispose();
    }

    private void Run()
    {
        WriteStatus("idle", "thread started");

        while (!_stop)
        {
            if (string.IsNullOrWhiteSpace(_host))
            {
                WriteStatus("idle", "no host configured");
                Thread.Sleep(10_000);
                continue;
            }

            TcpClient? tcp = null;
            try
            {
                _connecting = true;
                WriteStatus("connecting", $"{_host}:{_port}");
                CoopPlugin.Logger.LogInfo($"[coop] connecting to {_host}:{_port} ...");

                if (_p2p == null)
                {
                    tcp = new TcpClient();
                    if (!tcp.ConnectAsync(_host, _port).Wait(ConnectTimeoutMs))
                        throw new TimeoutException("connect timeout");
                }
                using var channel = _p2p == null ? new FrameChannel(tcp!) : new FrameChannel(_p2p);
                _channel = channel;
                if (_stop)
                    return;
                Session(channel);
            }
            catch (Exception e)
            {
                if (!_stop)
                {
                    CoopPlugin.Logger.LogWarning($"[coop] session error: {e.GetType().Name}: {e.Message}");
                    WriteStatus("disconnected", e.Message);
                }
            }
            finally
            {
                _connected = false;
                _connecting = false;
                _channel = null;
                try { tcp?.Dispose(); } catch { /* ignore */ }
            }

            if (_stop || _p2p != null || !_cfg.AutoReconnect)
                break;

            Thread.Sleep(_cfg.ReconnectDelayMs);

            var extra = CoopRuntime.ReconnectDelayRemainingMs();
            if (extra > 0)
            {
                CoopPlugin.Logger.LogInfo($"[coop] reconnect paused {extra / 1000}s (host asked to back off)");
                Thread.Sleep(extra);
            }
        }

        WriteStatus("stopped", "");
    }

    /// <summary>Queue one message for the host. Safe to call from any thread.</summary>
    public bool Send(string type, JsonObject data)
    {
        var channel = _channel;
        if (channel == null || !_connected || _stop)
            return false;

        try
        {
            return SendRaw(channel, type, data);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] send {type} failed: {e.Message}");
            channel.Dispose();
            return false;
        }
    }

    private void Session(FrameChannel channel)
    {
        var seat = Volatile.Read(ref _seat);
        var hello = new JsonObject
        {
            ["name"] = _name,
            ["id"] = seat?.Id ?? _cfg.PlayerId,
            ["rejoin"] = seat != null,
            ["ver"] = string.IsNullOrWhiteSpace(_cfg.Ver) ? ProtocolVersion : _cfg.Ver,
            ["mobileWaves"] = _cfg.FollowHostWaves,
            ["checkpointIdentity"] = _cfg.PlayerId,
            ["coopHeartbeat"] = true,
        };
        if (seat != null)
            hello["token"] = seat.Token;

        SendRaw(channel, "hello", hello);
        CoopPlugin.Logger.LogInfo($"[coop] -> hello name={_name} rejoin={seat != null} ver={hello["ver"]}");

        while (!_stop)
        {
            var json = channel.ReadFrame();
            if (json == null)
            {
                CoopPlugin.Logger.LogWarning("[coop] remote closed the connection");
                return;
            }

            if (!_stop)
                Handle(json, seat);
        }
    }

    private void Handle(string json, Seat? reconnectingSeat)
    {
        string type;
        JsonNode? data = null;
        try
        {
            var node = JsonNode.Parse(json);
            type = node?["t"]?.GetValue<string>() ?? "?";
            data = node?["d"];
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] malformed frame ({json.Length} B): {e.Message}");
            return;
        }

        switch (type)
        {
            case "coopPing":
                Send("coopPong", new JsonObject());
                return;
            case "welcome":
                {
                    var selfId = data?["selfId"]?.GetValue<string>() ?? "?";
                    var room = data?["room"]?.GetValue<string>() ?? "?";
                    var ver = data?["ver"]?.GetValue<string>();
                    var players = data?["players"] as JsonArray;

                    _channel?.CompleteP2pHandshake();
                    _connected = true;
                    _connecting = false;
                    CoopPlugin.Logger.LogInfo($"[coop] <- welcome selfId={selfId} room={room} hostVer={ver ?? "(none)"} players={players?.Count ?? 0}");
                    if (!string.IsNullOrEmpty(ver) && !string.IsNullOrWhiteSpace(_cfg.Ver) && ver != _cfg.Ver)
                        CoopPlugin.Logger.LogWarning($"[coop] version mismatch: host={ver} local={_cfg.Ver} (host usually drops the link)");

                    var token = data?["token"]?.GetValue<string>();
                    if (!string.IsNullOrEmpty(token) && selfId != "?")
                        Volatile.Write(ref _seat, new Seat(_host, _port, selfId, token));
                    if (data is JsonObject welcome)
                        welcome["rejoining"] = reconnectingSeat != null;

                    WriteStatus("connected", $"room={room} selfId={selfId} hostVer={ver ?? "none"}");
                    break;
                }

            case "resumeDenied":
                Interlocked.CompareExchange(ref _seat, null, reconnectingSeat);
                CoopPlugin.Logger.LogInfo("[coop] room seat expired");
                break;

            case "room":
                {
                    var players = data?["players"] as JsonArray;
                    CoopPlugin.Logger.LogInfo($"[coop] <- room players={players?.Count ?? 0}");
                    break;
                }

            case "notice":
                {
                    var text = data?["text"]?.GetValue<string>() ?? json;
                    CoopPlugin.Logger.LogInfo($"[coop] notice: {text}");
                    break;
                }

            case "turnState":
            case "turnExecute":
            case "scene":
            case "battleEntered":
                CoopPlugin.Logger.LogInfo($"[coop] <- {type}: {Truncate(json, 200)}");
                break;

            case "runOver":
                CoopPlugin.Logger.LogInfo($"[coop] run over: {Truncate(json, 200)}");
                break;

            case "watchState":
                break;

            default:
                CoopPlugin.Logger.LogInfo($"[coop] <- {type} ({json.Length} B): {Truncate(json, 160)}");
                break;
        }

        // Hand everything to the game bridge; it hops to the Unity main thread itself.
        CoopRuntime.OnMessage(this, type, data);
    }

    private static bool SendRaw(FrameChannel channel, string type, JsonObject data)
    {
        var envelope = new JsonObject
        {
            ["t"] = type,
            ["d"] = data,
        };
        return channel.WriteFrame(envelope.ToJsonString(new JsonSerializerOptions { WriteIndented = false }),
            transient: type == "watchState");
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s.Substring(0, max) + "...";

    private void WriteStatus(string state, string detail)
    {
        if (!ReferenceEquals(CoopRuntime.Client, this))
            return;
        try
        {
            Directory.CreateDirectory(Paths.ConfigPath);
            var path = Path.Combine(Paths.ConfigPath, "coop_status.txt");
            var text =
                $"state={state}\n" +
                $"detail={detail}\n" +
                $"host={_host}:{_port}\n" +
                $"name={_name} ver={_cfg.Ver}\n" +
                $"time={DateTime.Now:yyyy-MM-dd HH:mm:ss}\n";
            File.WriteAllText(path, text);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] cannot write status: {e.Message}");
        }
    }
}
