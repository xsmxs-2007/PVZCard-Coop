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

    private static string ProfileSlot(string id) => CoopPlugin.Settings.Profile.CheckpointSlot(id);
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
            NativeSlot = ProfileSlot(id);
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
        try
        {
            string slot = ProfileSlot(id);
            if (SaveUtils.Exists(slot))
                return Validate(SaveUtils.Load<SaveData>(slot), point);
            if (!CoopPlugin.Settings.Profile.OwnsLegacySaves) return null;

            string legacy = CoopPlayerProfile.CheckpointPrefix + id;
            var save = Validate(SaveUtils.Load<SaveData>(legacy), point);
            if (save == null) return null;
            try { File.Copy(SaveUtils.GetFilePath(legacy), SaveUtils.GetFilePath(slot)); }
            catch (IOException e) { CoopPlugin.Logger.LogWarning($"[coop] checkpoint migration: {e.Message}"); }
            return save;
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] checkpoint read failed: {e.Message}");
            return null;
        }
    }

    private static SaveData? Validate(SaveData? save, Point point) =>
        save?.mapSaveData is { } map && save.currentSceneType == SceneType.OverWorld &&
        save.playerData is { Health: > 0 } && FromMap(point.Seed, map.MapIndex, map) == point ? save : null;

    internal static string? ReadSnapshot(string id)
    {
        if (!ValidId(id)) return null;
        try
        {
            return CoopCheckpointBackup.Read(SaveUtils.GetFilePath(ProfileSlot(id)));
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] checkpoint snapshot read: {e.Message}");
            return null;
        }
    }

    private static SaveData? ReadTransfer(string raw, Func<SaveData, bool> validate, string? checkpoint = null)
    {
        if (raw.Length == 0 || raw.Length > CoopCheckpointBackup.MaxNativeBytes) return null;
        string slot = "coop.transfer." + Guid.NewGuid().ToString("N");
        string temp = SaveUtils.GetFilePath(slot);
        try
        {
            File.WriteAllText(temp, raw);
            var save = SaveUtils.Load<SaveData>(slot);
            if (save == null || !validate(save)) return null;
            if (checkpoint != null)
                File.Move(temp, SaveUtils.GetFilePath(ProfileSlot(checkpoint)), true);
            return save;
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] checkpoint transfer failed: {e.Message}");
            return null;
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception e) { CoopPlugin.Logger.LogWarning($"[coop] could not remove checkpoint transfer: {e.Message}"); }
        }
    }

    internal static string? CapturePlayer(string id)
    {
        if (CurrentPoint() is not { } point || !Capture(id, point)) return null;
        try
        {
            string path = SaveUtils.GetFilePath(ProfileSlot(id));
            if (new FileInfo(path).Length > CoopCheckpointBackup.MaxNativeBytes) return null;
            return JsonNode.Parse(File.ReadAllText(path))?["playerData"]?.ToJsonString();
        }
        finally { SaveUtils.Delete(ProfileSlot(id)); }
    }

    internal static SaveData? RestoreDesktop(string? raw, string? playerJson, int seed, int mapIndex)
    {
        if (raw == null || playerJson == null || raw.Length > CoopCheckpointBackup.MaxNativeBytes || playerJson.Length > CoopCheckpointBackup.MaxPayload)
            return null;
        if (JsonNode.Parse(raw) is not JsonObject root || JsonNode.Parse(playerJson) is not JsonObject player) return null;
        root["playerData"] = player;
        return ReadTransfer(root.ToJsonString(), save => save.mapSaveData is { } map &&
            save.currentSceneType == SceneType.OverWorld && save.playerData is { Health: > 0 } &&
            map.MapIndex == mapIndex && map.seed == CoopSeed.MapSeed(seed, mapIndex));
    }

    internal static SaveData? RestoreBackup(string id, Point point, string payload)
    {
        if (!ValidId(id)) return null;
        try
        {
            var raw = CoopCheckpointBackup.Decode(payload);
            return raw == null ? null : ReadTransfer(raw, save => Validate(save, point) != null, id);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] invalid checkpoint backup: {e.Message}");
            return null;
        }
    }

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
        bool ok = restoring
            ? !CoopSession.RunActive && (Load(id, point) != null ||
                data["backup"] is JsonValue value && value.TryGetValue<string>(out var raw) &&
                RestoreBackup(id, point, raw) != null)
            : Capture(id, point);
        var reply = new JsonObject { ["checkpoint"] = id, ["ok"] = ok };
        if (ok && !restoring && ReadSnapshot(id) is { } snapshot) reply["snapshot"] = snapshot;
        CoopRuntime.Send(restoring ? "checkpointCheckAck" : "checkpointAck", reply);
        if (!restoring)
            CoopUi.ShowNotice(ok ? "本机进度已写入联机检查点" : "本机保存失败，请返回地图后重试", 4f);
        else if (!ok)
            CoopUi.ShowNotice("本机联机检查点不存在或已损坏", 5f);
    }
}
