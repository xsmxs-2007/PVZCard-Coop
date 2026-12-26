using System;
using Game;

namespace PVZCard.Coop.Android;

/// <summary>
/// Overworld helpers: reseed the map from the host's run seed and follow the host's node clicks.
/// Mirrors PC patch P_LoadNewMap + CoopSession.ApplyTravelLocal.
/// </summary>
internal static class CoopMap
{
    internal static bool ApplyingTravel { get; private set; }

    /// <summary>
    /// Map index announced by the last LoadNewMap call. LoadNewMap sets the index before it asks
    /// MapManager to build the board, so InitMap can use the exact index even when
    /// RogueManager.CurrentMapIndex is not updated yet.
    /// </summary>
    internal static int PendingIndex = -1;

    internal static Game.RogueManager? Rogue
    {
        get
        {
            try
            {
                return BaseMonoManager<Game.RogueManager>.Instance;
            }
            catch (Exception e)
            {
                CoopPlugin.Logger.LogWarning($"[coop] RogueManager.Instance unavailable: {e.Message}");
                return null;
            }
        }
    }

    /// <summary>
    /// Re-init the freshly loaded map with the host-derived seed. Called from the
    /// LoadNewMap postfix, i.e. after the game has already built the map from its own seed.
    /// </summary>
    internal static void ReseedMap(Game.RogueManager rogue, int index)
    {
        try
        {
            var seed = CoopSeed.MapSeed(CoopSession.RunSeed, index);
            rogue.Seed = seed;

            var cfg = rogue.currentMapConfig;
            if (cfg == null)
            {
                CoopPlugin.Logger.LogWarning($"[coop] map reseed index={index} seed={seed}: no currentMapConfig");
                return;
            }

            rogue.mapManager.InitMap(seed, cfg._roomConfigs, cfg.FixedPreBossLake);
            Game.RunSeedManager.Init(seed, null);
            CoopPlugin.Logger.LogInfo(
                $"[coop] map reseed index={index} seed={seed} cfg={(string.IsNullOrEmpty(cfg.name) ? "?" : cfg.name)}");
            CoopDiag.Line("reseed", $"index={index} seed={seed} cfg={(string.IsNullOrEmpty(cfg.name) ? "?" : cfg.name)}");
            CoopDiag.Line("cfg",
                $"name={(string.IsNullOrEmpty(cfg.name) ? "?" : cfg.name)} " +
                $"rooms={(cfg._roomConfigs == null ? -1 : cfg._roomConfigs.Count)} " +
                $"fixedPreBoss={cfg.FixedPreBossLake}");

            // Board shape is the cheapest fingerprint to compare against the host's screen when the
            // seeds already match but the layouts still look different (config / room tables differ).
            try
            {
                var map = rogue.mapManager.GetMap();
                var layers = map?.GetLayerList();
                var nodes = 0;
                for (var i = 0; layers != null && i < layers.Count; i++)
                    nodes += layers[i]?.NodeCount ?? 0;
                var mapSeed = map != null ? map.seed : 0;
                CoopPlugin.Logger.LogInfo(
                    $"[coop] map shape layers={layers?.Count ?? -1} nodes={nodes} seed={mapSeed}");
                CoopDiag.Line("map", $"layers={layers?.Count ?? -1} nodes={nodes} seed={mapSeed}");
            }
            catch (Exception shapeError)
            {
                CoopPlugin.Logger.LogWarning($"[coop] map shape log failed: {shapeError.Message}");
            }
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogError($"[coop] map reseed failed: {e}");
        }
    }

    /// <summary>Click the host's node locally: Visit() then OnClick(), exactly like the PC guest.</summary>
    internal static bool ApplyTravel(int layerPos, int nodeIndex)
    {
        try
        {
            var rogue = Rogue;
            if (rogue == null)
            {
                CoopPlugin.Logger.LogWarning($"[coop] travel {layerPos}/{nodeIndex}: no RogueManager yet");
                return false;
            }

            var mm = rogue.mapManager;
            if (mm == null)
            {
                CoopPlugin.Logger.LogWarning($"[coop] travel {layerPos}/{nodeIndex}: no MapManager");
                return false;
            }

            var map = mm.GetMap();
            if (map == null)
            {
                CoopPlugin.Logger.LogWarning($"[coop] travel {layerPos}/{nodeIndex}: no map instance");
                return false;
            }

            var layers = map.GetLayerList();
            if (layers == null || layerPos < 0 || layerPos >= layers.Count)
            {
                CoopPlugin.Logger.LogWarning($"[coop] travel {layerPos}/{nodeIndex}: layer out of range (count={layers?.Count ?? -1})");
                return false;
            }

            var layer = layers[layerPos];
            if (layer == null)
            {
                CoopPlugin.Logger.LogWarning($"[coop] travel {layerPos}/{nodeIndex}: null layer");
                return false;
            }

            var node = layer.GetNodeByNodeIndex(nodeIndex);
            if (node == null)
            {
                CoopPlugin.Logger.LogWarning($"[coop] travel {layerPos}/{nodeIndex}: node not found");
                return false;
            }

            CoopLawnEventBridge.Advance(CoopSession.BattleId, CoopSession.BattleSeed);
            node.Layer.Visit(node);
            ApplyingTravel = true;
            try
            {
                node.OnClick();
            }
            finally
            {
                ApplyingTravel = false;
            }
            if (CoopSession.EventRoute is { } route && route.BattleId == CoopSession.BattleId)
            {
                route.TravelApplied = true;
                route.ApplyResult();
            }
            CoopPlugin.Logger.LogInfo($"[coop] applied travel {layerPos}/{nodeIndex} type={node.nodeType}");
            return true;
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogError($"[coop] apply travel {layerPos}/{nodeIndex} failed: {e}");
            return false;
        }
    }
}
