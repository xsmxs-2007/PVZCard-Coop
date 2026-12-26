using System;
using System.Text.Json.Nodes;
using System.Threading;

namespace PVZCard.Coop.Android;

/// <summary>
/// Thin indirection so the network layer never touches game (IL2CPP interop) types
/// unless the user explicitly enabled game hooks in the config.
/// </summary>
internal static class CoopRuntime
{
    internal static CoopClient? Client;
    internal static CoopHost? Host;
    internal static ICoopGameBridge? Bridge;

    /// <summary>
    /// After a host notice (version mismatch / room full / run already started) the host closes the
    /// socket. Hammering it every 5s just spams the log and the host's UI, so pause reconnects.
    /// </summary>
    private static long _reconnectAfterTicks;

    internal static void ClearReconnectDelay() => Interlocked.Exchange(ref _reconnectAfterTicks, 0);

    internal static void DelayReconnect(int seconds)
    {
        if (seconds <= 0)
            return;

        var until = DateTime.UtcNow.AddSeconds(seconds).Ticks;
        var current = Interlocked.Read(ref _reconnectAfterTicks);
        if (until > current)
            Interlocked.Exchange(ref _reconnectAfterTicks, until);
    }

    /// <summary>Milliseconds still to wait before the next connect attempt (0 when allowed).</summary>
    internal static int ReconnectDelayRemainingMs()
    {
        var until = Interlocked.Read(ref _reconnectAfterTicks);
        if (until <= 0)
            return 0;

        var remain = new DateTime(until, DateTimeKind.Utc) - DateTime.UtcNow;
        if (remain <= TimeSpan.Zero)
            return 0;

        return (int)Math.Min(remain.TotalMilliseconds, 60_000);
    }

    internal static bool IsConnected => Host != null || Client is { Connected: true };

    internal static bool Send(string type, JsonObject data)
    {
        if (Host is { } host)
        {
            void Apply()
            {
                if (ReferenceEquals(Host, host))
                    host.OnLocalMessage(type, data);
            }
            if (CoopMessagePump.IsReplaceableSnapshot(type, data is JsonObject snapshot && snapshot["description"] is JsonObject))
                MainThreadPump.PostSnapshot(host, CoopMessagePump.SnapshotRoute(null, CoopHost.Read(data, "to", "")), Apply);
            else
                MainThreadPump.Post(Apply);
            return true;
        }
        return Client?.Send(type, data) == true;
    }

    internal static void OnMessage(CoopClient source, CoopFrameChannel session, string type, JsonNode? data, int characters)
    {
        var bridge = Bridge;
        if (bridge == null)
            return; // game hooks disabled: the network layer already logged the frame

        void Apply()
        {
            if (ReferenceEquals(Client, source) && source.IsSession(session))
                bridge.OnMessage(type, data);
        }
        if (CoopMessagePump.IsReplaceableSnapshot(type, data is JsonObject snapshot && snapshot["description"] is JsonObject))
            MainThreadPump.PostSnapshot(session,
                CoopMessagePump.SnapshotRoute(data is JsonObject payload ? CoopHost.Read(payload, "from", "") : null, null), Apply, characters);
        else
            MainThreadPump.Dispatch(session, characters, Apply);
    }
}

/// <summary>Implemented by the game-type-dependent part of the plugin.</summary>
internal interface ICoopGameBridge
{
    void OnMessage(string type, JsonNode? data);
}
