using System;

namespace PVZCard.Coop;

[Serializable]
public class PlayerState
{
	public string id;

	public string name;

	[Newtonsoft.Json.JsonIgnore] internal string profileId;
	[Newtonsoft.Json.JsonIgnore] internal bool legacyNameMatch = true;
	[Newtonsoft.Json.JsonIgnore] internal string[] profileKeys;
	[Newtonsoft.Json.JsonIgnore] internal bool androidSave;
	[Newtonsoft.Json.JsonIgnore] internal bool lawnEvents;
	[Newtonsoft.Json.JsonIgnore] internal bool vanillaRoute;
	[Newtonsoft.Json.JsonIgnore] internal bool teamFeatures;

	public bool host;

	public bool ready;

	public bool connected = true;

	public int san;

	public int maxSan;

	public int money;

	public int scene = 1;

	public bool eventOpen;

	public bool busy;

	public float disconnectedAt;

	public int damage;

	public bool dead;

	public bool inBattle;

	public bool won;

	public int battleId;

	public int voteLayer = -1;

	public int voteNode = -1;

	public PlayerState Clone()
	{
		return (PlayerState)MemberwiseClone();
	}
}
