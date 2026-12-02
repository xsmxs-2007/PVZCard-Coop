using UnityEngine;

namespace PVZCard.Coop;

public static class ColorUtil
{
	public static readonly Color[] Palette = new Color[8]
	{
		new Color(0.36f, 0.78f, 1f),
		new Color(1f, 0.62f, 0.28f),
		new Color(0.55f, 0.92f, 0.45f),
		new Color(1f, 0.48f, 0.7f),
		new Color(0.85f, 0.68f, 1f),
		new Color(1f, 0.85f, 0.35f),
		new Color(0.35f, 0.9f, 0.85f),
		new Color(1f, 0.42f, 0.42f)
	};

	public static Color Of(int index)
	{
		if (index < 0)
		{
			index = 0;
		}
		return Palette[index % Palette.Length];
	}

	public static Color ToColor(string html, Color fallback)
	{
		if (!ColorUtility.TryParseHtmlString(html, out var color))
		{
			return fallback;
		}
		return color;
	}
}
