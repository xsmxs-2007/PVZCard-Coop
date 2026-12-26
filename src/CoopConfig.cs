using System;
using System.IO;
using System.Threading;
using Newtonsoft.Json;
using UnityEngine;

namespace PVZCard.Coop;

[Serializable]
public class CoopConfig
{
	public string id = "";
	public string checkpointIdentity = "";

	public float monsterHpPerPlayer = 0.5f;

	public float monsterAtkPerPlayer = 0.2f;

	public bool introShown;

	public string name = "";

	public string lastIp = "127.0.0.1";

	[JsonIgnore]
	public bool autoHost;

	[JsonIgnore]
	public string autoJoin = "";

	[JsonIgnore]
	public bool autoReady;

	[JsonIgnore]
	public bool autoStart;

	[JsonIgnore]
	public bool debug;

	[JsonIgnore]
	public bool openLobbyOnStart;

	[JsonIgnore]
	public bool autoplay;

	[JsonIgnore]
	public float autoStartDelay = 1f;

	[JsonIgnore]
	public bool testDamage;

	[JsonIgnore]
	public int testDamageAmount = 5;

	[JsonIgnore]
	public bool autoVote;

	[JsonIgnore]
	public bool testDrop;

	[JsonIgnore]
	public bool testChill;

	[JsonIgnore]
	public bool testPoison;

	[JsonIgnore]
	public bool testArmor;

	[JsonIgnore]
	public bool skipIntro;

	[JsonIgnore]
	public float testMenu = -1f;

	[JsonIgnore]
	public string testBossConfig = "";

	[JsonIgnore]
	public string testBattleConfig = "";

	[JsonIgnore]
	public bool dumpConfigs;

	[JsonIgnore]
	public int fixedPort;

	[JsonIgnore]
	public int targetFps;

	[JsonIgnore]
	public float timeScale;

	[JsonIgnore]
	public int netDelayMs;

	[JsonIgnore]
	public float testBackToMenu;

	[JsonIgnore]
	public float testAllWon;

	[JsonIgnore]
	public float testForceEnd;

	[JsonIgnore]
	public float testStuckWin;

	[JsonIgnore]
	public float testUnstick;

	[JsonIgnore]
	public float testResync;
	public bool autoSave = true;

	[JsonIgnore]
	public float testLoad;

	[JsonIgnore]
	public float testSave;

	[JsonIgnore]
	public float testExtra;

	[JsonIgnore]
	public int testSpeed;

	[JsonIgnore]
	public string updateUrl = "";

	[JsonIgnore]
	public bool noUpdate;

	[JsonIgnore]
	public string cfgOverrides = "";

	[JsonIgnore]
	public bool fromCommandLine;

	private static CoopConfig _current;

	public static CoopConfig Current
	{
		get
		{
			if (_current == null)
			{
				Load();
			}
			return _current;
		}
	}

	internal CoopPlayerProfile Profile => CoopPlayerProfile.Get(checkpointIdentity, name);

	private static string PathFile => Path.Combine(Application.persistentDataPath, "coop_config.json");

	public static void Load()
	{
		CoopConfig coopConfig = null;
		try
		{
			if (File.Exists(PathFile))
			{
				coopConfig = JsonConvert.DeserializeObject<CoopConfig>(File.ReadAllText(PathFile));
			}
		}
		catch (Exception ex)
		{
			Log.Error("load config failed: " + ex.Message);
		}
		if (coopConfig == null)
		{
			coopConfig = new CoopConfig();
		}
		if (string.IsNullOrEmpty(coopConfig.id))
		{
			coopConfig.id = Guid.NewGuid().ToString("N").Substring(0, 8);
		}
		if (string.IsNullOrEmpty(coopConfig.name))
		{
			coopConfig.name = DefaultName();
		}
		bool newCheckpointIdentity = !Guid.TryParseExact(coopConfig.checkpointIdentity, "N", out _);
		_current = coopConfig;
		if (newCheckpointIdentity)
		{
			coopConfig.checkpointIdentity = Guid.NewGuid().ToString("N");
			Save();
		}
		coopConfig.fromCommandLine = ApplyCommandLine(coopConfig);
		if (!newCheckpointIdentity && !coopConfig.fromCommandLine)
		{
			Save();
		}
	}

	private static string DefaultName()
	{
		try
		{
			string userName = Environment.UserName;
			if (!string.IsNullOrEmpty(userName))
			{
				return userName;
			}
		}
		catch
		{
		}
		return "玩家";
	}

	private static bool ApplyCommandLine(CoopConfig cfg)
	{
		bool result = false;
		string[] commandLineArgs;
		try
		{
			commandLineArgs = Environment.GetCommandLineArgs();
		}
		catch
		{
			return false;
		}
		for (int i = 0; i < commandLineArgs.Length; i++)
		{
			string text = commandLineArgs[i] ?? "";
			if (text.StartsWith("--coop-name="))
			{
				cfg.name = text.Substring("--coop-name=".Length);
				result = true;
				continue;
			}
			if (text.StartsWith("--coop-id="))
			{
				cfg.id = text.Substring("--coop-id=".Length);
				result = true;
				continue;
			}
			if (text == "--coop-host")
			{
				cfg.autoHost = true;
				continue;
			}
			if (text.StartsWith("--coop-join="))
			{
				cfg.autoJoin = text.Substring("--coop-join=".Length);
				continue;
			}
			switch (text)
			{
			case "--coop-no-autosave":
				cfg.autoSave = false;
				continue;
			case "--coop-ready":
				cfg.autoReady = true;
				continue;
			case "--coop-start":
				cfg.autoStart = true;
				continue;
			case "--coop-debug":
				cfg.debug = true;
				continue;
			case "--coop-open":
				cfg.openLobbyOnStart = true;
				continue;
			case "--coop-autoplay":
				cfg.autoplay = true;
				continue;
			}
			if (text.StartsWith("--coop-start-delay="))
			{
				if (float.TryParse(text.Substring("--coop-start-delay=".Length), out var result2))
				{
					cfg.autoStartDelay = result2;
				}
				continue;
			}
			if (text == "--coop-skipintro")
			{
				cfg.skipIntro = true;
				continue;
			}
			if (text.StartsWith("--coop-testdmg"))
			{
				cfg.testDamage = true;
				if (text.Contains("=") && int.TryParse(text.Substring(text.IndexOf('=') + 1), out var result3))
				{
					cfg.testDamageAmount = result3;
				}
				continue;
			}
			switch (text)
			{
			case "--coop-autovote":
				cfg.autoVote = true;
				continue;
			case "--coop-testdrop":
				cfg.testDrop = true;
				continue;
			case "--coop-testchill":
				cfg.testChill = true;
				continue;
			case "--coop-testpoison":
				cfg.testPoison = true;
				continue;
			case "--coop-testarmor":
				cfg.testArmor = true;
				continue;
			}
			if (text.StartsWith("--coop-testbattle="))
			{
				cfg.testBattleConfig = text.Substring("--coop-testbattle=".Length);
				cfg.testBossConfig = cfg.testBattleConfig;
			}
			else if (text == "--coop-dumpconfigs")
			{
				cfg.dumpConfigs = true;
			}
			else if (text.StartsWith("--coop-port="))
			{
				if (int.TryParse(text.Substring("--coop-port=".Length), out var result4))
				{
					cfg.fixedPort = result4;
				}
			}
			else if (text.StartsWith("--coop-fps="))
			{
				if (int.TryParse(text.Substring("--coop-fps=".Length), out var result5))
				{
					cfg.targetFps = result5;
				}
			}
			else if (text.StartsWith("--coop-timescale="))
			{
				if (float.TryParse(text.Substring("--coop-timescale=".Length), out var result6))
				{
					cfg.timeScale = result6;
				}
			}
			else if (text.StartsWith("--coop-lag="))
			{
				if (int.TryParse(text.Substring("--coop-lag=".Length), out var result7))
				{
					cfg.netDelayMs = result7;
				}
			}
			else if (text.StartsWith("--coop-testback="))
			{
				if (float.TryParse(text.Substring("--coop-testback=".Length), out var result8))
				{
					cfg.testBackToMenu = result8;
				}
			}
			else if (text.StartsWith("--coop-testallwon="))
			{
				if (float.TryParse(text.Substring("--coop-testallwon=".Length), out var result9))
				{
					cfg.testAllWon = result9;
				}
			}
			else if (text.StartsWith("--coop-testspeed="))
			{
				if (int.TryParse(text.Substring("--coop-testspeed=".Length), out var result10))
				{
					cfg.testSpeed = result10;
				}
			}
			else if (text.StartsWith("--coop-testforceend="))
			{
				if (float.TryParse(text.Substring("--coop-testforceend=".Length), out var result11))
				{
					cfg.testForceEnd = result11;
				}
			}
			else if (text.StartsWith("--coop-testunstick="))
			{
				if (float.TryParse(text.Substring("--coop-testunstick=".Length), out var result12))
				{
					cfg.testUnstick = result12;
				}
			}
			else if (text.StartsWith("--coop-testextra="))
			{
				if (float.TryParse(text.Substring("--coop-testextra=".Length), out var result13))
				{
					cfg.testExtra = result13;
				}
			}
			else if (text.StartsWith("--coop-testresync="))
			{
				if (float.TryParse(text.Substring("--coop-testresync=".Length), out var result14))
				{
					cfg.testResync = result14;
				}
			}
			else if (text.StartsWith("--coop-testload="))
			{
				if (float.TryParse(text.Substring("--coop-testload=".Length), out var result15))
				{
					cfg.testLoad = result15;
				}
			}
			else if (text.StartsWith("--coop-testsave="))
			{
				if (float.TryParse(text.Substring("--coop-testsave=".Length), out var result16))
				{
					cfg.testSave = result16;
				}
			}
			else if (text.StartsWith("--coop-teststuckwin="))
			{
				if (float.TryParse(text.Substring("--coop-teststuckwin=".Length), out var result17))
				{
					cfg.testStuckWin = result17;
				}
			}
			else if (text.StartsWith("--coop-update-url="))
			{
				cfg.updateUrl = text.Substring("--coop-update-url=".Length);
			}
			else if (text == "--coop-noupdate")
			{
				cfg.noUpdate = true;
			}
			else if (text.StartsWith("--coop-cfg="))
			{
				cfg.cfgOverrides = text.Substring("--coop-cfg=".Length);
			}
			else if (text.StartsWith("--coop-testboss"))
			{
				cfg.testBossConfig = (text.Contains("=") ? text.Substring(text.IndexOf('=') + 1) : "beach_boss_fight");
			}
			else if (text.StartsWith("--coop-testmenu"))
			{
				if (text.Contains("="))
				{
					if (float.TryParse(text.Substring(text.IndexOf('=') + 1), out var result18))
					{
						cfg.testMenu = result18;
					}
				}
				else
				{
					cfg.testMenu = 8f;
				}
			}
			else if (text.StartsWith("--coop-log="))
			{
				Log.FilePath = text.Substring("--coop-log=".Length);
			}
		}
		return result;
	}

	public static void Save()
	{
		string contents = JsonConvert.SerializeObject(_current, Formatting.Indented);
		for (int i = 0; i < 4; i++)
		{
			try
			{
				File.WriteAllText(PathFile, contents);
				break;
			}
			catch (Exception ex)
			{
				if (i == 3)
				{
					Log.Info("save config skipped (file busy): " + ex.Message);
					break;
				}
				try
				{
					Thread.Sleep(40);
				}
				catch
				{
				}
			}
		}
	}
}
