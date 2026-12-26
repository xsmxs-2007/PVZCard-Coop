using System.Collections.Generic;

namespace PVZCard.Coop;

public class CoopSavePlayer
{
	public string id;

	public string name;

	public string profileId;
	public string[] profileAliases;

	public bool host;

	public bool connected;

	public bool dead;

	public bool won;

	public int san;

	public int maxSan;

	public int money;

	public List<int> cards = new List<int>();
	public string playerJson;
}
