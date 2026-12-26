#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
#if PVZCOOP_ANDROID
using System.Text.Json;
#else
using Newtonsoft.Json;
#endif

namespace PVZCard.Coop;

internal sealed class CoopPlayerProfile
{
    private sealed class Catalog
    {
        public Catalog() { }
        public string ActiveId { get; set; } = "";
        public string LegacyOwnerId { get; set; } = "";
        public List<CoopPlayerProfile> Profiles { get; set; } = new();
    }

    internal const string CheckpointPrefix = "saveName.coop.checkpoint.";
    private const string CodePrefix = "PVZPROFILE1.";
    private const int MaxAliases = 24;
    private static Catalog? catalog;
    private static string FilePath => Path.Combine(Application.persistentDataPath, "coop-player-profile.json");
    private static string CatalogPath => Path.ChangeExtension(FilePath, null) + "s.json";

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string[] Aliases { get; set; } = Array.Empty<string>();

    internal string CheckpointSlot(string checkpoint) => CheckpointPrefix + Id + "." + checkpoint;
    internal string ShortId => Id.Substring(0, 8);
    internal bool OwnsLegacySaves => catalog?.LegacyOwnerId == Id;
    internal bool CanClaimLegacyName => OwnsLegacySaves || Aliases.Length != 0;
    internal string CompatibilityId(string legacy) => Aliases.Contains(Key(legacy)) ? Key(legacy) : Id;

    internal static string Uuid(string? value) =>
        Guid.TryParseExact(value, "N", out var uuid) && uuid != Guid.Empty ? uuid.ToString("N") : "";

    internal static string Key(string? value)
    {
        if (value?.Length == 8 && value.All(Uri.IsHexDigit)) return value.ToLowerInvariant();
        return Uuid(value);
    }

    internal static string[] Keys(params string[]?[] groups) =>
        groups.OfType<string[]>().SelectMany(group => group).Select(Key)
            .Where(key => key.Length != 0).Distinct(StringComparer.Ordinal).Take(MaxAliases + 2).ToArray();

    internal static CoopPlayerProfile Get(string legacy, string name)
    {
        if (catalog == null)
        {
            catalog = Read<Catalog>(CatalogPath);
            if (catalog?.Profiles == null || catalog.Profiles.Count == 0 ||
                catalog.Profiles.Any(profile => !Valid(profile)) ||
                catalog.Profiles.Select(profile => profile.Id).Distinct().Count() != catalog.Profiles.Count)
            {
                var original = Read<CoopPlayerProfile>(FilePath);
                if (!Valid(original))
                {
                    string displayName = new string((name ?? "").Trim().Where(ch => !char.IsControl(ch)).Take(16).ToArray());
                    original = NewProfile(string.IsNullOrWhiteSpace(displayName) ? "玩家" : displayName);
                }
                catalog = new Catalog
                {
                    ActiveId = original!.Id,
                    LegacyOwnerId = original.Id,
                    Profiles = new List<CoopPlayerProfile> { original }
                };
                AddLegacyIdentity(legacy);
                Persist();
            }
            else if (AddLegacyIdentity(legacy))
                Persist();
        }
        return catalog.Profiles.Find(profile => profile.Id == catalog.ActiveId) ?? catalog.Profiles[0];
    }

    private static bool AddLegacyIdentity(string legacy)
    {
        string key = Key(legacy);
        if (key.Length == 0 || catalog == null ||
            catalog.Profiles.Any(profile => profile.Id == key || profile.Aliases.Contains(key))) return false;
        var original = catalog.Profiles.Find(profile => profile.Id == catalog.LegacyOwnerId);
        if (original == null) return false;
        original.Aliases = Keys(original.Aliases, new[] { key }).TakeLast(MaxAliases).ToArray();
        return true;
    }

    internal static IReadOnlyList<CoopPlayerProfile> List(string legacy, string name)
    {
        Get(legacy, name);
        return catalog!.Profiles;
    }

    internal static bool ValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name!.Length <= 16 && !name.Any(char.IsControl);

    private static CoopPlayerProfile NewProfile(string name) =>
        new() { Id = Guid.NewGuid().ToString("N"), Name = name };

    internal static CoopPlayerProfile? Create(string name, string legacy, string previousName)
    {
        Get(legacy, previousName);
        if (!ValidName(name)) return null;
        return AddAndActivate(NewProfile(name.Trim()));
    }

    internal static CoopPlayerProfile? Select(string id)
    {
        var profile = catalog?.Profiles.Find(entry => entry.Id == id);
        if (profile == null) return null;
        if (catalog!.ActiveId == profile.Id) return profile;

        string previousId = catalog.ActiveId;
        catalog.ActiveId = profile.Id;
        if (Persist()) return profile;
        catalog.ActiveId = previousId;
        return null;
    }

    private static CoopPlayerProfile? AddAndActivate(CoopPlayerProfile profile)
    {
        var existing = catalog!.Profiles.Find(entry => entry.Id == profile.Id);
        if (existing != null) return Select(existing.Id);
        if (catalog.Profiles.Any(entry => entry.Aliases.Contains(profile.Id))) return null;

        // An imported profile may carry legacy IDs already owned by another local profile.
        var taken = new HashSet<string>(catalog.Profiles.SelectMany(entry => entry.Aliases.Append(entry.Id)));
        profile.Aliases = profile.Aliases.Where(alias => !taken.Contains(alias)).ToArray();
        catalog.Profiles.Add(profile);
        if (Select(profile.Id) != null) return profile;
        catalog.Profiles.Remove(profile);
        return null;
    }

    internal bool Rename(string name)
    {
        name = name.Trim();
        if (!ValidName(name)) return false;
        if (Name == name) return true;
        string previous = Name;
        Name = name;
        if (Persist()) return true;
        Name = previous;
        return false;
    }

    internal string Export() => CodePrefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(Encode(this)));

    internal static CoopPlayerProfile? Import(string code, string legacy, string name)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 4096) return null;
        code = code.Trim();
        if (!code.StartsWith(CodePrefix, StringComparison.Ordinal)) return null;
        try
        {
            var profile = Decode<CoopPlayerProfile>(Encoding.UTF8.GetString(Convert.FromBase64String(code.Substring(CodePrefix.Length))));
            if (!Valid(profile)) return null;
            Get(legacy, name);
            return AddAndActivate(profile!);
        }
        catch (Exception e) { Debug.LogWarning("[coop] player profile import failed: " + e.Message); }
        return null;
    }

    private static bool Valid(CoopPlayerProfile? profile) =>
        profile != null && !string.IsNullOrEmpty(profile.Id) && Uuid(profile.Id) == profile.Id && ValidName(profile.Name) &&
        profile.Aliases != null && profile.Aliases.Length <= MaxAliases &&
        profile.Aliases.All(alias => Key(alias) == alias && alias.Length != 0);

    private static T? Read<T>(string path) where T : class
    {
        try { return File.Exists(path) ? Decode<T>(File.ReadAllText(path)) : null; }
        catch (Exception e)
        {
            Debug.LogWarning("[coop] player profile read failed: " + e.Message);
            return null;
        }
    }

    private static bool Persist()
    {
        try
        {
            string path = CatalogPath;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            string temp = path + ".tmp";
            try
            {
                File.WriteAllText(temp, Encode(catalog));
#if PVZCOOP_ANDROID
                File.Move(temp, path, true);
#else
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
#endif
                return true;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        catch (Exception e) { Debug.LogWarning("[coop] player profile write failed: " + e.Message); }
        return false;
    }

    private static string Encode<T>(T value) =>
#if PVZCOOP_ANDROID
        JsonSerializer.Serialize(value);
    private static T? Decode<T>(string json) where T : class => JsonSerializer.Deserialize<T>(json);
#else
        JsonConvert.SerializeObject(value);
    private static T? Decode<T>(string json) where T : class => JsonConvert.DeserializeObject<T>(json);
#endif
}
