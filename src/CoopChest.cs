using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game;
using Game.ITEM;
using UnityEngine;

namespace PVZCard.Coop;

public static class CoopChest
{
	public class DiceRoll
	{
		public string p;

		public int v;
	}

	public static bool Active;

	public static int ChestId;

	public static List<int> Items = new List<int>();

	public static int Money;

	public static int PendingClaims;

	public static float ResolveAt = -1f;

	public static bool Claimed;

	public static int ClaimedType = -1;

	public static string LastText = "";

	public static float TextUntil;

	public static bool ShowDice;

	public static List<DiceRoll> Dice = new List<DiceRoll>();

	public static string DiceWinner = "";

	public static float DiceStart;

	public static float StartedAt;

	public static bool Received;

	private static readonly Dictionary<string, int> Claims = new Dictionary<string, int>();

	public static bool InChest()
	{
		CoopSession i = CoopSession.I;
		if (i.RunActive && i.LocalScene == SceneType.Chest)
		{
			return BaseMonoManager<RogueManager>.Instance != null;
		}
		return false;
	}

	public static void Tick(float dt)
	{
		CoopSession i = CoopSession.I;
		if (!InChest())
		{
			if (Active)
			{
				Reset();
			}
			return;
		}
		if (!Active)
		{
			Begin();
		}
		if (i.IsHost && ChestId > 0 && ResolveAt > 0f && Time.realtimeSinceStartup >= ResolveAt)
		{
			Resolve();
		}
	}

	private static void Reset()
	{
		Active = false;
		ChestId = 0;
		Items.Clear();
		Claims.Clear();
		Claimed = false;
		ClaimedType = -1;
		PendingClaims = 0;
		ResolveAt = -1f;
		ShowDice = false;
		Dice.Clear();
		DiceWinner = "";
		LastText = "";
		Received = false;
	}

	public static void Begin()
	{
		CoopSession i = CoopSession.I;
		if (!Received && (ChestId != i.TravelSerial || !Active || !i.IsHost))
		{
			Reset();
			Active = true;
			ChestId = i.TravelSerial;
			StartedAt = Time.realtimeSinceStartup;
			Log.Info("chest open id=" + ChestId + " host=" + i.IsHost);
			if (i.IsHost)
			{
				HostGenerate();
			}
		}
	}

	private static void HostGenerate()
	{
		try
		{
			RogueManager instance = BaseMonoManager<RogueManager>.Instance;
			Player player = ((instance != null) ? instance.GetPlayer() : null);
			if (player == null)
			{
				return;
			}
			IGameRandom gameRandom = RunSeedManager.CreateRandom("chest_reward");
			Money = gameRandom.Range(40, 50);
			instance.AddMoney(Money);
			List<ItemSO> list = new List<ItemSO>();
			foreach (ItemSO value in ConfigLoader.ItemConfigsDic.Values)
			{
				if (!(value == null) && value.item != null && value.ShowInGift && !value.IsBossItem)
				{
					list.Add(value);
				}
			}
			List<ItemSO> list2 = list.Where((ItemSO x) => !player.ItemManager.IsContainsItem(x.item.type)).ToList();
			if (list2.Count == 0)
			{
				list2 = list;
			}
			for (int num = 0; num < 3; num++)
			{
				if (list2.Count <= 0)
				{
					break;
				}
				int index = gameRandom.Range(0, list2.Count);
				Items.Add((int)list2[index].item.type);
				list2.RemoveAt(index);
			}
			Received = true;
			Log.Info("chest generated items=" + Items.Count + " money=" + Money);
			SendOpen(host: true);
		}
		catch (Exception ex)
		{
			Log.Error("chest generate: " + ex);
		}
	}

	private static void SendOpen(bool host)
	{
		CoopSession i = CoopSession.I;
		Envelope envelope = Env.Make("chestOpen", new
		{
			id = ChestId,
			items = Items,
			money = Money
		});
		if (host)
		{
			i.Server?.Broadcast(envelope);
		}
	}

	public static void ApplyOpen(int id, List<int> items, int money)
	{
		_ = CoopSession.I;
		if (Active && Received && ChestId == id)
		{
			return;
		}
		Active = true;
		Received = true;
		ChestId = id;
		Items = items ?? new List<int>();
		Money = money;
		try
		{
			RogueManager instance = BaseMonoManager<RogueManager>.Instance;
			if (instance != null && money > 0)
			{
				instance.AddMoney(money);
			}
		}
		catch
		{
		}
		Log.Info("chest items received: " + string.Join(",", Items.Select((int x) => x.ToString()).ToArray()));
	}

	public static string ItemName(int type)
	{
		try
		{
			if (ConfigLoader.ItemConfigsDic.TryGetValue((ItemType)type, out var value) && value?.item != null)
			{
				return string.IsNullOrEmpty(value.item.Name) ? value.item.type.ToString() : value.item.Name;
			}
		}
		catch
		{
		}
		ItemType itemType = (ItemType)type;
		return itemType.ToString();
	}

	public static string ItemDesc(int type)
	{
		try
		{
			if (ConfigLoader.ItemConfigsDic.TryGetValue((ItemType)type, out var value) && value?.item != null)
			{
				return value.item.Description;
			}
		}
		catch
		{
		}
		return "";
	}

	public static void Claim(int type)
	{
		CoopSession i = CoopSession.I;
		if (Active && !Claimed && !i.PendingWin && Items.Contains(type))
		{
			Claimed = true;
			ClaimedType = type;
			Log.Info("chest claim type=" + type + " me=" + CoopConfig.Current.id);
			if (i.IsHost)
			{
				HostClaim(CoopConfig.Current.id, type);
			}
			else
			{
				i.Link?.Send(Env.Make("chestClaim", new
				{
					id = ChestId,
					item = type
				}));
			}
		}
	}

	public static void HostClaim(string playerId, int type)
	{
		if (CoopSession.I.IsHost && Active && type >= 0 && !Claims.ContainsKey(playerId))
		{
			Claims[playerId] = type;
			PendingClaims++;
			if (ResolveAt < 0f)
			{
				ResolveAt = Time.realtimeSinceStartup + 1.2f;
			}
			Log.Info("host chest claim " + playerId + " -> " + type + " (" + Claims.Count + ")");
		}
	}

	private static void Resolve()
	{
		ResolveAt = -1f;
		CoopSession i = CoopSession.I;
		if (!i.IsHost)
		{
			return;
		}
		Dictionary<int, List<string>> dictionary = new Dictionary<int, List<string>>();
		foreach (KeyValuePair<string, int> claim in Claims)
		{
			if (!dictionary.ContainsKey(claim.Value))
			{
				dictionary[claim.Value] = new List<string>();
			}
			dictionary[claim.Value].Add(claim.Key);
		}
		List<KeyValuePair<string, int>> list = new List<KeyValuePair<string, int>>(Claims);
		Claims.Clear();
		foreach (KeyValuePair<int, List<string>> item in dictionary)
		{
			int key = item.Key;
			List<string> value = item.Value;
			List<DiceRoll> rolls;
			string text = RollWinner(value, out rolls);
			Items.Remove(key);
			Envelope envelope = Env.Make("chestResult", new
			{
				id = ChestId,
				item = key,
				winner = text,
				rolls = rolls.Select((DiceRoll r) => new { r.p, r.v }).ToList(),
				remaining = Items,
				names = value.Select((string id) => new
				{
					id = id,
					name = NameOf(id)
				}).ToList()
			});
			i.Server?.Broadcast(envelope);
			ApplyResult(key, text, rolls, Items, fromHost: true);
		}
		foreach (KeyValuePair<string, int> item2 in list)
		{
			_ = item2.Key == CoopConfig.Current.id;
		}
	}

	private static string RollWinner(List<string> ids, out List<DiceRoll> rolls)
	{
		System.Random random = new System.Random(Guid.NewGuid().GetHashCode());
		rolls = new List<DiceRoll>();
		string result = new List<string>(ids)[0];
		for (int i = 0; i < 20; i++)
		{
			rolls.Clear();
			int num = -1;
			List<string> list = new List<string>();
			foreach (string id in ids)
			{
				int num2 = random.Next(1, 7);
				rolls.Add(new DiceRoll
				{
					p = id,
					v = num2
				});
				if (num2 > num)
				{
					num = num2;
					list.Clear();
					list.Add(id);
				}
				else if (num2 == num)
				{
					list.Add(id);
				}
			}
			if (list.Count == 1)
			{
				result = list[0];
				break;
			}
			result = list[0];
		}
		return result;
	}

	public static void ApplyResult(int type, string winnerId, List<DiceRoll> rolls, List<int> remaining, bool fromHost)
	{
		_ = CoopSession.I;
		if (remaining != null)
		{
			Items = remaining;
		}
		if (winnerId == CoopConfig.Current.id)
		{
			Claimed = false;
			ClaimedType = -1;
			Grant(type);
			return;
		}
		Claimed = false;
		ClaimedType = -1;
		ShowDice = true;
		Dice = rolls ?? new List<DiceRoll>();
		DiceWinner = NameOf(winnerId);
		DiceStart = Time.realtimeSinceStartup;
		LastText = NameOf(winnerId) + " 掷骰子赢了，拿走「" + ItemName(type) + "」";
		TextUntil = Time.realtimeSinceStartup + 2.5f;
	}

	public static string NameOf(string id)
	{
		PlayerState playerState = CoopSession.I.Players.FirstOrDefault((PlayerState x) => x.id == id);
		if (playerState == null)
		{
			if (!(id == CoopConfig.Current.id))
			{
				return "玩家";
			}
			return CoopConfig.Current.name;
		}
		return playerState.name;
	}

	private static void Grant(int type)
	{
		try
		{
			_ = CoopSession.I;
			Log.Info("chest grant item " + type);
			RogueManager instance = BaseMonoManager<RogueManager>.Instance;
			if (!(instance == null))
			{
				Player player = instance.GetPlayer();
				if (CoopRuntime.Instance != null)
				{
					CoopRuntime.Instance.StartCoroutine(GrantAndExit(player, (ItemType)type));
				}
				else
				{
					player.AddItem((ItemType)type);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("chest grant: " + ex);
		}
	}

	private static IEnumerator GrantAndExit(Player player, ItemType type)
	{
		yield return player.AddItemCoroutine(type);
		yield return new WaitForSeconds(0.6f);
		try
		{
			if (SceneSwitcher.Instance != null)
			{
				SceneSwitcher.Instance.SwitchToNextChainedSceneOr(SceneType.OverWorld);
			}
		}
		catch (Exception ex)
		{
			Log.Error("chest exit: " + ex.Message);
		}
	}

	public static void Abort()
	{
		if (Active)
		{
			Log.Info("chest fallback to native UI");
			Reset();
		}
	}

	public static void ShowToast(string text, float seconds)
	{
		LastText = text;
		TextUntil = Time.realtimeSinceStartup + seconds;
	}
}
