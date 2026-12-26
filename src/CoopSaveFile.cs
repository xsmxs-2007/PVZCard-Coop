using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace PVZCard.Coop;

public static class CoopSaveFile
{
    internal const int MaxNameLength = 32;
    private const string LegacySlot = "legacy";
    private static readonly System.Reflection.FieldInfo SaveSettings = AccessTools.Field(typeof(SaveUtils), "JsonSettings");
    private static string DirectoryPath => Path.Combine(Application.persistentDataPath, "CoopSaves");
    private static string LegacyPath => Path.Combine(Application.persistentDataPath, "coop_save.json");
    internal static string CaptureSlot { get; private set; }

    internal sealed class Slot
    {
        internal string Id, Name, SavedAt;
    }

    internal static string NormalizeName(string name) => name?.Trim() ?? "";

    internal static bool ValidName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= MaxNameLength && !name.Any(char.IsControl);

    private static bool ValidId(string id) => id == LegacySlot || Guid.TryParseExact(id, "N", out _);

    private static string SlotPath(string id) => Path.Combine(DirectoryPath, id + ".json");

    internal static List<Slot> ListSlots()
    {
        var slots = new List<Slot>();
        try
        {
            if (Directory.Exists(DirectoryPath))
            {
                foreach (string path in Directory.EnumerateFiles(DirectoryPath, "*.json"))
                {
                    string id = Path.GetFileNameWithoutExtension(path);
                    if (!ValidId(id)) continue;
                    AddSlot(slots, ReadFile(path), id);
                }
            }
            if (!slots.Any(slot => slot.Id == LegacySlot))
                AddSlot(slots, ReadLegacy(), LegacySlot);
        }
        catch (Exception ex) { Log.Error("list coop saves: " + ex.Message); }
        return slots.OrderByDescending(slot => slot.SavedAt, StringComparer.Ordinal)
            .ThenBy(slot => slot.Name, StringComparer.Ordinal).ToList();
    }

    private static void AddSlot(List<Slot> slots, CoopSave save, string id)
    {
        if (CanRead(save))
            slots.Add(new Slot { Id = id, Name = save.name, SavedAt = save.savedAt });
    }

    internal static CoopSave Read(string id)
    {
        if (!ValidId(id)) return null;
        var save = ReadFile(SlotPath(id)) ?? (id == LegacySlot ? ReadLegacy() : null);
        if (!CanRead(save)) return null;
        save.slotId = id;
        return save;
    }

    private static bool CanRead(CoopSave save)
    {
        if (save == null || string.IsNullOrWhiteSpace(save.gameJson)) return false;
        var owner = save.PlayerRecords.FirstOrDefault(player => player.host);
        if (owner == null) return false;
        var profile = CoopConfig.Current.Profile;
        if (string.IsNullOrEmpty(owner.profileId) && (owner.profileAliases?.Length ?? 0) == 0)
            return profile.OwnsLegacySaves;
        var keys = CoopPlayerProfile.Keys(new[] { profile.Id }, profile.Aliases);
        return keys.Contains(owner.profileId) || owner.profileAliases?.Any(keys.Contains) == true;
    }

    private static CoopSave ReadLegacy()
    {
        var save = ReadFile(LegacyPath);
        string native = NativePath("saveName");
        if (save == null || !File.Exists(native)) return null;
        try
        {
            save.slotId = LegacySlot;
            save.name = "旧联机存档";
            save.gameJson = File.ReadAllText(native);
            var data = ReadGame(save.gameJson);
            return Matches(save, data) ? save : null;
        }
        catch (Exception ex)
        {
            Log.Error("read legacy coop save: " + ex.Message);
            return null;
        }
    }

    private static CoopSave ReadFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var save = JsonConvert.DeserializeObject<CoopSave>(File.ReadAllText(path));
            if (save?.playersByUuid != null)
                foreach (var pair in save.playersByUuid)
                {
                    if (CoopPlayerProfile.Uuid(pair.Key) != pair.Key || pair.Value == null) return null;
                    pair.Value.profileId = pair.Key;
                }
            return save;
        }
        catch (Exception ex)
        {
            Log.Error("read coop save: " + ex.Message);
            return null;
        }
    }

    private static JsonSerializerSettings NativeSettings => (JsonSerializerSettings)SaveSettings.GetValue(null);
    internal static SaveData ReadGame(string json) => JsonConvert.DeserializeObject<SaveData>(json, NativeSettings);
    internal static string WritePlayer(PlayerData data) => JsonConvert.SerializeObject(data, NativeSettings);
    internal static PlayerData ReadPlayer(string json) => JsonConvert.DeserializeObject<PlayerData>(json, NativeSettings);
    internal static bool Matches(CoopSave save, SaveData data) =>
        data?.playerData != null && data.mapSaveData is { } map && map.MapIndex == save.mapIndex &&
        map.seed == CoopSeed.MapSeed(save.seed, save.mapIndex);

    private static string NativePath(string slot) => Path.Combine(Application.persistentDataPath, "Saves", slot + ".json");

    internal static string Capture(RogueManager rogue)
    {
        var manager = BaseMonoManager<SaveManager>.Instance;
        if (manager == null) throw new InvalidOperationException("游戏存档模块尚未就绪");
        CaptureSlot = "coop.capture." + Guid.NewGuid().ToString("N");
        string path = NativePath(CaptureSlot);
        try
        {
            manager.SaveCurrent(rogue, SceneType.OverWorld);
            if (!File.Exists(path)) throw new IOException("本体未生成联机检查点");
            return File.ReadAllText(path);
        }
        finally
        {
            CaptureSlot = null;
            if (File.Exists(path)) File.Delete(path);
        }
    }

    public static void Write(CoopSave save)
    {
        if (!ValidId(save.slotId)) throw new ArgumentException("存档编号无效");
        if (!Matches(save, ReadGame(save.gameJson))) throw new InvalidDataException("联机进度与游戏检查点不一致");
        Directory.CreateDirectory(DirectoryPath);
        string path = SlotPath(save.slotId);
        string temp = path + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonConvert.SerializeObject(save, Formatting.Indented));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}

[HarmonyPatch(typeof(NPCDialogManager), "SaveDefineList")]
internal static class P_NamedCaptureDialogSave
{
    private static bool Prefix() => CoopSaveFile.CaptureSlot == null;
}
