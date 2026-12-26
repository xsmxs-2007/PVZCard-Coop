#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace PVZCard.Coop;

/// <summary>Transfers ordered game events and replaceable spectator snapshots to Unity.</summary>
internal sealed class CoopMessagePump
{
    private const int MaxSnapshotRoutes = 64;
    private const int MaxSnapshotBytes = 4 * 1024 * 1024;
    private readonly ConcurrentQueue<Action> ordered = new();
    private readonly object gate = new();
    private readonly Queue<(object owner, string route)> snapshotOrder = new();
    private readonly Dictionary<(object owner, string route), (Action Apply, int Bytes)> snapshots = new();
    private int snapshotBytes;

    // Watch state can also carry a card-inspection reply. Deliver those frames in order.
    internal static bool IsReplaceableSnapshot(string type, bool hasInspectionReply) =>
        type == "watchState" && !hasInspectionReply;

    internal static string SnapshotRoute(string? from, string? to)
    {
        if ((from?.Length ?? 0) > 32 || (to?.Length ?? 0) > 32) return "";
        return from + ":" + to;
    }

    internal void Post(Action apply) => ordered.Enqueue(apply);

    internal void PostSnapshot(object owner, string route, Action apply, int characters = 0)
    {
        int bytes = characters * sizeof(char);
        if (bytes > MaxSnapshotBytes) return;
        var key = (owner, route);
        lock (gate)
        {
            if (!snapshots.TryGetValue(key, out var previous))
                snapshotOrder.Enqueue(key);
            snapshotBytes += bytes - previous.Bytes;
            snapshots[key] = (apply, bytes);
            while (snapshots.Count > MaxSnapshotRoutes || snapshotBytes > MaxSnapshotBytes)
                TakeSnapshot();
        }
    }

    internal void Drain(int max, Action<Exception> logError)
    {
        int count = 0;
        for (; count < max && ordered.TryDequeue(out var next); count++)
            Apply(next, logError);
        for (int frames = 0; count < max && frames < 8 && ordered.IsEmpty; count++, frames++)
        {
            Action next;
            lock (gate)
            {
                if (snapshotOrder.Count == 0) break;
                next = TakeSnapshot();
            }
            Apply(next, logError);
        }
    }

    private Action TakeSnapshot()
    {
        var key = snapshotOrder.Dequeue();
        var frame = snapshots[key];
        snapshots.Remove(key);
        snapshotBytes -= frame.Bytes;
        return frame.Apply;
    }

    private static void Apply(Action next, Action<Exception> logError)
    {
        try { next(); }
        catch (Exception error) { logError(error); }
    }
}
