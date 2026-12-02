using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace PVZCard.Coop;

public class Envelope
{
	public string t;

	public JObject d;

	public static Envelope Parse(string json)
	{
		return JsonConvert.DeserializeObject<Envelope>(json);
	}

	public string ToJson()
	{
		return JsonConvert.SerializeObject(this);
	}

	public T Get<T>() where T : class
	{
		if (d == null)
		{
			return null;
		}
		return d.ToObject<T>();
	}
}
