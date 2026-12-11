using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Cards;
using Game.Cards.Buff;
using Game.Cards.Skill;
using Game.Scene.Battle;
using Game.UI;
using UnityEngine;

namespace PVZCard.Coop;

public static partial class SharedEnemies
{
	public class BuffEntry
	{
		public string n;

		public int l;
	}

	private class BuffIntent
	{
		public int id;

		public List<BuffEntry> buffs;

		public string player;

		public float time;
	}

	public static int PlayerCount = 1;

	public static bool ApplyingRemote;

	public static int BattleMaxHp;

	public static int LocalDamage;

	private static readonly Dictionary<int, Card> ById = new Dictionary<int, Card>();

	private static readonly Dictionary<Card, int> IdOf = new Dictionary<Card, int>();

	private static readonly Dictionary<CardData, Card> DataOf = new Dictionary<CardData, Card>();

	private static readonly Dictionary<int, int> PendingHp = new Dictionary<int, int>();

	private static readonly Dictionary<int, int> PendingDef = new Dictionary<int, int>();

	private static int _waveCounter;

	private static int _initialCounter;

	private static float _lastLogAt;

	private static readonly HashSet<Card> _dirtyBuffs = new HashSet<Card>();

	private static float _buffFlushTimer;

	private static int _lastDeathId = -1;

	private static float _lastDeathAt = -10f;

	private static int _lastBossDeathId = -1;

	private static float _lastBossDeathAt = -10f;

	private static readonly Dictionary<int, int> _childSeq = new Dictionary<int, int>();

	private static float _zeroTimer;

	private static readonly Dictionary<int, float> _zeroRetry = new Dictionary<int, float>();

	private static float _lastBuffLog;

	private static readonly List<BuffIntent> _intents = new List<BuffIntent>();

	private static readonly HashSet<int> _hostLost = new HashSet<int>();

	private static readonly HashSet<Card> _killIssued = new HashSet<Card>();

	public static bool Active
	{
		get
		{
			if (CoopSession.I.RunActive && CoopSession.I.InBattle)
			{
				return CoopSession.I.CfgSyncHp;
			}
			return false;
		}
	}

	public static bool BuffsOn
	{
		get
		{
			if (Active)
			{
				return CoopSession.I.CfgSyncBuffs;
			}
			return false;
		}
	}

	public static void ResetBattle(int playerCount)
	{
		MobileWaveCandidates.Clear();
		MobileWavesSent.Clear();
		MobilePirateWaves.Reset();
		ById.Clear();
		IdOf.Clear();
		DataOf.Clear();
		PendingHp.Clear();
		PendingDef.Clear();
		ResetVitals();
		ResetPirateBoss();
		ApplyingRemote = false;
		_waveCounter = 0;
		_initialCounter = 0;
		_dirtyBuffs.Clear();
		_buffFlushTimer = 0f;
		_hostLost.Clear();
		_killIssued.Clear();
		_lastBossDeathId = -1;
		_lastBossDeathAt = -10f;
		_lastDeathId = -1;
		_lastDeathAt = -10f;
		_childSeq.Clear();
		PlayerCount = Mathf.Max(1, playerCount);
		BattleMaxHp = 0;
		LocalDamage = 0;
		Log.Info("shared enemies reset scale=" + CoopSession.I.MonsterHpScale + "/" + CoopSession.I.MonsterAtkScale + " players=" + PlayerCount + " hpMult=" + (1f + CoopSession.I.MonsterHpScale * (float)(PlayerCount - 1)) + " atkMult=" + (1f + CoopSession.I.MonsterAtkScale * (float)(PlayerCount - 1)));
	}

	public static int ScaleHealth(int baseHp)
	{
		if (PlayerCount <= 1)
		{
			return baseHp;
		}
		return Mathf.CeilToInt((float)baseHp * (1f + CoopSession.I.MonsterHpScale * (float)(PlayerCount - 1)));
	}

	public static int ScaleAttack(int baseAtk)
	{
		if (PlayerCount <= 1)
		{
			return baseAtk;
		}
		return Mathf.CeilToInt((float)baseAtk * (1f + CoopSession.I.MonsterAtkScale * (float)(PlayerCount - 1)));
	}

	private static void TagAndScale(Card card, int id)
	{
		if (card == null || card.cardData == null || IdOf.ContainsKey(card))
		{
			return;
		}
		int captainId = PirateCaptainId(card);
		if (captainId > 0) id = captainId;
		if (ById.TryGetValue(id, out var value) && value != null && value.cardData != null && value.cardData.Health > 0 && value != card)
		{
			Log.Info("id collision, keep existing id=" + id + " old=" + value.cardData.CardType.ToString() + " new=" + card.cardData.CardType);
			return;
		}
		IdOf[card] = id;
		ById[id] = card;
		if (card.cardData.CardType == CardType.PirateShip) RegisterPirateShip(id, card);
		if (card.cardData != null)
		{
			DataOf[card.cardData] = card;
		}
		CardData cardData = card.cardData;
		if (PlayerCount > 1)
		{
			ApplyingRemote = true;
			try
			{
				cardData.MaxHealth = ScaleHealth(cardData.MaxHealth);
				cardData.Health = cardData.MaxHealth;
				cardData.ActualDamage = ScaleAttack(cardData.ActualDamage);
			}
			finally
			{
				ApplyingRemote = false;
			}
		}
		BattleMaxHp += cardData.MaxHealth;
		if (BeforeSpawn.TryGetValue(id, out var hits))
		{
			BeforeSpawn.Remove(id);
			foreach (var pending in hits)
				CommitHit(id, card, pending.hit, pending.player);
		}
		Log.Info("enemy tagged id=" + id + " type=" + cardData.CardType.ToString() + " hp=" + cardData.MaxHealth + " atk=" + cardData.ActualDamage);
		try
		{
			CoopSession.I?.SendEnemyMax(id, cardData.MaxHealth, cardData.ActualDamage);
		}
		catch
		{
		}
		if (PendingHp.TryGetValue(id, out var value2))
		{
			PendingHp.Remove(id);
			int defence = PendingDef.TryGetValue(id, out var value3) ? value3 : -1;
			PendingDef.Remove(id);
			ApplyHp(card, value2, null, defence);
		}
	}

	public static void NoteDeath(int id)
	{
		if (id > 0)
		{
			_lastDeathId = id;
			_lastDeathAt = Time.realtimeSinceStartup;
			if (ById.TryGetValue(id, out var value) && value != null && value.cardData != null && value.cardData.CardType >= CardType.Boss1)
			{
				_lastBossDeathId = id;
				_lastBossDeathAt = _lastDeathAt;
			}
		}
	}

	public static void OnCardSpawned(Card card)
	{
		if (!Active || ApplyingRemote || card == null || card.cardData == null)
		{
			return;
		}
		try
		{
			if (!card.cardData.IsEnemy || IdOf.ContainsKey(card))
			{
				return;
			}
			int captainId = PirateCaptainId(card);
			if (captainId > 0)
			{
				if (Reflect.GetField(card, "driver") is CardDriver) TagAndScale(card, captainId);
				return;
			}
			bool num = card.cardData.CardType >= CardType.Boss1;
			int num2 = -1;
			if (num && _lastBossDeathId > 0 && Time.realtimeSinceStartup - _lastBossDeathAt <= 3f)
			{
				num2 = _lastBossDeathId;
			}
			if (num2 < 0)
			{
				if (_lastDeathId < 0 || Time.realtimeSinceStartup - _lastDeathAt > 1.5f)
				{
					return;
				}
				num2 = _lastDeathId;
			}
			_childSeq.TryGetValue(num2, out var value);
			value++;
			if (value > 9)
			{
				return;
			}
			_childSeq[num2] = value;
			int num3 = num2 * 10 + value;
			if (!ById.ContainsKey(num3))
			{
				TagAndScale(card, num3);
				Log.Info("child tagged id=" + num3 + " parent=" + num2 + " type=" + card.cardData.CardType.ToString() + " hp=" + card.cardData.MaxHealth);
			}
		}
		catch (Exception ex)
		{
			Log.Error("tag runtime spawn: " + ex.Message);
		}
	}

	public static void TagBuffered(EnemyGenerator gen)
	{
		if (!Active || gen == null)
		{
			return;
		}
		int num = _waveCounter++;
		try
		{
			if (!(typeof(EnemyGenerator).GetField("cardBuffer", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(gen) is Dictionary<int, LinkedList<Card>> dictionary))
			{
				return;
			}
			foreach (KeyValuePair<int, LinkedList<Card>> item in dictionary)
			{
				Card card = item.Value.Last?.Value;
				if (card != null)
				{
					int id = 100000 + num * 100 + item.Key;
					TagAndScale(card, id);
					if (CoopSession.I.IsHost && TryGetIdOf(card, out int taggedId))
						MobileWaveCandidates.Add(taggedId);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("tag buffered enemies: " + ex.Message);
		}
	}

	public static void TagInitial()
	{
		if (!Active)
		{
			return;
		}
		try
		{
			GridManager instance = BaseMonoManager<GridManager>.Instance;
			if (instance == null || instance.grids == null)
			{
				return;
			}
			foreach (CardGrid grid in instance.grids)
			{
				if (!(grid == null))
				{
					CardDriver cardDriver = grid.GetCardDriver();
					if (!(cardDriver == null) && cardDriver.Card != null && cardDriver.Card.cardData != null && cardDriver.Card.cardData.IsEnemy && !IdOf.ContainsKey(cardDriver.Card))
					{
						TagAndScale(cardDriver.Card, 500000 + _initialCounter++);
					}
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("tag initial enemies: " + ex.Message);
		}
	}

	public static void MarkDirty(Card card)
	{
		if (CoopSession.I.IsHost && BuffsOn && !ApplyingRemote && card != null && card.cardData != null && card.cardData.IsEnemy && IdOf.ContainsKey(card))
		{
			_dirtyBuffs.Add(card);
		}
	}

	public static void MarkDirty(CardSkillManager manager)
	{
		if (Active && !ApplyingRemote && manager != null)
		{
			MarkDirty(Reflect.GetField(manager, "card") as Card);
		}
	}

	public static List<BuffEntry> BuildBuffs(Card card, bool includePositive = true)
	{
		if (!BuffsOn)
		{
			return new List<BuffEntry>();
		}
		return BuildBuffsCore(card, includePositive);
	}

	private static List<BuffEntry> BuildBuffsCore(Card card, bool includePositive)
	{
		List<BuffEntry> list = new List<BuffEntry>();
		CardSkillManager cardSkillManager = card?.SkillManager;
		if (cardSkillManager == null)
		{
			return list;
		}
		foreach (KeyValuePair<Type, CardSkillBase> item in cardSkillManager.GetSkillDic())
		{
			if (item.Value is CardBuff cardBuff && !(cardBuff.SkillSO == null) && cardBuff.Layer >= 0 && (includePositive || cardBuff.IsDebuff))
			{
				list.Add(new BuffEntry
				{
					n = cardBuff.SkillSO.name,
					l = cardBuff.Layer
				});
			}
		}
		return list;
	}

	public static int BuildIceThreshold(Card card)
	{
		CardSkillManager cardSkillManager = card?.SkillManager;
		if (cardSkillManager != null && cardSkillManager.TryGetSkill<Buff_Ice>(out var value))
		{
			return value.Threshold;
		}
		return -1;
	}

	public static void Tick(float dt)
	{
		if (CoopSession.I.IsHost)
		{
			FlushIntents();
			TickMobileWaves();
		}
		TickPirateBoss();
		TickZeroHp(dt);
		if (!Active || _dirtyBuffs.Count == 0)
		{
			return;
		}
		_buffFlushTimer += dt;
		if (_buffFlushTimer < 0.15f)
		{
			return;
		}
		_buffFlushTimer = 0f;
		foreach (Card dirtyBuff in _dirtyBuffs)
		{
			if (dirtyBuff != null && dirtyBuff.cardData != null && IdOf.TryGetValue(dirtyBuff, out var value))
			{
				SendBuffs(value, BuildBuffs(dirtyBuff, CoopSession.I.IsHost), BuildIceThreshold(dirtyBuff));
			}
		}
		_dirtyBuffs.Clear();
	}

	private static void TickZeroHp(float dt)
	{
		if (!Active)
		{
			return;
		}
		_zeroTimer += dt;
		if (_zeroTimer < 0.5f)
		{
			return;
		}
		_zeroTimer = 0f;
		foreach (KeyValuePair<int, Card> item in ById)
		{
			Card value = item.Value;
			if (value != null && value.cardData != null && value.cardData.Health <= 0 && !LocalEscapes.Contains(item.Key))
			{
				CardDriver cardDriver = Reflect.GetField(value, "driver") as CardDriver;
				if (!(cardDriver == null) && !cardDriver.IsDead && (!_zeroRetry.TryGetValue(item.Key, out var value2) || !(Time.realtimeSinceStartup - value2 < 2f)))
				{
					_zeroRetry[item.Key] = Time.realtimeSinceStartup;
					Log.Info("0hp watchdog -> force kill id=" + item.Key + " type=" + value.cardData.CardType.ToString() + " state=" + cardDriver.cardStateType);
					ForceKill(value, cardDriver);
				}
			}
		}
	}

	private static void SendBuffs(int id, List<BuffEntry> buffs, int ice)
	{
		Envelope envelope = Env.Make("enemyBuffs", new { battleId = CoopSession.I.CurrentBattleId, id, buffs, ice });
		CoopSession i = CoopSession.I;
		if (i.IsHost)
		{
			i.Server?.Broadcast(envelope);
		}
		else
		{
			i.Link?.Send(envelope);
		}
	}

	public static void MergeBuffIntent(int id, List<BuffEntry> buffs)
	{
		if (!ById.TryGetValue(id, out var value) || value == null || value.cardData is not { IsEnemy: true } || buffs == null)
		{
			return;
		}
		CardSkillManager skillManager = value.SkillManager;
		if (skillManager == null)
		{
			return;
		}
		try
		{
			for (int i = 0; i < buffs.Count; i++)
			{
				BuffEntry buffEntry = buffs[i];
				CardSkillSO skillSO = CardSkillManager.GetSkillSO(buffEntry.n);
				if (skillSO == null)
				{
					continue;
				}
				if (skillManager.GetSkillDic().TryGetValue(skillSO.SkillType, out var value2))
				{
					if (!(value2 is CardBuff cardBuff))
					{
						continue;
					}
					if (cardBuff is Buff_Power or Buff_TempPower && buffEntry.l < 0)
					{
						cardBuff.Layer = Math.Max(0, cardBuff.Layer + buffEntry.l);
					}
					else if (IsBufferBuff(cardBuff))
					{
						if (buffEntry.l < cardBuff.Layer)
						{
							cardBuff.Layer = Mathf.Max(0, buffEntry.l);
						}
					}
					else if (buffEntry.l > 0 && cardBuff.IsAbleToAdd())
					{
						cardBuff.Layer += Math.Min(buffEntry.l, cardBuff.MaxLayer);
					}
				}
				else if (buffEntry.l > 0)
				{
					var added = skillManager.AddCardBuff(buffEntry.n, Mathf.Max(1, buffEntry.l));
					if (added != null && added.Layer != buffEntry.l)
						added.Layer = Mathf.Clamp(buffEntry.l, 0, added.MaxLayer);
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("merge buff intent: " + ex.Message);
		}
	}

	public static List<BuffEntry> BuffsOf(int id)
	{
		if (!ById.TryGetValue(id, out var value) || value == null)
		{
			return null;
		}
		return BuildBuffs(value);
	}

	public static int IceOf(int id)
	{
		if (!ById.TryGetValue(id, out var value) || value == null)
		{
			return -1;
		}
		return BuildIceThreshold(value);
	}

	public static bool IsBufferBuff(CardBuff b)
	{
		if (b == null)
		{
			return false;
		}
		Type type = b.GetType();
		if (!(type == typeof(Buff_Buffer)))
		{
			return type.Name.IndexOf("Buffer", StringComparison.OrdinalIgnoreCase) >= 0;
		}
		return true;
	}

	public static bool TryGetIdOf(Card card, out int id)
	{
		id = 0;
		if (card != null)
		{
			return IdOf.TryGetValue(card, out id);
		}
		return false;
	}

	internal static void ReportPowerReduction(CardBuff buff, int previousLayer)
	{
		var session = CoopSession.I;
		if (!Active || !BuffsOn || ApplyingRemote || session.IsHost || buff.Layer >= previousLayer ||
			buff.SkillSO == null || buff.card?.cardData is not { IsEnemy: true } || !TryGetIdOf(buff.card, out int id)) return;
		SendBuffs(id, new List<BuffEntry> { new() { n = buff.SkillSO.name, l = buff.Layer - previousLayer } }, -1);
	}

	public static void ReportBufferUsed(Card card, int layer)
	{
		if (Active && !ApplyingRemote && TryGetIdOf(card, out var id))
		{
			layer = Mathf.Max(0, layer);
			Envelope envelope = Env.Make("bufferUsed", new { id, layer });
			CoopSession i = CoopSession.I;
			if (i.IsHost)
			{
				i.Server?.Broadcast(envelope);
			}
			else
			{
				i.Link?.Send(envelope);
			}
			Log.Info("buffer used id=" + id + " -> " + layer + " (local report)");
		}
	}

	public static void ApplyBufferUsed(int id, int layer)
	{
		if (!ById.TryGetValue(id, out var value) || value == null)
		{
			return;
		}
		CardSkillManager skillManager = value.SkillManager;
		if (skillManager == null)
		{
			return;
		}
		try
		{
			bool applyingRemote = ApplyingRemote;
			ApplyingRemote = true;
			try
			{
				Dictionary<Type, CardSkillBase> skillDic = skillManager.GetSkillDic();
				Type type = null;
				CardBuff cardBuff = null;
				foreach (KeyValuePair<Type, CardSkillBase> item in skillDic)
				{
					if (item.Value is CardBuff cardBuff2 && IsBufferBuff(cardBuff2))
					{
						type = item.Key;
						cardBuff = cardBuff2;
						break;
					}
				}
				if (type == null)
				{
					return;
				}
				layer = Mathf.Max(0, layer);
				if (cardBuff.Layer > layer)
				{
					if (layer <= 0)
					{
						skillManager.RemoveSkill(type);
					}
					else
					{
						cardBuff.Layer = layer;
					}
					Log.Info("buffer used id=" + id + " -> " + layer + " (applied)");
				}
			}
			finally
			{
				ApplyingRemote = applyingRemote;
			}
		}
		catch (Exception ex)
		{
			Log.Error("apply buffer used: " + ex.Message);
		}
	}

	public static void ApplyRemoteBuffs(int id, List<BuffEntry> buffs, int ice)
	{
		if (ById.TryGetValue(id, out var value) && value != null && value.cardData != null && value.cardData.IsEnemy)
		{
			float num = (Log.Verbose ? 0.5f : 5f);
			if (Time.realtimeSinceStartup - _lastBuffLog > num)
			{
				_lastBuffLog = Time.realtimeSinceStartup;
				Log.Info("remote buffs id=" + id + " count=" + (buffs?.Count ?? 0) + " ice=" + ice);
			}
			ApplyBuffs(value, buffs, ice);
		}
	}

	public static bool HostLost(Card card)
	{
		if (card == null)
		{
			return false;
		}
		if (IdOf.TryGetValue(card, out var value))
		{
			return _hostLost.Contains(value);
		}
		return false;
	}

	public static void SetHostLost(List<int> ids)
	{
		_hostLost.Clear();
		if (ids == null)
		{
			return;
		}
		foreach (int id in ids)
		{
			_hostLost.Add(id);
		}
	}

	public static void OnEscaped(Card card)
	{
		if (card == null || card.cardData == null || !IdOf.TryGetValue(card, out var value))
		{
			return;
		}
		bool num = card.cardData.CardType >= CardType.Boss1;
		// Keep the shared card model for the other boards, including host-side freeze decisions.
		if (!LocalEscapes.Add(value))
			return;
		DataOf.Remove(card.cardData);
		CoopSession i = CoopSession.I;
		if (num)
		{
			Log.Info("boss reached house id=" + value + " type=" + card.cardData.CardType.ToString() + " by=" + (i.IsHost ? "host" : "client"));
			i.OnBossLostLocal();
			return;
		}
		Log.Info("enemy escaped to house id=" + value + " by=" + (i.IsHost ? "host" : "client") + (i.CfgLeakLocal ? "" : " (shared: removed for everyone)"));
		if (!i.CfgLeakLocal && !i.IsDownedBattleHost)
		{
			i.ReportEscapedShared(value);
		}
		else if (i.IsHost && i.CfgLeakLocal)
		{
			_hostLost.Add(value);
			i.Server?.Broadcast(Env.Make("escapedIds", new
			{
				ids = new List<int>(_hostLost)
			}));
		}
		else if (!i.IsHost)
		{
			i.Link?.Send(Env.Make("escaped", new
			{
				id = value
			}));
		}
	}

	public static void EnqueueIntent(int id, List<BuffEntry> buffs, string player)
	{
		if (CoopSession.I.IsHost && buffs != null && buffs.Count != 0)
		{
			_intents.Add(new BuffIntent
			{
				id = id,
				buffs = buffs,
				player = (player ?? ""),
				time = Time.realtimeSinceStartup
			});
		}
	}

	private static void FlushIntents()
	{
		if (_intents.Count == 0)
		{
			return;
		}
		List<BuffIntent> list = new List<BuffIntent>(_intents);
		_intents.Clear();
		list.Sort(delegate(BuffIntent a, BuffIntent b)
		{
			int order = a.time.CompareTo(b.time);
			return order == 0 ? string.CompareOrdinal(a.player, b.player) : order;
		});
		HashSet<int> hashSet = new HashSet<int>();
		foreach (BuffIntent item in list)
		{
			MergeBuffIntent(item.id, item.buffs);
			hashSet.Add(item.id);
		}
		foreach (int item2 in hashSet)
		{
			CoopSession.I.Server?.Broadcast(Env.Make("enemyBuffs", new
			{
				battleId = CoopSession.I.CurrentBattleId,
				id = item2,
				buffs = BuffsOf(item2),
				ice = IceOf(item2)
			}));
		}
	}

	public static void DebugPoisonAll(int n)
	{
		if (!Active)
		{
			return;
		}
		try
		{
			GridManager instance = BaseMonoManager<GridManager>.Instance;
			if (instance == null)
			{
				return;
			}
			foreach (CardGrid grid in instance.grids)
			{
				if (!(grid == null))
				{
					CardDriver cardDriver = grid.GetCardDriver();
					if (!(cardDriver == null) && cardDriver.Card != null && cardDriver.Card.cardData != null && cardDriver.Card.cardData.IsEnemy)
					{
						cardDriver.Card.SkillManager.AddCardBuff("Venom", n);
					}
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("debug poison: " + ex.Message);
		}
	}

	public static void DebugClearBoard()
	{
		try
		{
			GridManager instance = BaseMonoManager<GridManager>.Instance;
			if (instance == null || CoopRuntime.Instance == null)
			{
				return;
			}
			foreach (CardGrid grid in instance.grids)
			{
				if (!(grid == null))
				{
					CardDriver cardDriver = grid.GetCardDriver();
					if (!(cardDriver == null) && cardDriver.Card != null && cardDriver.Card.cardData != null && cardDriver.Card.cardData.IsEnemy && !cardDriver.IsDead)
					{
						CoopRuntime.Instance.StartCoroutine(cardDriver.OnDeadCoroutine());
					}
				}
			}
			Log.Info("debug: cleared my board (shared hp untouched)");
		}
		catch (Exception ex)
		{
			Log.Error("debug clear board: " + ex);
		}
	}

	public static int DebugArmorAll(int n)
	{
		int num = 0;
		try
		{
			GridManager instance = BaseMonoManager<GridManager>.Instance;
			if (instance == null)
			{
				return 0;
			}
			foreach (CardGrid grid in instance.grids)
			{
				if (!(grid == null))
				{
					CardDriver cardDriver = grid.GetCardDriver();
					if (!(cardDriver == null) && cardDriver.Card != null && cardDriver.Card.cardData != null && cardDriver.Card.cardData.IsEnemy)
					{
						cardDriver.Card.cardData.Defence += n;
						num++;
					}
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("debug armor: " + ex.Message);
		}
		return num;
	}

	public static void DebugChillAll(int n)
	{
		if (!Active)
		{
			return;
		}
		try
		{
			GridManager instance = BaseMonoManager<GridManager>.Instance;
			if (instance == null)
			{
				return;
			}
			foreach (CardGrid grid in instance.grids)
			{
				if (!(grid == null))
				{
					CardDriver cardDriver = grid.GetCardDriver();
					if (!(cardDriver == null) && cardDriver.Card != null && cardDriver.Card.cardData != null && cardDriver.Card.cardData.IsEnemy)
					{
						cardDriver.Card.SkillManager.AddCardBuff("Ice", n);
					}
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("debug chill: " + ex.Message);
		}
	}

	private static void ApplyBuffs(Card card, List<BuffEntry> buffs, int ice)
	{
		CardSkillManager skillManager = card.SkillManager;
		if (skillManager == null)
		{
			return;
		}
		ApplyingRemote = true;
		try
		{
			foreach (KeyValuePair<Type, CardSkillBase> item in new List<KeyValuePair<Type, CardSkillBase>>(skillManager.GetSkillDic()))
			{
				if (!(item.Value is CardBuff cardBuff) || cardBuff.SkillSO == null ||
					(!cardBuff.IsDebuff && cardBuff is not (Buff_Power or Buff_TempPower)))
				{
					continue;
				}
				bool flag = false;
				if (buffs != null)
				{
					for (int i = 0; i < buffs.Count; i++)
					{
						if (buffs[i].n == cardBuff.SkillSO.name)
						{
							flag = true;
							break;
						}
					}
				}
				if (!flag)
				{
					skillManager.RemoveSkill(item.Key);
				}
			}
			if (buffs != null)
			{
				for (int j = 0; j < buffs.Count; j++)
				{
					BuffEntry buffEntry = buffs[j];
					CardSkillSO skillSO = CardSkillManager.GetSkillSO(buffEntry.n);
					if (skillSO == null)
					{
						continue;
					}
					if (skillManager.GetSkillDic().TryGetValue(skillSO.SkillType, out var value))
					{
						if (!(value is CardBuff cardBuff2) || cardBuff2.Layer == buffEntry.l)
						{
							continue;
						}
						if (cardBuff2.IsDebuff || cardBuff2 is Buff_Power or Buff_TempPower)
						{
							cardBuff2.Layer = buffEntry.l;
						}
						else if (IsBufferBuff(cardBuff2))
						{
							if (buffEntry.l < cardBuff2.Layer)
							{
								cardBuff2.Layer = Mathf.Max(0, buffEntry.l);
							}
						}
						else
						{
							cardBuff2.Layer = Mathf.Max(cardBuff2.Layer, buffEntry.l);
						}
					}
					else
					{
						var added = skillManager.AddCardBuff(buffEntry.n, Mathf.Max(1, buffEntry.l));
					if (added != null && added.Layer != buffEntry.l)
						added.Layer = Mathf.Clamp(buffEntry.l, 0, added.MaxLayer);
					}
				}
			}
			if (ice > 0 && skillManager.TryGetSkill<Buff_Ice>(out var value2))
			{
				value2.Threshold = ice;
			}
		}
		catch (Exception ex)
		{
			Log.Error("apply remote buffs: " + ex.Message);
		}
		finally
		{
			ApplyingRemote = false;
		}
	}

	public static void OnDefenceChanged(CardData data, int oldDef, int newDef)
	{
		if (Active && !ApplyingRemote && data != null && oldDef != newDef && data.IsEnemy && DataOf.TryGetValue(data, out var value) && value != null && IdOf.TryGetValue(value, out var value2))
		{
			ReportChange(value2, data, 0, newDef - oldDef);
		}
	}

	public static void OnHealthChanged(CardData data, int oldHp, int newHp)
	{
		if (!Active || ApplyingRemote || data == null || newHp == oldHp || !data.IsEnemy)
		{
			return;
		}
		if (!DataOf.TryGetValue(data, out var card) || !IdOf.TryGetValue(card, out int value))
			return;
		if (newHp < oldHp)
			LocalDamage += Math.Max(0, oldHp) - Math.Max(0, newHp);
		if (newHp <= 0)
			NoteDeath(value);
		ReportChange(value, data, newHp - oldHp, 0);
		if ((newHp <= 0 || Log.Verbose) && Time.realtimeSinceStartup - _lastLogAt > 0.5f)
		{
			_lastLogAt = Time.realtimeSinceStartup;
			Log.Info("shared hp local change id=" + value + " " + oldHp + " -> " + newHp);
		}
	}

	public static int CurrentHp()
	{
		int total = 0;
		foreach (var pair in ById)
			if (!LocalEscapes.Contains(pair.Key) && pair.Value?.cardData is { IsEnemy: true } data)
				total += Math.Max(0, data.Health);
		return total;
	}

	public static void ApplyRemoteHp(int id, int hp, string by = null, int def = -1)
	{
		if (!ById.TryGetValue(id, out var value) || value == null || value.cardData == null)
		{
			PendingHp[id] = hp;
			if (def >= 0)
			{
				PendingDef[id] = def;
			}
			Log.Info("shared hp pending id=" + id + " hp=" + hp);
			return;
		}
		Log.Info("shared hp remote id=" + id + " hp=" + hp + " def=" + def + " by=" + by + " (local before=" + value.cardData.Health + ")");
		ApplyHp(value, hp, by, def);
	}

	private static IEnumerator KillWhenReady(Card card, CardDriver drv)
	{
		for (int i = 0; i < 100; i++)
		{
			yield return new WaitForSeconds(0.2f);
			if (drv == null || drv.IsDead || card == null || card.cardData == null)
			{
				break;
			}
			if (drv.cardStateType == CardStateType.Battle)
			{
				Log.Info("0hp enemy entering battle -> kill");
				drv.StartCoroutine(drv.OnDeadCoroutine());
				break;
			}
		}
	}

	private static void ShowTeammateDamage(Card card, int dmg, string by, bool armour)
	{
		try
		{
			if (SingletonBasePanel<FloatTextUI>.Instance == null)
			{
				return;
			}
			CardDriver cardDriver = Reflect.GetField(card, "driver") as CardDriver;
			if (!(cardDriver == null) && !(cardDriver.BuffFloatTextAnchor == null))
			{
				int num = CoopSession.I.Players.FindIndex((PlayerState p) => p.id == by);
				Color color = ((num >= 0) ? ColorUtil.Of(num) : new Color(0.85f, 0.9f, 1f));
				string colorStr = "#" + ColorUtility.ToHtmlStringRGB(color);
				float x = ((num % 2 == 0) ? 0.07f : (-0.07f));
				Vector3 worldPos = cardDriver.BuffFloatTextAnchor.position + new Vector3(x, 0.02f, 0f);
				SingletonBasePanel<FloatTextUI>.Instance.DisplaySingleText(worldPos, "<size=130%>" + dmg + "</size>", colorStr);
			}
		}
		catch (Exception ex)
		{
			Log.Error("teammate damage text: " + ex.Message);
		}
	}

	public static void DebugDamageAll(int amount)
	{
		if (!Active)
		{
			return;
		}
		try
		{
			GridManager instance = BaseMonoManager<GridManager>.Instance;
			if (instance == null)
			{
				return;
			}
			foreach (CardGrid grid in instance.grids)
			{
				if (!(grid == null))
				{
					CardDriver cardDriver = grid.GetCardDriver();
					if (!(cardDriver == null) && cardDriver.Card != null && cardDriver.Card.cardData != null && cardDriver.Card.cardData.IsEnemy)
					{
						cardDriver.Hurt(new AttackData
						{
							Damage = amount,
							attackType = AttackType.Skill,
							IgnoreArmor = false
						});
						Log.Info("debug damage enemy -> " + cardDriver.Card.cardData.Health);
					}
				}
			}
		}
		catch (Exception ex)
		{
			Log.Error("debug damage: " + ex.Message);
		}
	}

	private static void ForceKill(Card card, CardDriver drv)
	{
		if (card == null || card.cardData == null || drv == null || drv.IsDead)
		{
			return;
		}
		if (!_killIssued.Add(card))
		{
			Log.Info("force kill skipped (already issued) type=" + card.cardData.CardType);
			return;
		}
		CardData cardData = card.cardData;
		try
		{
			if (drv.cardStateType == CardStateType.Battle && cardData.Health > 0 && !IsSharedPirateShip(drv))
			{
				int health = cardData.Health;
				drv.Hurt(new AttackData
				{
					Damage = health,
					attackType = AttackType.Skill,
					IgnoreArmor = true
				});
				Log.Info("force kill via hurt id-type=" + cardData.CardType.ToString() + " dmg=" + health + " state=" + drv.cardStateType);
				if (cardData.Health > 0)
				{
					cardData.Health = 0;
				}
			}
			else if (drv.cardStateType == CardStateType.Battle)
			{
				cardData.Health = 0;
				drv.StartCoroutine(drv.OnDeadCoroutine());
				Log.Info("force kill via dead coroutine id-type=" + cardData.CardType);
			}
			else if (CoopRuntime.Instance != null)
			{
				cardData.Health = 0;
				CoopRuntime.Instance.StartCoroutine(KillWhenReady(card, drv));
				Log.Info("force kill deferred id-type=" + cardData.CardType.ToString() + " state=" + drv.cardStateType);
			}
		}
		catch (Exception ex)
		{
			Log.Error("force kill: " + ex.Message);
		}
	}

	private static void ApplyHp(Card card, int hp, string by = null, int def = -1)
	{
		CardData cardData = card.cardData;
		if (cardData is not { IsEnemy: true })
		{
			return;
		}
		int num = cardData.Health - hp;
		int num2 = ((def >= 0 && cardData.Defence > def) ? (cardData.Defence - def) : 0);
		bool escaped = TryGetIdOf(card, out int id) && LocalEscapes.Contains(id);
		if (!escaped && CoopSession.I.CfgShowDamage && !string.IsNullOrEmpty(by) && by != CoopConfig.Current.id)
		{
			if (num > 0)
			{
				ShowTeammateDamage(card, num, by, armour: false);
			}
			else if (num2 > 0)
			{
				ShowTeammateDamage(card, num2, by, armour: true);
			}
		}
		ApplyingRemote = true;
		try
		{
			if (def >= 0)
			{
				cardData.Defence = def;
			}
			if (escaped)
			{
				cardData.Health = Mathf.Clamp(hp, 0, cardData.MaxHealth);
			}
			else if (hp <= 0)
			{
				if (IdOf.TryGetValue(card, out var value))
				{
					NoteDeath(value);
				}
				CardDriver cardDriver = Reflect.GetField(card, "driver") as CardDriver;
				if (cardDriver != null && !cardDriver.IsDead)
				{
					ForceKill(card, cardDriver);
				}
				else
				{
					Log.Info("remote kill skipped id-type=" + cardData.CardType.ToString() + " drv=" + (cardDriver != null) + " dead=" + (cardDriver != null && cardDriver.IsDead));
				}
				if (cardData.Health > 0)
				{
					cardData.Health = 0;
				}
			}
			else
			{
				cardData.Health = Mathf.Clamp(hp, 0, cardData.MaxHealth);
			}
		}
		catch (Exception ex)
		{
			Log.Error("apply remote hp: " + ex.Message);
		}
		finally
		{
			ApplyingRemote = false;
		}
	}
}
