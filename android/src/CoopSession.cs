using System;
using System.Text.Json.Nodes;
using Game.Scene.Battle;

namespace PVZCard.Coop.Android;

/// <summary>
/// Guest-side session state, mirroring the PC patch (PVZCard.Coop.CoopSession) where it matters
/// for joining a host's run: ready handshake, startRun seed, travel/battle ids and the turn gate.
/// </summary>
internal static class CoopSession
{
    private static bool _waitingExecute;
    private static bool _turnCancelPending;
    private static bool _hostCanCancelTurn;
    private static bool _travelPending;
    private static float _nextTravelRetry;
    private static bool _pendingRunLoad;
    private static bool _returningToMenu;
    private static bool _menuLoadRequested;
    private static float _runLoadAt;
    private static float _runLoadLogged;
    private static int _lastInitBattle = -1;
    private static bool _battleEntrySent;
    private static int _lastTravelSerial = -1;
    private static CardFamilySO? _familyCache;
    internal static int BattleSpawnCounter { get; set; }
    private static int _pendingExecuteBattleId;
    private static int _executeThroughTurn = -1;
    private static float _waitingSince;
    internal static bool Executing { get; private set; }
    private static float _executeDeferredSince;
    private static bool _resyncRequestedForBattle;
    private static float _lastDeferLog;
    private static bool _loggedFirstProbe;
    private static float _lastSanPoll = -10f;
    private static long _lastDamageSent = -1;
    private static float _nextDamagePoll;
    private static int _lastSan = int.MinValue;
    private static int _lastMaxSan = int.MinValue;
    private static int _lastMoney = int.MinValue;
    private static float _lastScenePoll = -10f;
    private static int _lastScene = -1;
    private static bool _lastBusy;
    private static bool _lastEventOpen;
    private static bool _sceneSent;
    private static int _wonBattle = -1;
    private static int _deadBattle = -1;
    private static int _pendingAllWonBattle;
    private static bool _winReleased;
    private static float _nextWaveWinCheck;
    private static int _lastWaveTurnSent = -1;
    private const string DeathInputHandle = "PVZCardCoopDead";
    private static bool _deathInputHeld;
    private static bool _revivePending;
    private static JsonNode? _pendingResync;
    private static float _allWonRetryAt = -1f;
    private static float _nextMapCheck;
    private static int _mapTries;
    private static int _mapTriedIndex = -1;

    /// <summary>We won this battle (either by clearing it or by the host's allWon).</summary>
    internal static bool LocalWon { get; private set; }

    /// <summary>We died this battle; the host excludes us from the turn quorum.</summary>
    internal static bool LocalDead { get; private set; }

    internal static int BattleId { get; private set; }
    internal static int BattleSeed { get; private set; }

    /// <summary>
    /// True while the host is authoritative for the battle RNG stream: PC's P_NextSeed replaces
    /// RunSeedManager.NextSeed("battle_spawn") with CoopSeed.StreamSeed(CurrentBattleSeed, counter++),
    /// which makes both sides spawn the exact same enemy waves from the same seed.
    /// </summary>
    internal static bool ShouldStreamBattleSeed =>
        RunActive && InBattle && BattleId > 0 && BattleSeed != 0 && CoopRuntime.IsConnected;

    internal static int NextBattleStreamSeed() => CoopSeed.StreamSeed(BattleSeed, BattleSpawnCounter++);

    /// <summary>
    /// BattleConfig name the host picked for the next battle (travel.config). The guest must use the
    /// exact same config or the two boards field different enemies; PC enforces this in
    /// P_GetNextBattleConfig by returning ConfigLoader.GetBattleConfig(name).
    /// </summary>
    internal static string PendingBattleConfig = "";

    /// <summary>Lua event id the host landed on (travel.event); forced through DebugDisplayEventById.</summary>
    internal static string PendingEventId = "";
    internal static VanillaEventRoute? EventRoute;

    internal static bool? PendingEventToStore;

    internal static string LastBattleConfig = "";
    internal static int LocalTurn { get; private set; }
    internal static int RunSeed { get; private set; }
    internal static int MapIndex { get; private set; } = -1;
    internal static int LastLayer { get; private set; } = -1;
    internal static int LastNode { get; private set; } = -1;
    internal static bool InBattle { get; private set; }

    /// <summary>Players the host reported (welcome/players); drives the enemy hp/atk scaling.</summary>
    internal static int PlayerCount { get; private set; } = 1;

    /// <summary>The host has started its run: our local map must now be regenerated from its seed.</summary>
    internal static bool RunActive { get; private set; }
    internal static bool ProtectSoloSave => RunActive || _returningToMenu;

    /// <summary>True once the injected CoopTicker is alive; BattleManager.Update only ticks as a fallback.</summary>
    internal static bool TickerActive { get; set; }

    /// <summary>We sent turnReady for this battle and are waiting for the host's turnExecute.</summary>
    internal static bool WaitingExecute => _waitingExecute;
    internal static bool CanCancelReady => _hostCanCancelTurn && CoopRuntime.IsConnected && InBattle &&
        SyncTurn && _waitingExecute && !_turnCancelPending && _pendingExecuteBattleId == 0 && !LocalDead && !LocalWon;
    internal static bool HostWaves { get; private set; }
    internal static bool HostedOnAndroid { get; private set; }
    internal static bool HostPirateSync { get; private set; }
    internal static bool SyncHp { get; private set; } = true;
    internal static bool SyncBuffs { get; private set; } = true;
    internal static bool SyncTurn { get; private set; } = true;
    internal static bool ShowPanels { get; private set; } = true;
    internal static bool ShowDamage { get; private set; } = true;
    private static readonly System.Collections.Generic.HashSet<string> TurnReadyPlayers = new();
    private static int _readyBattle = -1, _readyTurn = -1;

    internal static bool PlayerReadyForTurn(string id) => id == CoopRoster.SelfId ? _waitingExecute :
        _readyBattle == BattleId && _readyTurn == LocalTurn && TurnReadyPlayers.Contains(id);
    internal static bool SkipBattleDialogue { get; private set; }
    internal static bool LeakLocal { get; private set; } = true;

    // ---------------------------------------------------------------- inbound

    internal static void OnWelcome(JsonNode? data)
    {
        var room = data?["room"]?.GetValue<string>() ?? "?";
        CoopPlugin.Logger.LogInfo($"[coop] welcomed to room '{room}'");
        CoopDiag.Line("welcome", $"room={room} self={CoopRoster.SelfId} players={PlayerCount} hostVer={data?["ver"]?.GetValue<string>() ?? "(none)"}");

        UpdatePlayerCount(data?["players"] as JsonArray);
        HostWaves = data?["mobileWaves"]?.GetValue<bool>() == true;
        HostedOnAndroid = data?["androidHost"]?.GetValue<bool>() == true;
        HostPirateSync = data?["pirateSync"]?.GetValue<bool>() == true;
        _hostCanCancelTurn = data?["canCancelTurn"]?.GetValue<bool>() == true;
        _turnCancelPending = false;
        _sceneSent = false;
        _lastSan = int.MinValue;
        _lastDamageSent = -1;
        EnemySync.DiscardPredictions();

        if (data?["rejoining"]?.GetValue<bool>() == true)
            return;

        CoopBattleSpeed.ClearRoom();
        SkipBattleDialogue = false;
        ShowDamage = true;
        ShowPanels = true;
        if (!HostedOnAndroid && CoopPlugin.Settings.FollowHostWaves && !HostWaves)
            CoopUi.ShowNotice("房主未启用手机波次同步，建议安装 Windows 联机插件 2.6.3", 8f);
        if (CoopRuntime.Host != null || !CoopPlugin.Settings.AutoReady)
            return;

        var ok = CoopRuntime.Send("ready", new JsonObject { ["ready"] = true });
        CoopPlugin.Logger.LogInfo($"[coop] auto-ready sent={ok}");
    }

    /// <summary>The host broadcasts the player list on joins/leaves; keep the scaling factor in sync.</summary>
    internal static void OnPlayers(JsonNode? data)
    {
        var list = data?["players"] as JsonArray ?? data as JsonArray;
        if (UpdatePlayerCount(list) && CoopPlugin.Logger != null)
            CoopPlugin.Logger.LogInfo($"[coop] player count -> {PlayerCount} (enemy hp x{1f + CoopPlugin.Settings.MonsterHpPerPlayer * (PlayerCount - 1):F2})");
    }

    /// <summary>
    /// room.hpScale / room.atkScale are the host's authoritative per-player monster increments
    /// (lobby sliders). Adopting them keeps MaxHealth identical on both sides; if they differ,
    /// enemyHp values get clamped to a different MaxHealth and the health bars drift apart.
    /// </summary>
    internal static void ApplyRoomScales(JsonNode? data)
    {
        try
        {
            if (data?["cfg"] is JsonObject cfg)
            {
                CoopBattleSpeed.ApplyRoom(cfg);
                TeamPlay.Rules = cfg["teamRules"]?.GetValue<int>() ?? 0;
                SyncHp = cfg["hp"]?.GetValue<bool>() ?? SyncHp;
                SyncBuffs = cfg["buffs"]?.GetValue<bool>() ?? SyncBuffs;
                SyncTurn = cfg["turn"]?.GetValue<bool>() ?? SyncTurn;
                ShowDamage = cfg["dmg"]?.GetValue<bool>() ?? ShowDamage;
                ShowPanels = cfg["panels"]?.GetValue<bool>() ?? ShowPanels;
                SkipBattleDialogue = cfg["nodialog"]?.GetValue<bool>() ?? SkipBattleDialogue;
                LeakLocal = cfg["leak"]?.GetValue<bool>() ?? LeakLocal;
            }
            var hp = data?["hpScale"]?.GetValue<float>();
            var atk = data?["atkScale"]?.GetValue<float>();
            var changed = false;

            if (hp.HasValue)
            {
                var v = Math.Clamp(hp.Value, 0f, 2f);
                if (Math.Abs(v - CoopPlugin.Settings.MonsterHpPerPlayer) > 0.001f)
                {
                    CoopPlugin.Settings.MonsterHpPerPlayer = v;
                    changed = true;
                }
            }

            if (atk.HasValue)
            {
                var v = Math.Clamp(atk.Value, 0f, 1f);
                if (Math.Abs(v - CoopPlugin.Settings.MonsterAtkPerPlayer) > 0.001f)
                {
                    CoopPlugin.Settings.MonsterAtkPerPlayer = v;
                    changed = true;
                }
            }

            if (changed)
                CoopPlugin.Logger.LogInfo(
                    $"[coop] host monster scale hp={CoopPlugin.Settings.MonsterHpPerPlayer:F2} atk={CoopPlugin.Settings.MonsterAtkPerPlayer:F2} players={PlayerCount}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] room scale parse failed: {e.Message}");
        }
    }

    private static bool UpdatePlayerCount(JsonArray? players)
    {
        if (players == null || players.Count <= 0)
            return false;

        int count = Math.Max(1, players.Count);
        if (count == PlayerCount)
            return false;

        PlayerCount = count;
        return true;
    }

    private static string?[]? _desktopSaveParts;

    internal static void OnDesktopSavePart(JsonNode? payload)
    {
        if (payload is not JsonObject data || RunActive) return;
        int seq = CoopHost.Read(data, "seq", -1);
        int total = CoopHost.Read(data, "total", 0);
        if (total <= 0 || total > (CoopCheckpointBackup.MaxNativeBytes + 11999) / 12000 || seq < 0 || seq >= total) return;
        string part = CoopHost.Read(data, "data", "");
        if (part.Length > 12000) return;
        if (seq == 0) _desktopSaveParts = new string?[total];
        if (_desktopSaveParts?.Length == total) _desktopSaveParts[seq] = part;
    }

    internal static void OnStartRun(JsonNode? data)
    {
        EventRoute = null;
        TeamPlay.Reset();
        try
        {
            var seed = data?["seed"]?.GetValue<int>() ?? 0;
            var mapIndex = data?["mapIndex"]?.GetValue<int>() ?? -1;
            var resume = data?["resume"]?.GetValue<bool>() ?? false;
            SaveData? checkpoint = null;
            if (resume)
            {
                if (data is JsonObject restore && restore["checkpoint"] != null)
                    checkpoint = CoopCheckpoint.TakeRestore(restore);
                else if (_desktopSaveParts is { } parts && System.Array.TrueForAll(parts, part => part != null) &&
                    data?["players"] is JsonArray seats)
                {
                    foreach (var seat in seats)
                    {
                        if (seat?["id"]?.GetValue<string>() != CoopRoster.SelfId) continue;
                        checkpoint = CoopCheckpoint.RestoreDesktop(string.Concat(parts), seat["playerJson"]?.GetValue<string>(), seed, mapIndex);
                        break;
                    }
                }
                _desktopSaveParts = null;
                if (checkpoint == null)
                {
                    CoopUi.ShowNotice("本机缺少对应的联机检查点，无法续玩", 8f);
                    return;
                }
            }

            CoopUi.ReleaseOverlayInput();
            CoopPaint.Reset();
            OnMainMenuAwake();
            if (seed != 0)
                RunSeed = seed;
            if (mapIndex >= 0)
                MapIndex = mapIndex;

            RunActive = seed != 0;
            CoopLawnEventBridge.Reset();
            BattleId = BattleSeed = 0;
            LastLayer = LastNode = _lastInitBattle = -1;
            _lastTravelSerial = -1;
            InBattle = false;
            ReleaseDeathInput();
            _revivePending = false;
            _pendingRunLoad = _travelPending = false;
            WaveSpawn.PrepareBattle();
            EnemySync.Clear("new run");
            CoopPlugin.Logger.LogInfo($"[coop] startRun seed={RunSeed} mapIndex={MapIndex} resume={resume} runActive={RunActive}");
            CoopDiag.Line("startRun", $"seed={RunSeed} mapIndex={MapIndex} resume={resume} active={RunActive}");

            var rogue = seed != 0 ? CoopMap.Rogue : null;
            if (rogue != null && rogue.mapManager?.GetMap() != null)
            {
                CoopPlugin.Logger.LogWarning(
                    $"[coop] a run is already in progress locally (mapIndex={rogue.CurrentMapIndex}); " +
                    "the board was generated before the seed arrived - restart the run from the menu to sync with the host");
                return;
            }

            if (RunActive)
                StartLocalRun(checkpoint);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] startRun parse failed: {e.Message}");
        }
    }

    /// <summary>
    /// Host rejection / broadcast notice. PC sends notice{text} right before closing the peer for
    /// "version mismatch", "room full" and "run already started" — without this the user only sees
    /// the connection drop with no reason.
    /// </summary>
    internal static void OnNotice(JsonNode? data)
    {
        try
        {
            var text = data?["text"]?.GetValue<string>();
            if (string.IsNullOrEmpty(text))
                text = data?.ToJsonString() ?? "(empty notice)";

            CoopPlugin.Logger.LogWarning($"[coop] host notice: {text}");
            CoopDiag.Line("notice", text);
            CoopUi.ShowNotice("房主：" + text, 10f);
            CoopRuntime.DelayReconnect(20);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] notice parse failed: {e.Message}");
        }
    }

    /// <summary>
    /// PC resume: sent to a guest that reconnects mid-run. It carries the host's seed and the current
    /// map position, so the guest does not sit in the lobby while the host is already on the map or
    /// inside a battle.
    /// </summary>
    internal static void OnResume(JsonNode? data)
    {
        try
        {
            var seed = data?["seed"]?.GetValue<int>() ?? 0;
            var mapIndex = data?["mapIndex"]?.GetValue<int>() ?? -1;
            var layer = data?["layer"]?.GetValue<int>() ?? -1;
            var node = data?["node"]?.GetValue<int>() ?? -1;
            var battleId = data?["battleId"]?.GetValue<int>() ?? 0;
            var battleSeed = data?["battleSeed"]?.GetValue<int>() ?? 0;
            var travelSerial = data?["travelSerial"]?.GetValue<int>() ?? -1;

            if (RunActive && seed == RunSeed)
                TeamPlay.ResumeExchange(data?["completedTrade"]?.GetValue<string>());
            bool sameTravel = travelSerial >= 0 ? travelSerial == _lastTravelSerial :
                mapIndex == MapIndex && layer == LastLayer && node == LastNode && battleId == BattleId;
            if (RunActive && seed == RunSeed && sameTravel)
            {
                CoopLawnEventBridge.Restore(data?["event"]?.GetValue<string>(), battleId, battleSeed);
                CoopPlugin.Logger.LogInfo($"[coop] resumed existing run battle={BattleId} turn={LocalTurn}");
                return;
            }

            if (seed != 0)
            {
                RunSeed = seed;
                RunActive = true;
            }

            if (mapIndex >= 0)
                MapIndex = mapIndex;
            BattleId = battleId;
            BattleSeed = battleSeed;

            CoopPlugin.Logger.LogInfo(
                $"[coop] resume seed={RunSeed} mapIndex={MapIndex} layer={layer} node={node} " +
                $"battle={BattleId} battleSeed={BattleSeed} runActive={RunActive}");

            if (!RunActive || layer < 0 || node < 0)
                return;

            var rogue = CoopMap.Rogue;
            var hasMap = rogue != null && rogue.mapManager?.GetMap() != null;
            if (!hasMap)
            {
                if (!CoopPlugin.Settings.ResumeAutoLoad)
                {
                    // Rebuilding a run from a resume is fragile (fresh boot -> Main scene -> card
                    // select), so by default we do not hijack the menu: tell the player instead.
                    CoopPlugin.Logger.LogWarning("[coop] resume: host is mid-run and ResumeAutoLoad is off");
                    CoopUi.ShowNotice("房主正在进行一局，请让房主结束本局后再开始", 8f);
                    RunActive = false;
                    return;
                }

                // Reconnected before our own run existed (fresh app start): wait until the main menu
                // is alive before loading the run — LoadScene while the boot scene is still up, or
                // with a null card family, crashes natively.
                CoopPlugin.Logger.LogInfo("[coop] resume before the run exists locally - will load the run once the menu is ready");
                _pendingRunLoad = true;
                _runLoadAt = UnityEngine.Time.realtimeSinceStartup + 1f;
                _runLoadLogged = 0f;
            }

            OnTravel(data);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] resume parse failed: {e.Message}");
        }
    }

    /// <summary>Guest mirror of PC StartLocalRun: reset scene data and load the "Main" scene.</summary>
    private static void StartLocalRun(SaveData? checkpoint = null)
    {
        try
        {
            var menu = UnityEngine.Object.FindFirstObjectByType<MainMenuPanel>();
            if (menu != null && menu.familySO != null)
                _familyCache = menu.familySO;

            SceneDataBridge.Reset();
            if (checkpoint == null)
                SceneDataBridge.cardFamilySO = menu != null && menu.familySO != null ? menu.familySO : _familyCache;
            SceneDataBridge.saveData = checkpoint;
            SceneDataBridge.FirstPlayThisGame = false;

            try
            {
                SaveManager.ClearCurrent();
            }
            catch (Exception ex)
            {
                CoopPlugin.Logger.LogWarning($"[coop] clear current save failed: {ex.Message}");
            }

            GameSceneManager.LoadScene("Main", checkpoint == null);
            CoopPlugin.Logger.LogInfo(
                $"[coop] loading run, family={(SceneDataBridge.cardFamilySO != null ? SceneDataBridge.cardFamilySO.name : "default")}" +
                (menu == null ? " (cached)" : ""));
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogError($"[coop] start local run failed: {e}");
            RunActive = false;
        }
    }

    internal static void OnTravel(JsonNode? data)
    {
        try
        {
            var layer = data?["layer"]?.GetValue<int>() ?? -1;
            var node = data?["node"]?.GetValue<int>() ?? -1;
            var battleId = data?["battleId"]?.GetValue<int>() ?? 0;
            var battleSeed = data?["battleSeed"]?.GetValue<int>() ?? 0;
            var mapIndex = data?["mapIndex"]?.GetValue<int>() ?? -1;
            var travelSerial = data?["travelSerial"]?.GetValue<int>() ?? -1;

            if (!RunActive || layer < 0 || node < 0 || (travelSerial >= 0 && travelSerial <= _lastTravelSerial))
                return;
            CoopUi.ReleaseOverlayInput();
            _lastTravelSerial = travelSerial;
            TeamPlay.Travel(battleId);
            BattleId = battleId;
            BattleSeed = battleSeed;
            if (mapIndex >= 0)
                MapIndex = mapIndex;
            LastLayer = layer;
            LastNode = node;
            InBattle = false;
            _pendingExecuteBattleId = 0;
            _pendingResync = null;
            _pendingAllWonBattle = 0;
            ReleaseDeathInput();
            _revivePending = false;
            WaveSpawn.PrepareBattle();
            if (BattleId > 0)
                EnemySync.ResetBattle(data?["players"]?.GetValue<int>() ?? PlayerCount, $"travel to battle {BattleId}");
            else
                EnemySync.Clear("travel outside battle");
            _travelPending = true;

            PendingBattleConfig = data?["config"]?.GetValue<string>() ?? "";
            PendingEventId = data?["event"]?.GetValue<string>() ?? "";
            EventRoute = PendingEventId == VanillaEventRoute.EventId && data?["vanillaRoute"]?.GetValue<bool>() == true
                ? new VanillaEventRoute(BattleId) : null;
            PendingEventToStore = data?["toStore"]?.GetValue<bool>();

            CoopPlugin.Logger.LogInfo($"[coop] travel layer={layer} node={node} battle={BattleId} seed={BattleSeed} mapIndex={MapIndex}");
            CoopDiag.Line("travel", $"layer={layer} node={node} battle={BattleId} cfg={PendingBattleConfig} event={PendingEventId} toStore={PendingEventToStore}");

            var rogue = CoopMap.Rogue;
            if (rogue != null && MapIndex >= 0 && rogue.CurrentMapIndex != MapIndex)
            {
                CoopPlugin.Logger.LogWarning($"[coop] travel map mismatch local={rogue.CurrentMapIndex} host={MapIndex} - keeping coordinates until the map syncs");
                return;
            }

            if (!CoopMap.ApplyTravel(layer, node))
            {
                _travelPending = true;
                CoopPlugin.Logger.LogWarning("[coop] travel not applied yet (map scene not ready?) - will retry after the next map load");
            }
            else
            {
                _travelPending = false;
            }
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] travel parse failed: {e.Message}");
        }
    }

    /// <summary>
    /// PC RequestVote: the guest never walks the map locally. A node click becomes a vote to the
    /// host, and only the host's travel broadcast actually moves the guest (mirrors P_MapNodeClick).
    /// </summary>
    internal static void RequestVote(int layer, int node)
    {
        if (!RunActive || TeamPlay.BlocksMap || EventRoute is { Applied: false })
            return;

        CoopPlugin.Logger.LogInfo($"[coop] vote {layer}/{node}");
        CoopRuntime.Send("vote", new JsonObject
        {
            ["layer"] = layer,
            ["node"] = node,
        });
    }

    internal static bool VoteVanillaEventRoute(int choice)
    {
        if (!RunActive || EventRoute is not { Applying: false, Applied: false } route)
            return false;
        if (route.Result < 0 && CoopRuntime.Send(VanillaEventRoute.VoteMessage,
            new JsonObject { ["battleId"] = route.BattleId, ["choice"] = choice }))
            CoopUi.Toast("路标已投票，等待队友选择");
        return true;
    }

    internal static void OnVanillaEventRouteResult(JsonNode? data)
    {
        if (RunActive && EventRoute is { } route && data?["battleId"]?.GetValue<int>() == route.BattleId)
            route.ReceiveResult(data?["choice"]?.GetValue<int>() ?? -1);
    }

    internal static void OnTurnExecute(JsonNode? data)
    {
        int battleId = 0;
        int turn = LocalTurn;
        try
        {
            battleId = data?["battleId"]?.GetValue<int>() ?? 0;
            turn = data?["turn"]?.GetValue<int>() ?? LocalTurn;
        }
        catch
        {
            // tolerate shape changes
        }

        if (!InBattle)
        {
            CoopPlugin.Logger.LogWarning($"[coop] turnExecute battle={battleId} ignored: not in a battle scene");
            return;
        }

        if (battleId > 0 && BattleId > 0 && battleId != BattleId)
        {
            CoopPlugin.Logger.LogWarning($"[coop] turnExecute battle={battleId} ignored: stale (current {BattleId})");
            return;
        }

        QueueTurnExecution(turn);
        TryExecuteTurn();
    }

    private static void QueueTurnExecution(int throughTurn)
    {
        if (throughTurn < LocalTurn || LocalDead && CoopRuntime.Host == null || LocalWon)
            return;
        CoopUi.ReleaseOverlayInput();
        if (!LocalDead) CoopSpectator.Close();
        _waitingExecute = false;
        _turnCancelPending = false;
        if (_pendingExecuteBattleId == 0)
        {
            _executeDeferredSince = UnityEngine.Time.realtimeSinceStartup;
            _loggedFirstProbe = false;
        }
        _executeThroughTurn = _pendingExecuteBattleId == BattleId
            ? Math.Max(_executeThroughTurn, throughTurn) : throughTurn;
        _pendingExecuteBattleId = BattleId;
    }

    internal static void OnTurnState(JsonNode? data)
    {
        try
        {
            if (!InBattle || !SyncTurn || data?["battleId"]?.GetValue<int>() != BattleId ||
                data["turn"] is not JsonNode turnNode)
                return;

            if (data["resultsReleased"]?.GetValue<bool>() == true)
            {
                OnAllWon(data);
                return;
            }
            int hostTurn = turnNode.GetValue<int>();
            QueueTurnExecution(data["throughTurn"]?.GetValue<int>() ?? hostTurn - 1);
            if (_pendingExecuteBattleId == 0 && !Executing && hostTurn == LocalTurn && data["ready"] is JsonArray ready)
            {
                TurnReadyPlayers.Clear();
                _readyBattle = BattleId;
                _readyTurn = LocalTurn;
                foreach (var id in ready)
                    if (id is JsonValue value && value.TryGetValue<string>(out var playerId) && !string.IsNullOrEmpty(playerId))
                        TurnReadyPlayers.Add(playerId);
                bool readyNow = TurnReadyPlayers.Contains(CoopRoster.SelfId);
                if (readyNow && !_waitingExecute)
                    _waitingSince = UnityEngine.Time.realtimeSinceStartup;
                _waitingExecute = readyNow;
            }
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] turnState parse failed: {e.Message}");
        }
    }

    internal static void CancelReady()
    {
        if (CanCancelReady)
            _turnCancelPending = CoopRuntime.Send("turnCancel", new JsonObject
            {
                ["battleId"] = BattleId,
                ["turn"] = LocalTurn,
            });
    }

    internal static void OnTurnCancelAck(JsonNode? data)
    {
        if (!InBattle || data?["battleId"]?.GetValue<int>() != BattleId || data["turn"]?.GetValue<int>() != LocalTurn)
            return;
        _turnCancelPending = false;
        _waitingExecute = data["ready"]?.GetValue<bool>() == true;
    }

    private static bool GameReadyForTurn()
    {
        try
        {
            var bm = BaseMonoManager<BattleManager>.Instance;
            var fsm = bm?.GetFSM();
            var state = fsm?.GetCurrentState();
            if (state == null)
                return false;

            // C# `is` checks the managed wrapper type, which is always the base class
            // (MonoBaseState) because GetCurrentState() is declared with that return type.
            // Ask il2cpp whether the real object is one of the ready states instead.
            return state.TryCast<Game.Scene.Battle.GameState.StateDisplay>() != null
                   || state.TryCast<Game.Scene.Battle.GameState.StateDefault>() != null;
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogDebug($"[coop] fsm check failed: {e.Message}");
            return false;
        }
    }

    /// <summary>What the battle FSM looks like right now, for the deferred-turn log line.</summary>
    private static string FsmProbe()
    {
        try
        {
            var bm = BaseMonoManager<BattleManager>.Instance;
            if (bm == null)
                return "bm=null";

            var fsm = bm.GetFSM();
            if (fsm == null)
                return "fsm=null";

            var state = fsm.GetCurrentState();
            if (state == null)
                return "state=null";

            string managed = state.GetType().Name;
            string runtime;
            try
            {
                runtime = state.TryCast<Game.Scene.Battle.GameState.StateDisplay>() != null ? "StateDisplay"
                    : state.TryCast<Game.Scene.Battle.GameState.StateDefault>() != null ? "StateDefault"
                    : "other";
            }
            catch (Exception e2)
            {
                runtime = "castErr:" + e2.GetType().Name;
            }

            return $"state={managed} il2cpp={runtime}";
        }
        catch (Exception e)
        {
            return "probe error " + e.GetType().Name + ": " + e.Message;
        }
    }

    /// <summary>
    /// PC RequestResync: drop whatever we are waiting for and ask the host for the authoritative
    /// battleId/turn/ready/hp/scene (host answers with resyncData). Used when a turnExecute never
    /// becomes executable, i.e. our board is out of step with the host.
    /// </summary>
    internal static void RequestResync(string reason)
    {
        if (!RunActive || !CoopRuntime.IsConnected)
            return;

        _resyncRequestedForBattle = true;
        CoopSpectator.Close();
        if (CoopRuntime.Host is { } host)
        {
            host.SyncBattleNow();
            CoopUi.ShowNotice("已向队友发送当前回合和战场状态", 4f);
            return;
        }
        bool sent = CoopRuntime.Send("resync", new JsonObject { ["from"] = CoopPlugin.Settings.PlayerId });
        if (reason == "manual") CoopUi.ShowNotice(sent ? "正在同步房主进度…" : "暂时无法联系房主", 4f);
        CoopPlugin.Logger.LogWarning($"[coop] resync requested ({reason}) turn={LocalTurn} sent={sent}");
        CoopDiag.Line("resync", $"request reason={reason} turn={LocalTurn} sent={sent}");
    }

    /// <summary>Host answer to resync: adopt its battle/turn and re-apply its enemy hp snapshot.</summary>
    internal static void OnResyncData(JsonNode? data)
    {
        try
        {
            if (data == null)
                return;

            int battle = data["battleId"]?.GetValue<int>() ?? 0;
            int turn = data["turn"]?.GetValue<int>() ?? -1;
            int scene = data["scene"]?.GetValue<int>() ?? -1;

            if (!RunActive || battle <= 0 || battle != BattleId)
                return;
            if (!InBattle)
            {
                _pendingResync = data;
                return;
            }

            if (data["resultsReleased"]?.GetValue<bool>() == true)
            {
                OnAllWon(data);
                return;
            }
            OnTurnState(data);
            _resyncRequestedForBattle = true;

            CoopRoster.ApplyRoom(data);
            var hp = data["hp"] as JsonArray;
            if (SyncHp)
                EnemySync.ApplyHpPairs(hp);

            CoopPlugin.Logger.LogWarning(
                $"[coop] resyncData battle={battle} (local {BattleId}) turn={LocalTurn} scene={scene} hp={(hp?.Count ?? 0)}");
            CoopDiag.Line("resync", $"data battle={battle} turn={LocalTurn} scene={scene}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] resyncData failed: {e.Message}");
        }
    }

    /// <summary>
    /// PC runOver: the host ended the run. "host_left" means back to the lobby with the room kept,
    /// so reset the run state and go to the menu instead of staying on a stale board.
    /// </summary>
    internal static void OnRunOver(JsonNode? data)
    {
        try
        {
            string reason = data?["reason"]?.GetValue<string>() ?? "run over";

            CoopUi.ReleaseOverlayInput();
            CoopPaint.Reset();
            CoopLawnEventBridge.Reset();
            _returningToMenu |= RunActive;
            RunActive = false;
            TeamPlay.Reset();
            CoopBattleSpeed.Apply();
            InBattle = false;
            ReleaseDeathInput();
            _revivePending = false;
            BattleId = BattleSeed = RunSeed = 0;
            MapIndex = LastLayer = LastNode = _lastInitBattle = -1;
            _lastTravelSerial = -1;
            _pendingRunLoad = _travelPending = false;
            _pendingResync = null;
            PendingBattleConfig = PendingEventId = LastBattleConfig = "";
            EventRoute = null;
            PendingEventToStore = null;
            WaveSpawn.PrepareBattle();
            _waitingExecute = false;
            _turnCancelPending = false;
            _pendingExecuteBattleId = 0;
            _pendingAllWonBattle = 0;
            EnemySync.Clear("run over");

            CoopUi.ShowNotice(reason switch
            {
                "left_room" => "已离开联机房间",
                "host_left" => "房主结束了本局",
                _ => "本局已结束",
            }, 6f);
            CoopPlugin.Logger.LogInfo($"[coop] run over: {reason}");
            CoopDiag.Line("runOver", reason);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] runOver failed: {e.Message}");
        }
    }

    private static void ReturnToMenu()
    {
        if (_menuLoadRequested || SceneSwitcher.Instance is { IsSwitching: true })
            return;
        if (UnityEngine.Object.FindFirstObjectByType<MainMenuPanel>() != null)
        {
            OnMainMenuAwake();
            return;
        }
        _menuLoadRequested = true;
        GameSceneManager.LoadScene("Menu", false);
    }

    internal static void OnMainMenuAwake() => _returningToMenu = _menuLoadRequested = false;

    private static void TryExecuteTurn()
    {
        if (_pendingExecuteBattleId == 0 || _pendingExecuteBattleId != BattleId || !InBattle ||
            !CoopRuntime.IsConnected || (LocalDead && CoopRuntime.Host == null) || LocalWon)
            return;

        if (!LocalDead) CoopSpectator.Close();
        if (WaveSpawn.BlocksTurn || !GameReadyForTurn())
        {
            var now = UnityEngine.Time.realtimeSinceStartup;
            var waited = now - _executeDeferredSince;

            // first probe early (2s) so a stuck turn is visible in the report without waiting 10s,
            // then every 5s with the live FSM state name
            if (waited > 2f && !_loggedFirstProbe)
            {
                _loggedFirstProbe = true;
                CoopPlugin.Logger.LogWarning($"[coop] turnExecute waiting, fsm: {FsmProbe()}");
                CoopDiag.Line("turnWait", FsmProbe());
            }

            if (waited > 10f && now - _lastDeferLog > 5f)
            {
                _lastDeferLog = now;
                CoopPlugin.Logger.LogWarning($"[coop] turnExecute deferred {waited:F1}s (fsm busy, {FsmProbe()})");
            }

            // A turn that never becomes executable usually means our board drifted from the host
            // (missed turnExecute, stuck FSM). PC has ForceUnstickBattle + a resync request; ask the
            // host for the authoritative turn/hp once, then let the reply unlock the gate.
            if (waited > 20f && !_resyncRequestedForBattle)
                RequestResync("turnExecute stuck");

            return;
        }

        try
        {
            var bm = BaseMonoManager<BattleManager>.Instance;
            if (bm == null)
                return;

            Executing = true;
            try
            {
                bm.EndMyTurnForce();
            }
            finally
            {
                Executing = false;
            }

            _waitingExecute = false;
            _turnCancelPending = false;
            LocalTurn++;
            if (LocalTurn > _executeThroughTurn)
                _pendingExecuteBattleId = 0;
            CoopPlugin.Logger.LogInfo($"[coop] executed turn -> LocalTurn={LocalTurn}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogError($"[coop] EndMyTurnForce failed: {e}");
        }
    }

    /// <summary>Called every frame by CoopTicker: pending turn execution + throttled self-state reporting.</summary>
    internal static void Tick()
    {
        CoopBattleSpeed.Apply();
        if (_returningToMenu)
        {
            ReturnToMenu();
            return;
        }
        TryExecuteTurn();

        var now = UnityEngine.Time.realtimeSinceStartup;

        if (!CoopRuntime.IsConnected)
        {
            return;
        }

        // The host gates voting and travel on every player reporting scene=OverWorld,
        // so this has to run before a run is active too (lobby shows each player's scene).
        PollScene(now);

        // A resume that arrived before our own run existed: load it once the main menu is ready.
        if (_pendingRunLoad && now >= _runLoadAt)
        {
            var menu = UnityEngine.Object.FindFirstObjectByType<MainMenuPanel>();
            if (menu != null && menu.familySO != null)
            {
                _pendingRunLoad = false;
                CoopPlugin.Logger.LogInfo("[coop] resume: menu ready - loading the run");
                CoopDiag.Line("resume", "loading run (menu ready)");
                StartLocalRun();
            }
            else
            {
                _runLoadAt = now + 0.5f;
                if (now - _runLoadLogged > 5f)
                {
                    _runLoadLogged = now;
                    CoopPlugin.Logger.LogWarning(
                        $"[coop] resume waiting for main menu (menu={(menu == null ? "null" : "ok")})");
                }
            }
        }

        if (!RunActive)
            return;

        TeamMenu.CheckSupport(InBattle && LocalDead);
        if (TeamPlay.Rules != 0 && InBattle && !LocalDead && !LocalWon && !_waitingExecute && !Executing)
            TeamPlay.ApplyBenefits(GameReadyForTurn());

        if (InBattle && !SyncTurn && CoopRuntime.Host == null && !LocalDead && !LocalWon && GameReadyForTurn())
        {
            LocalTurn = ReadBattleTurnCount();
            if (_lastWaveTurnSent != LocalTurn && CoopRoster.HostDead(BattleId) &&
                CoopRuntime.Send("waveTurn", new JsonObject { ["battleId"] = BattleId, ["turn"] = LocalTurn }))
                _lastWaveTurnSent = LocalTurn;
        }

        if (InBattle && !_battleEntrySent && BattleId > 0 && BattleSceneReady() && GameReadyForTurn())
        {
            _battleEntrySent = CoopRuntime.Send("battleEntered", new JsonObject { ["battleId"] = BattleId });
            if (_battleEntrySent)
                CoopPlugin.Logger.LogInfo($"[coop] battleEntered battle={BattleId}");
        }

        if (InBattle && LocalDead && _deadBattle != BattleId)
            OnLocalDeath();

        if (InBattle && CoopRuntime.Host == null && (_revivePending || (LocalDead && CoopRoster.TeammateWon(BattleId))) &&
            BattleSceneReady() && ReviveLocal())
        {
            OnLocalWin();
            _revivePending = !LocalWon;
        }

        if (_waitingExecute && now - _waitingSince > 30f)
        {
            _turnCancelPending = false;
            _waitingSince = now;
            RequestResync("waiting for turn quorum");
        }

        if (_pendingAllWonBattle != 0 && now >= _allWonRetryAt)
            TryApplyAllWon(_pendingAllWonBattle);

        PollMap(now);
        if (_travelPending && !InBattle && now >= _nextTravelRetry && BattleSceneReady() &&
            CoopMap.Rogue?.CurrentMapIndex == MapIndex)
        {
            _nextTravelRetry = now + 0.5f;
            _travelPending = !CoopMap.ApplyTravel(LastLayer, LastNode);
        }
        EnemySync.ResolveUntagged();
        WaveSpawn.Tick(now);
        PirateBoss.ApplyPending();
        RetryHostWaveWin(now);

        if (now - _lastSanPoll < 1f)
            return;

        _lastSanPoll = now;
        PollSan();
        PollDamage(now);
    }

    /// <summary>
    /// PC sends damage{total} so the host can show each player's damage in the co-op panel.
    /// We accumulate the hp we actually removed from shared enemies (EnemySync.LocalDamage).
    /// </summary>
    private static void PollDamage(float now)
    {
        if (!RunActive || !InBattle || !ShowDamage || !CoopRuntime.IsConnected || now < _nextDamagePoll)
            return;

        _nextDamagePoll = now + 2f;

        long total = EnemySync.LocalDamage;
        if (total == _lastDamageSent)
            return;

        bool sent = CoopRuntime.Send("damage", new JsonObject { ["total"] = (int)Math.Min(int.MaxValue, total) });
        if (sent)
            _lastDamageSent = total;
        CoopPlugin.Logger.LogInfo($"[coop] damage total={total} sent={sent}");
    }

    /// <summary>
    /// PC PollLocalState: guests push scene/busy/eventOpen to the host so that
    /// EveryoneInOverworld() and the lobby player list stay accurate.
    /// </summary>
    private static void PollScene(float now)
    {
        if (now - _lastScenePoll < 0.2f)
            return;
        _lastScenePoll = now;

        int scene;
        bool busy;
        try
        {
            var switcher = SceneSwitcher.Instance;
            scene = switcher != null ? (int)switcher.CurrentSceneType : 9;
            busy = switcher != null && switcher.IsSwitching;
        }
        catch
        {
            return;
        }

        if (InBattle && _winReleased && !busy && scene != (int)SceneType.Battle)
            InBattle = false;

        var eventOpen = false;
        try
        {
            if (SingletonBasePanel<GameEventPanel>.HasInstance)
                eventOpen = SingletonBasePanel<GameEventPanel>.Instance.IsVisible;
        }
        catch
        {
            // panel singletons are optional; ignore
        }

        if (_sceneSent && scene == _lastScene && busy == _lastBusy && eventOpen == _lastEventOpen)
            return;

        _sceneSent = true;
        _lastScene = scene;
        _lastBusy = busy;
        _lastEventOpen = eventOpen;

        var ok = CoopRuntime.Send("scene", new JsonObject
        {
            ["scene"] = scene,
            ["eventOpen"] = eventOpen,
            ["busy"] = busy,
        });
        CoopPlugin.Logger.LogInfo($"[coop] scene -> {scene} busy={busy} event={eventOpen} sent={ok}");
    }

    private static void PollSan()
    {
        try
        {
            var data = CoopMap.Rogue?.player?.data;
            if (data == null)
                return;

            int san = data.Health;
            int maxSan = data.MaxHealth;
            int money = data.Money;
            if (san == _lastSan && maxSan == _lastMaxSan && money == _lastMoney)
                return;

            _lastSan = san;
            _lastMaxSan = maxSan;
            _lastMoney = money;

            if (InBattle && san <= 0)
                OnLocalDeath();

            var ok = CoopRuntime.Send("san", new JsonObject
            {
                ["san"] = san,
                ["maxSan"] = maxSan,
                ["money"] = money,
            });
            CoopPlugin.Logger.LogInfo($"[coop] san {san}/{maxSan} money={money} sent={ok}");
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] san poll failed: {e.Message}");
        }
    }

    // ---------------------------------------------------------------- outbound

    /// <summary>Called from the RogueManager.LoadNewMap postfix: regenerate the map from the host seed.</summary>
    internal static void OnMapLoaded(Game.RogueManager? rogue, int index)
    {
        CoopPlugin.Logger.LogInfo(
            $"[coop] map loaded index={index} runActive={RunActive} runSeed={RunSeed} " +
            $"rogue={(rogue == null ? "null" : "ok")}");

        if (!RunActive || RunSeed == 0 || rogue == null)
            return;

        CoopMap.ReseedMap(rogue, index);

        if (_travelPending && !InBattle && (MapIndex < 0 || MapIndex == index) && LastLayer >= 0 && LastNode >= 0)
        {
            _travelPending = !CoopMap.ApplyTravel(LastLayer, LastNode);
            CoopPlugin.Logger.LogInfo($"[coop] retried pending travel {LastLayer}/{LastNode} stillPending={_travelPending}");
        }
    }

    /// <summary>
    /// Safety net for the map seed. The LoadNewMap postfix covers the normal path, but if the
    /// game builds the overworld through another entry point (run setup, resume, scene reload)
    /// the boards silently diverge. Once a second: compare the live map seed with the host
    /// formula and rebuild it when they differ (max 3 attempts per map index).
    /// </summary>
    private static void PollMap(float now)
    {
        if (now < _nextMapCheck)
            return;
        _nextMapCheck = now + 1f;

        try
        {
            var rogue = CoopMap.Rogue;
            if (rogue == null)
                return;

            var mm = rogue.mapManager;
            if (mm == null)
                return;

            var map = mm.GetMap();
            if (map == null)
                return;

            var index = rogue.CurrentMapIndex;
            if (index < 0)
                return;

            var expected = CoopSeed.MapSeed(RunSeed, index);
            if (map.seed == expected)
            {
                _mapTries = 0;
                return;
            }

            if (_mapTriedIndex != index)
            {
                _mapTriedIndex = index;
                _mapTries = 0;
            }

            if (_mapTries >= 3)
                return;

            _mapTries++;
            CoopPlugin.Logger.LogWarning(
                $"[coop] map seed mismatch index={index} actual={map.seed} expected={expected} " +
                $"(attempt {_mapTries}/3)");
            CoopMap.ReseedMap(rogue, index);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogWarning($"[coop] map check failed: {e.Message}");
        }
    }

    /// <summary>Called from the SceneBattle.Init postfix once the battle scene is live.</summary>
    internal static void OnBattleSceneInit()
    {
        if (!RunActive)
            return;

        if (_lastInitBattle == BattleId && InBattle)
        {
            CoopPlugin.Logger.LogInfo($"[coop] battle re-init (same battle {BattleId}), keeping state");
            return;
        }

        _lastInitBattle = BattleId;
        _readyBattle = -1;
        _battleEntrySent = false;
        InBattle = true;
        LocalTurn = ReadBattleTurnCount();
        BattleSpawnCounter = 0;
        _pendingExecuteBattleId = 0;
        _waitingExecute = false;
        _turnCancelPending = false;
        _loggedFirstProbe = false;
        _resyncRequestedForBattle = false;
        _lastDamageSent = -1;
        LocalWon = false;
        LocalDead = false;
        _wonBattle = -1;
        _deadBattle = -1;
        _pendingAllWonBattle = 0;
        _winReleased = false;
        _nextWaveWinCheck = 0f;
        _lastWaveTurnSent = -1;
        _allWonRetryAt = -1f;
        WaveSpawn.Reset();
        EnemySync.TagInitial();
        if (_pendingResync != null)
        {
            OnResyncData(_pendingResync);
            _pendingResync = null;
        }
        CoopPlugin.Logger.LogInfo($"[coop] battle init id={BattleId} turn={LocalTurn}");
        CoopDiag.Line("battle", $"id={BattleId} turn={LocalTurn} players={PlayerCount}");
    }

    // ---------------------------------------------------------------- win / death

    internal static bool OnWinRequested()
    {
        if (!RunActive || !InBattle || _winReleased)
            return true;
        if (LocalDead && !PirateBoss.AwaitingCaptain)
            CoopRuntime.Host?.ReportDownedHostWavesFinished(BattleId);
        if (CanReportLocalWin() && (!WaveSpawn.SuppressLocalWaves || CoopRoster.WaveHostFinished(BattleId)))
            OnLocalWin();
        return false;
    }

    private static bool CanReportLocalWin() =>
        !LocalWon && !LocalDead && !WaveSpawn.HasPending && !PirateBoss.AwaitingCaptain;

    private static void RetryHostWaveWin(float now)
    {
        if (!InBattle || !_battleEntrySent || now < _nextWaveWinCheck || !WaveSpawn.SuppressLocalWaves ||
            !CanReportLocalWin() || !CoopRoster.WaveHostFinished(BattleId))
            return;

        _nextWaveWinCheck = now + 0.5f;
        var scene = SceneSwitcher.Instance;
        if (scene == null || scene.IsSwitching || scene.CurrentSceneType != SceneType.Battle || !GameReadyForTurn())
            return;

        // The native check may have run before the host was done spawning. Run it again so a
        // guest with no remaining enemies can report its win even if no more cards die locally.
        BaseMonoManager<BattleManager>.Instance?._progressMgr?.CheckIsWin(default);
    }

    internal static void OnTeammateWon(JsonNode? data)
    {
        if (!RunActive || !InBattle || !LocalDead || CoopRuntime.Host != null || data?["battleId"]?.GetValue<int>() != BattleId)
            return;
        _revivePending = true;
    }

    private static bool ReviveLocal()
    {
        if (!LocalDead)
            return true;
        if (CoopMap.Rogue?.player?.data is not { } player)
            return false;
        player.Health = Math.Min(10, player.MaxHealth);
        LocalDead = false;
        ReleaseDeathInput();
        _lastSan = int.MinValue;
        PollSan();
        CoopPlugin.Logger.LogInfo($"[coop] revived with {player.Health} SAN in battle {BattleId}");
        CoopDiag.Line("revive", $"battle={BattleId} san={player.Health}");
        return true;
    }

    private static void ReleaseDeathInput()
    {
        if (!_deathInputHeld)
            return;
        MyInput.ReturnHandle(DeathInputHandle);
        _deathInputHeld = false;
    }

    /// <summary>Harmony prefix for BattleManager.OnGameWin: tell the host we cleared this battle.</summary>
    internal static void OnLocalWin()
    {
        if (!RunActive || !InBattle || !CoopRuntime.IsConnected)
            return;
        if (_wonBattle == BattleId)
            return;

        var ok = CoopRuntime.Send("battleWon", new JsonObject { ["battleId"] = BattleId });
        if (ok)
        {
            _wonBattle = BattleId;
            LocalWon = true;
            LocalDead = false;
        }
        CoopPlugin.Logger.LogInfo($"[coop] battleWon battle={BattleId} sent={ok}");
    }

    /// <summary>Our san hit zero inside a battle: the host must drop us from the turn quorum.</summary>
    /// <summary>Death that did not come from the san poll (a boss reached the house).</summary>
    internal static void ReportLocalDeath(string reason)
    {
        CoopPlugin.Logger.LogWarning($"[coop] local death: {reason}");
        OnLocalDeath();
    }

    internal static void OnLocalDeath()
    {
        if (!RunActive || !InBattle || LocalWon)
            return;
        if (!LocalDead)
        {
            CoopUi.ReleaseOverlayInput();
            LocalDead = true;
            _waitingExecute = false;
            _turnCancelPending = false;
            if (CoopRuntime.Host == null) _pendingExecuteBattleId = 0;
            MyInput.Handle(DeathInputHandle);
            _deathInputHeld = true;
            if (CoopMap.Rogue?.player?.data is { } player)
                player.Health = 0;
            CoopUi.ShowNotice("已阵亡，等待队友完成战斗", 8f);
        }
        if (CoopRuntime.Host == null && CoopRoster.TeammateWon(BattleId))
        {
            _revivePending = true;
            return;
        }
        if (_deadBattle == BattleId)
            return;

        var ok = CoopRuntime.Send("battleDead", new JsonObject { ["battleId"] = BattleId });
        if (ok)
            _deadBattle = BattleId;
        CoopPlugin.Logger.LogInfo($"[coop] battleDead battle={BattleId} sent={ok}");
    }

    /// <summary>
    /// A teammate cleared the battle: PC ApplyAllWon force-wins locally, retrying until the
    /// battle scene is ready (WinTheGame() on a switching scene does nothing).
    /// </summary>
    internal static void OnAllWon(JsonNode? data)
    {
        var battleId = data?["battleId"]?.GetValue<int>() ?? BattleId;
        if (!RunActive || !InBattle)
            return;
        if (battleId > 0 && battleId != BattleId)
        {
            CoopPlugin.Logger.LogInfo($"[coop] ignore stale allWon for battle {battleId} (now {BattleId})");
            return;
        }
        if (_winReleased)
            return;

        CoopUi.ReleaseOverlayInput();
        TryApplyAllWon(battleId > 0 ? battleId : BattleId);
    }

    private static void TryApplyAllWon(int battleId)
    {
        var now = UnityEngine.Time.realtimeSinceStartup;
        if (!BattleSceneReady())
        {
            _pendingAllWonBattle = battleId;
            _allWonRetryAt = now + 0.5f;
            CoopPlugin.Logger.LogInfo("[coop] allWon: battle not ready yet, retrying shortly");
            return;
        }

        try
        {
            var bm = BaseMonoManager<BattleManager>.Instance;
            if (bm == null)
            {
                _pendingAllWonBattle = battleId;
                _allWonRetryAt = now + 1f;
                CoopPlugin.Logger.LogWarning("[coop] allWon: no BattleManager, retrying");
                return;
            }

            if (!ReviveLocal())
            {
                _pendingAllWonBattle = battleId;
                _allWonRetryAt = now + 0.5f;
                return;
            }
            _revivePending = false;
            _winReleased = true;
            bm.WinTheGame();
            _wonBattle = battleId;
            LocalWon = true;
            LocalDead = false;
            _pendingAllWonBattle = 0;
            _allWonRetryAt = -1f;
            CoopPlugin.Logger.LogInfo($"[coop] allWon battle={battleId} -> WinTheGame()");
        }
        catch (Exception e)
        {
            _winReleased = false;
            _pendingAllWonBattle = battleId;
            _allWonRetryAt = now + 1f;
            CoopPlugin.Logger.LogWarning($"[coop] allWon failed: {e.Message}");
        }
    }

    private static bool BattleSceneReady()
    {
        try
        {
            var switcher = SceneSwitcher.Instance;
            return switcher == null || !switcher.IsSwitching;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>Guest reads the game's own turn counter; phones returned -1 in the C++ build, so clamp it.</summary>
    private static int ReadBattleTurnCount()    {
        try
        {
            return System.Math.Max(0, GameBattleState.CurrentBattleTurnCount);
        }
        catch (Exception e)
        {
            CoopPlugin.Logger.LogDebug($"[coop] turn count unreadable: {e.Message}");
            return 0;
        }
    }

    /// <summary>Harmony prefix for BattleManager.EndMyTurn. Return true to run the original.</summary>
    internal static bool OnLocalEndTurn()
    {
        if (!RunActive || !InBattle)
            return true;
        if (LocalDead) return false;
        if (!SyncTurn) return true;

        return RequestEndTurn("EndMyTurn");
    }

    /// <summary>
    /// Harmony prefix for BattleManager.EndMyTurnForce. PC patches this too: the player pressing
    /// the button forces the original path, so it has to be gated exactly like EndMyTurn.
    /// Our own host-driven execution sets <see cref="Executing"/> so this prefix lets it through.
    /// </summary>
    internal static bool OnLocalEndMyTurnForce()
    {
        if (Executing)
            return true;

        if (!RunActive || !InBattle)
            return true;
        if (LocalDead) return false;
        if (!SyncTurn) return true;

        return RequestEndTurn("EndMyTurnForce");
    }

    private static bool RequestEndTurn(string source)
    {
        if (!CoopRuntime.IsConnected || _pendingExecuteBattleId != 0 || WaveSpawn.BlocksTurn ||
            LocalDead || LocalWon || !CoopRoster.EveryoneEntered(BattleId) || !GameReadyForTurn())
            return false;

        if (_waitingExecute)
        {
            CoopPlugin.Logger.LogInfo($"[coop] {source} ignored while waiting for turnExecute");
            return false;
        }

        var sent = CoopRuntime.Send("turnReady", new JsonObject
        {
            ["battleId"] = BattleId,
            ["turn"] = LocalTurn,
        });
        _waitingExecute = sent;
        _waitingSince = UnityEngine.Time.realtimeSinceStartup;

        CoopPlugin.Logger.LogInfo($"[coop] {source} blocked -> turnReady battle={BattleId} turn={LocalTurn} sent={sent}");
        return false;
    }

    /// <summary>Harmony postfix for BattleManager.get_CanEndMyTurn: grey the button out while we wait.</summary>
    internal static void OnCanEndMyTurnPostfix(ref bool __result)
    {
        if (__result && RunActive && InBattle && SyncTurn &&
            (_waitingExecute || _pendingExecuteBattleId != 0 || !CoopRuntime.IsConnected ||
             WaveSpawn.BlocksTurn || LocalDead || LocalWon || !CoopRoster.EveryoneEntered(BattleId)))
            __result = false;
    }
}
