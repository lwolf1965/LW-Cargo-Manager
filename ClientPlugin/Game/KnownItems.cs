using System;
using System.Collections.Generic;
using ClientPlugin.Policy;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Utils;

namespace ClientPlugin.Game;

/// <summary>
/// Every item the game knows in this world, mods included, as the policy sees it (category and name).
/// Item tags are checked against it: a tag that matches none of them is unknown, and its container is held.
/// Read once per world with DefinitionManager.GetDefinitionsOfTypeAndDescendants&lt;ItemDefinition&gt;(), so items
/// whose definition is a subclass (consumables, datapads, block schematics, quest items) are included.
/// If the read fails the list is empty and no item tag is reported, so a game change never holds every tagged container.
/// </summary>
internal static class KnownItems
{
    private static List<ItemKey> items;

    public static void ResetWorld() => items = null;

    public static IReadOnlyCollection<ItemKey> All()
    {
        if (items != null) return items;
        var result = new List<ItemKey>();
        try
        {
            var seen = new HashSet<(Category, string)>();
            foreach (ItemDefinition definition in Singleton<DefinitionManager>.Instance.GetDefinitionsOfTypeAndDescendants<ItemDefinition>())
            {
                if (definition == null) continue;
                var key = new ItemKey(ItemTraitsMapper.CategoryOf(definition), ItemNames.Of(definition));
                if (seen.Add((key.Category, key.Name))) result.Add(key);
            }
            PluginLog.Info($"Item list read from the game: {result.Count} items (item tags are checked against it).");
        }
        catch (Exception e)
        {
            result.Clear();
            PluginLog.Warn("Could not read the game's item list; unknown item tags are not reported: " + e.Message);
        }
        items = result;
        return items;
    }
}
