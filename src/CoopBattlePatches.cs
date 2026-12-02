using System;
using Game.Cards;
using UnityEngine;

namespace PVZCard.Coop;

internal static class CoopBattlePatches
{
	private static int _lastCol = -1;

	private static int _lastType = -1;

	private static float _lastAt = -99f;

	public static void NoteLocalReplacement(int col, CardType type)
	{
		_lastCol = col;
		_lastType = (int)type;
		_lastAt = Time.realtimeSinceStartup;
	}

	public static void ApplyRemoteNodeReplacement(int col, int type)
	{
		try
		{
			if (col == _lastCol && type == _lastType && Time.realtimeSinceStartup - _lastAt < 5f)
			{
				Log.Info("skip duplicate node replace col=" + col + " type=" + type);
				return;
			}
			EnemyGenerator instance = BaseMonoManager<EnemyGenerator>.Instance;
			if (!(instance == null))
			{
				instance.ReplaceNextWaveCard(col, (CardType)type);
				NoteLocalReplacement(col, (CardType)type);
			}
		}
		catch (Exception ex)
		{
			Log.Error("apply remote node replace: " + ex);
		}
	}
}
