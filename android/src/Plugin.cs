using System;
using System.Linq;
using System.Text.Json.Nodes;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;

namespace PVZCard.Coop.Android;

/// <summary>
/// BepInEx 6 (IL2CPP) entry point for the PVZCard co-op plugin.
/// Network protocol is byte-for-byte compatible with the PC side (PVZCard.Coop).
/// </summary>
[BepInPlugin(Guid, "PVZCard Coop (Android)", VersionString)]
public sealed class CoopPlugin : BasePlugin
{
    public const string Guid = "pvzcard.coop.android";
    public const string VersionString = "0.12.28";

    internal static ManualLogSource Logger { get; private set; } = null!;

    internal static CoopConfig Settings { get; private set; } = new();

    public override void Load()
    {
        Logger = Log;

        Log.LogInfo($"[coop] plugin {VersionString} loading");
        Log.LogInfo($"[coop] config dir: {Paths.ConfigPath}");
        Log.LogInfo($"[coop] plugin dir: {Paths.PluginPath}");

        CoopConfig config;
        try
        {
            config = CoopConfig.LoadOrCreate();
        }
        catch (Exception e)
        {
            Log.LogError($"[coop] failed to load config: {e}");
            return;
        }

        Log.LogInfo($"[coop] enabled={config.Enabled} host={config.Host}:{config.Port} name={config.Name} ver={config.Ver}");

        Settings = config;
        CoopDiag.NewSession();
        CoopDiag.Line("load", $"host={config.Host}:{config.Port} name={config.Name} hooks={config.EnableGameHooks}");

        if (!config.Enabled)
        {
            Log.LogWarning("[coop] disabled by config, not starting client");
            return;
        }

        if (config.EnableGameHooks)
            TryEnableGameHooks();

        if (!config.ConnectOnStartup)
        {
            Log.LogInfo("[coop] startup join paused after leaving room");
            return;
        }

        var client = new CoopClient(config);
        CoopRuntime.Client = client;
        client.Start();
        Log.LogInfo("[coop] client thread started");
    }

    private void TryEnableGameHooks()
    {
        // Bridge first: even if some patch fails, inbound state/messages still reach the session.
        CoopRuntime.Bridge = new GameBridge();

        var harmony = new Harmony("pvzcard.coop.android");
        var patched = 0;
        var failed = 0;
        var names = new System.Collections.Generic.List<string>();

        foreach (var type in typeof(CoopPlugin).Assembly.GetTypes())
        {
            if (type.GetCustomAttributes(typeof(HarmonyLib.HarmonyPatch), true).Length == 0)
                continue;

            try
            {
                harmony.PatchAll(type);
                patched++;
                names.Add(type.Name);
            }
            catch (Exception e)
            {
                failed++;
                Log.LogError($"[coop] patch {type.Name} failed: {e.Message}");
            }
        }

        try
        {
            Log.LogInfo($"[coop] game hooks: {patched} patch classes applied, {failed} failed, " +
                        $"{harmony.GetPatchedMethods().Count()} methods patched");
            Log.LogInfo($"[coop] patch classes: {string.Join(", ", names)}");
        }
        catch
        {
            // diagnostics only
        }

        StartTicker();
    }

    /// <summary>
    /// Stop the current client thread and start a new one with the (possibly just edited)
    /// host/port. Called by the overlay's connect button and the host input field.
    /// </summary>
    internal static void RestartClient()
    {
        var previous = CoopRuntime.Client;
        if (previous?.UsesP2p == true && CoopSession.RunActive)
        {
            CoopP2p.RetryChannel();
            return;
        }
        CoopP2p.Reset();
        previous?.Stop();

        var cfg = Settings;
        cfg.Normalise();
        var client = new CoopClient(cfg, previous);
        CoopRuntime.Client = client;
        client.Start();

        Logger.LogInfo($"[coop] client restarted -> {cfg.Host}:{cfg.Port}");
    }

    internal static void AttachP2p(System.IO.Stream stream)
    {
        var previous = CoopRuntime.Client;
        previous?.Stop();
        CoopRuntime.ClearReconnectDelay();
        CoopRuntime.Client = new CoopClient(Settings, previous, stream);
        CoopRuntime.Client.Start();
    }

    internal static void DisconnectClient()
    {
        var host = CoopRuntime.Host;
        CoopRuntime.Host = null;
        host?.Dispose();
        var client = CoopRuntime.Client;
        CoopRuntime.Client = null;
        bool notifiedHost = client?.StopAfterLeave(client.UsesP2p ? CoopP2p.DetachClient() : null) == true;
        CoopP2p.Reset(drainHosted: host != null);
        CoopRuntime.ClearReconnectDelay();
        Settings.ConnectOnStartup = false;
        Settings.Save();
        Logger.LogInfo($"[coop] left room, notified host={notifiedHost}");
    }

    internal static bool OpenHost()
    {
        if (CoopRuntime.IsConnected || CoopSession.RunActive || CoopRuntime.Bridge == null)
            return false;
        try
        {
            var host = new CoopHost(Settings);
            CoopRuntime.Client?.Stop();
            CoopRuntime.Client = null;
            CoopP2p.Reset();
            CoopRuntime.ClearReconnectDelay();
            CoopRuntime.Host = host;
            Settings.ConnectOnStartup = false;
            Settings.Save();
            host.Open();
            return true;
        }
        catch (Exception e)
        {
            CoopRuntime.Host?.Dispose();
            CoopRuntime.Host = null;
            Logger.LogWarning($"[coop] could not open room: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Injected MonoBehaviour that drains the main-thread queue every frame. Needed because
    /// startRun / travel arrive while no BattleManager is updating (menu, overworld map).
    /// </summary>
    private void StartTicker()
    {
        try
        {
            ClassInjector.RegisterTypeInIl2Cpp<CoopTicker>();
            var go = new UnityEngine.GameObject("PVZCardCoopTicker");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<CoopTicker>();
            CoopSession.TickerActive = true;
            Log.LogInfo("[coop] per-frame ticker created");
        }
        catch (Exception e)
        {
            CoopSession.TickerActive = false;
            Log.LogWarning($"[coop] ticker failed (queue drains only in battle): {e}");
        }
    }
}
