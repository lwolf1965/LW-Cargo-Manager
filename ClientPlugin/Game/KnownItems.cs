using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ClientPlugin.Policy;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Utils;

namespace ClientPlugin.Game;

/// <summary>
/// Every item the game knows in this world, mods included, as the policy sees it (category and name).
/// Item tags are checked against it: a tag that matches none of them is unknown, and its container is held.
/// Read once per world from DefinitionManager.GetDefinitionsOfType&lt;ItemDefinition&gt;() through reflection
/// (the game returns its own enumerable type). If the read fails the list is empty and no item tag is reported,
/// so a game change never holds every tagged container.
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
            var manager = Singleton<DefinitionManager>.Instance;
            var method = manager.GetType()
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "GetDefinitionsOfType" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
            if (method == null) throw new MissingMethodException("DefinitionManager.GetDefinitionsOfType<T>()");
            var definitions = method.MakeGenericMethod(typeof(ItemDefinition)).Invoke(manager, null);
            var seen = new HashSet<(Category, string)>();
            foreach (var definition in Enumerate(definitions).OfType<ItemDefinition>())
            {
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

    /// <summary>Walks IEnumerable, or any type with a GetEnumerator() (the game's struct enumerables).</summary>
    private static IEnumerable<object> Enumerate(object source)
    {
        if (source == null) yield break;
        if (source is IEnumerable enumerable)
        {
            foreach (var value in enumerable) yield return value;
            yield break;
        }
        var getEnumerator = source.GetType().GetMethod("GetEnumerator", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes);
        var enumerator = getEnumerator?.Invoke(source, null);
        if (enumerator == null) yield break;
        var type = enumerator.GetType();
        var moveNext = type.GetMethod("MoveNext", Type.EmptyTypes);
        var current = type.GetProperty("Current");
        if (moveNext == null || current == null) yield break;
        while ((bool)moveNext.Invoke(enumerator, null)) yield return current.GetValue(enumerator);
        (enumerator as IDisposable)?.Dispose();
    }
}
