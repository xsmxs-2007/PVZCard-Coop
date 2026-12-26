using System;
using System.Collections.Generic;
using System.Linq;

namespace PVZCard.Coop;

public class CoopSave
{
	public int ver = 1;
	public string slotId;
	public string name;
	public string gameJson;

	public int seed;
	public int[] teamRelics;

	public int mapIndex;

	public string savedAt;

	// Unbound records from saves and clients that predate player UUIDs.
	public List<CoopSavePlayer> players = new();
	public Dictionary<string, CoopSavePlayer> playersByUuid = new(StringComparer.Ordinal);

	internal IEnumerable<CoopSavePlayer> PlayerRecords =>
		(playersByUuid?.Values.AsEnumerable() ?? Enumerable.Empty<CoopSavePlayer>())
			.Concat(players ?? Enumerable.Empty<CoopSavePlayer>()).Where(player => player != null);

	internal void SetPlayer(CoopSavePlayer player)
	{
		string uuid = CoopPlayerProfile.Uuid(player.profileId);
		if (uuid.Length == 0)
		{
			if (!(players ??= new()).Contains(player)) players.Add(player);
			return;
		}
		players?.Remove(player);
		player.profileId = uuid;
		playersByUuid ??= new(StringComparer.Ordinal);
		if (playersByUuid.TryGetValue(uuid, out var existing) && !ReferenceEquals(existing, player))
			throw new InvalidOperationException("同一 UUID 对应多个存档席位");
		playersByUuid[uuid] = player;
		ver = 2;
	}
}
