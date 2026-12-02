namespace PVZCard.Coop;

internal static class CoopSeed
{
	public static int MapSeed(int runSeed, int index)
	{
		int num = runSeed * 486187739 + index * 7919 + 104729;
		int num2 = (num ^ (num >> 16)) * 2146121005;
		return (num2 ^ (num2 >> 15)) & 0x7FFFFFFF;
	}

	public static int StreamSeed(int baseSeed, int counter)
	{
		int num = baseSeed + counter * -2048144777;
		int num2 = (num ^ (num >>> 13)) * 1540483477;
		int num3 = (num2 ^ (num2 >>> 15)) * 668265261;
		return (num3 ^ (num3 >>> 16)) & 0x7FFFFFFF;
	}
}
