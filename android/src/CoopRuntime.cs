using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;

namespace PVZCard.Coop.Android;

/// <summary>
/// Thin indirection so the network layer never touches game (IL2CPP interop) types
/// unless the user explicitly enabled game hooks in the config.
/// </summary>
internal static class CoopRuntime
{
    /// <summary>
    /// Every message is applied on Unity's main thread. Touching IL2CPP objects (or calling
    /// LoadScene / Switch) from the socket thread crashes the process natively — 0.7.4 died on
    /// `resume` because StartLocalRun ran off-thread. The queue is drained by CoopTicker.Update.
    /// Kept as a set only so the whitelist stays greppable; anything not listed still goes through
    /// the pump (defaulting to main thread).
    /// </summary>
    private static readonly HashSet<string> MainThreadTypes = new()
    {
        "resume", "startRun", "turnExecute", "allWon", "someoneWon", "runOver", "travel", "scene",
    };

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
            MainThreadPump.Post(() =>
            {
                if (ReferenceEquals(Host, host))
                    host.OnLocalMessage(type, data);
            });
            return true;
        }
        return Client?.Send(type, data) == true;
    }

    internal static void OnMessage(CoopClient source, string type, JsonNode? data)
    {
        var bridge = Bridge;
        if (bridge == null)
            return; // game hooks disabled: the network layer already logged the frame

        // Default to the main thread for every message type: Unity/IL2CPP calls must not happen on
        // the socket thread, and a new message type must not silently become an off-thread crash.
        _ = MainThreadTypes;
        MainThreadPump.Post(() =>
        {
            if (ReferenceEquals(Client, source))
                bridge.OnMessage(type, data);
        });
    }
}

/// <summary>Implemented by the game-type-dependent part of the plugin.</summary>
internal interface ICoopGameBridge
{
    void OnMessage(string type, JsonNode? data);
}
