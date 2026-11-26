using System.Collections.Generic;
using ClientPlugin.Policy;
using Keen.VRage.DCS.Components;

namespace ClientPlugin.Game;

/// <summary>
/// [Alerts] and log for blocks held because of an unknown tag ("[Oer]", "[Ore Main]"): the plugin leaves their
/// inventory untouched instead of emptying them. One alert line per block; each block is logged once per world.
/// </summary>
internal static class UnknownTags
{
    private static readonly HashSet<string> Logged = new();

    public static void ResetWorld() => Logged.Clear();

    public static IEnumerable<string> For(GridInfo grid)
    {
        var seen = new HashSet<Entity>();
        foreach (var store in grid.Stores)
        {
            var unknown = store.Info.Tags.Unknown;
            if (unknown.Count == 0 || store.BlockEntity == null || !seen.Add(store.BlockEntity)) continue;
            var line = TagParser.UnknownAlert(store.Name, unknown);
            if (Logged.Add(store.Name))
                PluginLog.Warn($"'{store.Name}': unknown tag ({string.Join(", ", unknown)}). The block is left untouched; fix the name or use [Lock].");
            yield return line;
        }
    }
}
