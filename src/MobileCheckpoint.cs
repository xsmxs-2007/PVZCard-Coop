using System;
using System.IO;
using Game;
using Game.Scene.OverWorld;
using HarmonyLib;
using Newtonsoft.Json.Linq;

namespace PVZCard.Coop;

public partial class CoopSession
{
    private static string ProfileCheckpointSlot(string id) => CoopConfig.Current.Profile.CheckpointSlot(id);
    internal static string MobileSaveSlot { get; private set; }
    internal bool MobileRoom { get; private set; }
    internal bool MobilePirateSummons { get; private set; }

    private static bool ReadMobilePoint(JToken data, int seed, MapSaveData map, int mapIndex)
    {
        return data != null && map != null && data.Value<int?>("seed") == seed &&
            data.Value<int?>("mapIndex") == mapIndex && data.Value<int?>("mapSeed") == map.seed &&
            map.seed == CoopSeed.MapSeed(seed, mapIndex) &&
            data.Value<int?>("layer") == map.currentLayerIndex && data.Value<int?>("node") == map.currentNodeIndex;
    }

    private void HandleMobileCheckpoint(JToken data, bool restoring)
    {
        string id = data?.Value<string>("checkpoint");
        if (!MobileRoom || RunActive == restoring || !Guid.TryParseExact(id, "N", out _))
            return;
        if (restoring)
        {
            bool found = false;
            try { found = ReadMobileSave(data, id) != null; }
            catch (Exception e) { Log.Error("mobile checkpoint check: " + e.Message); }
            if (!found)
            {
                try { found = RecoverMobileSave(data, id); }
                catch (Exception e) { Log.Error("mobile checkpoint recovery: " + e.Message); }
            }
            SendToHost(Env.Make("checkpointCheckAck", new { checkpoint = id, ok = found }));
            if (!found)
                CoopUI.Notify("本机联机检查点不存在或已损坏");
            return;
        }
        bool saved = false;
        var rogue = BaseMonoManager<RogueManager>.Instance;
        var manager = BaseMonoManager<SaveManager>.Instance;
        if (SceneSwitcher.Instance is { IsSwitching: false, CurrentSceneType: SceneType.OverWorld } &&
            (!SingletonBasePanel<GameEventPanel>.TryGetInstance(out var events) || !events.IsVisible) &&
            rogue?.player?.data is { Health: > 0 } && manager != null &&
            ReadMobilePoint(data, Seed, rogue.mapManager?.GetMap()?.ToSaveData(), rogue.CurrentMapIndex))
        {
            bool forced = ForceSave;
            try
            {
                ForceSave = true;
                MobileSaveSlot = ProfileCheckpointSlot(id);
                manager.SaveCurrent(rogue);
                saved = ReadMobileSave(data, id) != null;
            }
            catch (Exception e) { Log.Error("mobile checkpoint save: " + e.Message); }
            finally
            {
                MobileSaveSlot = null;
                ForceSave = forced;
            }
        }
        string snapshot = null;
        if (saved)
        {
            try
            {
                var path = MobileCheckpointPath(ProfileCheckpointSlot(id));
                snapshot = CoopCheckpointBackup.Read(path);
            }
            catch (Exception e) { Log.Error("mobile checkpoint backup: " + e.Message); }
        }
        SendToHost(Env.Make("checkpointAck", new { checkpoint = id, ok = saved, snapshot }));
        CoopUI.Notify(saved ? "本机进度已写入联机检查点" : "本机保存失败，请回到地图后重试");
        Log.Info("mobile checkpoint written=" + saved);
    }

    private static string MobileCheckpointPath(string slot) =>
        Path.Combine(UnityEngine.Application.persistentDataPath, "Saves", slot + ".json");

    private static bool RecoverMobileSave(JToken data, string id)
    {
        var raw = CoopCheckpointBackup.Decode(data.Value<string>("backup"));
        if (raw == null) return false;
        var save = CoopSaveFile.ReadGame(raw);
        if (!ValidMobileSave(data, save)) return false;
        string path = MobileCheckpointPath(ProfileCheckpointSlot(id));
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp = path + ".restore";
        try
        {
            File.WriteAllText(temp, raw);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
            return true;
        }
        finally { File.Delete(temp); }
    }

    private static SaveData ReadMobileSave(JToken data, string id)
    {
        string slot = ProfileCheckpointSlot(id);
        if (File.Exists(MobileCheckpointPath(slot)))
        {
            var scoped = SaveUtils.Load<SaveData>(slot);
            return ValidMobileSave(data, scoped) ? scoped : null;
        }
        if (!CoopConfig.Current.Profile.OwnsLegacySaves) return null;

        string legacy = CoopPlayerProfile.CheckpointPrefix + id;
        var save = SaveUtils.Load<SaveData>(legacy);
        if (!ValidMobileSave(data, save)) return null;
        try { File.Copy(MobileCheckpointPath(legacy), MobileCheckpointPath(slot)); }
        catch (IOException e) { Log.Error("mobile checkpoint migration: " + e.Message); }
        return save;
    }

    private static bool ValidMobileSave(JToken data, SaveData save) =>
        save?.mapSaveData is { } map && save.currentSceneType == SceneType.OverWorld &&
        save.playerData is { Health: > 0 } && ReadMobilePoint(data, data.Value<int>("seed"), map, map.MapIndex);

    private void RestoreMobileCheckpoint(JToken data)
    {
        string id = data?.Value<string>("checkpoint");
        if (!MobileRoom || RunActive || !Guid.TryParseExact(id, "N", out _))
            return;
        SaveData save;
        try { save = ReadMobileSave(data, id); }
        catch (Exception e)
        {
            Log.Error("mobile checkpoint load: " + e.Message);
            save = null;
        }
        if (save == null)
        {
            CoopUI.Notify("本机联机检查点不存在或已损坏");
            return;
        }
        ResetRunLocal();
        Seed = data.Value<int>("seed");
        MapIndex = save.mapSaveData.MapIndex;
        RunActive = true;
        RunStarting = true;
        ResumeFlow = true;
        CoopUI.LobbyOpen = false;
        CoopUI.ClearVoteLabels();
        SceneDataBridge.Reset();
        SceneDataBridge.saveData = save;
        SceneDataBridge.FirstPlayThisGame = false;
        GameSceneManager.LoadScene("Main", withTransition: false);
        Log.Info("mobile checkpoint restored map=" + MapIndex);
    }
}

[HarmonyPatch(typeof(SaveUtils), "GetFilePath")]
internal static class P_MobileCheckpointSavePath
{
    private static void Prefix(ref string fileName)
    {
        if (fileName == "saveName" && (CoopSaveFile.CaptureSlot ?? CoopSession.MobileSaveSlot) is { } slot)
            fileName = slot;
    }
}

[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.ClearCurrent))]
internal static class P_MobileRoomSoloSave
{
    private static bool Prefix() => !(CoopSession.I.RunActive && !CoopSession.I.IsHost && CoopSession.I.MobileRoom);
}
