using System.Collections.Generic;

namespace PVZCard.Coop;

public class CoopSave
{
	public int ver = 1;
	public string slotId;
	public string name;
	public string gameJson;

	public int seed;

	public int mapIndex;

	public string savedAt;

	public List<CoopSavePlayer> players = new List<CoopSavePlayer>();
}
