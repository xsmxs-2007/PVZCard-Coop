namespace PVZCard.Coop.Android;

/// <summary>
/// Seed derivation copied verbatim from the PC patch (PVZCard.Coop.CoopSeed) so both ends
/// generate the same map and the same enemy spawn stream for a given run seed.
/// </summary>
internal static class CoopSeed
{
    /// <summary>Seed for map layer generation: depends on run seed and map index.</summary>
    internal static int MapSeed(int runSeed, int index)
    {
        unchecked
        {
            int num = runSeed * 486187739 + index * 7919 + 104729;
            int num2 = (num ^ (num >> 16)) * 2146121005;
            return (num2 ^ (num2 >> 15)) & 0x7FFFFFFF;
        }
    }

    /// <summary>Seed for one draw of a battle spawn stream on the host's chosen battle seed.</summary>
    internal static int StreamSeed(int baseSeed, int counter)
    {
        unchecked
        {
            int num = baseSeed + counter * -2048144777;
            int num2 = (num ^ (int)((uint)num >> 13)) * 1540483477;
            int num3 = (num2 ^ (int)((uint)num2 >> 15)) * 668265261;
            return (num3 ^ (int)((uint)num3 >> 16)) & 0x7FFFFFFF;
        }
    }
}
