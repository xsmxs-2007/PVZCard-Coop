using System;
using System.IO;
using System.Text.Json;
using BepInEx;

namespace PVZCard.Coop.Android;

public sealed class CoopConfig
{
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Enables the Harmony patches that touch the game (turn gate, later shared HP / map).
    /// Turn it off to test the network layer alone without loading IL2CPP interop types.
    /// </summary>
    public bool EnableGameHooks { get; set; } = true;

    /// <summary>Send "ready" as soon as the host welcomes us (the host waits for it before starting).</summary>
    public bool AutoReady { get; set; } = true;

    /// <summary>Host machine address (IPv4, IPv6 literal or hostname). Empty = never connect.</summary>
    public string Host { get; set; } = "";

    public int Port { get; set; } = 47778;

    public string Name { get; set; } = "Android";

    /// <summary>
    /// Empty uses the Windows plugin's current TCP protocol version.
    /// </summary>
    public string Ver { get; set; } = "";

    public string PlayerId { get; set; } = "";

    public bool AutoReconnect { get; set; } = true;
    public bool ConnectOnStartup { get; set; } = true;

    public int ReconnectDelayMs { get; set; } = 5000;

    /// <summary>Extra enemy max HP per additional player (PC default 0.5). Keep equal to the host's config.</summary>
    public float MonsterHpPerPlayer { get; set; } = 0.5f;

    /// <summary>Extra enemy attack per additional player (PC default 0.2). Keep equal to the host's config.</summary>
    public float MonsterAtkPerPlayer { get; set; } = 0.2f;

    /// <summary>Log every shared-hp change, not only kills.</summary>
    public bool VerboseEnemyLog { get; set; } = false;

    /// <summary>
    /// Tag buffered wave enemies as 100000 + wave*100 + col so their hp is shared. Off by default:
    /// the wave counter only matches the host's EnqueueData counter when one wave is buffered at a
    /// time, so the candidate ids are logged first and verified against the host log.
    /// </summary>
    public bool SyncWaveEnemies { get; set; } = false;

    /// <summary>
    /// Use the Windows host's wave cards and shared ids when it advertises mobile wave support.
    /// </summary>
    public bool FollowHostWaves { get; set; } = true;

    /// <summary>
    /// Reconnected while the host is mid-run: rebuild the run locally and jump into the host's
    /// battle. Off by default — the replay goes through the intro/card pick and can leave the guest
    /// stuck, so we only show a notice unless the player opts in.
    /// </summary>
    public bool ResumeAutoLoad { get; set; } = false;
    public bool AutoSave { get; set; } = true;

    /// <summary>First time the co-op window is opened, show the help/intro panel (PC does the same).</summary>
    public bool IntroShown { get; set; } = false;

    /// <summary>
    /// Substring of the TMP font asset name used for the overlay (e.g. "WenQuanYi"). Empty means
    /// "use whatever the game uses on screen right now". Candidates are logged on first build.
    /// </summary>
    public string UiFont { get; set; } = "";

    /// <summary>
    /// Comma separated OS font families to try building a dynamic TMP font from (Android ships
    /// Noto Sans CJK). Empty = only use fonts the game already loaded.
    /// </summary>
    public string UiFontSystem { get; set; } = "";

    /// <summary>Global multiplier for overlay font sizes (A-/A+ buttons write this).</summary>
    public float UiFontScale { get; set; } = 1.0f;

    internal CoopPlayerProfile Profile => CoopPlayerProfile.Get(PlayerId, Name);

    public static string FilePath => Path.Combine(Paths.ConfigPath, "pvzcard.coop.android.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = null,
        PropertyNameCaseInsensitive = true,
    };

    public static CoopConfig LoadOrCreate()
    {
        var path = FilePath;
        if (File.Exists(path))
        {
            var text = File.ReadAllText(path);
            var cfg = JsonSerializer.Deserialize<CoopConfig>(text, JsonOpts) ?? new CoopConfig();
            var hadId = !string.IsNullOrWhiteSpace(cfg.PlayerId);
            cfg.Normalise();
            if (!hadId)
                cfg.Save(); // keep the generated PlayerId across launches
            return cfg;
        }

        var fresh = new CoopConfig();
        fresh.Normalise();
        try
        {
            Directory.CreateDirectory(Paths.ConfigPath);
            File.WriteAllText(path, JsonSerializer.Serialize(fresh, JsonOpts));
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] cannot write default config: {e.Message}");
        }

        return fresh;
    }

    public void Normalise()
    {
        if (string.IsNullOrWhiteSpace(PlayerId))
            PlayerId = Guid.NewGuid().ToString("N").Substring(0, 8);
        if (string.IsNullOrWhiteSpace(Name))
            Name = "Android";
        if (Port <= 0 || Port > 65535)
            Port = 47778;
        if (ReconnectDelayMs < 1000)
            ReconnectDelayMs = 1000;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Paths.ConfigPath);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOpts));
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] cannot save config: {e.Message}");
        }
    }
}
