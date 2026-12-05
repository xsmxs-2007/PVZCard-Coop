using System;
using System.IO;
using System.Text.Json.Nodes;
using Game.Scene.OverWorld;

namespace PVZCard.Coop.Android;

internal static class CoopCheckpoint
{
    internal sealed record Point(int Seed, int MapIndex, int MapSeed, int Layer, int Node)
    {
        internal JsonObject Encode(string checkpoint) => new()
        {
            ["checkpoint"] = checkpoint, ["seed"] = Seed, ["mapIndex"] = MapIndex,
            ["mapSeed"] = MapSeed, ["layer"] = Layer, ["node"] = Node
        };

        internal static Point? Decode(JsonObject data)
        {
            int seed = CoopHost.Read(data, "seed", 0);
            int map = CoopHost.Read(data, "mapIndex", -1);
            var point = new Point(seed, map, CoopHost.Read(data, "mapSeed", -1),
                CoopHost.Read(data, "layer", -1), CoopHost.Read(data, "node", -1));
            return seed != 0 && map >= 0 && point.MapSeed == CoopSeed.MapSeed(seed, map) ? point : null;
        }
    }

    private const string Prefix = "saveName.coop.checkpoint.";
    internal static string? NativeSlot { get; private set; }
    private static SaveData? _stagedLocal;

    internal static void StageLocalRestore(SaveData save) => _stagedLocal = save;

    internal static Point? CurrentPoint()
    {
        if (!CoopSession.RunActive || SceneSwitcher.Instance is not { IsSwitching: false, CurrentSceneType: SceneType.OverWorld } ||
            SingletonBasePanel<GameEventPanel>.TryGetInstance(out var events) && events.IsVisible ||
            CoopMap.Rogue is not { } rogue || rogue.player?.data is not { Health: > 0 } ||
            rogue.mapManager?.GetMap()?.ToSaveData() is not { } map)
            return null;
        return FromMap(CoopSession.RunSeed, rogue.CurrentMapIndex, map);
    }

    private static Point FromMap(int seed, int mapIndex, MapSaveData map) =>
        new(seed, mapIndex, map.seed, map.currentLayerIndex, map.currentNodeIndex);

    internal static bool ValidId(string id) => Guid.TryParseExact(id, "N", out _);

    internal static bool Capture(string id, Point point)
    {
        if (!ValidId(id) || CurrentPoint() != point || CoopMap.Rogue is not { } rogue || rogue.saveManager == null)
            return false;
        try
        {
            NativeSlot = Prefix + id;
            rogue.saveManager.SaveCurrent(rogue, new Il2CppSystem.Nullable<SceneType>(SceneType.OverWorld),
                null, new Il2CppSystem.Nullable<int>(), new Il2CppSystem.Nullable<bool>());
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] checkpoint capture failed: {e.Message}");
            return false;
        }
        finally
        {
            NativeSlot = null;
        }
        return Load(id, point) != null;
    }

    internal static SaveData? Load(string id, Point point)
    {
        if (!ValidId(id))
            return null;
        try { return Validate(SaveUtils.Load<SaveData>(Prefix + id), point); }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] checkpoint read failed: {e.Message}");
            return null;
        }
    }

    private static SaveData? Validate(SaveData? save, Point point) =>
        save?.mapSaveData is { } map && save.currentSceneType == SceneType.OverWorld &&
        save.playerData is { Health: > 0 } && FromMap(point.Seed, map.MapIndex, map) == point ? save : null;

    internal static SaveData? TakeRestore(JsonObject data)
    {
        var local = _stagedLocal;
        _stagedLocal = null;
        if (Point.Decode(data) is not { } point)
            return null;
        return local != null ? Validate(local, point) : Load(CoopHost.Read(data, "checkpoint", ""), point);
    }

    internal static void OnRequest(JsonNode? payload, bool restoring)
    {
        if (payload is not JsonObject data || Point.Decode(data) is not { } point)
            return;
        string id = CoopHost.Read(data, "checkpoint", "");
        if (!ValidId(id))
            return;
        bool ok = restoring ? !CoopSession.RunActive && Load(id, point) != null : Capture(id, point);
        CoopRuntime.Send(restoring ? "checkpointCheckAck" : "checkpointAck", new JsonObject { ["checkpoint"] = id, ["ok"] = ok });
        if (!restoring)
            CoopUi.ShowNotice(ok ? "本机进度已写入联机检查点" : "本机保存失败，请返回地图后重试", 4f);
        else if (!ok)
            CoopUi.ShowNotice("本机联机检查点不存在或已损坏", 5f);
    }
}
