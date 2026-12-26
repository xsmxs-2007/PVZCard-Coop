using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using BurningToilet.Cmd;
using BurningToilet.FSM;
using Game;
using Game.Cards;
using Game.ITEM;
using Game.Scene.Battle;
using Game.Scene.Battle.GameState;
using Game.Scene.OverWorld;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace PVZCard.Coop;

public partial class CoopSession
{
	public class HelloMsg
	{
		public bool mobileWaves;
		public bool coopHeartbeat;
		public bool lawnEventsV1;
		public bool vanillaRouteV1;
		public bool teamFeaturesV1;
		public string checkpointIdentity, profileId;
		public string[] profileAliases;
		public bool androidSave;
		public bool? legacyNameMatch;
		public string name;

		public string id;

		public bool rejoin;

		public string token;

		public string ver;
	}

	public class HpEntry
	{
		public int id;

		public int hp;
		public int def;
		public List<SharedEnemies.BuffEntry> buffs;
		public int ice;
		[JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
		public SharedEnemies.PirateState pirate;
	}

	private readonly Dictionary<string, string> reconnectTokens = new();
	private string reconnectToken;
	private float nextCoopHeartbeat;

	public const int MaxPlayers = 8;

	public static readonly CoopSession I = new CoopSession();

	public CoopMode Mode;

	public HostServer Server;

	public ClientLink Link;

	public readonly Discovery Discovery = new Discovery();

	public readonly List<PlayerState> Players = new List<PlayerState>();

	public readonly List<RoomInfo> Rooms = new List<RoomInfo>();

	public readonly List<RoomInfo> KnownRooms = new List<RoomInfo>();

	public readonly Dictionary<string, float> RoomSeen = new Dictionary<string, float>();

	public string RoomName = "";

	public int Port;

	public bool RunActive;

	public bool RunStarting;

	public int Seed;

	public int MapIndex;

	public string Status = "";

	public string LastError = "";

	public SceneType LocalScene = SceneType.Start;

	public bool LocalBusy;

	public bool LocalEventOpen;

	public int LocalSan = -1;

	public int LocalMaxSan = -1;

	public int BattleSerial;

	public int CurrentBattleId;

	internal bool ApplyingMapTravel { get; private set; }
	internal bool SupportsLawnEvents => IsHost && CoopLawnEventBridge.Available &&
		Players.All(player => player.host || player.lawnEvents);

	public int CurrentBattleSeed;

	public int TravelSerial;

	public int LastTravelLayer = -1;

	public int LastTravelNode = -1;

	public int LastTravelBattleId;

	public int LastTravelBattleSeed;

	public string LastTravelConfig;

	public string LastTravelEvent;

	public bool LastTravelToStore;

	public bool Reconnecting;

	public int ReconnectAttempts;

	private string _hostIp;

	private int _hostPort;
	internal bool UsingP2p { get; private set; }

	private float _reconnectTimer;

	private float _purgeTimer;

	private float _allWonTimer;

	public const float ReconnectGrace = 180f;

	public string PendingBattleConfig;

	public string PendingEventId;

	public bool PendingEventToStore;

	public string LastBattleConfig;

	public string LastEventId;

	public bool LastEventToStore;

	public bool InBattle;

	public bool WinChainStarted;

	public bool PendingWin;

	public string LastDeckId;

	public string LastDeckName;

	public List<string> LastDeckCards;

	public bool ForceSave;

	public bool ForceWinGate;

	private bool _allWonSent;

	public bool SkipIntroPending;

	public bool ResumeFlow;

	public int BattlePlayerCount = 1;

	public float MonsterHpScale = 0.5f;

	public float MonsterAtkScale = 0.2f;

	public bool CfgSyncHp = true;

	public bool CfgSyncTurn = true;

	public bool CfgSyncBuffs = true;

	public bool CfgFreezeGrowth = true;

	public bool CfgShowDamage = true;

	public bool CfgShowPanels = true;

	public bool CfgAutoWinAll;

	public bool CfgSkipDialogue = true;

	public bool CfgLeakLocal = true;

	public bool CfgSyncSpeed = true;

	public int HostSpeed = -1;

	public int _clientSpeedBeforeRun = -1;

	public static string SpeedKey = "battle_time_scale";

	private bool _applyingSpeed;

	private float _speedPoll;

	private int _lastPanelSpeed = -1;

	private int _lastSentDamage = -1;

	private int _lastMoneySent = -1;

	public bool LocalDead;
	internal bool IsDownedBattleHost => IsHost && RunActive && InBattle && LocalDead;
	private int _hostWavesFinishedBattle;
	private int _lastWaveTurnSent = -1;
	private int _authorizedThroughTurn = -1;

	public bool LocalWon;

	public bool LocalReady;
	private bool hostCanCancelTurn;
	internal bool HostSupportsPirateSync { get; private set; }
	private (int Battle, int Turn)? pendingTurnCancel;
	private int lastManualTurnFrame = -1;

	internal bool CancelPending => pendingTurnCancel == (CurrentBattleId, LocalTurn);
	internal bool CanCancelTurn => LocalReady && RunActive && InBattle && CfgSyncTurn &&
		(IsHost || hostCanCancelTurn) && !Reconnecting && !LocalDead && !LocalWon && !Executing &&
		_pendingExecuteBattle < 0 && !_executedTurns.Contains(CurrentBattleId + ":" + LocalTurn) &&
		Players.Any(p => p.id != CoopConfig.Current.id && p.connected && !p.dead && !p.won && !ReadyIds.Contains(p.id));

	public bool Executing;

	public int LocalTurn;

	public readonly HashSet<string> ReadyIds = new HashSet<string>();

	private readonly Dictionary<string, int> _peerTurn = new Dictionary<string, int>();

	private readonly Dictionary<string, int> _peerTurnBattle = new Dictionary<string, int>();

	private float _catchUpSince;

	private readonly Dictionary<string, float> _waitSince = new Dictionary<string, float>();

	public int LastTurnSeen = -1;

	public int BattleSpawnCounter;

	private readonly HashSet<string> _executedTurns = new HashSet<string>();

	private readonly Dictionary<int, HashSet<string>> _battleEntered = new Dictionary<int, HashSet<string>>();

	private float _executingSince;

	private int _pendingExecuteBattle = -1;

	private bool _enterPending;

	private float _enterSince;

	private float _battleStartedAt;

	private bool _sawBattleState;

	private bool _sawExecuteHandle;

	private readonly CoopMessagePump _inbox = new CoopMessagePump();

	private float _roomDirtyTimer;

	private bool _roomDirty;

	private float _autoStartTimer = -1f;

	private float _runOverTimer = -1f;

	private float _menuSince = -1f;

	private string _runOverReason;

	private float _sanTimer;

	private float _tick;

	private float _scenePollTimer;

	private float _lastVoteBlockLog;

	private float _lastWaitLog;

	private float _turnStateResend;

	private float _lastFadeClear;

	private CardFamilySO _familyCache;

	private float _testBackTimer;

	public string WaitingNames = "";

	public float WaitingSince;

	private float _travelCooldown;

	private bool _travelPending;

	private int _pendingLayer = -1;

	private int _pendingMapIndex = -1;

	private string[] _saveChunks;

	private int _saveTotal = -1;

	private int _pendingRestoreSan = -1;

	private int _pendingRestoreMaxSan = -1;

	private int _pendingRestoreMoney = -1;

	private float _restoreForceAt = -1f;

	private List<int> _pendingRestoreCards;

	private float _pendingMapSince;

	private int _pendingNode = -1;

	public float SkipIn = -1f;

	private int _lastInitBattle = -1;

	private readonly Dictionary<string, List<int>> _deckCache = new Dictionary<string, List<int>>();

	private float _pendingSaveAt = -1f;

	private CoopSave _pendingLoad;

	private float _pendingWinTimer;

	private float _turnStuckTimer;





	private static FieldInfo _progressField;

	private float _winRetryAt;

	private float _stuckWinTimer;

	private int _winTurnAtApply = -1;

	private bool _testAllWonDone;

	private bool _testSpeedDone;

	public float LastWinCurrentAt;

	private float _winArmedAt;

	private int _timeoutCount;

	private int _timeoutTurn = -1;

	private float _lastUnstickAt = -99f;

	public static bool TestSolo
	{
		get
		{
			if (CoopConfig.Current != null)
			{
				return CoopConfig.Current.testStuckWin > 0f;
			}
			return false;
		}
	}

	public bool SpeedLocked
	{
		get
		{
			if (!IsHost && RunActive)
			{
				return CfgSyncSpeed;
			}
			return false;
		}
	}

	public bool ApplyingSpeed => _applyingSpeed;

	public bool CanForceSkip
	{
		get
		{
			if (IsHost && RunActive && InBattle)
			{
				return !string.IsNullOrEmpty(WaitingNames);
			}
			return false;
		}
	}

	public string RunOverText => _runOverReason;

	public bool RunOverVisible => _runOverTimer > 0f;

	public bool IsHost => Mode == CoopMode.Host;

	public bool IsClient => Mode == CoopMode.Client;

	public bool InLobby
	{
		get
		{
			if (Mode != CoopMode.None)
			{
				return !RunActive;
			}
			return false;
		}
	}

	public PlayerState LocalPlayer
	{
		get
		{
			string id = CoopConfig.Current.id;
			for (int i = 0; i < Players.Count; i++)
			{
				if (Players[i].id == id)
				{
					return Players[i];
				}
			}
			return null;
		}
	}

	public int LocalIndex
	{
		get
		{
			string id = CoopConfig.Current.id;
			for (int i = 0; i < Players.Count; i++)
			{
				if (Players[i].id == id)
				{
					return i;
				}
			}
			return 0;
		}
	}

	public bool AllReady
	{
		get
		{
			if (Players.Count >= 2)
			{
				return Players.All((PlayerState p) => p.connected && p.ready);
			}
			return false;
		}
	}

	public string LocalName => CoopConfig.Current.name;

	public bool HasPendingLoad => _pendingLoad != null;

	public CoopSave PendingLoad => _pendingLoad;

	public static bool BattleReady
	{
		get
		{
			try
			{
				BattleManager instance = BaseMonoManager<BattleManager>.Instance;
				if (instance == null)
				{
					return false;
				}
				if (_progressField == null)
				{
					_progressField = typeof(BattleManager).GetField("_progressMgr", BindingFlags.Instance | BindingFlags.NonPublic) ?? typeof(BattleManager).GetField("progressMgr", BindingFlags.Instance | BindingFlags.NonPublic);
				}
				if (_progressField == null)
				{
					return true;
				}
				return _progressField.GetValue(instance) != null;
			}
			catch
			{
				return false;
			}
		}
	}

	private static float TurnResolveLimit
	{
		get
		{
			float num = Mathf.Max(0.1f, Time.timeScale);
			return Mathf.Clamp(12f * (2f / num), 12f, 90f);
		}
	}

	public event Action<string, string> OnExtra;

	public void SeedHostSpeed()
	{
		if (!IsHost || !CfgSyncSpeed)
		{
			return;
		}
		try
		{
			if (SingletonBasePanel<SettingPanel>.Instance != null && SingletonBasePanel<SettingPanel>.Instance.TryGetIntValue(SpeedKey, out var value) && value > 0)
			{
				NoteHostSpeed(value, fromPanel: true);
			}
		}
		catch (Exception ex)
		{
			Log.Error("seed speed: " + ex.Message);
		}
	}

	public void NoteHostSpeed(int v, bool fromPanel)
	{
		if (fromPanel)
		{
			_lastPanelSpeed = v;
		}
		if (HostSpeed != v)
		{
			HostSpeed = v;
			MarkRoomDirty();
			Log.Info((fromPanel ? "host battle speed -> " : "host battle speed (injected) -> ") + v);
		}
	}

	public void ApplyHostSpeed(int v)
	{
		if (IsHost || !RunActive || v <= 0 || !CfgSyncSpeed)
		{
			return;
		}
		try
		{
			SettingPanel instance = SingletonBasePanel<SettingPanel>.Instance;
			if (instance == null)
			{
				Log.Info("apply speed " + v + ": no SettingPanel yet");
				return;
			}
			if (instance.TryGetIntValue(SpeedKey, out var value))
			{
				if (_clientSpeedBeforeRun < 0)
				{
					_clientSpeedBeforeRun = value;
				}
				if (value == v)
				{
					return;
				}
			}
			else
			{
				Log.Info("apply speed " + v + ": key " + SpeedKey + " unreadable, no baseline to restore");
			}
			_applyingSpeed = true;
			try
			{
				instance.NotifyIntValueChanged(SpeedKey, v);
			}
			finally
			{
				_applyingSpeed = false;
			}
			Log.Info("battle speed <- host " + v);
		}
		catch (Exception ex)
		{
			Log.Error("apply speed: " + ex.Message);
		}
	}

	public void RestoreSpeed()
	{
		if (_clientSpeedBeforeRun < 0)
		{
			return;
		}
		int clientSpeedBeforeRun = _clientSpeedBeforeRun;
		_clientSpeedBeforeRun = -1;
		try
		{
			SettingPanel instance = SingletonBasePanel<SettingPanel>.Instance;
			if (!(instance == null))
			{
				_applyingSpeed = true;
				try
				{
					instance.NotifyIntValueChanged(SpeedKey, clientSpeedBeforeRun);
				}
				finally
				{
					_applyingSpeed = false;
				}
				Log.Info("battle speed restored to " + clientSpeedBeforeRun);
			}
		}
		catch (Exception ex)
		{
			Log.Error("restore speed: " + ex.Message);
		}
	}

	public void HostRoom()
	{
		ApplyCfgOverrides();
		if (Mode != CoopMode.None)
		{
			LeaveRoom();
		}
		CoopConfig current = CoopConfig.Current;
		RoomName = current.name + " 的房间";
		MonsterHpScale = current.monsterHpPerPlayer;
		MonsterAtkScale = current.monsterAtkPerPlayer;
		Log.Info("host room monster scale hp=" + MonsterHpScale + " atk=" + MonsterAtkScale);
		Server = new HostServer();
		int preferredPort = ((CoopConfig.Current.fixedPort > 0) ? CoopConfig.Current.fixedPort : 47778);
		bool flag = CoopConfig.Current.fixedPort > 0;
		if (!Server.Start(preferredPort, flag))
		{
			LastError = (flag ? ("端口 " + preferredPort + " 被占用（已指定固定端口，内网穿透请关掉占用它的程序）") : "端口被占用，无法创建房间");
			Server = null;
			return;
		}
		var hostServer = Server;
		hostServer.PeerConnected += OnPeerConnected;
		hostServer.PeerMessage += (peer, message) => OnPeerMessage(hostServer, peer, message);
		hostServer.PeerClosed += (peer, reason) => OnPeerClosed(hostServer, peer, reason);
		TeamPlay.Rules = 0;
		Mode = CoopMode.Host;
		CoopUI.ResetLobbySavePicker();
		Port = Server.Port;
		Players.Clear();
		PlayerState item = new PlayerState
		{
			id = current.id,
			name = current.name,
			profileId = current.Profile.Id,
			legacyNameMatch = current.Profile.OwnsLegacySaves,
			profileKeys = CoopPlayerProfile.Keys(new[] { current.Profile.Id }, current.Profile.Aliases),
			host = true,
			ready = true,
			connected = true,
			scene = 1
		};
		Players.Add(item);
		Discovery.StartBeacon(RoomName, current.name, Port, Players.Count, 8, started: false);
		Status = "房间已创建: " + RoomName + " (端口 " + Port + ")";
		Log.Info("host room " + RoomName + " port " + Port);
		BroadcastRoom(immediate: true);
	}

	public void JoinRoom(string ip, int port)
	{
		if (Mode != CoopMode.None)
		{
			LeaveRoom();
		}
		if (!string.IsNullOrWhiteSpace(ip))
		{
			ip = Discovery.PreferLoopback(ip);
			Link = MakeClientLink();
			if (!Link.Connect(ip.Trim(), port))
			{
				string lastError = Link.LastError;
				LastError = (string.IsNullOrEmpty(lastError) ? "连接失败" : lastError) + "（" + ip + ":" + port + "）";
				Log.Error("join failed: " + LastError);
				Link = null;
			}
			else
			{
				Mode = CoopMode.Client;
				Port = port;
				_hostIp = ip.Trim();
				_hostPort = port;
				Reconnecting = false;
				ReconnectAttempts = 0;
				Discovery.StartListener();
				var payload = new
				{
					name = CoopConfig.Current.name,
					ver = CoopVersion.Value,
					checkpointIdentity = CoopConfig.Current.Profile.CompatibilityId(CoopConfig.Current.checkpointIdentity),
			legacyNameMatch = CoopConfig.Current.Profile.CanClaimLegacyName,
			profileId = CoopConfig.Current.Profile.Id,
			profileAliases = CoopConfig.Current.Profile.Aliases,
					coopHeartbeat = true,
					lawnEventsV1 = CoopLawnEventBridge.Available,
					vanillaRouteV1 = true, teamFeaturesV1 = true,
					pirateSummons = true
				};
				Link.Send(Env.Make("hello", payload));
				Status = "正在加入房间...";
				Log.Info("joining " + ip + ":" + port);
			}
		}
	}

	private ClientLink MakeClientLink()
	{
		var link = new ClientLink();
		link.Message += message => OnServerMessage(link, message);
		link.Closed += reason => OnServerClosed(link, reason);
		return link;
	}

	internal void AttachP2p(Stream channel)
	{
		bool resume = Mode == CoopMode.Client && Reconnecting && UsingP2p;
		if (!resume && Mode != CoopMode.None)
		{
			channel.Dispose();
			return;
		}
		UsingP2p = true;
		Mode = CoopMode.Client;
		_hostIp = null;
		_hostPort = 0;
		Port = 0;
		LastError = null;
		Link = MakeClientLink();
		Link.Attach(channel);
		if (resume)
		{
			SendReconnectHello();
			return;
		}
		ReconnectAttempts = 0;
		Link.Send(Env.Make("hello", new
		{
			name = CoopConfig.Current.name,
			ver = CoopVersion.Value,
			checkpointIdentity = CoopConfig.Current.Profile.CompatibilityId(CoopConfig.Current.checkpointIdentity),
			legacyNameMatch = CoopConfig.Current.Profile.CanClaimLegacyName,
			profileId = CoopConfig.Current.Profile.Id,
			profileAliases = CoopConfig.Current.Profile.Aliases,
			coopHeartbeat = true,
			lawnEventsV1 = CoopLawnEventBridge.Available,
			vanillaRouteV1 = true, teamFeaturesV1 = true,
			pirateSummons = true
		}));
		Status = "P2P 已连接，正在加入房间…";
		Log.Info("joining via P2P");
	}

	public void LeaveRoom()
	{
		try
		{
			if (IsClient && Link is { } leaving)
			{
				Link = null;
				leaving.Finish(Env.Make("leave", null), UsingP2p ? CoopP2p.DetachClient() : null);
			}
		}
		catch
		{
		}
		CloseNetwork();
		ResetRunLocal();
		Players.Clear();
		Mode = CoopMode.None;
		RunActive = false;
		Status = "已离开房间";
	}

	private void CloseNetwork()
	{
		reconnectTokens.Clear();
		reconnectToken = null;
		try
		{
			Server?.Stop();
		}
		catch
		{
		}
		Server = null;
		try
		{
			Link?.Close();
		}
		catch
		{
		}
		Link = null;
		UsingP2p = false;
		CoopP2p.Reset();
		Discovery.StopBeacon();
		Discovery.Stop();
	}

	public void ToggleReady()
	{
		PlayerState localPlayer = LocalPlayer;
		if (localPlayer != null)
		{
			localPlayer.ready = !localPlayer.ready;
			if (IsHost)
			{
				BroadcastRoom(immediate: true);
			}
			else
			{
				Link?.Send(Env.Make("ready", new { localPlayer.ready }));
			}
		}
	}

	internal void ToggleTeamRule(int flag)
	{
		if (!IsHost || RunActive || RunStarting) return;
		if (Players.Any(p => !p.host && !p.teamFeatures))
		{
			CoopUI.Notify("请先让队友更新联机插件");
			return;
		}
		TeamPlay.Rules ^= flag;
		BroadcastRoom(immediate: true);
	}

	public object CfgPayload()
	{
		return new
		{
			teamRules = TeamPlay.Rules,
			hp = CfgSyncHp,
			turn = CfgSyncTurn,
			buffs = CfgSyncBuffs,
			freeze = CfgFreezeGrowth,
			dmg = CfgShowDamage,
			panels = CfgShowPanels,
			autowin = CfgAutoWinAll,
			nodialog = CfgSkipDialogue,
			leak = CfgLeakLocal,
			spd = CfgSyncSpeed,
			speed = (CfgSyncSpeed ? HostSpeed : (-1))
		};
	}

	private void ApplyCfg(JObject cfg)
	{
		if (cfg != null)
		{
			TeamPlay.Rules = cfg.Value<int?>("teamRules") ?? 0;
			CfgSyncHp = cfg["hp"]?.ToObject<bool>() ?? CfgSyncHp;
			CfgSyncTurn = cfg["turn"]?.ToObject<bool>() ?? CfgSyncTurn;
			CfgSyncBuffs = cfg["buffs"]?.ToObject<bool>() ?? CfgSyncBuffs;
			CfgFreezeGrowth = cfg["freeze"]?.ToObject<bool>() ?? CfgFreezeGrowth;
			CfgShowDamage = cfg["dmg"]?.ToObject<bool>() ?? CfgShowDamage;
			CfgShowPanels = cfg["panels"]?.ToObject<bool>() ?? CfgShowPanels;
			CfgAutoWinAll = cfg["autowin"]?.ToObject<bool>() ?? CfgAutoWinAll;
			CfgSkipDialogue = cfg["nodialog"]?.ToObject<bool>() ?? CfgSkipDialogue;
			CfgLeakLocal = cfg["leak"]?.ToObject<bool>() ?? CfgLeakLocal;
			CfgSyncSpeed = cfg["spd"]?.ToObject<bool>() ?? CfgSyncSpeed;
		}
	}

	public void ApplyCfgOverrides()
	{
		string cfgOverrides = CoopConfig.Current.cfgOverrides;
		if (string.IsNullOrEmpty(cfgOverrides))
		{
			return;
		}
		if (cfgOverrides.Contains("turn=0"))
		{
			CfgSyncHp = false;
			CfgSyncBuffs = false;
			CfgFreezeGrowth = false;
		}
		string[] array = cfgOverrides.Split(',');
		for (int i = 0; i < array.Length; i++)
		{
			string[] array2 = array[i].Split('=');
			if (array2.Length == 2)
			{
				bool flag = array2[1].Trim() == "1" || array2[1].Trim().ToLowerInvariant() == "true";
				switch (array2[0].Trim())
				{
				case "hp":
					CfgSyncHp = flag;
					break;
				case "turn":
					CfgSyncTurn = flag;
					break;
				case "buffs":
					CfgSyncBuffs = flag;
					break;
				case "freeze":
					CfgFreezeGrowth = flag;
					break;
				case "dmg":
					CfgShowDamage = flag;
					break;
				case "panels":
					CfgShowPanels = flag;
					break;
				case "autowin":
					CfgAutoWinAll = flag;
					break;
				case "nodialog":
					CfgSkipDialogue = flag;
					break;
				case "leak":
					CfgLeakLocal = flag;
					break;
				case "spd":
					CfgSyncSpeed = flag;
					break;
				}
			}
		}
		Log.Info("cfg overrides applied: " + cfgOverrides);
	}

	public void SetCfg(string key, bool value)
	{
		if (IsHost)
		{
			if (key == "turn" && !value)
			{
				CfgSyncHp = false;
				CfgSyncBuffs = false;
				CfgFreezeGrowth = false;
				Log.Info("turn sync off -> shared hp / buffs / freeze growth disabled");
			}
			else if (key == "turn" && value && !CfgSyncHp)
			{
				CfgSyncHp = true;
				CfgSyncBuffs = true;
				CfgFreezeGrowth = true;
				Log.Info("turn sync on -> shared hp / buffs / freeze growth restored");
			}
			switch (key)
			{
			case "hp":
				CfgSyncHp = value;
				break;
			case "turn":
				CfgSyncTurn = value;
				break;
			case "buffs":
				CfgSyncBuffs = value;
				break;
			case "freeze":
				CfgFreezeGrowth = value;
				break;
			case "dmg":
				CfgShowDamage = value;
				break;
			case "panels":
				CfgShowPanels = value;
				break;
			case "autowin":
				CfgAutoWinAll = value;
				break;
			case "nodialog":
				CfgSkipDialogue = value;
				break;
			case "leak":
				CfgLeakLocal = value;
				break;
			case "spd":
				CfgSyncSpeed = value;
				break;
			}
			MarkRoomDirty();
			Log.Info("coop setting " + key + " = " + value);
		}
	}

	public void SetMonsterScale(float hpPerPlayer, float atkPerPlayer)
	{
		if (IsHost)
		{
			MonsterHpScale = Mathf.Clamp(hpPerPlayer, 0f, 2f);
			MonsterAtkScale = Mathf.Clamp(atkPerPlayer, 0f, 1f);
			CoopConfig.Current.monsterHpPerPlayer = MonsterHpScale;
			CoopConfig.Current.monsterAtkPerPlayer = MonsterAtkScale;
			CoopConfig.Save();
			BroadcastRoom(immediate: true);
		}
	}

	public void RequestStartRun()
	{
		StartNamedRun("联机存档 " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"));
	}

	internal void StartNamedRun(string name)
	{
		if (IsHost && !RunActive)
		{
			if (!AllReady)
			{
				LastError = "还有玩家没有准备";
				return;
			}
			name = CoopSaveFile.NormalizeName(name);
			if (!CoopSaveFile.ValidName(name))
			{
				LastError = "请输入有效的存档名称";
				return;
			}
			if (CoopSaveFile.ListSlots().Any(slot => string.Equals(slot.Name, name, StringComparison.OrdinalIgnoreCase)))
			{
				LastError = "存档名称已存在，请换一个名称";
				return;
			}
			LastError = "";
			int seed = (Seed = Math.Abs(Guid.NewGuid().GetHashCode()) % 1000000000);
			RunActive = true;
			RunStarting = true;
			MapIndex = 0;
			Server?.Broadcast(Env.Make("startRun", new { seed }));
			SeedHostSpeed();
			BroadcastRoom(immediate: true);
			Log.Info("host start run seed=" + seed);
			StartLocalRun(new CoopSave { slotId = Guid.NewGuid().ToString("N"), name = name });
		}
	}

	private void StartLocalRun(CoopSave namedSave = null)
	{
		try
		{
			CoopUI.LobbyOpen = false;
			CoopUI.ClearVoteLabels();
			CoopUI.CloseDeckWindow();
		}
		catch
		{
		}
		ResetRunLocal();
		activeNamedSave = namedSave;
		RunActive = true;
		RunStarting = true;
		try
		{
			MainMenuPanel mainMenuPanel = UnityEngine.Object.FindFirstObjectByType<MainMenuPanel>();
			SceneDataBridge.Reset();
			if (mainMenuPanel != null && mainMenuPanel.familySO != null)
			{
				_familyCache = mainMenuPanel.familySO;
			}
			SceneDataBridge.cardFamilySO = ((mainMenuPanel != null && mainMenuPanel.familySO != null) ? mainMenuPanel.familySO : _familyCache);
			SceneDataBridge.saveData = null;
			SceneDataBridge.FirstPlayThisGame = false;
			try
			{
				SaveManager.ClearCurrent();
			}
			catch (Exception ex)
			{
				Log.Error("clear current save: " + ex.Message);
			}
			GameSceneManager.LoadScene("Main", withTransition: false);
			Log.Info("loading run, family=" + ((SceneDataBridge.cardFamilySO != null) ? SceneDataBridge.cardFamilySO.name : "default") + ((mainMenuPanel != null) ? "" : " (cached)"));
		}
		catch (Exception ex2)
		{
			Log.Error("start local run failed: " + ex2);
			RunActive = false;
		}
	}

	public void ResetRunLocal()
	{
		TeamPlay.Reset();
		vanillaEventRoute = null;
		CoopLawnEventBridge.Reset();
		ClearNamedSave();
		RunActive = false;
		RunStarting = false;
		InBattle = false;
		LocalDead = false;
		LocalWon = false;
		LocalReady = false;
		Executing = false;
		LocalTurn = 0;
		LastTurnSeen = -1;
		_lastMoneySent = -1;
		ReadyIds.Clear();
		CurrentBattleId = 0;
		_hostWavesFinishedBattle = 0;
		PendingBattleConfig = null;
		PendingEventId = null;
		PendingEventToStore = false;
		LastBattleConfig = null;
		LastEventId = null;
		VotesClear();
		_runOverTimer = -1f;
		_autoStartTimer = -1f;
		Reconnecting = false;
		ReconnectAttempts = 0;
		TravelSerial = 0;
		LastTravelLayer = -1;
		LastTravelNode = -1;
		LastTravelBattleId = 0;
		LastTravelBattleSeed = 0;
		LastTravelConfig = null;
		LastTravelEvent = null;
		LastTravelToStore = false;
	}

	private void OnPeerConnected(Peer peer)
	{
		Log.Info("peer connected, waiting hello");
	}

	private void OnPeerMessage(HostServer source, Peer peer, string json)
	{
		Envelope env;
		try
		{
			env = Envelope.Parse(json);
		}
		catch (Exception ex)
		{
			Log.Error("bad message: " + ex.Message);
			return;
		}
		if (env == null) return;
		void Apply()
		{
			if (ReferenceEquals(Server, source) && !peer.Finishing)
				HandleHostMessage(peer, env);
		}
		if (CoopMessagePump.IsReplaceableSnapshot(env.t, env.d?["description"] is JObject))
			_inbox.PostSnapshot(peer, CoopMessagePump.SnapshotRoute(null, env.d?.Value<string>("to")), Apply, json.Length);
		else
			peer.Dispatch(_inbox, json.Length, Apply);
	}

	private void OnPeerClosed(HostServer source, Peer peer, string reason)
	{
		_inbox.Post(delegate
		{
			if (!ReferenceEquals(Server, source) || string.IsNullOrEmpty(peer.Id)) return;
			PlayerState playerState = Players.FirstOrDefault((PlayerState p) => p.id == peer.Id);
			if (playerState != null && !(Server?.Peers.Any(p => p != peer && p.Id == peer.Id && p.Alive) ?? false))
			{
				playerState.connected = false;
				playerState.disconnectedAt = Time.realtimeSinceStartup;
				_peerTurn.Remove(playerState.id);
				_peerTurnBattle.Remove(playerState.id);
				if (ReadyIds.Remove(playerState.id))
					BroadcastTurnState();
				Log.Info("player disconnected " + playerState.name + " (" + reason + ")");
				BroadcastRoom(immediate: true);
				if (RunActive)
				{
					if (Players.Count((PlayerState p) => p.connected) == 0)
					{
						RunOver("all left");
					}
					else
					{
						CheckWipe();
						CheckTurnQuorum(CurrentBattleId, LocalTurn);
						MaybeAllWon();
					}
				}
			}
		});
	}

	private void OnServerMessage(ClientLink source, string json)
	{
		Envelope env;
		try
		{
			env = Envelope.Parse(json);
		}
		catch (Exception ex)
		{
			Log.Error("bad server message: " + ex.Message);
			return;
		}
		if (env == null) return;
		void Apply()
		{
			if (ReferenceEquals(source, Link))
				HandleClientMessage(env);
		}
		if (CoopMessagePump.IsReplaceableSnapshot(env.t, env.d?["description"] is JObject))
			_inbox.PostSnapshot(source, CoopMessagePump.SnapshotRoute(env.d?.Value<string>("from"), null), Apply, json.Length);
		else
			source.Dispatch(_inbox, json.Length, Apply);
	}

	private void OnServerClosed(ClientLink source, string reason)
	{
		_inbox.Post(delegate
		{
			if (Mode == CoopMode.Client && ReferenceEquals(source, Link))
			{
				Log.Info("host closed: " + reason);
				if (!string.IsNullOrEmpty(reconnectToken))
				{
					StartReconnect();
				}
				else
				{
					LastError = "与房主的连接已断开";
					Mode = CoopMode.None;
					Link = null;
					UsingP2p = false;
					RunActive = false;
					Players.Clear();
					Discovery.Stop();
					if (_runOverTimer < 0f)
					{
						ReturnToMenu();
					}
				}
			}
		});
	}

	private void HandleHostMessage(Peer peer, Envelope env)
	{
		if (env.t == VanillaEventRoute.VoteMessage)
		{
			var player = Players.FirstOrDefault(p => p.id == peer.Id && p.connected);
			if (RunActive && player != null && vanillaEventRoute is { } route &&
				env.d?.Value<int?>("battleId") == route.BattleId)
			{
				route.Vote(player.id, env.d?.Value<int?>("choice") ?? -1);
				CheckVanillaEventRoute();
			}
			return;
		}

		string t = env.t;
		if (t == null)
		{
			return;
		}
		if ((t == "hello") != string.IsNullOrEmpty(peer.Id))
			return;
		peer.LastCoopMessage = Time.realtimeSinceStartup;
		if (t == "coopPong") return;
		if (t == "teamAction")
		{
			TeamPlay.Receive(peer.Id, env.d?.Value<string>("payload") ?? "");
			return;
		}
		if (t == "waveTurn")
		{
			if (IsDownedBattleHost && !CfgSyncTurn && env.d?.Value<int?>("battleId") == CurrentBattleId &&
				Players.Any(p => p.id == peer.Id && p.connected && !p.dead && !p.won && p.battleId == CurrentBattleId))
			{
				int turn = env.d.Value<int?>("turn") ?? -1;
				if (turn >= 0 && (!_peerTurn.TryGetValue(peer.Id, out int previous) || turn > previous))
				{
					_peerTurn[peer.Id] = turn;
					_peerTurnBattle[peer.Id] = CurrentBattleId;
				}
			}
			return;
		}
		if (CoopSpectator.Handles(t))
		{
			CoopSpectator.Route(this, env, peer.Id);
			return;
		}
		if (t == "turnCancel")
		{
			int battle = env.d.Value<int>("battleId");
			int turn = env.d.Value<int>("turn");
			bool valid = RunActive && InBattle && CfgSyncTurn && battle == CurrentBattleId &&
				turn >= LocalTurn && !_executedTurns.Contains(battle + ":" + turn) &&
				_peerTurn.TryGetValue(peer.Id, out int votedTurn) && votedTurn == turn;
			if (valid && ReadyIds.Remove(peer.Id))
			{
				BroadcastTurnState();
				CheckTurnQuorum(battle, turn);
			}
			peer.Send(Env.Make("turnCancelAck", new { battleId = battle, turn, ready = ReadyIds.Contains(peer.Id) }));
			return;
		}
		if (t == "enemyHit")
		{
			SharedEnemies.ReceiveHit(env.d, peer.Id);
			return;
		}
		if (t == "pirateHurt")
		{
			SharedEnemies.ReceivePirateHit(env.d);
			return;
		}
		switch (t.Length)
		{
		case 5:
			switch (t[0])
			{
			case 'h':
			{
				if (!(t == "hello"))
				{
					break;
				}
				HelloMsg hello = env.Get<HelloMsg>();
				if (hello?.ver != CoopVersion.Value)
				{
					peer.Finish(Env.Make("notice", new { text = $"联机版本不同，请安装房主版本 {CoopVersion.Value}" }));
					break;
				}
				if (TeamPlay.Rules != 0 && !hello.teamFeaturesV1)
				{
					peer.Finish(Env.Make("notice", new { text = "房间启用了扩展玩法，请更新联机插件" }));
					return;
				}
				peer.MobileWaves = hello.mobileWaves;
				peer.CoopHeartbeat = hello.coopHeartbeat;
				if (hello != null && hello.rejoin && !string.IsNullOrEmpty(hello.id))
				{
					PlayerState playerState8 = Players.FirstOrDefault((PlayerState p) => p.id == hello.id);
					if (playerState8 is { host: false } && reconnectTokens.TryGetValue(hello.id, out var token) && token == hello.token)
					{
						foreach (var oldLink in Server.Peers.Where(p => p != peer && p.Id == hello.id)) oldLink.Close();
						playerState8.connected = true;
						playerState8.lawnEvents = hello.lawnEventsV1;
						playerState8.vanillaRoute = hello.vanillaRouteV1;
						playerState8.teamFeatures = hello.teamFeaturesV1;
						playerState8.disconnectedAt = 0f;
						peer.Id = playerState8.id;
						peer.Name = playerState8.name;
						peer.CompleteHandshake();
						peer.Send(Env.Make("welcome", new
						{
							selfId = playerState8.id,
							canCancelTurn = true,
							mobileWaves = peer.MobileWaves,
							waveHostFinishedBattle = _hostWavesFinishedBattle,
							pirateSync = true,
							ver = CoopVersion.Value,
							room = RoomName,
							players = Players
						}));
						if (!RunActive)
						{
							peer.Send(Env.Make("resumeLobby", null));
							BroadcastRoom(immediate: true);
							break;
						}
						peer.Send(Env.Make("resume", new
						{
							completedTrade = TeamPlay.LastExchange(peer.Id),
							seed = Seed,
							mapIndex = ((BaseMonoManager<RogueManager>.Instance != null) ? BaseMonoManager<RogueManager>.Instance.CurrentMapIndex : 0),
							travelSerial = TravelSerial,
							layer = LastTravelLayer,
							node = LastTravelNode,
							battleId = LastTravelBattleId,
							battleSeed = LastTravelBattleSeed,
							config = LastTravelConfig,
							@event = LastTravelEvent,
							toStore = LastTravelToStore,
							vanillaRoute = vanillaEventRoute != null
						}));
						if (TeamPlay.Rules != 0) peer.Send(Env.Make("teamState", new { payload = TeamPlay.Encode(TeamPlay.State) }));
						if (vanillaEventRoute is { Result: >= 0 } resolvedRoute)
							peer.Send(VanillaEventRouteResult(resolvedRoute));
                        if (_allWonSent)
                            peer.Send(Env.Make("allWon", new { battleId = CurrentBattleId }));
						try
						{
							if (InBattle && (CfgSyncTurn || SharedEnemies.Active))
							{
								SendResyncTo(peer);
							}
						}
						catch (Exception ex)
						{
							Log.Error("send hp snapshot: " + ex.Message);
						}
						BroadcastRoom(immediate: true);
						Log.Info("player reconnected: " + playerState8.name);
						break;
					}
				}
				if (hello.rejoin)
				{
					peer.Finish(Env.Make("resumeDenied", null));
					break;
				}
				if (Players.Count >= MaxPlayers)
				{
					peer.Finish(Env.Make("notice", new { text = "房间已满（最多 " + 8 + " 人）" }));
					Log.Info("reject peer: room full");
					break;
				}
				if (RunActive)
				{
					peer.Finish(Env.Make("notice", new { text = "本局已经开始，无法中途加入" }));
					Log.Info("reject peer: run already started");
					break;
				}
				string name = (string.IsNullOrWhiteSpace(hello?.name) ? "玩家" : hello.name.Trim());
				if (name.Length > 16)
				{
					name = name.Substring(0, 16);
				}
				string primary = CoopPlayerProfile.Uuid(hello.profileId);
                string[] keys = CoopPlayerProfile.Keys(new[] { primary, hello.checkpointIdentity }, hello.profileAliases);
                if (keys.Length != 0 && Players.Any(p => p.profileId == keys[0] ||
                    (primary.Length == 0 || CoopPlayerProfile.Uuid(p.profileId).Length == 0) &&
                    p.profileKeys?.Any(keys.Contains) == true))
                {
                    peer.Finish(Env.Make("notice", new { text = "这个玩家档案已经在房间中" }));
                    break;
                }
                string text4 = name;
				int num5 = 2;
				while (Players.Any((PlayerState p) => p.name == name))
				{
					name = text4 + " (" + num5 + ")";
					num5++;
				}
				string text5 = Guid.NewGuid().ToString("N").Substring(0, 8);
				peer.Id = text5;
				peer.Name = name;
				peer.CompleteHandshake();
				PlayerState item = new PlayerState
				{
					id = text5,
					name = name,
					profileId = keys.FirstOrDefault(),
					legacyNameMatch = hello.legacyNameMatch != false,
					profileKeys = keys,
					androidSave = hello.androidSave,
					lawnEvents = hello.lawnEventsV1,
					vanillaRoute = hello.vanillaRouteV1,
					teamFeatures = hello.teamFeaturesV1,
					ready = false,
					connected = true,
					scene = 1
				};
				Players.Add(item);
				reconnectTokens[text5] = Guid.NewGuid().ToString("N");
				peer.Send(Env.Make("welcome", new
				{
					selfId = text5,
					canCancelTurn = true,
					mobileWaves = peer.MobileWaves,
					waveHostFinishedBattle = _hostWavesFinishedBattle,
					pirateSync = true,
					token = reconnectTokens[text5],
					room = RoomName,
					players = Players,
					ver = CoopVersion.Value
				}));
				BroadcastRoom(immediate: true);
				Status = name + " 加入了房间";
				Log.Info("player joined " + name + " (" + text5 + ")");
				break;
			}
			case 'r':
				if (t == "ready")
				{
					PlayerState playerState9 = Players.FirstOrDefault((PlayerState p) => p.id == peer.Id);
					if (playerState9 != null)
					{
						playerState9.ready = env.d?["ready"]?.ToObject<bool>() == true;
					}
					BroadcastRoom(immediate: true);
				}
				break;
			case 's':
			{
				if (!(t == "scene"))
				{
					break;
				}
				PlayerState playerState10 = Players.FirstOrDefault((PlayerState p) => p.id == peer.Id);
				if (playerState10 != null)
				{
					playerState10.scene = env.d?["scene"]?.ToObject<int>() ?? playerState10.scene;
					playerState10.eventOpen = env.d?["eventOpen"]?.ToObject<bool>() == true;
					playerState10.busy = env.d?["busy"]?.ToObject<bool>() == true;
					BroadcastRoom(immediate: false);
					if (RunActive)
					{
						CheckVotes();
					}
				}
				break;
			}
			case 'e':
			{
				if (!(t == "extra"))
				{
					break;
				}
				string text6 = env.d?["key"]?.ToObject<string>() ?? "";
				string text7 = env.d?["data"]?.ToObject<string>() ?? "";
				if (!string.IsNullOrEmpty(text6))
				{
					Log.Info("extra recv key=" + text6 + " from=" + (env.d?["from"]?.ToObject<string>() ?? "?") + " len=" + text7.Length);
					try
					{
						if (text6 == "paint" && CoopPaint.TryHandleEraseRequest(text7)) break;
						this.OnExtra?.Invoke(text6, text7);
					}
					catch (Exception ex2)
					{
						Log.Error("extra handler: " + ex2.Message);
					}
					Server?.BroadcastExcept(peer, env);
				}
				break;
			}
			case 'l':
				if (t == "leave")
				{
					PlayerState playerState7 = Players.FirstOrDefault((PlayerState p) => p.id == peer.Id);
					if (playerState7 != null)
					{
						Players.Remove(playerState7);
						BroadcastRoom(immediate: true);
					}
				}
				break;
			}
			break;
		case 4:
			switch (t[0])
			{
			case 'v':
				if (t == "vote")
				{
					PlayerState playerState11 = Players.FirstOrDefault((PlayerState p) => p.id == peer.Id);
					if (playerState11 != null && !TeamPlay.BlocksMap && vanillaEventRoute is not { Applied: false })
					{
						playerState11.voteLayer = env.d?["layer"]?.ToObject<int>() ?? (-1);
						playerState11.voteNode = env.d?["node"]?.ToObject<int>() ?? (-1);
						Log.Info("peer vote " + playerState11.name + " " + playerState11.voteLayer + "/" + playerState11.voteNode);
						BroadcastRoom(immediate: true);
						CheckVotes();
					}
				}
				break;
			case 'p':
				_ = t == "ping";
				break;
			}
			break;
		case 7:
			switch (t[1])
			{
			case 'e':
				if (t == "deckReq")
				{
					string text2 = env.d?["target"]?.ToObject<string>();
					string text3 = peer.Id;
					bool relics = env.d?.Value<bool?>("relicsOnly") == true;
					if (text2 == CoopConfig.Current.id)
					{
						SendDeckData(text3, relics);
					}
					else
					{
						Server?.Broadcast(Env.Make("deckReq", new
						{
							target = text2,
							from = text3,
							relicsOnly = relics
						}));
					}
				}
				break;
			case 's':
				if (t == "escaped")
				{
					int num4 = env.d?["id"]?.ToObject<int>() ?? (-1);
					Log.Info("peer reports an escaped monster id=" + num4);
					if (!CfgLeakLocal && num4 > 0)
					{
						Server?.Broadcast(Env.Make("escapedIds", new
						{
							ids = new List<int> { num4 }
						}));
					}
				}
				break;

			}
			break;
		case 10:
			switch (t[1])
			{
			case 'h':
				if (t == "chestClaim")
				{
					CoopChest.HostClaim(peer.Id, env.d?["item"]?.ToObject<int>() ?? (-1));
				}
				break;
			case 'u':
				if (t == "bufferUsed")
				{
					int valueOrDefault3 = (env.d?["id"]?.ToObject<int>()).GetValueOrDefault();
					int valueOrDefault4 = (env.d?["layer"]?.ToObject<int>()).GetValueOrDefault();
					SharedEnemies.ApplyBufferUsed(valueOrDefault3, valueOrDefault4);
					Server?.BroadcastExcept(peer, Env.Make("bufferUsed", new
					{
						id = valueOrDefault3,
						layer = valueOrDefault4
					}));
				}
				break;
			case 'n':
				if (t == "enemyBuffs" && env.d?.Value<int?>("battleId") == CurrentBattleId && SharedEnemies.BuffsOn)
				{
					int valueOrDefault2 = (env.d?["id"]?.ToObject<int>()).GetValueOrDefault();
					List<SharedEnemies.BuffEntry> buffs = env.d?["buffs"]?.ToObject<List<SharedEnemies.BuffEntry>>();
					_ = env.d?["ice"]?.ToObject<int>() ?? (-1);
					SharedEnemies.EnqueueIntent(valueOrDefault2, buffs, peer.Name);
				}
				break;
			case 'a':
				if (t == "battleDead")
				{
					if (!RunActive || !InBattle || (env.d?.Value<int?>("battleId") ?? CurrentBattleId) != CurrentBattleId)
						break;
					PlayerState playerState = Players.FirstOrDefault((PlayerState p) => p.id == peer.Id);
					if (playerState != null)
					{
						playerState.dead = true;
						playerState.san = 0;
					}
					BroadcastRoom(immediate: true);
					CheckWipe();
					CheckTurnQuorum(CurrentBattleId, LocalTurn);
				}
				break;
			}
			break;
		case 6:
			switch (t[0])
			{
			case 'd':
				if (t == "damage")
				{
					PlayerState playerState4 = Players.FirstOrDefault((PlayerState p) => p.id == peer.Id);
					if (playerState4 != null)
					{
						playerState4.damage = Mathf.Max(0, (env.d?["total"]?.ToObject<int>()).GetValueOrDefault());
					}
					BroadcastRoom(immediate: false);
				}
				break;
			case 'r':
				if (t == "resync")
				{
					SendResyncTo(peer);
				}
				break;
			}
			break;
		case 9:
			switch (t[0])
			{
			case 't':
			{
				if (!(t == "turnReady") || !CfgSyncTurn)
				{
					break;
				}
				int num2 = env.d?["battleId"]?.ToObject<int>() ?? (-1);
				int num3 = env.d?["turn"]?.ToObject<int>() ?? (-1);
				if (num2 > 0 && num2 != CurrentBattleId)
				{
					Log.Info("ignore stale turnReady for battle " + num2 + " (now " + CurrentBattleId + ")");
					break;
				}
				PlayerState playerState6 = Players.FirstOrDefault((PlayerState p) => p.id == peer.Id);
				if (playerState6 != null && num2 > 0 && !playerState6.dead && !playerState6.won &&
					num3 >= LocalTurn && !_executedTurns.Contains(num2 + ":" + num3))
				{
					ReadyIds.Add(playerState6.id);
					_peerTurn[playerState6.id] = num3;
					_peerTurnBattle[playerState6.id] = num2;
					Log.Info("turn ready " + playerState6.name + " battle=" + num2 + " turn=" + num3 + " curBattle=" + CurrentBattleId + " localTurn=" + LocalTurn);
					BroadcastTurnState();
					CheckTurnQuorum(num2, num3);
				}
				break;
			}
			case 'b':
			{
				if (!(t == "battleWon"))
				{
					break;
				}
				int num = env.d?["battleId"]?.ToObject<int>() ?? (-1);
				if (num != -1 && num != CurrentBattleId)
				{
					Log.Info("ignore stale battleWon for battle " + num + " (now " + CurrentBattleId + ")");
					break;
				}
				PlayerState playerState5 = Players.FirstOrDefault((PlayerState p) => p.id == peer.Id);
				if (playerState5 != null)
				{
					playerState5.won = true;
					playerState5.dead = false;
					playerState5.battleId = CurrentBattleId;
					BroadcastVictoryOrRevival();
					BroadcastRoom(immediate: true);
				}
				MaybeAllWon();
				CheckTurnQuorum(CurrentBattleId, LocalTurn);
				break;
			}
			}
			break;
		case 3:
			if (t == "san")
			{
				PlayerState playerState3 = Players.FirstOrDefault((PlayerState p) => p.id == peer.Id);
				if (playerState3 != null)
				{
					playerState3.san = env.d?["san"]?.ToObject<int>() ?? playerState3.san;
					playerState3.maxSan = env.d?["maxSan"]?.ToObject<int>() ?? playerState3.maxSan;
					playerState3.money = env.d?["money"]?.ToObject<int>() ?? playerState3.money;
					BroadcastRoom(immediate: false);
				}
			}
			break;
		case 8:
			if (t == "deckData")
			{
				if (RecordSaveReply(peer, env.d)) break;
				try
				{
					if (env.d?.Value<bool?>("relicsOnly") != true)
						CacheDeck(env.d?["id"]?.ToObject<string>(), env.d?["name"]?.ToObject<string>(), env.d?["cards"]?.ToObject<List<string>>());
				}
				catch
				{
				}
				Server?.Broadcast(env);
				if (env.d?["to"]?.ToObject<string>() == CoopConfig.Current.id)
				{
					LastDeckId = env.d?["id"]?.ToObject<string>();
					LastDeckName = env.d?["name"]?.ToObject<string>();
					LastDeckCards = env.d?["cards"]?.ToObject<List<string>>();
					CoopUI.OpenDeckWindow(LastDeckId, LastDeckCards, env.d?["details"], env.d?["relics"]);
				}
			}
			break;
		case 13:
			if (t == "battleEntered")
			{
				PlayerState playerState2 = Players.FirstOrDefault((PlayerState p) => p.id == peer.Id);
				if (playerState2 != null)
				{
					int battleId = env.d?["battleId"]?.ToObject<int>() ?? CurrentBattleId;
					playerState2.inBattle = true;
					playerState2.battleId = battleId;
					playerState2.won = false;
					playerState2.dead = false;
					RegisterBattleEntered(battleId, playerState2.id);
					Log.Info("battle entered by " + playerState2.name + " battle=" + battleId);
					BroadcastRoom(immediate: true);
				}
			}
			break;
		case 12:
			if (t == "nodeReplaced")
			{
				int col = env.d?["col"]?.ToObject<int>() ?? (-1);
				int valueOrDefault = (env.d?["type"]?.ToObject<int>()).GetValueOrDefault();
				CoopBattlePatches.ApplyRemoteNodeReplacement(col, valueOrDefault);
				Server?.BroadcastExcept(peer, Env.Make("nodeReplaced", new
				{
					col = col,
					type = valueOrDefault
				}));
			}
			break;
		case 11:
			break;
		}
	}

	private void HandleClientMessage(Envelope env)
	{
		if (env.t == "teamState")
		{
			TeamPlay.ReceiveState(env.d?.Value<string>("payload") ?? "");
			return;
		}
		if (env.t == "teamGift")
		{
			TeamPlay.ReceiveGift(env.d.Value<int>("battle"), env.d.Value<string>("receipt"), env.d.Value<int>("choice"));
			return;
		}
		if (env.t == VanillaEventRoute.ResultMessage)
		{
			if (RunActive && vanillaEventRoute is { } route && env.d?.Value<int?>("battleId") == route.BattleId)
				route.ReceiveResult(env.d?.Value<int?>("choice") ?? -1);
			return;
		}

		string t = env.t;
		if (t == null)
		{
			return;
		}
		if (t is "hostDown" or "hostOut")
		{
			if (RunActive && InBattle && !LocalDead && !LocalWon &&
				(env.d?.Value<int?>("battleId") ?? CurrentBattleId) == CurrentBattleId)
				CoopUI.Notify("房主已阵亡，存活队员继续战斗", new Color(1f, 0.75f, 0.4f));
			return;
		}
		if (t == "coopPing")
		{
			SendToHost(Env.Make("coopPong", new { }));
			return;
		}
		if (t == "resumeDenied")
		{
			FinishReconnect(ok: false);
			return;
		}
		if (t == "checkpointReq" || t == "checkpointCheck")
		{
			HandleMobileCheckpoint(env.d, t == "checkpointCheck");
			return;
		}
		if (t == "startRun" && env.d?["checkpoint"] != null)
		{
			RestoreMobileCheckpoint(env.d);
			return;
		}
		if (t == "pirateState")
		{
			SharedEnemies.ReceivePirateState(env.d);
			return;
		}
		if (t == "wavePreview")
		{
			P_MobileWavePreview.Receive(this, env.d);
			return;
		}
		if (t == "pirateSummons")
		{
			MobilePirateWaves.Receive(this, env.d);
			return;
		}
		if (CoopSpectator.Handles(t))
		{
			CoopSpectator.Receive(this, env);
			return;
		}
		if (t == "turnCancelAck")
		{
			var key = (env.d.Value<int>("battleId"), env.d.Value<int>("turn"));
			if (pendingTurnCancel == key)
			{
				pendingTurnCancel = null;
				if (key == (CurrentBattleId, LocalTurn) && !_executedTurns.Contains(key.Item1 + ":" + key.Item2))
					LocalReady = env.d.Value<bool>("ready");
			}
			return;
		}
		if (t == "resumeLobby")
		{
			FinishReconnect(ok: true);
			if (RunActive) ReturnToMenu(keepRoom: true);
			CoopUI.OpenLobby();
			return;
		}
		switch (t.Length)
		{
		case 10:
			switch (t[1])
			{
			case 'e':
				if (t == "resyncData")
				{
					ApplyResync(env.d);
				}
				break;
			case 'u':
				if (t == "bufferUsed")
				{
					int valueOrDefault5 = (env.d?["id"]?.ToObject<int>()).GetValueOrDefault();
					int valueOrDefault6 = (env.d?["layer"]?.ToObject<int>()).GetValueOrDefault();
					SharedEnemies.ApplyBufferUsed(valueOrDefault5, valueOrDefault6);
				}
				break;
			case 'n':
				if (t == "enemyBuffs" && env.d?.Value<int?>("battleId") == CurrentBattleId && SharedEnemies.BuffsOn)
				{
					int valueOrDefault7 = (env.d?["id"]?.ToObject<int>()).GetValueOrDefault();
					List<SharedEnemies.BuffEntry> buffs = env.d?["buffs"]?.ToObject<List<SharedEnemies.BuffEntry>>();
					int ice = env.d?["ice"]?.ToObject<int>() ?? (-1);
					SharedEnemies.ApplyRemoteBuffs(valueOrDefault7, buffs, ice);
				}
				break;
			case 's':
				if (t == "escapedIds")
				{
					SharedEnemies.SetHostLost(env.d?["ids"]?.ToObject<List<int>>());
				}
				break;
			case 'p':
			{
				if (!(t == "hpSnapshot"))
				{
					break;
				}
				JObject jObject = env.d?["hp"] as JObject;
				int num5 = 0;
				if (jObject != null)
				{
					foreach (KeyValuePair<string, JToken> item in jObject)
					{
						if (int.TryParse(item.Key, out var result))
						{
							SharedEnemies.ApplyRemoteHp(result, item.Value.ToObject<int>());
							num5++;
						}
					}
				}
				Log.Info("hp snapshot applied: " + num5);
				break;
			}
			case 'o':
				if (t == "someoneWon")
				{
					OnSomebodyWon(env.d?["battleId"]?.ToObject<int>() ?? CurrentBattleId, fromHost: false);
				}
				break;
			}
			break;
		case 8:
			switch (t[1])
			{
			case 'a':
			{
				if (!(t == "saveFile"))
				{
					break;
				}
				int num3 = env.d?["seq"]?.ToObject<int>() ?? (-1);
				int num4 = env.d?["total"]?.ToObject<int>() ?? (-1);
				string text9 = env.d?["data"]?.ToObject<string>() ?? "";
				if (num3 >= 0 && num4 > 0 && num3 < num4)
				{
					if (_saveChunks == null || _saveTotal != num4 || _saveChunks.Length != num4)
					{
						_saveTotal = num4;
						_saveChunks = new string[num4];
					}
					_saveChunks[num3] = text9;
				}
				break;
			}
			case 't':
			{
				if (!(t == "startRun"))
				{
					break;
				}
				Seed = env.d?["seed"]?.ToObject<int>() ?? Seed;
				bool valueOrDefault3 = env.d?["resume"]?.ToObject<bool>() == true;
				int valueOrDefault4 = (env.d?["mapIndex"]?.ToObject<int>()).GetValueOrDefault();
				string savedPlayerJson = null;
				if (valueOrDefault3)
				{
					try
					{
						JArray jArray = env.d?["players"] as JArray;
						string id = CoopConfig.Current.id;
						string name = CoopConfig.Current.name;
						bool hasOwnSeat = jArray?.Any(row => row.Value<string>("id") == id) == true;
						if (jArray != null)
						{
							for (int i = 0; i < jArray.Count; i++)
							{
								string? obj4 = jArray[i]?["id"]?.ToObject<string>();
								string text7 = jArray[i]?["name"]?.ToObject<string>();
								if (obj4 == id || (!hasOwnSeat && !string.IsNullOrEmpty(name) && text7 == name))
								{
									_pendingRestoreSan = jArray[i]?["san"]?.ToObject<int>() ?? (-1);
									_pendingRestoreMaxSan = jArray[i]?["maxSan"]?.ToObject<int>() ?? (-1);
									_pendingRestoreMoney = jArray[i]?["money"]?.ToObject<int>() ?? (-1);
									savedPlayerJson = jArray[i]?["playerJson"]?.ToObject<string>();
									try
									{
										_pendingRestoreCards = jArray[i]?["cards"]?.ToObject<List<int>>();
									}
									catch
									{
										_pendingRestoreCards = null;
									}
									_restoreForceAt = -1f;
									Log.Info("resume: my saved state san=" + _pendingRestoreSan + "/" + _pendingRestoreMaxSan + " money=" + _pendingRestoreMoney);
									break;
								}
							}
						}
					}
					catch (Exception ex3)
					{
						Log.Error("resume player parse: " + ex3.Message);
					}
					Seed = env.d?["seed"]?.ToObject<int>() ?? Seed;
					_pendingMapIndex = ((valueOrDefault4 > 0) ? valueOrDefault4 : 0);
					MapIndex = valueOrDefault4;
					ResumeFlow = true;
					Log.Info("resume: skip intro/picks for this guest");
				}
				Log.Info("client start run seed=" + Seed + " (runActive=" + RunActive + ", resume=" + valueOrDefault3 + ")");
				if (RunActive)
				{
					ResetRunLocal();
				}
				string text8 = (valueOrDefault3 ? TryBuildSaveJson() : null);
				bool flag = false;
				if (!string.IsNullOrEmpty(text8))
				{
					flag = ApplyRemoteSave(text8, savedPlayerJson);
					if (flag)
					{
						_pendingMapIndex = -1;
					}
				}
				_saveChunks = null;
				_saveTotal = -1;
				if (!flag)
				{
					StartLocalRun();
				}
				break;
			}
			case 'e':
				if (t == "deckData" && env.d?["to"]?.ToObject<string>() == CoopConfig.Current.id)
				{
					LastDeckId = env.d?["id"]?.ToObject<string>();
					LastDeckName = env.d?["name"]?.ToObject<string>();
					LastDeckCards = env.d?["cards"]?.ToObject<List<string>>();
					CoopUI.OpenDeckWindow(LastDeckId, LastDeckCards, env.d?["details"], env.d?["relics"]);
				}
				break;
			}
			break;
		case 7:
			switch (t[0])
			{
			case 'w':
			{
				if (!(t == "welcome"))
				{
					break;
				}
				string text2 = env.d?["selfId"]?.ToObject<string>();
				if (!string.IsNullOrEmpty(text2)) Link?.CompleteHandshake();
				hostCanCancelTurn = env.d.Value<bool?>("canCancelTurn") == true;
				HostSupportsPirateSync = env.d.Value<bool?>("pirateSync") == true;
				pendingTurnCancel = null;
				if (text2 != null)
				{
					CoopConfig.Current.id = text2;
					reconnectToken = env.d.Value<string>("token") ?? reconnectToken;
					MobileRoom = env.d.Value<bool?>("androidHost") == true;
					MobilePirateSummons = env.d.Value<bool?>("pirateSummons") == true;
				}
				RoomName = env.d?["room"]?.ToObject<string>() ?? "房间";
				ReadPlayers(env.d?["players"]);
				Status = "已加入房间: " + RoomName;
				if (UsingP2p && !Reconnecting) CoopUI.CloseP2pPanel();
				Log.Info("joined room " + RoomName + " selfId=" + text2);
				string text3 = env.d?["ver"]?.ToObject<string>();
				if (!string.IsNullOrEmpty(text3) && text3 != CoopVersion.Value)
				{
					LastError = "版本不一致：你的版本 " + CoopVersion.Value + "，房主版本 " + text3;
					try
					{
						CoopUI.Notify(LastError + "，请换成同一版本", new Color(1f, 0.5f, 0.45f), 8f);
					}
					catch
					{
					}
					Log.Error("host version mismatch: " + text3);
					LeaveRoom();
				}
				break;
			}
			case 'e':
				if (t == "enemyHp")
					SharedEnemies.ReceiveVitals(env.d);
				break;
			case 'd':
				if (t == "deckReq" && env.d?["target"]?.ToObject<string>() == CoopConfig.Current.id)
				{
					SendDeckData(env.d?["from"]?.ToObject<string>(), env.d?.Value<bool?>("relicsOnly") == true,
						env.d?.Value<string>("saveRequest"));
				}
				break;
			case 'r':
			{
				if (!(t == "runOver"))
				{
					break;
				}
				string text = env.d?["reason"]?.ToObject<string>() ?? "run over";
				if (text == "host_left")
				{
					Log.Info("host ended the run (back to menu), keep room");
					_allWonSent = false;
					PendingWin = false;
					WinChainStarted = false;
					ResetRunLocal();
					RunActive = false;
					Status = "房主结束了本局，可等待房主重新开始";
					try
					{
						CoopUI.Notify("房主结束了本局，已回到房间", new Color(1f, 0.85f, 0.5f), 4f);
					}
					catch
					{
					}
					ReturnToMenu(keepRoom: true);
				}
				else
				{
					HandleRunOver(text);
				}
				break;
			}
			}
			break;
		case 6:
			switch (t[0])
			{
			case 'a':
				if (t == "allWon")
				{
					int num9 = env.d?["battleId"]?.ToObject<int>() ?? (-1);
					if (num9 != -1 && num9 != CurrentBattleId)
					{
						Log.Info("ignore stale allWon for battle " + num9 + " (now " + CurrentBattleId + ")");
					}
					else
					{
						ApplyAllWon();
					}
				}
				break;
			case 'r':
			{
				if (!(t == "resume"))
				{
					break;
				}
				int valueOrDefault8 = (env.d?["seed"]?.ToObject<int>()).GetValueOrDefault();
				if (valueOrDefault8 != 0 && Seed != 0 && valueOrDefault8 != Seed)
				{
					LastError = "无法重连：本局进度不一致";
					FinishReconnect(ok: false);
					break;
				}
				TeamPlay.ResumeExchange(env.d?.Value<string>("completedTrade"));
				int valueOrDefault9 = (env.d?["travelSerial"]?.ToObject<int>()).GetValueOrDefault();
				int num8 = env.d?["layer"]?.ToObject<int>() ?? (-1);
				int node = env.d?["node"]?.ToObject<int>() ?? (-1);
				int valueOrDefault10 = (env.d?["battleId"]?.ToObject<int>()).GetValueOrDefault();
				int valueOrDefault11 = (env.d?["battleSeed"]?.ToObject<int>()).GetValueOrDefault();
				string configName = env.d?["config"]?.ToObject<string>();
				string eventId = env.d?["event"]?.ToObject<string>();
				bool valueOrDefault12 = env.d?["toStore"]?.ToObject<bool>() == true;
				int valueOrDefault13 = (env.d?["mapIndex"]?.ToObject<int>()).GetValueOrDefault();
				if (valueOrDefault9 > TravelSerial && num8 >= 0)
				{
					BeginVanillaEventRoute(env, valueOrDefault10, eventId);
					TravelSerial = valueOrDefault9;
					ApplyTravel(num8, node, valueOrDefault10, valueOrDefault11, configName, eventId, valueOrDefault12, valueOrDefault13);
				}
				else if (valueOrDefault9 == TravelSerial)
					CoopLawnEventBridge.Restore(eventId, valueOrDefault10, valueOrDefault11);
				FinishReconnect(ok: true);
				LocalScene = (SceneType)(-1);
				CoopUI.Notify("已重新连接到房主");
				Log.Info("resumed run, travelSerial=" + TravelSerial);
				break;
			}
			case 't':
				if (t == "travel")
				{
					int layer = env.d?["layer"]?.ToObject<int>() ?? (-1);
					int node2 = env.d?["node"]?.ToObject<int>() ?? (-1);
					int valueOrDefault14 = (env.d?["battleId"]?.ToObject<int>()).GetValueOrDefault();
					int valueOrDefault15 = (env.d?["battleSeed"]?.ToObject<int>()).GetValueOrDefault();
					string configName2 = env.d?["config"]?.ToObject<string>();
					string eventId2 = env.d?["event"]?.ToObject<string>();
					bool valueOrDefault16 = env.d?["toStore"]?.ToObject<bool>() == true;
					int valueOrDefault17 = (env.d?["mapIndex"]?.ToObject<int>()).GetValueOrDefault();
					int valueOrDefault18 = (env.d?["travelSerial"]?.ToObject<int>()).GetValueOrDefault();
					if (valueOrDefault18 > TravelSerial)
					{
						TravelSerial = valueOrDefault18;
					}
					BeginVanillaEventRoute(env, valueOrDefault14, eventId2);
					BattlePlayerCount = Mathf.Max(1, env.d?["players"]?.ToObject<int>() ?? I.Players.Count);
					ApplyTravel(layer, node2, valueOrDefault14, valueOrDefault15, configName2, eventId2, valueOrDefault16, valueOrDefault17);
				}
				break;
			case 'n':
				if (t == "notice")
				{
					Status = env.d?["text"]?.ToObject<string>() ?? Status;
				}
				break;
			}
			break;
		case 9:
			switch (t[0])
			{
			case 'c':
				if (t == "chestOpen")
				{
					CoopChest.ApplyOpen((env.d?["id"]?.ToObject<int>()).GetValueOrDefault(), env.d?["items"]?.ToObject<List<int>>(), (env.d?["money"]?.ToObject<int>()).GetValueOrDefault());
				}
				break;
			case 'v':
				if (t == "voteState")
				{
					ReadPlayers(env.d?["players"]);
				}
				break;
			case 't':
			{
				if (!(t == "turnState"))
				{
					break;
				}
				if (env.d.Value<int>("battleId") != CurrentBattleId || env.d.Value<int>("turn") < LocalTurn)
					break;
				ReadyIds.Clear();
				List<string> list = env.d?["ready"]?.ToObject<List<string>>();
				if (list != null)
				{
					foreach (string item2 in list)
					{
						ReadyIds.Add(item2);
					}
				}
				int num = env.d?["turn"]?.ToObject<int>() ?? (-1);
				QueueAuthorizedTurns(env.d.Value<int?>("throughTurn") ?? num - 1);
				if (!Executing && _authorizedThroughTurn < LocalTurn && num == LocalTurn && pendingTurnCancel == null)
					LocalReady = ReadyIds.Contains(CoopConfig.Current.id);
				break;
			}
			}
			break;
		case 11:
			switch (t[0])
			{
			case 'c':
				if (t == "chestResult")
				{
					CoopChest.ApplyResult(env.d?["item"]?.ToObject<int>() ?? (-1), env.d?["winner"]?.ToObject<string>(), env.d?["rolls"]?.ToObject<List<CoopChest.DiceRoll>>(), env.d?["remaining"]?.ToObject<List<int>>(), fromHost: false);
				}
				break;
			case 't':
				if (t == "turnExecute")
				{
					int valueOrDefault19 = (env.d?["battleId"]?.ToObject<int>()).GetValueOrDefault();
					int turn = env.d.Value<int>("turn");
					if (valueOrDefault19 == CurrentBattleId)
						QueueAuthorizedTurns(turn);
				}
				break;
			}
			break;
		case 4:
			if (t == "room")
			{
				RoomName = env.d?["room"]?.ToObject<string>() ?? RoomName;
				ReadPlayers(env.d?["players"]);
				MonsterHpScale = env.d?["hpScale"]?.ToObject<float>() ?? MonsterHpScale;
				MonsterAtkScale = env.d?["atkScale"]?.ToObject<float>() ?? MonsterAtkScale;
				ApplyCfg(env.d?["cfg"] as JObject);
				int num6 = env.d?["cfg"]?["speed"]?.ToObject<int>() ?? (-1);
				if (num6 > 0)
				{
					ApplyHostSpeed(num6);
				}
				float num7 = env.d?["skipIn"]?.ToObject<float>() ?? (-1f);
				SkipIn = ((num7 > 0f) ? num7 : (-1f));
			}
			break;
		case 5:
		{
			if (!(t == "extra"))
			{
				break;
			}
			string text5 = env.d?["key"]?.ToObject<string>() ?? "";
			string text6 = env.d?["data"]?.ToObject<string>() ?? "";
			if (string.IsNullOrEmpty(text5))
			{
				break;
			}
			Log.Info("extra recv key=" + text5 + " from=" + (env.d?["from"]?.ToObject<string>() ?? "?") + " len=" + text6.Length);
			try
			{
				this.OnExtra?.Invoke(text5, text6);
				break;
			}
			catch (Exception ex2)
			{
				Log.Error("extra handler: " + ex2.Message);
				break;
			}
		}
		case 12:
			if (t == "nodeReplaced")
			{
				CoopBattlePatches.ApplyRemoteNodeReplacement(env.d?["col"]?.ToObject<int>() ?? (-1), (env.d?["type"]?.ToObject<int>()).GetValueOrDefault());
			}
			break;
		}
	}

	private void ReadPlayers(JToken token)
	{
		if (token != null)
		{
			List<PlayerState> list;
			try
			{
				list = token.ToObject<List<PlayerState>>();
			}
			catch
			{
				return;
			}
			if (list != null)
			{
				Players.Clear();
				Players.AddRange(list);
			}
		}
	}

	public void SendExtra(string key, string json)
	{
		if (string.IsNullOrEmpty(key) || (!IsHost && !IsClient))
		{
			return;
		}
		Envelope envelope = Env.Make("extra", new
		{
			key = key,
			data = (json ?? ""),
			from = CoopConfig.Current.id
		});
		try
		{
			if (IsHost)
			{
				Server?.Broadcast(envelope);
			}
			else
			{
				Link?.Send(envelope);
			}
			Log.Info("extra send key=" + key + " len=" + (json ?? "").Length);
		}
		catch (Exception ex)
		{
			Log.Error("send extra: " + ex.Message);
		}
	}

	public void SendEnemyMax(int id, int max, int atk)
	{
		if (!IsHost || Server == null || id <= 0 || max <= 0)
		{
			return;
		}
		try
		{
			Server.Broadcast(Env.Make("enemyMax", new { battleId = CurrentBattleId, id, max, atk }));
		}
		catch (Exception ex)
		{
			Log.Error("send enemy max: " + ex.Message);
		}
	}

	public void MarkRoomDirty()
	{
		_roomDirty = true;
	}

	private void BroadcastRoom(bool immediate)
	{
		if (IsHost && Server != null)
		{
			if (!immediate && !_roomDirty)
			{
				_roomDirty = true;
				return;
			}
			_roomDirty = false;
			Server.Broadcast(Env.Make("room", new
			{
				room = RoomName,
				players = Players,
				hpScale = MonsterHpScale,
				waveHostFinishedBattle = _hostWavesFinishedBattle,
				atkScale = MonsterAtkScale,
				skipIn = SkipIn,
				cfg = CfgPayload()
			}));
			Discovery.PlayerCount = Players.Count;
		}
	}

	private void BroadcastTurnState()
	{
		if (IsHost && Server != null)
		{
			Server.Broadcast(Env.Make("turnState", new
			{
				battleId = CurrentBattleId,
				turn = LocalTurn,
				throughTurn = _authorizedThroughTurn,
				ready = ReadyIds.ToList()
			}));
		}
	}

	private void SendToHost(Envelope env)
	{
		if (IsClient)
		{
			Link?.Send(env);
		}
	}

	public void Update(float dt)
	{
		if (!RunActive && _clientSpeedBeforeRun > 0)
		{
			RestoreSpeed();
		}
		_tick += dt;
		_inbox.Drain(64, error => Log.Error("inbox action: " + error));
		if (SkipIntroPending)
		{
			SceneSwitcher instance = SceneSwitcher.Instance;
			if (instance != null && !instance.IsSwitching)
			{
				SkipIntroPending = false;
				try
				{
					Log.Info("skip intro -> overworld (deferred)");
					instance.Switch(SceneType.OverWorld);
				}
				catch (Exception ex2)
				{
					Log.Error("skip intro: " + ex2);
				}
			}
		}
		PollLocalState(dt);
		if (RunActive && TeamPlay.Rules != 0)
		{
			TeamMenu.CheckSupport(InBattle && LocalDead);
			if (IsHost) TeamPlay.TickHost(LocalTurn);
			if (InBattle && !LocalDead && !LocalWon && !LocalReady && !Executing)
				TeamPlay.ApplyBenefits(GameReadyForTurn());
		}
		TickNamedSave();
		TickSavedExit();
		if (_pendingMapIndex >= 0)
		{
			SceneSwitcher instance2 = SceneSwitcher.Instance;
			if (_pendingMapSince <= 0f)
			{
				_pendingMapSince = Time.realtimeSinceStartup;
			}
			bool flag = Time.realtimeSinceStartup - _pendingMapSince > 8f;
			bool num = (instance2 != null && !instance2.IsSwitching && LocalScene == SceneType.OverWorld && !InBattle) || flag;
			if (flag)
			{
				Log.Info("pending map sync timeout -> force load mapIndex=" + _pendingMapIndex);
			}
			if (num)
			{
				int pendingMapIndex = _pendingMapIndex;
				_pendingMapIndex = -1;
				_pendingMapSince = 0f;
				try
				{
					RogueManager instance3 = BaseMonoManager<RogueManager>.Instance;
					if (instance3 != null && instance3.CurrentMapIndex != pendingMapIndex)
					{
						Log.Info("sync map index -> " + pendingMapIndex + " (was " + instance3.CurrentMapIndex + ")");
						instance3.LoadNewMap(pendingMapIndex);
					}
				}
				catch (Exception ex4)
				{
					Log.Error("sync map index failed: " + ex4);
				}
			}
		}
		if (_pendingLayer >= 0)
		{
			SceneSwitcher instance4 = SceneSwitcher.Instance;
			if (instance4 != null && !instance4.IsSwitching && _pendingMapIndex < 0)
			{
				int pendingLayer = _pendingLayer;
				int pendingNode = _pendingNode;
				_pendingLayer = -1;
				_pendingNode = -1;
				ApplyTravelLocal(pendingLayer, pendingNode, CurrentBattleId, CurrentBattleSeed, PendingBattleConfig, PendingEventId, PendingEventToStore);
			}
		}
		if (_travelPending && Time.realtimeSinceStartup > _travelCooldown + 0.5f)
		{
			_travelPending = false;
		}
		if (IsHost)
		{
			Discovery.Tick(dt);
			HostTick(dt);
			if (RunActive && CfgSyncSpeed)
			{
				_speedPoll += dt;
				if (_speedPoll >= 0.5f)
				{
					_speedPoll = 0f;
					try
					{
						if (SingletonBasePanel<SettingPanel>.Instance != null && SingletonBasePanel<SettingPanel>.Instance.TryGetIntValue(SpeedKey, out var value) && value > 0)
						{
							if (_lastPanelSpeed < 0)
							{
								_lastPanelSpeed = value;
								if (HostSpeed < 0)
								{
									NoteHostSpeed(value, fromPanel: true);
								}
							}
							else if (value != _lastPanelSpeed)
							{
								NoteHostSpeed(value, fromPanel: true);
							}
						}
					}
					catch
					{
					}
				}
			}
			if (_roomDirty && (_roomDirtyTimer -= dt) <= 0f)
			{
				_roomDirtyTimer = 0.2f;
				BroadcastRoom(immediate: true);
			}
		}
		else
		{
			Discovery.Tick(dt);
			DrainDiscovery();
		}
		if (!IsHost && SkipIn > 0f)
		{
			SkipIn = Mathf.Max(0f, SkipIn - dt);
		}
		BattleTick(dt);
		SharedEnemies.Tick(dt);
		SendDamageIfChanged();
		if (Reconnecting)
		{
			TickReconnect(dt);
		}
		if (IsHost)
		{
			TickPurgeOffline(dt);
		}
		if (IsHost && InBattle && !_allWonSent)
		{
			_allWonTimer += dt;
			if (_allWonTimer > 0.5f)
			{
				_allWonTimer = 0f;
				MaybeAllWon();
			}
		}
		if (IsClient && PendingWin && !_allWonSent)
		{
			TickPendingWin(dt);
		}
		if (Mode != CoopMode.None && LocalScene == SceneType.Start && Time.realtimeSinceStartup - _lastFadeClear > 1.5f)
		{
			_lastFadeClear = Time.realtimeSinceStartup;
			ClearFadeOverlay();
		}
		if (CoopConfig.Current.testBackToMenu > 0f && InBattle)
		{
			_testBackTimer += dt;
			if (_testBackTimer > CoopConfig.Current.testBackToMenu)
			{
				_testBackTimer = -9999f;
				Log.Info("test: back to menu");
				ReturnToMenu(keepRoom: true);
			}
		}
		if ((RunActive || TestSolo) && InBattle && LocalWon && !PendingWin && !WinChainStarted)
		{
			_stuckWinTimer += dt;
			if (_stuckWinTimer > 26f)
			{
				_stuckWinTimer = 0f;
				bool flag2 = false;
				try
				{
					flag2 = RescueStuckWin();
				}
				catch (Exception ex5)
				{
					Log.Error("stuck win rescue: " + ex5.Message);
				}
				if (!flag2)
				{
					Log.Info("stuck win flag cleared after 26s (battle STILL " + CurrentBattleId + ")");
					LocalWon = false;
					_allWonSent = false;
					PendingWin = false;
					PlayerState localPlayer = LocalPlayer;
					if (localPlayer != null)
					{
						localPlayer.won = false;
					}
				}
			}
		}
		else
		{
			_stuckWinTimer = 0f;
		}
		if (CoopConfig.Current.testAllWon > 0f && RunActive && InBattle && !_testAllWonDone && Time.realtimeSinceStartup - _battleStartedAt > CoopConfig.Current.testAllWon)
		{
			_testAllWonDone = true;
			Log.Info("test: forcing all-won " + CoopConfig.Current.testAllWon + "s after battle init");
			ApplyAllWon();
		}
		if (CoopConfig.Current.testSpeed > 0 && RunActive && InBattle && !_testSpeedDone && Time.realtimeSinceStartup - _battleStartedAt > 6f)
		{
			_testSpeedDone = true;
			Log.Info("test: battle speed -> " + CoopConfig.Current.testSpeed + " (host=" + IsHost + ")");
			try
			{
				if (IsHost)
				{
					NoteHostSpeed(CoopConfig.Current.testSpeed, fromPanel: false);
				}
				else
				{
					SettingPanel instance5 = SingletonBasePanel<SettingPanel>.Instance;
					if (instance5 == null)
					{
						Log.Error("test speed: SettingPanel.Instance is null");
					}
					else
					{
						instance5.NotifyIntValueChanged(SpeedKey, CoopConfig.Current.testSpeed);
					}
				}
			}
			catch (Exception ex6)
			{
				Log.Error("test speed: " + ex6.Message);
			}
		}
		if (_winRetryAt > 0f && Time.realtimeSinceStartup >= _winRetryAt && RunActive && InBattle)
		{
			_winRetryAt = 0f;
			if (PendingWin || IsHost)
			{
				ApplyAllWon();
			}
		}
		if (IsHost && InBattle)
		{
			TickTurnStuck(dt);
		}
		if (IsHost && InBattle)
		{
			_turnStateResend += dt;
			if (_turnStateResend >= 1f)
			{
				_turnStateResend = 0f;
				BroadcastTurnState();
			}
		}
		if (_runOverTimer > 0f)
		{
			_runOverTimer -= dt;
			if (_runOverTimer <= 0f)
			{
				ReturnToMenu();
			}
		}
		if (CoopConfig.Current.autoStart && IsHost && !RunActive && AllReady && _autoStartTimer < 0f)
		{
			_autoStartTimer = Math.Max(0.5f, CoopConfig.Current.autoStartDelay);
		}
		if (_autoStartTimer > 0f)
		{
			_autoStartTimer -= dt;
			if (_autoStartTimer <= 0f)
			{
				RequestStartRun();
			}
		}
	}

	private void DrainDiscovery()
	{
		while (true)
		{
			if (!Discovery.Found.TryDequeue(out var room))
			{
				break;
			}
			string key = room.ip + ":" + room.port;
			RoomSeen[key] = Time.realtimeSinceStartup;
			int num = KnownRooms.FindIndex((RoomInfo r) => r.ip == room.ip && r.port == room.port);
			if (num >= 0)
			{
				KnownRooms[num] = room;
				continue;
			}
			KnownRooms.Add(room);
			Log.Info("room found " + room.room + " @ " + room.ip + ":" + room.port + " " + room.count + "/" + room.max + " " + room.state + ((room.ip == "127.0.0.1") ? " (本机)" : ""));
		}
		for (int num2 = KnownRooms.Count - 1; num2 >= 0; num2--)
		{
			RoomInfo roomInfo = KnownRooms[num2];
			string key2 = roomInfo.ip + ":" + roomInfo.port;
			if (!RoomSeen.TryGetValue(key2, out var value) || Time.realtimeSinceStartup - value > 4f)
			{
				KnownRooms.RemoveAt(num2);
				RoomSeen.Remove(key2);
			}
		}
	}

	private void PollLocalState(float dt)
	{
		_scenePollTimer -= dt;
		if (_scenePollTimer > 0f)
		{
			return;
		}
		_scenePollTimer = 0.1f;
		SceneSwitcher instance = SceneSwitcher.Instance;
		SceneType sceneType = ((instance != null) ? instance.CurrentSceneType : SceneType.Start);
		bool flag = instance != null && instance.IsSwitching;
		bool flag2 = false;
		try
		{
			if (SingletonBasePanel<GameEventPanel>.HasInstance)
			{
				GameEventPanel instance2 = SingletonBasePanel<GameEventPanel>.Instance;
				flag2 = instance2 != null && instance2.IsVisible;
			}
		}
		catch
		{
		}
		SceneType localScene = LocalScene;
		bool flag3 = sceneType != LocalScene || flag != LocalBusy || flag2 != LocalEventOpen;
		LocalScene = sceneType;
		if (localScene == SceneType.Battle && sceneType != SceneType.Battle)
		{
			InBattle = false;
			if (LocalPlayer != null) LocalPlayer.inBattle = false;
		}
		LocalBusy = flag;
		LocalEventOpen = flag2;
		PlayerState localPlayer = LocalPlayer;
		if (localPlayer != null)
		{
			localPlayer.scene = (int)sceneType;
			localPlayer.eventOpen = flag2;
			localPlayer.busy = flag;
		}
		PollSan();
		if (_pendingRestoreSan >= 0 || _pendingRestoreMoney >= 0 || _pendingRestoreMaxSan >= 0)
		{
			if ((sceneType == SceneType.OverWorld && !flag) || Time.realtimeSinceStartup > _restoreForceAt)
			{
				try
				{
					Player player = ((BaseMonoManager<RogueManager>.Instance != null) ? BaseMonoManager<RogueManager>.Instance.GetPlayer() : null);
					if (player != null && player.data != null)
					{
						if (_pendingRestoreMaxSan > 0)
						{
							player.data.MaxHealth = _pendingRestoreMaxSan;
						}
						if (_pendingRestoreSan > 0)
						{
							player.data.Health = Mathf.Min(_pendingRestoreSan, player.data.MaxHealth);
						}
						if (_pendingRestoreMoney >= 0)
						{
							player.data.Money = _pendingRestoreMoney;
						}
						if (_pendingRestoreCards != null && _pendingRestoreCards.Count > 0)
						{
							try
							{
								CardInventory inventory = player.Inventory;
								List<CardData> list = new List<CardData>(player.data.inventoryData);
								inventory.RemoveCardsByReference(list.ToArray());
								int num = 0;
								for (int i = 0; i < _pendingRestoreCards.Count; i++)
								{
									CardConfig value = null;
									if (ConfigLoader.CardConfigsDic != null)
									{
										ConfigLoader.CardConfigsDic.TryGetValue((CardType)_pendingRestoreCards[i], out value);
									}
									if (!(value == null))
									{
										inventory.AddCard(value);
										num++;
									}
								}
								Log.Info("resume: deck restored " + num + "/" + _pendingRestoreCards.Count);
							}
							catch (Exception ex)
							{
								Log.Error("resume deck: " + ex.Message);
							}
						}
						_pendingRestoreCards = null;
						ResumeFlow = false;
						Log.Info("resume: applied my saved state san=" + player.data.Health + "/" + player.data.MaxHealth + " money=" + player.data.Money);
						_pendingRestoreSan = (_pendingRestoreMaxSan = (_pendingRestoreMoney = -1));
						_restoreForceAt = -1f;
					}
				}
				catch (Exception ex2)
				{
					Log.Error("resume apply: " + ex2.Message);
				}
			}
			else if (_restoreForceAt < 0f)
			{
				_restoreForceAt = Time.realtimeSinceStartup + 20f;
			}
		}
		if (flag3)
		{
			if (sceneType != localScene)
			{
				Log.Info("scene -> " + sceneType.ToString() + " busy=" + flag + " event=" + flag2);
			}
			if (IsHost)
			{
				BroadcastRoom(immediate: false);
			}
			else if (IsClient)
			{
				SendToHost(Env.Make("scene", new
				{
					scene = (int)sceneType,
					eventOpen = flag2,
					busy = flag
				}));
			}
			if (sceneType == SceneType.Ending && RunActive)
			{
				Log.Info("ending scene reached");
				RunOver("victory");
			}
		}
		CheckBackToMenu(sceneType, flag);
	}

	private bool MenuPanelVisible()
	{
		try
		{
			return UnityEngine.Object.FindFirstObjectByType<MainMenuPanel>() != null;
		}
		catch
		{
			return false;
		}
	}

	public static void ClearFadeOverlay()
	{
		try
		{
			TransitionUIMgr transitionUIMgr = UnityEngine.Object.FindFirstObjectByType<TransitionUIMgr>();
			if (transitionUIMgr == null)
			{
				return;
			}
			transitionUIMgr.EnsureMaterialInstance();
			if (transitionUIMgr.blackScreenImage != null && transitionUIMgr.blackScreenImage.material != null)
			{
				float num = transitionUIMgr.blackScreenImage.material.GetFloat("_Size");
				transitionUIMgr.blackScreenImage.material.SetFloat("_Size", 0f);
				FieldInfo field = typeof(TransitionUIMgr).GetField("IsTransitioning", BindingFlags.Instance | BindingFlags.NonPublic);
				if (field != null)
				{
					field.SetValue(transitionUIMgr, false);
				}
				if (num > 0.01f)
				{
					Log.Info("fade overlay cleared (was " + num.ToString("0.0") + ")");
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("clear fade: " + ex.Message);
		}
	}

	private void CheckBackToMenu(SceneType scene, bool busy)
	{
		if (RunStarting && SceneSwitcher.Instance != null && !MenuPanelVisible())
			RunStarting = false;
		if (!RunActive || RunStarting || busy || _runOverTimer > 0f || scene != SceneType.Start || !MenuPanelVisible())
		{
			_menuSince = -1f;
		}
		else if (_menuSince < 0f)
		{
			_menuSince = Time.realtimeSinceStartup;
		}
		else if (!(Time.realtimeSinceStartup - _menuSince < 1.2f))
		{
			_menuSince = -1f;
			OnBackToMenu();
		}
	}

	private void OnBackToMenu()
	{
		Log.Info("back to menu while run active -> reset run (mode=" + Mode.ToString() + ")");
		_runOverTimer = -1f;
		_autoStartTimer = -1f;
		_allWonSent = false;
		PendingWin = false;
		WinChainStarted = false;
		ResetRunLocal();
		RunActive = false;
		for (int i = 0; i < Players.Count; i++)
		{
			PlayerState playerState = Players[i];
			playerState.dead = false;
			playerState.won = false;
			playerState.voteLayer = -1;
			playerState.voteNode = -1;
		}
		if (IsHost)
		{
			PlayerState localPlayer = LocalPlayer;
			if (localPlayer != null)
			{
				localPlayer.ready = true;
			}
			Server?.Broadcast(Env.Make("runOver", new
			{
				reason = "host_left"
			}));
			Status = "已回到主菜单，房间保持开启，可重新开始";
			LastError = "";
			BroadcastRoom(immediate: true);
			Log.Info("host back to menu, room kept, run reset");
		}
		else
		{
			try
			{
				CoopUI.Notify("已离开本局", new Color(1f, 0.85f, 0.5f));
			}
			catch
			{
			}
			LeaveRoom();
		}
	}

	private void PollSan()
	{
		try
		{
			RogueManager instance = BaseMonoManager<RogueManager>.Instance;
			Player player = ((instance != null) ? instance.player : null);
			if (player == null || player.data == null)
			{
				return;
			}
			int health = player.data.Health;
			int maxHealth = player.data.MaxHealth;
			int num = LocalMoney();
			bool num2 = health != LocalSan || maxHealth != LocalMaxSan;
			bool flag = num != _lastMoneySent;
			if (num2 || flag)
			{
				LocalSan = health;
				LocalMaxSan = maxHealth;
				_lastMoneySent = num;
				PlayerState localPlayer = LocalPlayer;
				if (localPlayer != null)
				{
					localPlayer.san = health;
					localPlayer.maxSan = maxHealth;
					localPlayer.money = num;
				}
				if (flag)
				{
					Log.Info("money -> " + num);
				}
				if (IsHost)
				{
					BroadcastRoom(immediate: false);
				}
				else if (IsClient)
				{
					SendToHost(Env.Make("san", new
					{
						san = health,
						maxSan = maxHealth,
						money = num
					}));
				}
			}
		}
		catch
		{
		}
	}

	public void VotesClear()
	{
		for (int i = 0; i < Players.Count; i++)
		{
			Players[i].voteLayer = -1;
			Players[i].voteNode = -1;
		}
	}

	public static bool EventPanelVisible()
	{
		try
		{
			if (!SingletonBasePanel<GameEventPanel>.HasInstance)
			{
				return false;
			}
			GameEventPanel instance = SingletonBasePanel<GameEventPanel>.Instance;
			return instance != null && instance.IsVisible;
		}
		catch
		{
			return false;
		}
	}

	public void RequestVote(int layer, int node)
	{
		if (!RunActive || TeamPlay.BlocksMap)
		{
			return;
		}
		SceneSwitcher instance = SceneSwitcher.Instance;
		if (instance == null || instance.CurrentSceneType != SceneType.OverWorld || instance.IsSwitching || _travelPending || Time.realtimeSinceStartup < _travelCooldown || EventPanelVisible() || LocalScene != SceneType.OverWorld || vanillaEventRoute is { Applied: false })
		{
			return;
		}
		PlayerState localPlayer = LocalPlayer;
		if (localPlayer != null)
		{
			localPlayer.voteLayer = layer;
			localPlayer.voteNode = node;
			Log.Info("vote " + layer + "/" + node);
			if (IsHost)
			{
				BroadcastRoom(immediate: true);
				CheckVotes();
			}
			else
			{
				SendToHost(Env.Make("vote", new { layer, node }));
			}
		}
	}

	private bool EveryoneInOverworld()
	{
		if (vanillaEventRoute is { Applied: false }) return false;
		for (int i = 0; i < Players.Count; i++)
		{
			PlayerState playerState = Players[i];
			if (playerState.connected && (playerState.scene != 1 || playerState.eventOpen || playerState.busy))
			{
				return false;
			}
		}
		return true;
	}

	private void CheckVotes()
	{
		if (!IsHost || !RunActive || _travelPending || _travelCooldown > Time.realtimeSinceStartup || EventPanelVisible() || vanillaEventRoute is { Applied: false })
		{
			return;
		}
		List<PlayerState> list = Players.Where((PlayerState p) => p.connected).ToList();
		if (list.Count == 0 || list.Any((PlayerState p) => p.voteLayer < 0))
		{
			return;
		}
		int layer = list[0].voteLayer;
		int node = list[0].voteNode;
		if (list.Any((PlayerState p) => p.voteLayer != layer || p.voteNode != node))
		{
			return;
		}
		if (!EveryoneInOverworld())
		{
			if (!(Time.realtimeSinceStartup - _lastVoteBlockLog > 2f))
			{
				return;
			}
			_lastVoteBlockLog = Time.realtimeSinceStartup;
			StringBuilder stringBuilder = new StringBuilder();
			foreach (PlayerState item in list)
			{
				stringBuilder.Append(item.name).Append(":scene=").Append(item.scene)
					.Append(item.eventOpen ? "(event)" : "")
					.Append(" ");
			}
			Log.Info("votes agreed but not all in overworld: " + stringBuilder);
		}
		else
		{
			StartTravel(layer, node);
		}
	}

	private void StartTravel(int layerPos, int nodeIndex, bool force = false)
	{
		if (TeamPlay.BlocksMap || SavingBeforeExit || vanillaEventRoute is { Applied: false } || !force && SaveBeforeTravel()) return;
		RogueManager instance = BaseMonoManager<RogueManager>.Instance;
		if (instance == null)
		{
			return;
		}
		MapNode mapNode = null;
		try
		{
			List<MapLayer> layerList = instance.mapManager.GetMap().GetLayerList();
			if (layerPos < 0 || layerPos >= layerList.Count)
			{
				return;
			}
			mapNode = layerList[layerPos].GetNodeByNodeIndex(nodeIndex);
		}
		catch (Exception ex)
		{
			Log.Error("find node: " + ex);
			return;
		}
		if (mapNode == null)
		{
			Log.Error("travel node not found " + layerPos + "/" + nodeIndex);
			return;
		}
		if (!force && (!mapNode.IsSelectable || mapNode.IsVisited))
		{
			Log.Info("node not selectable, clear votes");
			VotesClear();
			BroadcastRoom(immediate: true);
			return;
		}
		_travelCooldown = Time.realtimeSinceStartup + 2.5f;
		_travelPending = true;
		int num = ++BattleSerial;
		int num2 = Math.Abs(Guid.NewGuid().GetHashCode()) % 1000000000;
		CurrentBattleId = num;
		TeamPlay.Travel(num, mapNode.nodeType is MapNodeType.HardFight or MapNodeType.Boss);
		CurrentBattleSeed = num2;
		LastBattleConfig = null;
		LastEventId = null;
		LastEventToStore = false;
		VotesClear();
		BattlePlayerCount = Mathf.Max(1, Players.Count(p => p.connected));
		vanillaEventRoute = null;
		ApplyTravelLocal(layerPos, nodeIndex, num, num2, null, null, toStore: false);
		if (LastEventId == VanillaEventRoute.EventId &&
			Players.All(player => player.host || player.vanillaRoute))
			vanillaEventRoute = new VanillaEventRoute(num) { TravelApplied = true };
		TravelSerial++;
		LastTravelLayer = layerPos;
		LastTravelNode = nodeIndex;
		LastTravelBattleId = num;
		LastTravelBattleSeed = num2;
		LastTravelConfig = LastBattleConfig;
		LastTravelEvent = LastEventId;
		LastTravelToStore = LastEventToStore;
		string lastBattleConfig = LastBattleConfig;
		Server?.Broadcast(Env.Make("travel", new
		{
			layer = layerPos,
			node = nodeIndex,
			battleId = num,
			battleSeed = num2,
			config = lastBattleConfig,
			@event = LastEventId,
			vanillaRoute = vanillaEventRoute != null,
			toStore = LastEventToStore,
			mapIndex = instance.CurrentMapIndex,
			travelSerial = TravelSerial,
			players = BattlePlayerCount
		}));
		BroadcastRoom(immediate: true);
		Log.Info("host travel to " + layerPos + "/" + nodeIndex + " battle=" + lastBattleConfig + " event=" + LastEventId + " toStore=" + LastEventToStore);
	}

	private void ApplyTravel(int layer, int node, int battleId, int battleSeed, string configName, string eventId, bool toStore, int mapIndex)
	{
		TeamPlay.Travel(battleId);
		if (!RunActive)
		{
			return;
		}
		try
		{
			RogueManager instance = BaseMonoManager<RogueManager>.Instance;
			if (instance != null && mapIndex >= 0 && instance.CurrentMapIndex != mapIndex)
			{
				Log.Info("travel mapIndex mismatch local=" + instance.CurrentMapIndex + " host=" + mapIndex + " -> sync map first");
				CurrentBattleId = battleId;
				CurrentBattleSeed = battleSeed;
				PendingBattleConfig = configName;
				PendingEventId = eventId;
				PendingEventToStore = toStore;
				_pendingLayer = layer;
				_pendingNode = node;
				_pendingMapIndex = mapIndex;
				return;
			}
		}
		catch (Exception ex)
		{
			Log.Error("travel map index check failed: " + ex);
		}
		CurrentBattleId = battleId;
		CurrentBattleSeed = battleSeed;
		PendingBattleConfig = configName;
		PendingEventId = eventId;
		PendingEventToStore = toStore;
		_travelCooldown = Time.realtimeSinceStartup + 2.5f;
		_travelPending = true;
		VotesClear();
		if (SceneSwitcher.Instance != null && SceneSwitcher.Instance.IsSwitching)
		{
			_pendingLayer = layer;
			_pendingNode = node;
			Log.Info("travel deferred until switch ends");
		}
		else
		{
			ApplyTravelLocal(layer, node, battleId, battleSeed, configName, eventId, toStore);
		}
	}

	private void ApplyTravelLocal(int layerPos, int nodeIndex, int battleId, int battleSeed, string configName, string eventId, bool toStore)
	{
		RogueManager instance = BaseMonoManager<RogueManager>.Instance;
		if (instance == null)
		{
			return;
		}
		PendingBattleConfig = configName;
		PendingEventId = eventId;
		PendingEventToStore = toStore;
		try
		{
			List<MapLayer> layerList = instance.mapManager.GetMap().GetLayerList();
			if (layerPos >= 0 && layerPos < layerList.Count)
			{
				MapNode nodeByNodeIndex = layerList[layerPos].GetNodeByNodeIndex(nodeIndex);
				if (nodeByNodeIndex != null)
				{
					CoopLawnEventBridge.Advance(battleId, battleSeed);
					nodeByNodeIndex.Layer.Visit(nodeByNodeIndex);
					ApplyingMapTravel = true;
					try { nodeByNodeIndex.OnClick(); }
					finally { ApplyingMapTravel = false; }
					if (vanillaEventRoute is { } route && route.BattleId == battleId)
					{
						route.TravelApplied = true;
						route.ApplyResult();
					}
					Log.Info("applied travel " + layerPos + "/" + nodeIndex + " type=" + nodeByNodeIndex.nodeType);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("apply travel local: " + ex);
		}
	}

	public void OnBattleSceneInit(BattleConfig config)
	{
		if (!RunActive)
		{
			return;
		}
		if (_lastInitBattle == CurrentBattleId && InBattle)
		{
			Log.Info("battle re-init (same battle " + CurrentBattleId + "), keep shared hp tables");
			return;
		}
		_lastInitBattle = CurrentBattleId;
		_hostWavesFinishedBattle = 0;
		_lastWaveTurnSent = -1;
		_authorizedThroughTurn = -1;
		pendingTurnCancel = null;
		InBattle = true;
		LocalDead = false;
		LocalWon = false;
		LocalReady = false;
		Executing = false;
		LocalTurn = Math.Max(0, GameBattleState.CurrentBattleTurnCount);
		LastTurnSeen = GameBattleState.CurrentBattleTurnCount;
		BattleSpawnCounter = 0;
		_pendingExecuteBattle = -1;
		ReadyIds.Clear();
		_peerTurn.Clear();
		_peerTurnBattle.Clear();
		_catchUpSince = 0f;
		_executedTurns.Clear();
		_battleEntered.Clear();
		SharedEnemies.ResetBattle(BattlePlayerCount);
		PendingWin = false;
		_allWonSent = false;
		_lastSentDamage = -1;
		if (IsHost)
		{
			foreach (PlayerState player in Players)
			{
				player.damage = 0;
			}
		}
		foreach (PlayerState player2 in Players)
		{
			player2.dead = false;
			player2.won = false;
		}
		PlayerState localPlayer = LocalPlayer;
		if (localPlayer != null)
		{
			localPlayer.dead = false;
			localPlayer.won = false;
		}
		_allWonTimer = 0f;
		_winRetryAt = 0f;
		_testAllWonDone = false;
		_testSpeedDone = false;
		_enterPending = true;
		_enterSince = Time.realtimeSinceStartup;
		_battleStartedAt = Time.realtimeSinceStartup;
		Log.Info("battle init " + ((config != null) ? config.name : "?") + " id=" + CurrentBattleId + " turn=" + LocalTurn);
	}

	public bool CanEndTurnLocal()
	{
		if (!RunActive || !InBattle || Reconnecting || LocalDead || LocalWon || Executing ||
			(!IsHost && _authorizedThroughTurn >= LocalTurn))
		{
			return false;
		}
		if (Players.Count == 0)
		{
			return true;
		}
		foreach (PlayerState player in Players)
		{
			if (player.connected && !player.dead && !player.won && (!player.inBattle || player.battleId != CurrentBattleId))
			{
				return false;
			}
		}
		return true;
	}

	internal void ToggleTurnReady()
	{
		if (lastManualTurnFrame == Time.frameCount || CoopUI.BlocksInput) return;
		lastManualTurnFrame = Time.frameCount;
		if (!LocalReady)
		{
			RequestEndTurn();
			return;
		}
		if (!CanCancelTurn || CancelPending) return;
		if (IsHost)
		{
			LocalReady = false;
			ReadyIds.Remove(CoopConfig.Current.id);
			BroadcastTurnState();
			CheckTurnQuorum(CurrentBattleId, LocalTurn);
		}
		else
		{
			pendingTurnCancel = (CurrentBattleId, LocalTurn);
			SendToHost(Env.Make("turnCancel", new { battleId = CurrentBattleId, turn = LocalTurn }));
		}
	}

	public void RequestEndTurn()
	{
		if (!Reconnecting && CanEndTurnLocal() && GameReadyForTurn() && !LocalReady && CfgSyncTurn)
		{
			LocalReady = true;
			if (IsHost)
			{
				ReadyIds.Add(CoopConfig.Current.id);
				BroadcastTurnState();
				CheckTurnQuorum(CurrentBattleId, LocalTurn);
			}
			else
			{
				SendToHost(Env.Make("turnReady", new
				{
					battleId = CurrentBattleId,
					turn = LocalTurn
				}));
			}
			Log.Info("local end turn ready turn=" + LocalTurn);
		}
	}

	private void RegisterBattleEntered(int battleId, string playerId)
	{
		if (battleId > 0)
		{
			if (!_battleEntered.TryGetValue(battleId, out var value))
			{
				value = new HashSet<string>();
				_battleEntered[battleId] = value;
			}
			value.Add(playerId);
		}
	}

	private List<PlayerState> Participants(int battleId)
	{
		HashSet<string> entered = null;
		_battleEntered.TryGetValue(battleId, out entered);
		return Players.Where((PlayerState p) => p.connected && !p.dead && !p.won && ((entered != null && entered.Contains(p.id)) || (p.inBattle && p.battleId == battleId))).ToList();
	}

	private void CheckTurnQuorum(int battleId, int turn)
	{
		if (!IsHost || !RunActive || !InBattle || _allWonSent || Executing)
		{
			return;
		}
		if (battleId <= 0)
		{
			battleId = CurrentBattleId;
		}
		int num = Math.Max(LocalTurn, 0);
		if (battleId != CurrentBattleId || Players.Any(p => p.connected && !p.dead && !p.won && (!p.inBattle || p.battleId != battleId)))
			return;
		List<PlayerState> list2 = Participants(battleId);
		if (list2.Count == 0)
		{
			Log.Info("turn quorum: no participants for battle " + battleId);
		}
		else
		{
			if (!CfgSyncTurn)
			{
				return;
			}
			List<PlayerState> list3 = list2.Where(p => !ReadyIds.Contains(p.id) || (!p.host && (!_peerTurn.TryGetValue(p.id, out int readyTurn) || readyTurn != LocalTurn))).ToList();
			if (list3.Count > 0)
			{
				float realtimeSinceStartup = Time.realtimeSinceStartup;
				foreach (PlayerState item in list2)
				{
					if (ReadyIds.Contains(item.id))
					{
						_waitSince.Remove(item.id);
					}
					else if (!_waitSince.ContainsKey(item.id))
					{
						_waitSince[item.id] = realtimeSinceStartup;
					}
				}
				WaitingNames = string.Join(",", list3.Select((PlayerState p) => p.name).ToArray());
				WaitingSince = Time.realtimeSinceStartup;
				if (realtimeSinceStartup - _lastWaitLog > 3f)
				{
					_lastWaitLog = realtimeSinceStartup;
					Log.Info("turn quorum: waiting " + WaitingNames);
				}
				return;
			}
			SkipIn = -1f;
			WaitingNames = "";
			if (!_executedTurns.Add(battleId + ":" + LocalTurn)) return;
			_authorizedThroughTurn = LocalTurn;
			Log.Info("turn execute battle=" + battleId + " turn=" + turn + " keyTurn=" + num + " parts=" + list2.Count + " (" + string.Join(",", list2.Select((PlayerState p) => p.name).ToArray()) + ")");
			Server?.Broadcast(Env.Make("turnExecute", new { battleId, turn = LocalTurn }));
			ExecuteTurn(battleId);
			ReadyIds.Clear();
		}
	}

	public void RequestResync()
	{
		if (!RunActive || !InBattle || LocalDead || LocalWon || Reconnecting) return;
		CoopSpectator.Close();
		if (IsHost)
		{
			if (Executing && Time.realtimeSinceStartup - _executingSince > TurnResolveLimit)
				ForceUnstickBattle();
			foreach (var peer in Server.Peers.Where(peer => !string.IsNullOrEmpty(peer.Id))) SendResyncTo(peer);
			CheckTurnQuorum(CurrentBattleId, LocalTurn);
			CoopUI.Notify("已向队友发送当前回合和战场状态");
			return;
		}
		Log.Info("client request resync (was Executing=" + Executing + " turn=" + LocalTurn + ")");
		if (Executing && Time.realtimeSinceStartup - _executingSince > TurnResolveLimit)
			ForceUnstickBattle();
		SendToHost(Env.Make("resync", new
		{
			from = CoopConfig.Current.id
		}));
		Log.Info("resync requested");
		try
		{
			CoopUI.Notify("正在同步房主进度…", new Color(1f, 0.85f, 0.4f), 4f);
		}
		catch
		{
		}
	}

	private void SendResyncTo(Peer peer)
	{
		List<string> list = ReadyIds.ToList();
		var list2 = SharedEnemies.Active ? SharedEnemies.SnapshotVitals() : new List<HpEntry>();
		peer?.Send(Env.Make("resyncData", new
		{
			battleId = CurrentBattleId,
			turn = LocalTurn,
			throughTurn = _authorizedThroughTurn,
			resultsReleased = _allWonSent,
			ready = list,
			players = Players,
			waveHostFinishedBattle = _hostWavesFinishedBattle,
			hp = list2,
			scene = (int)LocalScene
		}));
		if (peer?.MobileWaves == true && InBattle && SharedEnemies.Active)
			SharedEnemies.SendMobileWaveSnapshot(peer);
		Log.Info("resync sent: battle=" + CurrentBattleId + " turn=" + LocalTurn + " ready=" + list.Count + " hp=" + list2.Count);
	}

	private void ApplyResync(JObject d)
	{
		int valueOrDefault = (d?["battleId"]?.ToObject<int>()).GetValueOrDefault();
		int valueOrDefault2 = (d?["turn"]?.ToObject<int>()).GetValueOrDefault();
		if (!RunActive || !InBattle || valueOrDefault != CurrentBattleId) return;
        if (d.Value<bool?>("resultsReleased") == true)
        {
            ApplyAllWon();
            return;
        }
        if (valueOrDefault2 < LocalTurn) return;
		QueueAuthorizedTurns(d.Value<int?>("throughTurn") ?? valueOrDefault2 - 1);
		List<string> list = d?["ready"]?.ToObject<List<string>>() ?? new List<string>();
		List<HpEntry> list2 = d?["hp"]?.ToObject<List<HpEntry>>() ?? new List<HpEntry>();
		Log.Info("resync apply: battle=" + valueOrDefault + " turn=" + valueOrDefault2 + " ready=" + list.Count + " hp=" + list2.Count);
		CurrentBattleId = valueOrDefault;
		ReadyIds.Clear();
		foreach (string item in list)
		{
			ReadyIds.Add(item);
		}
		LocalReady = !Executing && _authorizedThroughTurn < LocalTurn && valueOrDefault2 == LocalTurn && ReadyIds.Contains(CoopConfig.Current.id);
		pendingTurnCancel = null;
		ReadPlayers(d?["players"]);
		foreach (HpEntry item2 in list2)
		{
			if (item2 != null)
			{
				SharedEnemies.AcceptPirateState(item2.id, item2.pirate);
				SharedEnemies.ApplyRemoteHp(item2.id, item2.hp, null, item2.def);
				if (item2.buffs != null) SharedEnemies.ApplyRemoteBuffs(item2.id, item2.buffs, item2.ice);
			}
		}
		BroadcastRoom(immediate: true);
	}

	private bool GameReadyForTurn()
	{
		try
		{
			BattleManager instance = BaseMonoManager<BattleManager>.Instance;
			MonoBaseState monoBaseState = ((!(instance != null)) ? null : instance.GetFSM()?.GetCurrentState());
			return monoBaseState is StateDisplay || monoBaseState is StateDefault;
		}
		catch
		{
			return false;
		}
	}

	private void QueueAuthorizedTurns(int throughTurn)
	{
		if (!IsClient || !RunActive || !InBattle || !CfgSyncTurn || LocalDead || LocalWon || throughTurn < LocalTurn) return;
		_authorizedThroughTurn = Math.Max(_authorizedThroughTurn, throughTurn);
		LocalReady = false;
		pendingTurnCancel = null;
	}

	public void ExecuteTurn(int battleId)
	{
		if (RunActive && InBattle && (battleId == 0 || battleId == CurrentBattleId) &&
			(!LocalDead || IsDownedBattleHost) && !LocalWon && !Executing)
		{
			if (!LocalDead) CoopSpectator.Close();
			LocalReady = false;
			pendingTurnCancel = null;
			if (!GameReadyForTurn())
			{
				_pendingExecuteBattle = battleId;
				Log.Info("execute deferred battle=" + battleId + " (fsm busy)");
			}
			else
			{
				StartExecuteTurn();
			}
		}
	}

	private void StartExecuteTurn()
	{
		pendingTurnCancel = null;
		Executing = true;
		LocalReady = false;
		ReadyIds.Clear();
		_executingSince = Time.realtimeSinceStartup;
		_sawBattleState = false;
		_sawExecuteHandle = false;
		try
		{
			BattleManager instance = BaseMonoManager<BattleManager>.Instance;
			if (instance != null)
			{
				instance.EndMyTurnForce();
			}
			Log.Info("execute turn " + LocalTurn);
		}
		catch (Exception ex)
		{
			Log.Error("execute turn: " + ex);
		}
	}

	public static int LocalMoney()
	{
		try
		{
			RogueManager instance = BaseMonoManager<RogueManager>.Instance;
			return (instance != null && instance.player != null && instance.player.data != null) ? instance.player.data.Money : 0;
		}
		catch
		{
			return 0;
		}
	}

	private void CacheDeck(string id, string name, List<string> cards)
	{
		if (cards == null)
		{
			return;
		}
		List<int> list = new List<int>();
		for (int i = 0; i < cards.Count; i++)
		{
			string text = cards[i];
			if (!string.IsNullOrEmpty(text))
			{
				int num = text.LastIndexOf('|');
				if (num >= 0 && int.TryParse(text.Substring(num + 1), out var result))
				{
					list.Add(result);
				}
			}
		}
		if (!string.IsNullOrEmpty(id))
		{
			_deckCache[id] = list;
		}
		if (!string.IsNullOrEmpty(name))
		{
			_deckCache["name:" + name] = list;
		}
		Log.Info("deck cached: " + name + " (" + list.Count + " cards)");
	}

	private List<int> CachedDeck(PlayerState p)
	{
		if (p == null)
		{
			return null;
		}
		if (!string.IsNullOrEmpty(p.id) && _deckCache.TryGetValue(p.id, out var value))
		{
			return value;
		}
		if (!string.IsNullOrEmpty(p.name) && _deckCache.TryGetValue("name:" + p.name, out value))
		{
			return value;
		}
		return null;
	}

	private void DoSave()
	{
		RogueManager instance = BaseMonoManager<RogueManager>.Instance;
		if (instance == null || instance.player == null || instance.player.data == null || instance.player.data.Health <= 0)
		{
			return;
		}
		bool forceSave = ForceSave;
		try
		{
			ForceSave = true;
			CoopSave coopSave = new CoopSave
			{
				slotId = activeNamedSave.slotId,
				teamRelics = TeamPlay.SavedRelics,
				name = activeNamedSave.name,
				gameJson = CoopSaveFile.Capture(instance),
				seed = Seed,
				mapIndex = ((BaseMonoManager<RogueManager>.Instance != null) ? BaseMonoManager<RogueManager>.Instance.CurrentMapIndex : MapIndex),
				savedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
			};
			for (int i = 0; i < Players.Count; i++)
			{
				PlayerState playerState = Players[i];
				if (playerState == null || string.IsNullOrEmpty(playerState.id))
				{
					continue;
				}
				CoopSavePlayer coopSavePlayer = new CoopSavePlayer
				{
					id = playerState.id,
					name = playerState.name,
					profileId = playerState.profileId,
					profileAliases = playerState.profileKeys,
					host = playerState.host,
					connected = playerState.connected,
					dead = playerState.dead,
					won = playerState.won,
					san = playerState.san,
					maxSan = playerState.maxSan,
					money = playerState.money
				};
				if (playerState.host)
				{
					coopSavePlayer.playerJson = CoopSaveFile.WritePlayer(instance.player.data);
					try
					{
						List<CardData> inventoryData = instance.player.data.inventoryData;
						if (inventoryData != null)
						{
							for (int j = 0; j < inventoryData.Count; j++)
							{
								if (inventoryData[j] != null)
								{
									coopSavePlayer.cards.Add((int)inventoryData[j].CardType);
								}
							}
						}
					}
					catch (Exception ex)
					{
						Log.Error("save host deck: " + ex.Message);
					}
				}
				else
				{
					var previous = MatchSaveSeat(activeNamedSave, playerState);
					savedPlayerJson.TryGetValue(playerState.id, out coopSavePlayer.playerJson);
					if (previous != null)
					{
						coopSavePlayer.profileId = previous.profileId ?? coopSavePlayer.profileId;
						coopSavePlayer.profileAliases = CoopPlayerProfile.Keys(playerState.profileKeys, previous.profileAliases);
					}
					if (!playerState.connected)
					{
						coopSavePlayer.playerJson ??= previous?.playerJson;
						if (coopSavePlayer.playerJson == null && previous == null)
							throw new InvalidOperationException($"{playerState.name} 的检查点尚未收到，请在其重连后保存");
					}
					List<int> list = !playerState.connected && previous != null ? previous.cards : CachedDeck(playerState);
					if (list != null)
					{
						coopSavePlayer.cards.AddRange(list);
					}
				}
				coopSave.SetPlayer(coopSavePlayer);
			}
			if (!coopSave.PlayerRecords.Any())
			{
				coopSave.SetPlayer(new CoopSavePlayer
				{
					id = CoopConfig.Current.id,
					name = CoopConfig.Current.name,
					profileId = CoopConfig.Current.Profile.Id,
					profileAliases = CoopConfig.Current.Profile.Aliases,
					host = true,
					connected = true,
					san = instance.player.data.Health,
					maxSan = instance.player.data.MaxHealth,
					money = instance.player.data.Money
				});
			}
			CoopSaveFile.Write(coopSave);
			activeNamedSave = coopSave;
			CoopUI.ResetLobbySavePicker();
			CoopUI.Notify("已保存「" + coopSave.name + "」");
			Log.Info("host save done players=" + coopSave.PlayerRecords.Count() + " decks=" + coopSave.PlayerRecords.Count(x => x.cards != null && x.cards.Count > 0));
		}
		catch (Exception ex2)
		{
			Log.Error("host save: " + ex2);
			CoopUI.Notify("保存失败：" + ex2.Message, new Color(1f, 0.6f, 0.45f), 4f);
		}
		finally
		{
			ForceSave = forceSave;
		}
	}

	private List<string> RoomIds()
	{
		List<string> list = new List<string>();
		for (int i = 0; i < Players.Count; i++)
		{
			PlayerState playerState = Players[i];
			if (playerState != null && (playerState.host || playerState.connected) && !string.IsNullOrEmpty(playerState.id))
			{
				list.Add(playerState.id);
			}
		}
		if (list.Count == 0)
		{
			list.Add(CoopConfig.Current.id);
		}
		return list;
	}

	public void RequestLoadSave()
	{
		RequestNamedLoadSave(CoopSaveFile.ListSlots().FirstOrDefault()?.Id);
	}

	internal void RequestNamedLoadSave(string slotId)
	{
		if (!IsHost || RunActive || RunStarting)
		{
			return;
		}
		CoopSave coopSave = CoopSaveFile.Read(slotId);
		if (coopSave == null)
		{
			CoopUI.Notify("没有找到联机存档，请在局内设置中保存游戏", new Color(1f, 0.6f, 0.45f), 4f);
			return;
		}
		int count = RoomIds().Count;
		int num = coopSave.PlayerRecords.Count();
		Log.Info("load coop save: room=" + count + " save=" + num + " seed=" + coopSave.seed + " map=" + coopSave.mapIndex);
		if (count > num)
		{
			CoopUI.Notify("当前房间 " + count + " 人，存档只有 " + num + " 人 —— 人数多了，无法继续", new Color(1f, 0.55f, 0.45f), 5f);
		}
		else if (count < num)
		{
			_pendingLoad = coopSave;
			CoopUI.Notify("存档 " + num + " 人、当前房间 " + count + " 人，请在下方确认是否继续", new Color(1f, 0.85f, 0.5f), 5f);
		}
		else
		{
			ApplyLoadSave(coopSave);
		}
	}

	public void ConfirmPendingLoad()
	{
		CoopSave pendingLoad = _pendingLoad;
		_pendingLoad = null;
		if (pendingLoad != null && IsHost && !RunActive && !RunStarting)
		{
			if (RoomIds().Count > pendingLoad.PlayerRecords.Count())
				CoopUI.Notify("当前房间人数超过该存档的席位数");
			else ApplyLoadSave(pendingLoad);
		}
	}

	public void CancelPendingLoad()
	{
		_pendingLoad = null;
		Log.Info("load coop save cancelled");
	}

	private static CoopSavePlayer MatchSaveSeat(CoopSave save, PlayerState player)
    {
        var seats = save.PlayerRecords.Where(seat => seat.host == player.host).ToList();
        var identities = player.profileKeys ?? Array.Empty<string>();
        var primary = seats.Where(seat => !string.IsNullOrEmpty(seat.profileId) && seat.profileId == player.profileId).ToList();
        if (primary.Count != 0) return primary.Count == 1 ? primary[0] : null;
        var byId = seats.Where(seat => identities.Contains(seat.profileId) ||
            seat.profileAliases?.Any(identities.Contains) == true).ToList();
        if (byId.Count != 0) return byId.Count == 1 ? byId[0] : null;
        if (!player.legacyNameMatch) return null;
        if (player.host && seats.Count == 1 && string.IsNullOrEmpty(seats[0].profileId)) return seats[0];
        var legacy = seats.Where(seat => string.IsNullOrEmpty(seat.profileId) && (seat.profileAliases?.Length ?? 0) == 0 &&
            (seat.id == player.id || string.Equals(seat.name, player.name, StringComparison.OrdinalIgnoreCase))).ToList();
        return legacy.Count == 1 ? legacy[0] : null;
    }

    private void ApplyLoadSave(CoopSave save)
	{
		try
		{
			SaveData saveData = CoopSaveFile.ReadGame(save.gameJson);
			if (!CoopSaveFile.Matches(save, saveData))
			{
				CoopUI.Notify("游戏存档不存在或已损坏，无法继续", new Color(1f, 0.55f, 0.45f), 4f);
				return;
			}
			var assigned = new Dictionary<PlayerState, CoopSavePlayer>();
            foreach (var player in Players.Where(player => player.connected))
            {
                var seat = MatchSaveSeat(save, player);
                if (seat == null || assigned.ContainsValue(seat) || player.androidSave && string.IsNullOrEmpty(seat.playerJson))
                {
                    CoopUI.Notify($"{player.name} 缺少匹配的存档席位，请使用原玩家档案和原昵称后重试", new Color(1f, .55f, .45f), 6f);
                    return;
                }
                assigned.Add(player, seat);
            }
            bool profilesChanged = false;
            foreach (var pair in assigned)
            {
                var player = pair.Key;
                var seat = pair.Value;
                var aliases = CoopPlayerProfile.Keys(seat.profileAliases, player.profileKeys);
                string uuid = CoopPlayerProfile.Uuid(seat.profileId);
                if (uuid.Length == 0) uuid = CoopPlayerProfile.Uuid(player.profileId);
                if (uuid.Length != 0 && (save.playersByUuid == null || !save.playersByUuid.ContainsKey(uuid)))
                {
                    seat.profileId = uuid;
                    save.SetPlayer(seat);
                    profilesChanged = true;
                }
                if (aliases.Length != 0 && seat.profileAliases?.SequenceEqual(aliases) != true)
                {
                    seat.profileAliases = aliases;
                    profilesChanged = true;
                }
            }
            if (profilesChanged)
            {
                try { CoopSaveFile.Write(save); }
                catch (Exception e) { Log.Error("save profile migration: " + e.Message); }
            }
			Seed = save.seed;
			MapIndex = save.mapIndex;
			bool hasSave = BroadcastSaveFile(save.gameJson);
			Log.Info("resume coop save: seed=" + save.seed + " map=" + save.mapIndex + " players=" + assigned.Count + " hasSave=" + hasSave);
			try
			{
                foreach (var pair in assigned)
                {
                    var player = pair.Key;
                    var seat = pair.Value;
                    if (player.host) continue;
                    var peer = Server?.Peers.FirstOrDefault(link => link.Id == player.id);
                    peer?.Send(Env.Make("startRun", new
                    {
                        seed = save.seed,
                        mapIndex = save.mapIndex,
                        resume = true,
                        hasSave,
                        players = new[] { new { id = player.id, player.name, seat.san, seat.maxSan, seat.money, seat.cards, seat.playerJson } }
                    }));
                }
			}
			catch (Exception ex2)
			{
				Log.Error("resume broadcast: " + ex2.Message);
			}
			try
			{
				CoopUI.LobbyOpen = false;
				CoopUI.ClearVoteLabels();
				CoopUI.CloseDeckWindow();
			}
			catch
			{
			}
			ResetRunLocal();
			activeNamedSave = save;
			TeamPlay.Reset(save.teamRelics);
			if (TeamPlay.Rules != 0) TeamPlay.Sync();
			RunActive = true;
			RunStarting = true;
			try
			{
				MainMenuPanel mainMenuPanel = UnityEngine.Object.FindFirstObjectByType<MainMenuPanel>();
				if (mainMenuPanel != null && mainMenuPanel.familySO != null)
				{
					_familyCache = mainMenuPanel.familySO;
				}
			}
			catch
			{
			}
			SceneDataBridge.Reset();
			SceneDataBridge.saveData = saveData;
			SceneDataBridge.FirstPlayThisGame = false;
			GameSceneManager.LoadScene("Main", withTransition: false);
			Log.Info("resume: loading saved run, map=" + save.mapIndex);
		}
		catch (Exception ex3)
		{
			Log.Error("resume coop save failed: " + ex3);
			CoopUI.Notify("读取存档失败：" + ex3.Message, new Color(1f, 0.55f, 0.45f), 4f);
		}
	}

	private bool BroadcastSaveFile(string text2)
	{
		try
		{
			if (string.IsNullOrEmpty(text2))
			{
				Log.Error("resume: host save file empty");
				return false;
			}
			int num = (text2.Length + 12000 - 1) / 12000;
			for (int i = 0; i < num; i++)
			{
				int length = Math.Min(12000, text2.Length - i * 12000);
				string data = text2.Substring(i * 12000, length);
				Server?.Broadcast(Env.Make("saveFile", new
				{
					seq = i,
					total = num,
					data = data
				}));
			}
			Log.Info("resume: broadcast save file chunks=" + num + " chars=" + text2.Length);
			return true;
		}
		catch (Exception ex)
		{
			Log.Error("resume: broadcast save file failed: " + ex.Message);
			return false;
		}
	}

	private string TryBuildSaveJson()
	{
		if (_saveChunks == null || _saveTotal <= 0)
		{
			return null;
		}
		if (_saveChunks.Length != _saveTotal)
		{
			return null;
		}
		for (int i = 0; i < _saveChunks.Length; i++)
		{
			if (_saveChunks[i] == null)
			{
				return null;
			}
		}
		StringBuilder stringBuilder = new StringBuilder();
		for (int j = 0; j < _saveChunks.Length; j++)
		{
			stringBuilder.Append(_saveChunks[j]);
		}
		return stringBuilder.ToString();
	}

	private bool ApplyRemoteSave(string json, string playerJson)
	{
		try
		{
			SaveData saveData = CoopSaveFile.ReadGame(json);
			try
			{
				if (saveData != null && !string.IsNullOrEmpty(playerJson) &&
					CoopSaveFile.ReadPlayer(playerJson) is { } playerData)
				{
					saveData.playerData = playerData;
					_pendingRestoreCards = null;
					_pendingRestoreSan = _pendingRestoreMaxSan = _pendingRestoreMoney = -1;
					ResumeFlow = false;
				}
			}
			catch (Exception ex)
			{
				Log.Error("resume: load remote save failed: " + ex.Message);
			}
			if (saveData == null)
			{
				Log.Error("resume: remote save is null after load");
				return false;
			}
			try
			{
				CoopUI.LobbyOpen = false;
				CoopUI.ClearVoteLabels();
				CoopUI.CloseDeckWindow();
			}
			catch
			{
			}
			RunActive = true;
			RunStarting = true;
			SceneDataBridge.Reset();
			SceneDataBridge.saveData = saveData;
			SceneDataBridge.FirstPlayThisGame = false;
			GameSceneManager.LoadScene("Main", withTransition: false);
			Log.Info("resume: guest loaded host save (" + json.Length + " chars)");
			return true;
		}
		catch (Exception ex2)
		{
			Log.Error("resume: apply remote save failed: " + ex2.Message);
			return false;
		}
	}

	public void RequestDeck(string targetId, bool relicsOnly = false)
	{
		if (string.IsNullOrEmpty(targetId))
		{
			return;
		}
		string id = CoopConfig.Current.id;
		if (targetId == id)
		{
			SendDeckData(id, relicsOnly);
			return;
		}
		Envelope envelope = Env.Make("deckReq", new
		{
			target = targetId,
			from = id,
			relicsOnly
		});
		if (IsHost)
		{
			Server?.Broadcast(envelope);
		}
		else
		{
			SendToHost(envelope);
		}
	}

	internal static List<ItemType> LocalRelics()
	{
		var player = BaseMonoManager<RogueManager>.Instance?.player;
		return player?.ItemManager?.items?.Where(item => item != null).Select(item => item.type).ToList()
			?? player?.data?.itemData?.ToList() ?? new List<ItemType>();
	}

	private void SendDeckData(string to, bool relicsOnly = false, string saveRequest = null)
	{
		List<string> list = new List<string>();
		List<CardData> snapshots = new List<CardData>();
		string playerJson = null;
		try
		{
			var playerData = BaseMonoManager<RogueManager>.Instance?.player?.data;
			if (saveRequest != null)
			{
				if (playerData == null) return;
				playerJson = CoopSaveFile.WritePlayer(playerData);
			}
			List<CardData> list2 = playerData?.inventoryData;
			if (!relicsOnly && list2 != null)
			{
				foreach (CardData item in list2)
				{
					if (item != null)
					{
						string cardName = item.CardName;
						int cardType = (int)item.CardType;
						list.Add(cardName + "|" + cardType);
						var snapshot = item.ShallowClone();
						snapshot.CustomArtPngData = null;
						snapshots.Add(snapshot);
					}
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("deck data: " + ex.Message);
			if (saveRequest != null) return;
		}
		Envelope envelope = Env.Make("deckData", new
		{
			id = CoopConfig.Current.id,
			name = CoopConfig.Current.name,
			cards = list,
			details = snapshots.Count == list.Count ? snapshots : null,
			relicsOnly,
			relics = relicsOnly ? LocalRelics() : null,
			to = to,
			saveRequest,
			playerJson
		});
		if (IsHost)
		{
			Server?.Broadcast(envelope);
		}
		else
		{
			SendToHost(envelope);
		}
	}

	public void ReportEscapedShared(int id)
	{
		if (id > 0)
		{
			if (IsHost)
			{
				Server?.Broadcast(Env.Make("escapedIds", new
				{
					ids = new List<int> { id }
				}));
			}
			else
			{
				SendToHost(Env.Make("escaped", new { id }));
			}
		}
	}

	public bool AllPlayersDead()
	{
		bool result = false;
		foreach (PlayerState player in Players)
		{
			if (player.connected)
			{
				result = true;
				if (!player.dead)
				{
					return false;
				}
			}
		}
		return result;
	}

	public bool OthersFighting()
	{
		if (!RunActive || !InBattle)
		{
			return false;
		}
		foreach (PlayerState player in Players)
		{
			if (player.connected && !(player.id == CoopConfig.Current.id) && !player.dead && !player.won && player.inBattle && player.battleId == CurrentBattleId)
			{
				return true;
			}
		}
		return false;
	}

	public void OnWinDeferred()
	{
		if (RunActive && InBattle && !PendingWin)
		{
			PendingWin = true;
			LocalWon = true;
			LocalReady = false;
			PlayerState localPlayer = LocalPlayer;
			if (localPlayer != null)
			{
				localPlayer.won = true;
				localPlayer.dead = false;
			}
			BroadcastVictoryOrRevival();
			Log.Info("win deferred: waiting for teammates battle=" + CurrentBattleId);
			if (IsHost)
			{
				BroadcastRoom(immediate: true);
				MaybeAllWon();
			}
			else
			{
				SendToHost(Env.Make("battleWon", new
				{
					battleId = CurrentBattleId
				}));
			}
		}
	}

	private void TickPendingWin(float dt)
	{
		if (!PendingWin || !CfgAutoWinAll)
		{
			_pendingWinTimer = 0f;
			return;
		}
		PlayerState playerState = Players.FirstOrDefault((PlayerState p) => p.host);
		if (playerState != null && playerState.connected && playerState.scene == 0)
		{
			_pendingWinTimer = 0f;
			return;
		}
		_pendingWinTimer += dt;
		if (_pendingWinTimer > 1.5f)
		{
			Log.Info("host left the battle, releasing deferred win");
			_pendingWinTimer = 0f;
			ApplyAllWon();
		}
	}

	private void TickTurnStuck(float dt)
	{
		if (!CfgSyncTurn || Executing || ReadyIds.Count == 0) return;
		_turnStuckTimer += dt;
		if (_turnStuckTimer >= 1f)
		{
			_turnStuckTimer = 0;
			CheckTurnQuorum(CurrentBattleId, LocalTurn);
		}
	}

	public void MaybeAllWon()
	{
		if (!IsHost || !RunActive || _allWonSent || !InBattle || !BattleReady)
		{
			return;
		}
		bool winner = Players.Any(p => p.connected && p.won && p.battleId == CurrentBattleId);
		bool stillFighting = Players.Any(p => p.connected && !p.dead && !(p.won && p.battleId == CurrentBattleId));
		if (winner && (LastBattleConfig == "boss_1" || CfgAutoWinAll && !LocalDead || !stillFighting))
		{
			_allWonSent = true;
			Log.Info("battle complete: release rewards");
			Server?.Broadcast(Env.Make("allWon", new
			{
				battleId = CurrentBattleId
			}));
			ApplyAllWon();
		}
	}

	public void ApplyAllWon()
	{
		if (!RunActive || !InBattle || (LocalWon && !PendingWin))
			return;
		if (!BattleReady)
		{
			Log.Info("allWon: battle not ready yet, retry shortly");
			PendingWin = true;
			_winRetryAt = Time.realtimeSinceStartup + 0.5f;
			return;
		}
		Log.Info("opening local battle rewards");
		ForceWinGate = true;
		try
		{
			BattleManager instance = BaseMonoManager<BattleManager>.Instance;
			if (instance == null)
			{
				throw new Exception("no BattleManager");
			}
			if (LocalDead) ReviveLocal();
			instance.WinTheGame();
			MyInput.ReturnHandle("CoopDead");
			_allWonSent = true;
			PendingWin = false;
			_winRetryAt = 0f;
			LocalWon = true;
			LocalDead = false;
			PlayerState localPlayer = LocalPlayer;
			if (localPlayer != null)
			{
				localPlayer.won = true;
				localPlayer.dead = false;
			}
			if (IsHost)
			{
				OnSomebodyWon(CurrentBattleId, fromHost: true);
			}
		}
		catch (Exception ex)
		{
			Log.Error("apply all won failed: " + ex.Message);
			_allWonSent = false;
			LocalWon = false;
			PlayerState localPlayer2 = LocalPlayer;
			if (localPlayer2 != null)
			{
				localPlayer2.won = false;
			}
			_winRetryAt = Time.realtimeSinceStartup + 1f;
		}
		finally
		{
			ForceWinGate = false;
		}
	}

	public void OnLocalWin()
	{
		if (RunActive && InBattle && !LocalWon && (!LocalDead || ForceWinGate))
		{
			LocalWon = true;
			LocalDead = false;
			PlayerState localPlayer = LocalPlayer;
			if (localPlayer != null)
			{
				localPlayer.won = true;
				localPlayer.dead = false;
			}
			LocalSan = -1;
			if (IsHost)
			{
				BroadcastRoom(immediate: true);
				OnSomebodyWon(CurrentBattleId, fromHost: true);
			}
			else
			{
				SendToHost(Env.Make("battleWon", new
				{
					battleId = CurrentBattleId
				}));
			}
			Log.Info("local battle won battle=" + CurrentBattleId);
			StartWinWatchdog();
		}
	}

	public void DebugStuckWin()
	{
		if (InBattle || (TestSolo && SceneSwitcher.Instance != null && SceneSwitcher.Instance.CurrentSceneType == SceneType.Battle))
		{
			LocalWon = true;
			PlayerState localPlayer = LocalPlayer;
			if (localPlayer != null)
			{
				localPlayer.won = true;
			}
			Log.Info("debug: fake local win (no win chain), watchdog should rescue");
			StartWinWatchdog();
		}
	}

	private void StartWinWatchdog()
	{
		_winArmedAt = Time.realtimeSinceStartup;
		WinChainStarted = false;
		Log.Info("win watchdog armed (OnGameWin found=" + (FindOnGameWin() != null) + ")");
		try
		{
			if (CoopRuntime.Instance != null)
			{
				CoopRuntime.Instance.StartCoroutine(WinWatchdog());
			}
		}
		catch (Exception ex)
		{
			Log.Error("win watchdog start: " + ex.Message);
		}
	}

	private static MethodInfo FindOnGameWin()
	{
		try
		{
			return typeof(BattleManager).GetMethod("OnGameWin", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
		}
		catch
		{
			return null;
		}
	}

	private static bool RescueStuckWin()
	{
		SceneSwitcher instance = SceneSwitcher.Instance;
		if (instance != null && instance.CurrentSceneType != SceneType.Battle)
		{
			return true;
		}
		if (BaseMonoManager<BattleManager>.Instance == null)
		{
			return false;
		}
		MethodInfo methodInfo = FindOnGameWin();
		if (methodInfo == null)
		{
			return false;
		}
		Log.Info("stuck win: replaying OnGameWin (battle " + I.CurrentBattleId + ")");
		ReplayOnGameWin(methodInfo);
		instance = SceneSwitcher.Instance;
		if (instance != null)
		{
			return instance.CurrentSceneType != SceneType.Battle;
		}
		return false;
	}

	private static bool ReplayOnGameWin(MethodInfo mi)
	{
		try
		{
			BattleManager instance = BaseMonoManager<BattleManager>.Instance;
			if (instance == null)
			{
				return false;
			}
			IEnumerator enumerator = (IEnumerator)mi.Invoke(instance, new object[1]);
			if (enumerator == null)
			{
				return false;
			}
			instance.StartCoroutine(enumerator);
			return true;
		}
		catch (Exception ex)
		{
			Log.Error("win watchdog invoke: " + ex.Message);
			return false;
		}
	}

	private IEnumerator WinWatchdog()
	{
		yield return new WaitForSecondsRealtime(8f);
		if ((!RunActive && !TestSolo) || !LocalWon)
		{
			yield break;
		}
		if (WinChainStarted)
		{
			Log.Info("win watchdog: game chain already running");
			yield break;
		}
		float num = ((LastWinCurrentAt > 0f) ? LastWinCurrentAt : _winArmedAt);
		float num2 = Time.realtimeSinceStartup - num;
		if (num2 < 15f)
		{
			Log.Info("win watchdog: win chain may still be running (" + num2.ToString("0.0") + "s), wait");
			yield return new WaitForSecondsRealtime(15f - num2 + 0.5f);
			if ((!RunActive && !TestSolo) || !LocalWon)
			{
				yield break;
			}
			if (WinChainStarted)
			{
				Log.Info("win watchdog: chain started during grace, skip");
				yield break;
			}
			SceneSwitcher instance = SceneSwitcher.Instance;
			if ((instance != null && instance.CurrentSceneType != SceneType.Battle) || BaseMonoManager<BattleManager>.Instance == null)
			{
				yield break;
			}
		}
		SceneSwitcher instance2 = SceneSwitcher.Instance;
		if ((instance2 != null && instance2.CurrentSceneType != SceneType.Battle) || BaseMonoManager<BattleManager>.Instance == null)
		{
			yield break;
		}
		MethodInfo mi = FindOnGameWin();
		if (mi == null)
		{
			Log.Error("win watchdog: OnGameWin not found");
			yield break;
		}
		Log.Info("win watchdog: battle scene did not advance, replaying OnGameWin");
		ReplayOnGameWin(mi);
		yield return new WaitForSecondsRealtime(3f);
		if ((!RunActive && !TestSolo) || !LocalWon)
		{
			yield break;
		}
		instance2 = SceneSwitcher.Instance;
		if (instance2 != null && instance2.CurrentSceneType != SceneType.Battle)
		{
			yield break;
		}
		Log.Info("win watchdog: replay did not help, clearing stuck command queue");
		try
		{
			CmdSequenceManager.GlobalSequence.Clear();
		}
		catch (Exception ex)
		{
			Log.Error("win watchdog clear: " + ex.Message);
		}
		ReplayOnGameWin(mi);
		yield return new WaitForSecondsRealtime(3f);
		if ((RunActive || TestSolo) && LocalWon)
		{
			instance2 = SceneSwitcher.Instance;
			if (instance2 != null && instance2.CurrentSceneType == SceneType.Battle)
			{
				Log.Error("win watchdog: still stuck in battle " + CurrentBattleId + " after two replays");
			}
		}
	}

	private void BroadcastVictoryOrRevival()
	{
		if (IsHost) OnSomebodyWon(CurrentBattleId, fromHost: true);
	}

	private void OnSomebodyWon(int battleId, bool fromHost)
	{
		if (!RunActive || battleId != CurrentBattleId) return;
		if (fromHost && Server != null)
		{
			Server.Broadcast(Env.Make("someoneWon", new { battleId }));
		}
		if (!LocalDead || !InBattle || IsHost)
		{
			return;
		}
		ReviveLocal();
		LocalDead = false;
		LocalWon = true;
		PlayerState localPlayer = LocalPlayer;
		if (localPlayer != null)
		{
			localPlayer.dead = false;
			localPlayer.won = true;
			localPlayer.san = LocalSan;
		}
		try
		{
			MyInput.ReturnHandle("CoopDead");
			BattleManager instance = BaseMonoManager<BattleManager>.Instance;
			if (instance != null)
			{
				instance.GetFSM().SwitchState<StateDefault>();
				instance.WinTheGame();
			}
		}
		catch (Exception ex)
		{
			Log.Error("force win after revive: " + ex);
		}
		Log.Info("revived and following winner chain");
		if (IsHost)
		{
			BroadcastRoom(immediate: true);
			return;
		}
		SendToHost(Env.Make("san", new
		{
			san = LocalSan,
			maxSan = LocalMaxSan
		}));
		SendToHost(Env.Make("battleWon", new
		{
			battleId = CurrentBattleId
		}));
	}

	public void ReviveLocal()
	{
		try
		{
			RogueManager instance = BaseMonoManager<RogueManager>.Instance;
			Player player = ((instance != null) ? instance.player : null);
			if (player != null && player.data != null)
			{
				int health = Math.Min(10, player.data.MaxHealth);
				player.data.Health = health;
				LocalSan = player.data.Health;
				LocalMaxSan = player.data.MaxHealth;
				Log.Info("revive local to " + health);
			}
		}
		catch (Exception ex)
		{
			Log.Error("revive: " + ex);
		}
	}

	public void OnBossLostLocal()
	{
		if (RunActive && InBattle && !LocalDead)
		{
			Log.Info("boss entered the house -> local battle lost");
			OnLocalDeath();
		}
	}

	public void OnLocalDeath()
	{
		if (!RunActive)
		{
			return;
		}
		if (!InBattle)
		{
			try
			{
				RogueManager instance = BaseMonoManager<RogueManager>.Instance;
				if (instance?.player?.data != null && instance.player.data.Health <= 0)
				{
					instance.player.data.Health = 1;
				}
				return;
			}
			catch
			{
				return;
			}
		}
		if (LocalDead)
		{
			return;
		}
		if (!IsHost && Players.Any(p => p.connected && p.won && p.battleId == CurrentBattleId && p.id != CoopConfig.Current.id))
		{
			Log.Info("death after teammate already won -> revive instead");
			ReviveLocal();
			LocalDead = false;
			LocalWon = true;
			PlayerState localPlayer = LocalPlayer;
			if (localPlayer != null)
			{
				localPlayer.dead = false;
				localPlayer.won = true;
				localPlayer.san = LocalSan;
			}
			try
			{
				MyInput.ReturnHandle("CoopDead");
				BattleManager instance2 = BaseMonoManager<BattleManager>.Instance;
				if (instance2 != null)
				{
					instance2.GetFSM().SwitchState<StateDefault>();
					instance2.WinTheGame();
				}
			}
			catch (Exception ex)
			{
				Log.Error("death-after-win chain: " + ex);
			}
			if (IsHost)
			{
				BroadcastRoom(immediate: true);
				return;
			}
			SendToHost(Env.Make("san", new
			{
				san = LocalSan,
				maxSan = LocalMaxSan
			}));
			SendToHost(Env.Make("battleWon", new
			{
				battleId = CurrentBattleId
			}));
			return;
		}
		LocalDead = true;
		LocalReady = false;
		ReadyIds.Remove(CoopConfig.Current.id);
		pendingTurnCancel = null;
		PlayerState localPlayer2 = LocalPlayer;
		if (localPlayer2 != null)
		{
			localPlayer2.dead = true;
			localPlayer2.san = 0;
		}
		try
		{
			if (BaseMonoManager<RogueManager>.Instance?.player?.data is { Health: > 0 } data)
				data.Health = 0;
			MyInput.Handle("CoopDead");
			BattleManager instance3 = BaseMonoManager<BattleManager>.Instance;
			if (!IsHost && instance3 != null)
			{
				_pendingExecuteBattle = -1;
				instance3.GetFSM().SwitchState<StateDoNothing>();
			}
		}
		catch (Exception ex2)
		{
			Log.Error("death freeze: " + ex2);
		}
		if (IsHost)
		{
			BroadcastRoom(immediate: true);
			try
			{
				Server?.Broadcast(Env.Make("hostDown", new
				{
					battleId = CurrentBattleId
				}));
				Log.Info("host down broadcast battle=" + CurrentBattleId);
			}
			catch (Exception ex3)
			{
				Log.Error("host out broadcast: " + ex3.Message);
			}
			CheckWipe();
			MaybeAllWon();
			CheckTurnQuorum(CurrentBattleId, LocalTurn);
		}
		else
		{
			SendToHost(Env.Make("battleDead", new
			{
				battleId = CurrentBattleId
			}));
		}
		Log.Info("local death battle=" + CurrentBattleId);
	}

	internal void ReportDownedHostWavesFinished()
	{
		if (!IsDownedBattleHost || CurrentBattleId <= 0 || _hostWavesFinishedBattle == CurrentBattleId) return;
		_hostWavesFinishedBattle = CurrentBattleId;
		BroadcastRoom(immediate: true);
		Log.Info("downed host finished native waves for battle " + CurrentBattleId);
	}

	private void CheckWipe()
	{
		if (IsHost && RunActive)
		{
			List<PlayerState> list = Players.Where((PlayerState p) => p.connected).ToList();
			if (list.Count != 0 && !list.Any((PlayerState p) => !p.dead) && !list.Any((PlayerState p) => p.won) && InBattle)
			{
				RunOver("wipe");
			}
		}
	}

	public void HostTick(float dt)
	{
		float now = Time.realtimeSinceStartup;
		if (Server != null && now >= nextCoopHeartbeat)
		{
			nextCoopHeartbeat = now + 4f;
			foreach (var peer in Server.Peers.Where(peer => peer.CoopHeartbeat && !string.IsNullOrEmpty(peer.Id)))
			{
				if (now - peer.LastCoopMessage > 24f) peer.Close();
				else peer.Send(Env.Make("coopPing", null));
			}
		}
		if (RunActive)
		{
			CheckVanillaEventRoute();
			CheckVotesIfReady();
		}
	}

	public void BattleTick(float dt)
	{
		if (!RunActive || !InBattle)
		{
			return;
		}
		int currentBattleTurnCount = GameBattleState.CurrentBattleTurnCount;
		if (currentBattleTurnCount != LastTurnSeen)
		{
			LastTurnSeen = currentBattleTurnCount;
			LocalTurn = Math.Max(0, currentBattleTurnCount);
			if (IsHost)
			{
				BroadcastTurnState();
			}
			Log.Info("turn counter -> " + LocalTurn);
		}
		if (IsHost && CfgSyncTurn && !Executing && !_enterPending)
		{
			List<PlayerState> list = Participants(CurrentBattleId);
			int num = int.MaxValue;
			bool flag = list.Count > 0;
			foreach (PlayerState item in list)
			{
				if (!(item.id == CoopConfig.Current.id))
				{
					if (!_peerTurn.TryGetValue(item.id, out var value))
					{
						flag = false;
						break;
					}
					if (_peerTurnBattle.TryGetValue(item.id, out var value2) && value2 != CurrentBattleId)
					{
						flag = false;
						break;
					}
					if (value < num)
					{
						num = value;
					}
				}
			}
			int num2 = -1;
			foreach (KeyValuePair<string, int> item2 in _peerTurn)
			{
				if ((!_peerTurnBattle.TryGetValue(item2.Key, out var value3) || value3 == CurrentBattleId) && item2.Value > num2)
				{
					num2 = item2.Value;
				}
			}
			if (num2 > LocalTurn + 1)
			{
				Log.Info("turn catch-up: discard stale peer turn " + num2 + " (local=" + LocalTurn + ", battle=" + CurrentBattleId + ")");
				foreach (string item3 in _peerTurn.Keys.ToList())
				{
					if ((!_peerTurnBattle.TryGetValue(item3, out var value4) || value4 == CurrentBattleId) && _peerTurn[item3] > LocalTurn + 1)
					{
						_peerTurn[item3] = LocalTurn;
					}
				}
				num2 = LocalTurn;
			}
			bool num3 = LocalWon && num2 > LocalTurn;
			if (num3)
			{
				if (_catchUpSince <= 0f)
				{
					_catchUpSince = Time.realtimeSinceStartup;
				}
			}
			else
			{
				_catchUpSince = 0f;
			}
			if (num3 && flag && num > LocalTurn)
			{
				Log.Info("turn catch-up: local=" + LocalTurn + " peers(max=" + num2 + ",min=" + ((num == int.MaxValue) ? (-1) : num) + ") -> adopt " + num2);
				LocalTurn = num;
				LastTurnSeen = GameBattleState.CurrentBattleTurnCount;
				_catchUpSince = 0f;
				BroadcastTurnState();
			}
		}
		bool flag2 = GameReadyForTurn();
		if (!CfgSyncTurn && flag2)
			AdvanceWavesWithoutTurnSync();
		if (_enterPending && (flag2 || Time.realtimeSinceStartup - _enterSince > 25f))
		{
			_enterPending = false;
			Log.Info("battle enter announced (ready=" + flag2 + ")");
			PlayerState localPlayer = LocalPlayer;
			if (localPlayer != null)
			{
				localPlayer.inBattle = true;
				localPlayer.battleId = CurrentBattleId;
			}
			if (IsHost)
			{
				RegisterBattleEntered(CurrentBattleId, CoopConfig.Current.id);
				BroadcastRoom(immediate: true);
			}
			else
			{
				SendToHost(Env.Make("battleEntered", new
				{
					battleId = CurrentBattleId
				}));
			}
		}
		if (Executing)
		{
			if (!flag2)
			{
				_sawBattleState = true;
			}
			else if (_sawBattleState && Time.realtimeSinceStartup - _executingSince > 0.15f)
			{
				Executing = false;
				LocalReady = false;
				// The host may already have received readiness for the next turn during its animation.
				if (!IsHost) ReadyIds.Clear();
				_sawBattleState = false;
				_timeoutCount = 0;
				Log.Info("turn resolved -> " + LocalTurn);
			}
			else if (Time.realtimeSinceStartup - _executingSince > TurnResolveLimit)
			{
				Log.Info("turn resolve timeout (timeScale=" + Time.timeScale.ToString("0.00") + " limit=" + TurnResolveLimit.ToString("0") + "s)");
				Executing = false;
				LocalReady = false;
				if (!IsHost) ReadyIds.Clear();
				_sawBattleState = false;
				Log.Info("turn resolve timeout -> released at turn " + LocalTurn);
				if (_timeoutTurn != LocalTurn)
				{
					_timeoutTurn = LocalTurn;
					_timeoutCount = 0;
				}
				_timeoutCount++;
				if (_timeoutCount >= 2 && Time.realtimeSinceStartup - _lastUnstickAt > 30f)
				{
					_timeoutCount = 0;
					_lastUnstickAt = Time.realtimeSinceStartup;
					ForceUnstickBattle();
				}
			}
		}
		if (_pendingExecuteBattle > 0 && flag2 && !Executing)
		{
			int pendingExecuteBattle = _pendingExecuteBattle;
			_pendingExecuteBattle = -1;
			if (pendingExecuteBattle == CurrentBattleId && (!LocalDead || IsDownedBattleHost))
			{
				StartExecuteTurn();
			}
		}
		if (IsClient && CfgSyncTurn && flag2 && !Executing && !LocalDead && !LocalWon && !Reconnecting &&
			_authorizedThroughTurn >= LocalTurn && _executedTurns.Add(CurrentBattleId + ":" + LocalTurn))
			ExecuteTurn(CurrentBattleId);
	}

	private void AdvanceWavesWithoutTurnSync()
	{
		if (IsDownedBattleHost)
		{
			if (!Executing && !_allWonSent && _hostWavesFinishedBattle != CurrentBattleId &&
				Participants(CurrentBattleId).Any(p => _peerTurn.TryGetValue(p.id, out int turn) && turn > LocalTurn &&
					_peerTurnBattle.TryGetValue(p.id, out int battle) && battle == CurrentBattleId))
				StartExecuteTurn();
			return;
		}
		if (!IsClient || Reconnecting || LocalDead || LocalWon || _lastWaveTurnSent == LocalTurn ||
			!Players.Any(p => p.host && p.dead && p.battleId == CurrentBattleId)) return;

		_lastWaveTurnSent = LocalTurn;
		SendToHost(Env.Make("waveTurn", new { battleId = CurrentBattleId, turn = LocalTurn }));
	}

	public void ForceUnstickBattle()
	{
		BattleManager instance = BaseMonoManager<BattleManager>.Instance;
		if (instance == null)
		{
			return;
		}
		string text = "?";
		try
		{
			text = instance.GetFSM()?.GetCurrentState()?.GetType().Name ?? "?";
		}
		catch
		{
		}
		Log.Error("battle FSM unstick: state=" + text + " battle=" + CurrentBattleId + " turn=" + LocalTurn + " -> forcing StateDefault");
		try
		{
			MyInput.ReturnHandle("ExecuteBattle");
		}
		catch
		{
		}
		try
		{
			instance.GetFSM().SwitchState<StateDefault>();
		}
		catch (Exception ex)
		{
			Log.Error("force unstick: " + ex.Message);
		}
		Executing = false;
		LocalReady = false;
		ReadyIds.Clear();
		_sawBattleState = false;
		try
		{
			CoopUI.Notify("战斗结算卡住了，已尝试强制恢复", new Color(1f, 0.85f, 0.4f), 4f);
		}
		catch
		{
		}
	}

	private void CheckVotesIfReady()
	{
		if (SavingBeforeExit) return;
		if (!RunActive)
		{
			return;
		}
		List<PlayerState> list = Players.Where((PlayerState p) => p.connected).ToList();
		if (list.Count != 0 && !list.Any((PlayerState p) => p.voteLayer < 0))
		{
			int layer = list[0].voteLayer;
			int node = list[0].voteNode;
			if (!list.Any((PlayerState p) => p.voteLayer != layer || p.voteNode != node) && EveryoneInOverworld())
			{
				StartTravel(layer, node);
			}
		}
	}

	public void DebugJumpToBoss()
	{
		if (!IsHost || !RunActive)
		{
			return;
		}
		RogueManager instance = BaseMonoManager<RogueManager>.Instance;
		if (instance == null)
		{
			return;
		}
		try
		{
			List<MapLayer> layerList = instance.mapManager.GetMap().GetLayerList();
			Log.Info("debug boss: layers=" + layerList.Count + " mapIndex=" + instance.CurrentMapIndex);
			for (int num = layerList.Count - 1; num >= 0; num--)
			{
				MapLayer mapLayer = layerList[num];
				for (int i = 0; i < mapLayer.NodeCount; i++)
				{
					MapNode node = mapLayer.GetNode(i);
					if (node != null && node.nodeType.ToString() == "Boss")
					{
						Log.Info("debug boss: jump to " + num + "/" + node.NodeIndex);
						StartTravel(num, node.NodeIndex, force: true);
						return;
					}
				}
			}
			Log.Info("debug boss: no boss node on this map");
		}
		catch (Exception ex)
		{
			Log.Error("debug boss: " + ex.Message);
		}
	}

	public void RunOver(string reason)
	{
		if (RunActive)
		{
			RunActive = false;
			_runOverReason = ((reason == "victory") ? "本局胜利" : ((reason == "wipe") ? "全员阵亡" : "本局结束"));
			if (IsHost)
			{
				Server?.Broadcast(Env.Make("runOver", new { reason }));
				Log.Info("run over: " + reason);
			}
			HandleRunOver(reason);
		}
	}

	private void HandleRunOver(string reason)
	{
		if (!(_runOverTimer > 0f))
		{
			_runOverTimer = 4.5f;
			Status = ((reason == "victory") ? "本局胜利！" : ((reason == "wipe") ? "全员阵亡，本局结束" : "本局结束"));
			RunActive = false;
			try
			{
				MyInput.ReturnHandle("CoopDead");
			}
			catch
			{
			}
			Log.Info("handle run over: " + reason);
		}
	}

	private void SendDamageIfChanged()
	{
		if (!CfgShowDamage || !RunActive || !InBattle)
		{
			return;
		}
		int localDamage = SharedEnemies.LocalDamage;
		PlayerState localPlayer = LocalPlayer;
		if (localPlayer != null)
		{
			localPlayer.damage = localDamage;
		}
		if (localDamage != _lastSentDamage)
		{
			_lastSentDamage = localDamage;
			Log.Info("damage total=" + localDamage);
			if (IsHost)
			{
				BroadcastRoom(immediate: false);
			}
			else
			{
				SendToHost(Env.Make("damage", new
				{
					total = localDamage
				}));
			}
		}
	}

	private void StartReconnect()
	{
		if (Reconnecting)
		{
			return;
		}
		if (!UsingP2p && (string.IsNullOrEmpty(_hostIp) || _hostPort <= 0))
		{
			FinishReconnect(ok: false);
			return;
		}
		Reconnecting = true;
		SharedEnemies.DiscardPredictions();
		ReconnectAttempts = 0;
		_reconnectTimer = 0f;
		try
		{
			Link?.Close();
		}
		catch
		{
		}
		Link = null;
		try
		{
			CoopUI.Notify("与房主断开，正在重连…", new Color(1f, 0.8f, 0.4f), 5f);
		}
		catch
		{
		}
		Log.Info(UsingP2p ? "start P2P channel reconnect" : "start reconnect to " + _hostIp + ":" + _hostPort);
	}

	private void TickReconnect(float dt)
	{
		_reconnectTimer -= dt;
		if (_reconnectTimer > 0f)
		{
			return;
		}
		_reconnectTimer = 3f;
		if (Link?.Connected == true) return;
		ReconnectAttempts++;
		if (UsingP2p)
		{
			CoopP2p.RetryChannel();
			return;
		}
		string text = Discovery.PreferLoopback(_hostIp);
		if (text != _hostIp)
		{
			Log.Info("reconnect target " + _hostIp + " is this machine -> use " + text);
			_hostIp = text;
		}
		Log.Info("reconnect attempt " + ReconnectAttempts);
		ClientLink clientLink = MakeClientLink();
		if (!clientLink.Connect(_hostIp, _hostPort))
		{
			try
			{
				clientLink.Close();
				return;
			}
			catch
			{
				return;
			}
		}
		Link = clientLink;
		SendReconnectHello();
	}

	private void SendReconnectHello()
	{
		Link?.Send(Env.Make("hello", new
		{
			name = CoopConfig.Current.name,
			id = CoopConfig.Current.id,
			ver = CoopVersion.Value,
			token = reconnectToken,
			rejoin = true,
			checkpointIdentity = CoopConfig.Current.Profile.CompatibilityId(CoopConfig.Current.checkpointIdentity),
			legacyNameMatch = CoopConfig.Current.Profile.CanClaimLegacyName,
			profileId = CoopConfig.Current.Profile.Id,
			profileAliases = CoopConfig.Current.Profile.Aliases,
			coopHeartbeat = true,
			lawnEventsV1 = CoopLawnEventBridge.Available,
			vanillaRouteV1 = true, teamFeaturesV1 = true,
			pirateSummons = true
		}));
		Log.Info(UsingP2p ? "P2P reconnect hello sent" : "reconnect hello sent");
	}

	private void FinishReconnect(bool ok)
	{
		if (UsingP2p) CoopUI.CloseP2pPanel();
		Reconnecting = false;
		ReconnectAttempts = 0;
		if (!ok)
		{
			LastError = "重连失败，已退出本局";
			Mode = CoopMode.None;
			Link?.Close();
			Link = null;
			UsingP2p = false;
			RunActive = false;
			Players.Clear();
			Discovery.Stop();
			if (_runOverTimer < 0f)
			{
				ReturnToMenu();
			}
		}
	}

	public void DebugDropConnection()
	{
		Log.Info("debug: force connection drop");
		if (IsClient)
		{
			try
			{
				Link?.Close();
			}
			catch
			{
			}
		}
	}

	private void TickPurgeOffline(float dt)
	{
		_purgeTimer -= dt;
		if (_purgeTimer > 0f)
		{
			return;
		}
		_purgeTimer = 5f;
		if (Players.Count == 0 || RunActive)
		{
			return;
		}
		List<PlayerState> list = Players.Where((PlayerState p) => !p.connected && p.disconnectedAt > 0f && Time.realtimeSinceStartup - p.disconnectedAt > 180f).ToList();
		foreach (PlayerState item in list)
		{
			Players.Remove(item);
			reconnectTokens.Remove(item.id);
			Log.Info("drop offline player " + item.name);
		}
		if (list.Count > 0)
		{
			BroadcastRoom(immediate: true);
		}
	}

	private void ReturnToMenu(bool keepRoom = false)
	{
		_runOverTimer = -1f;
		try
		{
			if (Mode != CoopMode.None)
			{
				if (keepRoom)
				{
					ResetRunLocal();
					RunActive = false;
				}
				else
				{
					CloseNetwork();
					Mode = CoopMode.None;
					Players.Clear();
					RunActive = false;
				}
			}
			GameSceneManager.LoadScene("Menu", withTransition: false);
			ClearFadeOverlay();
		}
		catch (Exception ex)
		{
			Log.Error("return to menu: " + ex);
		}
	}

	public void Shutdown()
	{
		CloseNetwork();
	}
}
