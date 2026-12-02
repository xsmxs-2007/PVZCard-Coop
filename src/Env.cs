using Newtonsoft.Json.Linq;

namespace PVZCard.Coop;

public static class Env
{
	public static Envelope Make(string type, object payload)
	{
		return new Envelope
		{
			t = type,
			d = ((payload == null) ? new JObject() : JObject.FromObject(payload))
		};
	}
}
