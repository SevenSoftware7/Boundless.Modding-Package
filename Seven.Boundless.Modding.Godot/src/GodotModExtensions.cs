namespace Seven.Boundless.Modding;

using System.Collections.Generic;


public static class GodotModExtensions {
	public static void Load(this IEnumerable<GodotModInfo> mods, GodotModLoader modLoader) {
		foreach (GodotModInfo modInfo in mods) {
			GodotMod.Load(modInfo, modLoader);
		}
	}
}