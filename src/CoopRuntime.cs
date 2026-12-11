using System;
using System.Collections.Generic;
using System.Linq;
using Game;
using Game.Scene.Battle;
using Game.Scene.OverWorld;
using Game.Scene.Upgrade;
using UnityEngine;

namespace PVZCard.Coop;

public class CoopRuntime : MonoBehaviour
{
	public static CoopRuntime Instance;

	private float _autoTimer;

	private bool _autoHostDone;

	private bool _lobbyOpened;

	private bool _windowApplied;

	private float _windowCheck;

	private bool _autoJoinDone;

	private bool _autoReadyDone;

	private float _toastTimer;

	private float _autoTurnTimer;

	private float _sceneTimer;

	private SceneType _lastScene = SceneType.Start;

	private static bool? _wantWindowed;

	private float _dumpTimer;

	private bool _dumped;

	private float _testBossTimer;

	private bool _testBossJumped;

	private float _testMenuTimer;

	private bool _testMenuDone;

	private int _armorAdded;

	private float _armorTimer;

	private float _testPoisonTimer;

	private bool _testPoisoned;

	private float _testChillTimer;

	private float _stuckWinTimer;

	private bool _stuckWinDone;

	private float _extraTimer;

	private bool _extraDone;

	private float _saveAt = -1f;

	private float _loadAt = -1f;

	private float _resyncAt = -1f;

	private bool _resyncDone;

	private float _unstickTimer;

	private bool _unstickDone;

	private float _forceEndTimer;

	private bool _forceEndDone;

	private float _testDropTimer;

	private bool _testDropped;

	private float _testDamageTimer;

	private void Awake()
	{
		Instance = this;
		gameObject.AddComponent<CoopSpectatorDriver>();
	}

	private void LateUpdate()
	{
		var session = CoopSession.I;
		var local = session.LocalPlayer;
		bool inBattle = session.RunActive && session.InBattle && !session.Reconnecting &&
			local != null && session.Players.Count > 1;
		bool lastSurvivor = inBattle && !session.LocalDead && !session.LocalWon &&
			session.Players.All(player => player == local || player.battleId == session.CurrentBattleId && player.dead);
		CoopSurvivorMusic.Tick(inBattle, lastSurvivor);
	}

	private void Update()
	{
		try
		{
			if (!Application.runInBackground)
			{
				Application.runInBackground = true;
			}
			float unscaledDeltaTime = Time.unscaledDeltaTime;
			Log.Tick();
			bool? wantWindowed = _wantWindowed;
			bool num;
			if (!wantWindowed.HasValue)
			{
				bool? flag = (_wantWindowed = Environment.GetCommandLineArgs().Any((string a) => a == "--coop-windowed"));
				num = flag.Value;
			}
			else
			{
				num = wantWindowed == true;
			}
			if (num)
			{
				_windowCheck -= unscaledDeltaTime;
				if (_windowCheck <= 0f)
				{
					_windowCheck = 2f;
					if (!_windowApplied || Screen.fullScreen)
					{
						_windowApplied = true;
						Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
					}
				}
			}
			CoopConfig current = CoopConfig.Current;
			if (current.targetFps > 0 && Application.targetFrameRate != current.targetFps)
			{
				QualitySettings.vSyncCount = 0;
				Application.targetFrameRate = current.targetFps;
				Log.Info("test: target fps -> " + current.targetFps);
			}
			if (current.timeScale > 0f && Mathf.Abs(Time.timeScale - current.timeScale) > 0.01f)
			{
				Time.timeScale = current.timeScale;
				Log.Info("test: timeScale -> " + current.timeScale);
			}
			try
			{
				CoopPaint.Tick(unscaledDeltaTime);
			}
			catch (Exception ex)
			{
				Log.Error("paint: " + ex.Message);
			}
			CoopSession.I.Update(unscaledDeltaTime);
			CoopP2p.Update(CoopSession.I);
			CoopUI.Update(unscaledDeltaTime);
			CoopUI.SyncVoteLabels();
			if (CoopConfig.Current.testDamage)
			{
				TestDamageTick(unscaledDeltaTime);
			}
			if (CoopConfig.Current.testDrop)
			{
				TestDropTick(unscaledDeltaTime);
			}
			if (CoopConfig.Current.testForceEnd > 0f)
			{
				TestForceEndTick(unscaledDeltaTime);
			}
			if (CoopConfig.Current.testStuckWin > 0f)
			{
				TestStuckWinTick(unscaledDeltaTime);
			}
			if (CoopConfig.Current.testUnstick > 0f)
			{
				TestUnstickTick(unscaledDeltaTime);
			}
			if (CoopConfig.Current.testResync > 0f)
			{
				TestResyncTick(unscaledDeltaTime);
			}
			if (CoopConfig.Current.testLoad > 0f)
			{
				TestLoadTick(unscaledDeltaTime);
			}
			if (CoopConfig.Current.testSave > 0f)
			{
				TestSaveTick(unscaledDeltaTime);
			}
			if (CoopConfig.Current.testExtra > 0f)
			{
				TestExtraTick(unscaledDeltaTime);
			}
			if (CoopConfig.Current.testChill)
			{
				TestChillTick(unscaledDeltaTime);
			}
			if (CoopConfig.Current.testPoison)
			{
				TestPoisonTick(unscaledDeltaTime);
			}
			if (CoopConfig.Current.testMenu >= 0f)
			{
				TestMenuTick(unscaledDeltaTime);
			}
			if (!string.IsNullOrEmpty(CoopConfig.Current.testBossConfig))
			{
				TestBossTick(unscaledDeltaTime);
			}
			if (CoopConfig.Current.dumpConfigs)
			{
				DumpTick(unscaledDeltaTime);
			}
			if (CoopConfig.Current.testArmor && CoopSession.I.InBattle && _armorAdded < 1)
			{
				_armorTimer += unscaledDeltaTime;
				if (_armorTimer > 1f)
				{
					_armorTimer = 0f;
					if (SharedEnemies.DebugArmorAll(10) > 0)
					{
						_armorAdded = 1;
						Log.Info("debug armor +10 applied");
					}
				}
			}
			Auto(unscaledDeltaTime);
			AutoPlay(unscaledDeltaTime);
			ToastTick(unscaledDeltaTime);
		}
		catch (Exception ex2)
		{
			Log.Error("runtime update: " + ex2.Message);
		}
	}

	private void OnGUI()
	{
		CoopUI.OnGUI();
	}

	private void OnApplicationQuit()
	{
		try
		{
			CoopSession.I.Shutdown();
		}
		catch
		{
		}
	}

	private void Auto(float dt)
	{
		CoopConfig current = CoopConfig.Current;
		if (current.openLobbyOnStart && !_lobbyOpened)
		{
			_lobbyOpened = true;
			CoopUI.OpenLobby();
		}
		if (current.autoHost && !_autoHostDone)
		{
			_autoHostDone = true;
			CoopSession.I.HostRoom();
		}
		if (!string.IsNullOrEmpty(current.autoJoin) && !_autoJoinDone)
		{
			_autoJoinDone = true;
			string text = current.autoJoin.Trim();
			string ip = text;
			int port = 47778;
			if (text.StartsWith("["))
			{
				int num = text.IndexOf(']');
				if (num > 1)
				{
					ip = text.Substring(1, num - 1);
					if (num + 1 < text.Length && text[num + 1] == ':' && int.TryParse(text.Substring(num + 2), out var result))
					{
						port = result;
					}
				}
			}
			else if (text.Split(':').Length - 1 == 1)
			{
				int num2 = text.LastIndexOf(':');
				if (num2 > 0 && int.TryParse(text.Substring(num2 + 1), out var result2))
				{
					ip = text.Substring(0, num2);
					port = result2;
				}
			}
			CoopSession.I.JoinRoom(ip, port);
		}
		if (current.autoReady && !_autoReadyDone)
		{
			CoopSession i = CoopSession.I;
			if (i.Mode != CoopMode.None && !i.RunActive && i.LocalPlayer != null && !i.LocalPlayer.ready)
			{
				i.ToggleReady();
				_autoReadyDone = true;
			}
		}
	}

	private void DumpTick(float dt)
	{
		if (_dumped)
		{
			return;
		}
		_dumpTimer += dt;
		if (_dumpTimer < 6f)
		{
			return;
		}
		_dumped = true;
		try
		{
			BattleConfig[] array = Resources.FindObjectsOfTypeAll<BattleConfig>();
			List<string> list = new List<string>();
			BattleConfig[] array2 = array;
			foreach (BattleConfig battleConfig in array2)
			{
				if (battleConfig != null)
				{
					list.Add(battleConfig.name);
				}
			}
			list.Sort();
			Log.Info("dump battle configs (" + list.Count + "): " + string.Join(",", list.ToArray()));
			MapConfigSO[] array3 = Resources.FindObjectsOfTypeAll<MapConfigSO>();
			List<string> list2 = new List<string>();
			MapConfigSO[] array4 = array3;
			foreach (MapConfigSO mapConfigSO in array4)
			{
				if (mapConfigSO != null)
				{
					list2.Add(mapConfigSO.name);
				}
			}
			list2.Sort();
			Log.Info("dump map configs (" + list2.Count + "): " + string.Join(",", list2.ToArray()));
		}
		catch (Exception ex)
		{
			Log.Error("dump configs: " + ex.Message);
		}
	}

	private void TestBossTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (!_testBossJumped && i.IsHost && i.RunActive && i.LocalScene == SceneType.OverWorld && !i.LocalBusy && !i.InBattle)
		{
			_testBossTimer += dt;
			if (!(_testBossTimer < 2f))
			{
				_testBossJumped = true;
				Log.Info("debug boss: jumping to boss node");
				i.DebugJumpToBoss();
			}
		}
	}

	private void TestMenuTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (_testMenuDone || !i.RunActive || !i.InBattle)
		{
			return;
		}
		_testMenuTimer += dt;
		if (_testMenuTimer < Mathf.Max(1f, CoopConfig.Current.testMenu))
		{
			return;
		}
		_testMenuDone = true;
		CoopConfig.Current.autoStart = false;
		Log.Info("debug: quit run to main menu");
		try
		{
			GameSceneManager.LoadScene("Menu");
		}
		catch (Exception ex)
		{
			Log.Error("test menu: " + ex.Message);
		}
	}

	private void TestPoisonTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (i.RunActive && i.InBattle && !_testPoisoned)
		{
			_testPoisonTimer += dt;
			if (!(_testPoisonTimer < 4f))
			{
				_testPoisoned = true;
				Log.Info("debug poison applied");
				SharedEnemies.DebugPoisonAll(5);
			}
		}
	}

	private void TestChillTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (i.RunActive && i.InBattle)
		{
			_testChillTimer += dt;
			if (!(_testChillTimer < 1.5f))
			{
				_testChillTimer = 0f;
				Log.Info("debug chill tick");
				SharedEnemies.DebugChillAll(1);
			}
		}
	}

	private void TestResyncTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (!_resyncDone && i.RunActive && i.InBattle)
		{
			if (_resyncAt < 0f)
			{
				_resyncAt = Time.realtimeSinceStartup + CoopConfig.Current.testResync;
			}
			else if (!(Time.realtimeSinceStartup < _resyncAt))
			{
				_resyncDone = true;
				Log.Info("test: auto click 结束结算并同步");
				i.RequestResync();
			}
		}
	}

	private void TestLoadTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (i.IsHost && !i.RunActive)
		{
			if (_loadAt < 0f)
			{
				_loadAt = Time.realtimeSinceStartup + CoopConfig.Current.testLoad;
				Log.Info("test: load save armed");
			}
			else if (!(Time.realtimeSinceStartup < _loadAt))
			{
				_loadAt = float.MaxValue;
				Log.Info("test: auto click 继续游戏");
				i.RequestLoadSave();
			}
		}
	}

	private void TestSaveTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (i.RunActive && i.IsHost)
		{
			if (_saveAt < 0f)
			{
				_saveAt = Time.realtimeSinceStartup + CoopConfig.Current.testSave;
			}
			else if (!(Time.realtimeSinceStartup < _saveAt))
			{
				_saveAt = Time.realtimeSinceStartup + CoopConfig.Current.testSave;
				Log.Info("test: auto save (coop)");
				i.RequestSave();
			}
		}
	}

	private void TestExtraTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (!_extraDone && i.Mode != CoopMode.None)
		{
			_extraTimer += dt;
			if (!(_extraTimer < CoopConfig.Current.testExtra))
			{
				_extraDone = true;
				Log.Info("debug: send extra (smoke)");
				i.SendExtra("smoke", "{\"n\":1}");
			}
		}
	}

	private void TestUnstickTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (i.RunActive && i.InBattle && !_unstickDone)
		{
			_unstickTimer += dt;
			if (!(_unstickTimer < CoopConfig.Current.testUnstick))
			{
				_unstickDone = true;
				Log.Info("debug: trigger ForceUnstickBattle");
				i.ForceUnstickBattle();
			}
		}
	}

	private void TestStuckWinTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (!_stuckWinDone && (i.InBattle || (CoopConfig.Current.testStuckWin > 0f && SceneSwitcher.Instance != null && SceneSwitcher.Instance.CurrentSceneType == SceneType.Battle)) && (i.RunActive || !(CoopConfig.Current.testStuckWin <= 0f)))
		{
			_stuckWinTimer += dt;
			if (!(_stuckWinTimer < CoopConfig.Current.testStuckWin))
			{
				_stuckWinDone = true;
				i.DebugStuckWin();
			}
		}
	}

	private void TestForceEndTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (!i.RunActive || !i.InBattle || _forceEndDone)
		{
			return;
		}
		_forceEndTimer += dt;
		if (_forceEndTimer < CoopConfig.Current.testForceEnd)
		{
			return;
		}
		_forceEndDone = true;
		Log.Info("debug: call BattleManager.EndMyTurnForce()");
		try
		{
			BattleManager instance = BaseMonoManager<BattleManager>.Instance;
			if (instance != null)
			{
				instance.EndMyTurnForce();
			}
		}
		catch (Exception ex)
		{
			Log.Error("debug force end: " + ex.Message);
		}
	}

	private void TestDropTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (i.RunActive && i.InBattle && i.Mode == CoopMode.Client && !_testDropped)
		{
			_testDropTimer += dt;
			if (!(_testDropTimer < 8f))
			{
				_testDropped = true;
				Log.Info("debug: test drop connection");
				i.DebugDropConnection();
			}
		}
	}

	private void TestDamageTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (i.RunActive && i.InBattle)
		{
			_testDamageTimer += dt;
			if (!(_testDamageTimer < 4f))
			{
				_testDamageTimer = 0f;
				Log.Info("debug test damage tick");
				SharedEnemies.DebugDamageAll(Mathf.Max(1, CoopConfig.Current.testDamageAmount));
			}
		}
	}

	private void AutoPlay(float dt)
	{
		CoopConfig current = CoopConfig.Current;
		if (!current.autoplay && !current.autoVote)
		{
			return;
		}
		CoopSession i = CoopSession.I;
		if (!i.RunActive)
		{
			return;
		}
		if (i.LocalScene != _lastScene)
		{
			_lastScene = i.LocalScene;
			_sceneTimer = 0f;
		}
		_sceneTimer += dt;
		if (i.LocalScene == SceneType.OverWorld && !i.LocalBusy && !i.LocalEventOpen && !i.InBattle)
		{
			if (!string.IsNullOrEmpty(current.testBossConfig))
			{
				return;
			}
			PlayerState localPlayer = i.LocalPlayer;
			if (localPlayer != null && localPlayer.voteLayer < 0 && _sceneTimer > 1.5f)
			{
				VoteFirstSelectable(i);
			}
		}
		if (current.autoplay && i.InBattle && i.CanEndTurnLocal() && !i.LocalReady && !i.Executing)
		{
			_autoTurnTimer += dt;
			if (_autoTurnTimer > 2f)
			{
				_autoTurnTimer = 0f;
				i.RequestEndTurn();
			}
		}
		else
		{
			_autoTurnTimer = 0f;
		}
		if (i.ResumeFlow && i.LocalScene == SceneType.CardOption && _sceneTimer > 1.5f)
		{
			SceneCardOption sceneCardOption = UnityEngine.Object.FindFirstObjectByType<SceneCardOption>();
			if (sceneCardOption != null)
			{
				Log.Info("resume: skip starter card pick");
				sceneCardOption.Continue();
			}
			_sceneTimer = 0f;
		}
		if (i.LocalScene == SceneType.CardOption && _sceneTimer > 3f)
		{
			SceneCardOption sceneCardOption2 = UnityEngine.Object.FindFirstObjectByType<SceneCardOption>();
			if (sceneCardOption2 != null)
			{
				sceneCardOption2.Continue();
			}
			_sceneTimer = 0f;
		}
		if (i.LocalScene == SceneType.Chest && _sceneTimer > 3f)
		{
			SceneChest sceneChest = UnityEngine.Object.FindFirstObjectByType<SceneChest>();
			if (sceneChest != null)
			{
				sceneChest.Exit();
			}
			_sceneTimer = 0f;
		}
		if (i.LocalScene == SceneType.Fire && _sceneTimer > 3f)
		{
			SceneUpgrade sceneUpgrade = UnityEngine.Object.FindFirstObjectByType<SceneUpgrade>();
			if (sceneUpgrade != null)
			{
				sceneUpgrade.StartSleep();
			}
			_sceneTimer = 0f;
		}
	}

	private static void VoteFirstSelectable(CoopSession s)
	{
		try
		{
			RogueManager instance = BaseMonoManager<RogueManager>.Instance;
			if (instance == null)
			{
				return;
			}
			Map map = instance.mapManager.GetMap();
			if (map == null)
			{
				return;
			}
			List<MapLayer> layerList = map.GetLayerList();
			for (int i = 0; i < layerList.Count; i++)
			{
				MapLayer mapLayer = layerList[i];
				for (int j = 0; j < mapLayer.NodeCount; j++)
				{
					MapNode node = mapLayer.GetNode(j);
					if (node != null && node.IsSelectable && !node.IsVisited)
					{
						s.RequestVote(i, node.NodeIndex);
						return;
					}
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("autoplay vote: " + ex.Message);
		}
	}

	private void ToastTick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (i.RunActive && i.LocalScene == SceneType.OverWorld && i.LocalPlayer != null)
		{
			_toastTimer += dt;
		}
	}
}
