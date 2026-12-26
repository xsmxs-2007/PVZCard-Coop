#nullable enable
using System;

#if PVZCOOP_ANDROID
namespace PVZCard.Coop.Android;
#else
namespace PVZCard.Coop;
#endif

/// <summary>Optional registration point for the standalone event plugin.</summary>
public static class CoopLawnEventBridge
{
    private static Func<string?, bool>? _ownsEvent;
    private static Func<GameEventMgr, string?, bool, int, int, bool>? _open;
    private static Action<string?, int, int>? _restore;
    private static Action<int, int>? _advance;
    private static Action? _reset;

    public static Func<bool> Register(Func<string?, bool> ownsEvent,
        Func<GameEventMgr, string?, bool, int, int, bool> open, Action<string?, int, int> restore,
        Action<int, int> advance, Action reset)
    {
        _ownsEvent = ownsEvent;
        _open = open;
        _restore = restore;
        _advance = advance;
        _reset = reset;
#if PVZCOOP_ANDROID
        return () => CoopSession.RunActive;
#else
        return () => CoopSession.I.RunActive;
#endif
    }

    internal static bool Available => _open != null;
    internal static bool IsLawnEvent(string? id) => _ownsEvent?.Invoke(id) == true;
    internal static bool TryOpen(GameEventMgr manager, string? id, bool mayDraw, int travel, int seed) =>
        _open?.Invoke(manager, id, mayDraw, travel, seed) == true;
    internal static void Restore(string? id, int travel, int seed) => _restore?.Invoke(id, travel, seed);
    internal static void Advance(int travel, int seed) => _advance?.Invoke(travel, seed);
    internal static void Reset() => _reset?.Invoke();
}
