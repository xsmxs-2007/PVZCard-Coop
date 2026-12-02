using System;
using HarmonyLib;
using UnityEngine;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(SettingPanel), "NotifyIntValueChanged")]
internal static class P_SettingIntChanged
{
	private static float _lastBlockNotice;

	private static bool Prefix(string keyID, int value)
	{
		try
		{
			CoopSession i = CoopSession.I;
			if (i.SpeedLocked && !i.ApplyingSpeed && keyID == CoopSession.SpeedKey)
			{
				if (SingletonBasePanel<SettingPanel>.Instance != null && SingletonBasePanel<SettingPanel>.Instance.TryGetIntValue(CoopSession.SpeedKey, out var value2) && value2 == value)
				{
					return true;
				}
				Log.Info("blocked client battle speed change value=" + value);
				if (Time.realtimeSinceStartup - _lastBlockNotice > 3f)
				{
					_lastBlockNotice = Time.realtimeSinceStartup;
					CoopUI.Notify("战斗速度由房主同步，这局客机不能自己改", new Color(1f, 0.72f, 0.45f));
				}
				return false;
			}
		}
		catch
		{
		}
		return true;
	}

	private static void Postfix(string keyID, int value)
	{
		try
		{
			CoopSession i = CoopSession.I;
			if (!string.IsNullOrEmpty(keyID))
			{
				if (CoopSession.SpeedKey == "" && value > 0 && value < 100)
				{
					Log.Info("setting int changed key=" + keyID + " value=" + value);
				}
				if (i.CfgSyncSpeed && i.RunActive && !(keyID != CoopSession.SpeedKey) && !(CoopSession.SpeedKey == "") && i.IsHost && i.HostSpeed != value)
				{
					i.NoteHostSpeed(value, fromPanel: true);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("setting int hook: " + ex.Message);
		}
	}
}
