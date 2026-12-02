using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace PVZCard.Coop;

public static class CoopSaveFile
{
	public static string FilePath => Path.Combine(Application.persistentDataPath, "coop_save.json");

	public static bool Exists
	{
		get
		{
			try
			{
				return File.Exists(FilePath);
			}
			catch
			{
				return false;
			}
		}
	}

	public static void Write(CoopSave s)
	{
		try
		{
			File.WriteAllText(FilePath, JsonConvert.SerializeObject(s, Formatting.Indented));
			Log.Info("coop save written: players=" + ((s.players != null) ? s.players.Count : 0) + " seed=" + s.seed + " map=" + s.mapIndex);
		}
		catch (Exception ex)
		{
			Log.Error("coop save write failed: " + ex.Message);
		}
	}

	public static CoopSave Read()
	{
		try
		{
			if (!Exists)
			{
				return null;
			}
			CoopSave coopSave = JsonConvert.DeserializeObject<CoopSave>(File.ReadAllText(FilePath));
			if (coopSave == null || coopSave.players == null)
			{
				return null;
			}
			return coopSave;
		}
		catch (Exception ex)
		{
			Log.Error("coop save read failed: " + ex.Message);
			return null;
		}
	}

	public static void Delete()
	{
		try
		{
			if (Exists)
			{
				File.Delete(FilePath);
			}
		}
		catch
		{
		}
	}

	public static int CountMatched(CoopSave s, IEnumerable<string> ids)
	{
		if (s == null || s.players == null)
		{
			return 0;
		}
		HashSet<string> set = new HashSet<string>(ids ?? new List<string>());
		return s.players.Count((CoopSavePlayer p) => p != null && set.Contains(p.id));
	}
}
