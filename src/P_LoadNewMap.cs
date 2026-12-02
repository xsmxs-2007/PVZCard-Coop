using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using Game;
using HarmonyLib;

namespace PVZCard.Coop;

[HarmonyPatch(typeof(RogueManager), nameof(RogueManager.LoadNewMap))]
internal static class P_LoadNewMap
{
	// Seed the original map generation before the game creates nodes and starts their animations.
	private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
	{
		var setter = AccessTools.PropertySetter(typeof(RogueManager), nameof(RogueManager.Seed));
		var resolve = AccessTools.Method(typeof(P_LoadNewMap), nameof(ResolveSeed));
		bool found = false;
		foreach (var instruction in instructions)
		{
			if (instruction.Calls(setter))
			{
				found = true;
				yield return new CodeInstruction(OpCodes.Ldarg_1).MoveLabelsFrom(instruction);
				yield return new CodeInstruction(OpCodes.Call, resolve);
			}
			yield return instruction;
		}
		if (!found) throw new InvalidOperationException("未找到地图种子赋值点");
	}

	private static int ResolveSeed(int original, int index)
	{
		var session = CoopSession.I;
		if (!session.RunActive) return original;
		int seed = CoopSeed.MapSeed(session.Seed, index);
		Log.Info($"map seeded index={index} seed={seed}");
		return seed;
	}
}
