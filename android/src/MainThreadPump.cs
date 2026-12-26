using System;

namespace PVZCard.Coop.Android;

internal static class MainThreadPump
{
    private static readonly CoopMessagePump Queue = new();

    internal static void Post(Action action) => Queue.Post(action);
    internal static void PostSnapshot(object owner, string route, Action action, int characters = 0) =>
        Queue.PostSnapshot(owner, route, action, characters);
    internal static bool Dispatch(CoopFrameChannel channel, int characters, Action action) => channel.Dispatch(Queue, characters, action);
    internal static void Drain(int max = 64) =>
        Queue.Drain(max, error => CoopPlugin.Logger.LogError($"[coop] main-thread action failed: {error}"));
}
