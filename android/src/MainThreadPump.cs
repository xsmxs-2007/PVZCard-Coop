using System;
using System.Collections.Concurrent;

namespace PVZCard.Coop.Android;

/// <summary>
/// Network frames arrive on a background thread, but every IL2CPP call must happen on the
/// Unity main thread. Messages are queued here and drained from a Harmony postfix that runs
/// once per frame (BattleManager.Update while a battle is active).
/// </summary>
internal static class MainThreadPump
{
    private static readonly ConcurrentQueue<Action> Queue = new();
    private static int _dropped;

    internal static void Post(Action action) => Queue.Enqueue(action);

    internal static void Drain(int max = 64)
    {
        var n = 0;
        while (n < max && Queue.TryDequeue(out var action))
        {
            n++;
            try
            {
                action();
            }
            catch (Exception e)
            {
                CoopPlugin.Logger.LogError($"[coop] main-thread action failed: {e}");
            }
        }

        var dropped = Queue.Count;
        if (dropped > 0 && dropped % 100 == 0 && dropped != _dropped)
        {
            _dropped = dropped;
            CoopPlugin.Logger.LogWarning($"[coop] main-thread queue backlog {dropped} (no Update running?)");
        }
    }
}
