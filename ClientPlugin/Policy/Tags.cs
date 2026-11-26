using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ClientPlugin.Policy;

/// <summary>A category tag with its priority, e.g. [Ore P1] → (Ore, 1).</summary>
/// <summary>A category tag with its priority, e.g. [Ore P1] → (Ore, 1). Group: added by a group tag like [Player].</summary>
public readonly record struct CategoryTag(Category Category, int Priority, string Group = null);

/// <summary>What an LCD tagged [Cargo ...] shows.</summary>
public enum LcdViewKind
{
    /// <summary>[Cargo]: fill bars for every category of the grid.</summary>
    Summary,
    /// <summary>[Cargo Ore], [Cargo Components] ...: item list for one category.</summary>
    Category,
    /// <summary>[Cargo Alerts]: problems and recent messages.</summary>
    Alerts,
    /// <summary>[Cargo Ruler]: test pattern to see how many lines and characters fit.</summary>
    Ruler,
    /// <summary>[Power]: generation, use, batteries.</summary>
    Power,
    /// <summary>[Power Sources]: reactors, solar, wind, batteries.</summary>
    PowerSources,
    /// <summary>[Power Users]: consumers, biggest draw first.</summary>
    PowerUsers,
    /// <summary>[Damage]: block count, damaged and unfinished blocks.</summary>
    Damage,
    /// <summary>[Skip]: leave this screen to the game (cockpits: keep one screen, use the next).</summary>
    Skip,
    /// <summary>[Turrets]: ammo per turret type, stock vs target, Gearforge production.</summary>
    Turrets,
}


/// <summary>
/// Width: characters per line from the name ([Cargo Ore 54]); 0 = the plugin setting.
/// Page: [Cargo Parts 2] continues the list where page 1 stopped (one digit = page, 2-3 digits = width).
/// </summary>
public readonly record struct LcdView(LcdViewKind Kind, Category Category, int Width = 0, int Page = 1);

/// <summary>All tags found in one block name.</summary>
public sealed class BlockTags
{
    public static readonly BlockTags Empty = new();

    public bool Unload { get; init; }
    public bool UnloadAll { get; init; }
    public bool NoUnload { get; init; }
    public bool Lock { get; init; }
    public bool NoTidy { get; init; }
    /// <summary>[Make Ammo] on a Gearforge: the plugin may queue ammo there to keep the turret reserve.</summary>
    public bool MakeAmmo { get; init; }
    public IReadOnlyList<CategoryTag> Categories { get; init; } = Array.Empty<CategoryTag>();
    /// <summary>Single-item tags: [Si], [Iron Ore P1]. They win over category tags.</summary>
    public IReadOnlyList<ItemTag> Items { get; init; } = Array.Empty<ItemTag>();
    /// <summary>LCD views, in name order. The first one is used for the block's first text surface.</summary>
    public IReadOnlyList<LcdView> LcdViews { get; init; } = Array.Empty<LcdView>();
    /// <summary>
    /// Bracket words the plugin does not understand: "[Main]", "[Oer]", "[Ore Main]". A block with any of them
    /// is held (left untouched, like [Lock]) and reported, so a typo never empties a container.
    /// Item tags are only known to be unknown once the game's item list is checked (<see cref="TagParser.WithItemCheck"/>).
    /// </summary>
    public IReadOnlyList<string> Unknown { get; init; } = Array.Empty<string>();

    /// <summary>Nothing moves in or out: [Lock], or an unknown tag (fail closed).</summary>
    public bool Held => Lock || Unknown.Count > 0;

    public bool HasAnyCategory => Categories.Count > 0;
    public bool HasAnyItemTag => Items.Count > 0;
    /// <summary>Has a category or an item tag (a sort destination of some kind).</summary>
    public bool HasAnyStorageTag => Categories.Count > 0 || Items.Count > 0;

    /// <summary>Best (lowest) priority of an item tag that matches, int.MaxValue if none.</summary>
    public int ItemPriorityFor(ItemKey item)
    {
        var best = int.MaxValue;
        foreach (var tag in Items)
            if (tag.Priority < best && ItemMatch.Matches(tag.Text, item))
                best = tag.Priority;
        return best;
    }

    public bool AcceptsItem(ItemKey item) => ItemPriorityFor(item) != int.MaxValue;
    public bool IsLcd => LcdViews.Count > 0;

    /// <summary>
    /// Screens in name order, including the short forms without "Cargo" ([Parts 54], [Ore], [Parts 2]).
    /// Used for LCD blocks (they have no storage, so a category tag there can only mean a screen).
    /// </summary>
    public IReadOnlyList<LcdView> ScreenViews { get; init; } = Array.Empty<LcdView>();

    public bool Accepts(Category category)
    {
        foreach (var tag in Categories)
            if (tag.Category == category)
                return true;
        return false;
    }

    /// <summary>Priority of this container for a category (1 = first). int.MaxValue if not tagged for it.</summary>
    public int PriorityFor(Category category)
    {
        var best = int.MaxValue;
        foreach (var tag in Categories)
            if (tag.Category == category && tag.Priority < best)
                best = tag.Priority;
        return best;
    }
}

/// <summary>
/// Parses tags from block names. Case-insensitive, one tag per bracket, optional modifier:
/// "Cargo 3 [Ore P1] [NoTidy]", "Dock A [Unload]", "Dock B [unload all]".
/// Any other bracket text is an item tag ([Si], [Iron Ore P1]). Bracket text that is no tag, and an item tag that
/// matches no item in the game, is unknown: the block is held and reported (fail closed).
/// </summary>
public static class TagParser
{
    public const int DefaultPriority = 5;

    private static readonly Regex TagRx = new(
        @"\[\s*([A-Za-z]+)(?:\s+([A-Za-z0-9]+))?\s*\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Dictionary<string, Category> CategoryWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ore"] = Category.Ore,
        ["Ores"] = Category.Ore,
        ["Ice"] = Category.Ice,
        ["Part"] = Category.Parts,
        ["Parts"] = Category.Parts,
        ["Ammo"] = Category.Ammo,
        ["Tool"] = Category.Tools,
        ["Tools"] = Category.Tools,
        ["Consumable"] = Category.Consumables,
        ["Consumables"] = Category.Consumables,
        ["Bottle"] = Category.Consumables,
        ["Bottles"] = Category.Consumables,
        ["Cell"] = Category.Cells,
        ["Cells"] = Category.Cells,
        ["PowerCells"] = Category.Cells,
        ["Battery"] = Category.Cells,
        ["Batteries"] = Category.Cells,
        ["Misc"] = Category.Misc,
    };

    public static BlockTags Parse(string name, int defaultPriority = DefaultPriority)
    {
        if (string.IsNullOrEmpty(name) || name.IndexOf('[') < 0)
            return BlockTags.Empty;

        bool unload = false, unloadAll = false, noUnload = false, locked = false, noTidy = false, makeAmmo = false;
        var categories = new List<CategoryTag>();
        var lcdViews = new List<LcdView>();
        var screens = new List<LcdView>();
        var items = new List<ItemTag>();
        var unknown = new List<string>();

        foreach (Match bracket in AnyBracketRx.Matches(name))
        {
            // Short screen form for LCDs: [Ore], [Parts 54], [Parts 2 54]. Still parsed as a category below.
            var shortScreen = ShortScreenRx.Match(bracket.Value);
            var isScreen = false;
            if (shortScreen.Success && !Is(shortScreen.Groups[1].Value, "Cargo")
                && TryCargoView(shortScreen.Groups[1].Value, shortScreen.Groups[2], shortScreen.Groups[3], out var shortView))
            {
                screens.Add(shortView);
                isScreen = true;
            }
            // Not a tag at all: report it, unless it is a screen form ([Parts 2 54]) or the Russian [NoSort].
            void Unknown()
            {
                if (!isScreen && !IsRussianNoSort(bracket.Value)) unknown.Add(Inner(bracket.Value));
            }

            var status = StatusRx.Match(bracket.Value);
            if (status.Success)
            {
                var statusWidth = status.Groups[3].Success ? Math.Clamp(int.Parse(status.Groups[3].Value), 20, 200) : 0;
                var sub = status.Groups[2].Success ? status.Groups[2].Value : null;
                LcdViewKind kind;
                if (Is(status.Groups[1].Value, "Damage")) kind = LcdViewKind.Damage;
                else if (sub == null) kind = LcdViewKind.Power;
                else if (Is(sub, "Sources") || Is(sub, "Generators")) kind = LcdViewKind.PowerSources;
                else kind = LcdViewKind.PowerUsers;
                lcdViews.Add(new LcdView(kind, Category.None, statusWidth));
                screens.Add(lcdViews[^1]);
                continue;
            }

            var cargo = CargoRx.Match(bracket.Value);
            if (cargo.Success)
            {
                if (!cargo.Groups[1].Success)
                {
                    var summaryWidth = cargo.Groups[3].Success ? Math.Clamp(int.Parse(cargo.Groups[3].Value), 20, 200) : 0;
                    lcdViews.Add(new LcdView(LcdViewKind.Summary, Category.None, summaryWidth));
                    screens.Add(lcdViews[^1]);
                }
                else if (TryCargoView(cargo.Groups[1].Value, cargo.Groups[2], cargo.Groups[3], out var cargoView))
                {
                    lcdViews.Add(cargoView);
                    screens.Add(cargoView);
                }
                else Unknown(); // [Cargo Oer]
                continue;
            }

            var m = TagRx.Match(bracket.Value);
            if (!m.Success || m.Length != bracket.Length)
            {
                var result = TryItemTag(bracket.Value, defaultPriority, out var itemTag);
                if (result == ItemTagResult.Item) items.Add(itemTag);
                else if (result == ItemTagResult.Invalid) Unknown();
                continue;
            }
            var word = m.Groups[1].Value;
            var modifier = m.Groups[2].Success ? m.Groups[2].Value : null;

            if (Is(word, "Cargo"))
            {
                if (modifier == null) lcdViews.Add(new LcdView(LcdViewKind.Summary, Category.None));
                else if (Is(modifier, "Alerts") || Is(modifier, "Alert")) lcdViews.Add(new LcdView(LcdViewKind.Alerts, Category.None));
                else if (Is(modifier, "Ruler")) lcdViews.Add(new LcdView(LcdViewKind.Ruler, Category.None));
                else if (CategoryWords.TryGetValue(modifier, out var lcdCategory)) lcdViews.Add(new LcdView(LcdViewKind.Category, lcdCategory));
                else Unknown();
                continue;
            }

            if (Is(word, "Make") && modifier != null && Is(modifier, "Ammo"))
            {
                makeAmmo = true;
                continue;
            }

            if (Is(word, "Unload"))
            {
                if (modifier == null) unload = true;
                else if (Is(modifier, "All")) { unload = true; unloadAll = true; }
                else Unknown(); // [Unload Al]
                continue;
            }

            if (modifier == null)
            {
                if (Is(word, "NoUnload")) { noUnload = true; continue; }
                if (Is(word, "Lock") || Is(word, "NoSort")) { locked = true; continue; } // [NoSort]: alias used by other sorters
                if (Is(word, "NoTidy")) { noTidy = true; continue; }
            }

            if (Groups.TryGetValue(word, out var group))
            {
                var groupPriority = defaultPriority;
                if (modifier != null && !TryParsePriority(modifier, out groupPriority))
                {
                    Unknown();
                    continue;
                }
                foreach (var member in group.Categories)
                    categories.Add(new CategoryTag(member, groupPriority, group.Label));
                continue;
            }

            if (CategoryWords.TryGetValue(word, out var category))
            {
                var priority = defaultPriority;
                if (modifier != null && !TryParsePriority(modifier, out priority))
                {
                    Unknown(); // "[Ore Main]" is not a valid tag
                    continue;
                }
                categories.Add(new CategoryTag(category, priority));
                continue;
            }

            var itemResult = TryItemTag(bracket.Value, defaultPriority, out var item);
            if (itemResult == ItemTagResult.Item) items.Add(item);
            else if (itemResult == ItemTagResult.Invalid) Unknown();
        }

        // Russian alias for [NoSort] used by other sorters
        if (name.IndexOf(RussianNoSort, StringComparison.OrdinalIgnoreCase) >= 0)
            locked = true;

        if (!unload && !noUnload && !locked && !noTidy && !makeAmmo && categories.Count == 0 && lcdViews.Count == 0
            && items.Count == 0 && screens.Count == 0 && unknown.Count == 0)
            return BlockTags.Empty;

        return new BlockTags
        {
            Unload = unload,
            UnloadAll = unloadAll,
            NoUnload = noUnload,
            Lock = locked,
            NoTidy = noTidy,
            MakeAmmo = makeAmmo,
            Categories = categories,
            Items = items,
            LcdViews = lcdViews,
            ScreenViews = screens,
            Unknown = unknown,
        };
    }

    /// <summary>Alert line for a held block: "Box 3: unknown tag [Oer], left untouched".</summary>
    public static string UnknownAlert(string blockName, IReadOnlyList<string> unknown)
    {
        var name = StripTags(blockName, "Block");
        var list = string.Join(" ", unknown.Select(u => "[" + u + "]"));
        return unknown.Count == 1
            ? $"{name}: unknown tag {list}, left untouched"
            : $"{name}: unknown tags {list}, left untouched";
    }

    private const string RussianNoSort = "[Не сортировать]";

    private static bool IsRussianNoSort(string bracket) => bracket.Equals(RussianNoSort, StringComparison.OrdinalIgnoreCase);

    /// <summary>"[ Oer ]" → "Oer": the bracket text as the player wrote it, for the report.</summary>
    private static string Inner(string bracket) => bracket.Trim('[', ']').Trim();

    /// <summary>
    /// Adds the item tags that match no item in <paramref name="knownItems"/> (every item the game knows, mods included)
    /// to <see cref="BlockTags.Unknown"/>. An empty item list means the game list could not be read: then nothing changes,
    /// so a failed read never holds every tagged container.
    /// </summary>
    public static BlockTags WithItemCheck(BlockTags tags, IReadOnlyCollection<ItemKey> knownItems)
    {
        if (tags.Items.Count == 0 || knownItems == null || knownItems.Count == 0) return tags;
        List<string> missing = null;
        foreach (var tag in tags.Items)
        {
            var found = false;
            foreach (var item in knownItems)
                if (ItemMatch.Matches(tag.Text, item)) { found = true; break; }
            if (found) continue;
            missing ??= new List<string>(tags.Unknown);
            missing.Add(tag.Priority == DefaultPriority ? tag.Text : $"{tag.Text} P{tag.Priority}");
        }
        if (missing == null) return tags;
        return new BlockTags
        {
            Unload = tags.Unload,
            UnloadAll = tags.UnloadAll,
            NoUnload = tags.NoUnload,
            Lock = tags.Lock,
            NoTidy = tags.NoTidy,
            MakeAmmo = tags.MakeAmmo,
            Categories = tags.Categories,
            Items = tags.Items,
            LcdViews = tags.LcdViews,
            ScreenViews = tags.ScreenViews,
            Unknown = missing,
        };
    }

    /// <summary>[Cargo], [Cargo Ore], [Cargo 54], [Cargo Parts 2], [Cargo Parts 2 54]: view, optional page (1 digit), optional width (2-3 digits).</summary>
    private static readonly Regex CargoRx = new(
        @"^\[\s*Cargo(?:\s+([A-Za-z]+))?(?:\s+([1-9]))?(?:\s+(\d{2,3}))?\s*\]$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>[Power], [Power Sources 54], [Power Users], [Damage], also with "Status": [Status Power].</summary>
    private static readonly Regex StatusRx = new(
        @"^\[\s*(?:Status\s+)?(Power|Damage)(?:\s+(Sources|Generators|Users|Consumers))?(?:\s+(\d{2,3}))?\s*\]$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>[Ore], [Parts 54], [Parts 2 54]: a screen word with optional page and width (LCD blocks only).</summary>
    private static readonly Regex ShortScreenRx = new(
        @"^\[\s*([A-Za-z]+)(?:\s+([1-9]))?(?:\s+(\d{2,3}))?\s*\]$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>"Ore", "Parts", "Alerts", "Ruler" + page/width groups → a screen.</summary>
    private static bool TryCargoView(string word, Group pageGroup, Group widthGroup, out LcdView view)
    {
        var page = pageGroup.Success ? int.Parse(pageGroup.Value) : 1;
        var width = widthGroup.Success ? Math.Clamp(int.Parse(widthGroup.Value), 20, 200) : 0;
        if (Is(word, "Alerts") || Is(word, "Alert"))
            view = new LcdView(LcdViewKind.Alerts, Category.None, width);
        else if (Is(word, "Ruler"))
            view = new LcdView(LcdViewKind.Ruler, Category.None, width);
        else if (Is(word, "Skip"))
            view = new LcdView(LcdViewKind.Skip, Category.None);
        else if (Is(word, "Turrets") || Is(word, "Turret"))
            view = new LcdView(LcdViewKind.Turrets, Category.None, width);
        else if (CategoryWords.TryGetValue(word, out var category))
            view = new LcdView(LcdViewKind.Category, category, width, page);
        else
        {
            view = default;
            return false;
        }
        return true;
    }

    private static readonly Regex AnyBracketRx = new(@"\[[^\]]*\]", RegexOptions.Compiled);

    /// <summary>"Base LCD [Cargo] [Lock]" → "Base LCD". Used for LCD titles and dock names.</summary>
    public static string StripTags(string name, string fallback = "")
    {
        var s = AnyBracketRx.Replace(name ?? "", "");
        s = Regex.Replace(s, @"\s{2,}", " ").Trim();
        return s.Length == 0 ? fallback : s;
    }

    /// <summary>Group tags: one word for several categories.</summary>
    private static readonly Dictionary<string, (string Label, Category[] Categories)> Groups =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Everything a character carries except ammo: hand weapons/tools + medkits, O2, H2, suit batteries.
            ["Player"] = ("Player", new[] { Category.Tools, Category.Consumables }),
        };

    public static bool TryCategoryWord(string word, out Category category) => CategoryWords.TryGetValue(word, out category);

    /// <summary>
    /// First words of tags that belong to other plugins: known, never items, never unknown. Whole word only:
    /// "[Camera]" is still an item tag.
    /// CAM: LW Camera Plugin ("Dock [Unload All] [CAM]"). Without this, [CAM] on a connector would be an item tag,
    /// which makes the connector a sort destination and switches the sorter on for its grid.
    /// NoMake: LW Build Planner ("Assembler [NoMake]": crafter reserved for the player). Its output is still collected.
    /// </summary>
    private static readonly HashSet<string> OtherPluginWords = new(StringComparer.OrdinalIgnoreCase) { "CAM", "NoMake" };

    private enum ItemTagResult
    {
        /// <summary>A valid item tag ([Si], [Iron Ore P1]).</summary>
        Item,
        /// <summary>A known word that is no item: a screen word ([Skip]) or another plugin's tag ([CAM]).</summary>
        Known,
        /// <summary>No tag at all: "[Ore Main]", "[Lock now]", "[#1]".</summary>
        Invalid,
    }

    private static readonly Regex ItemTagRx = new(
        @"^\[\s*([A-Za-z][A-Za-z0-9\- ]*?)(?:\s+([Pp][1-9]))?\s*\]$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>[Si], [Iron Ore], [Heavy-duty Plate P2]. Latin letters, digits, '-' and spaces only.</summary>
    private static ItemTagResult TryItemTag(string bracket, int defaultPriority, out ItemTag tag)
    {
        tag = default;
        var m = ItemTagRx.Match(bracket);
        if (!m.Success) return ItemTagResult.Invalid;
        var text = m.Groups[1].Value.Trim();
        if (text.Length == 0) return ItemTagResult.Invalid;
        // Words that are tags on their own are never items.
        foreach (var exact in new[] { "Skip", "Ruler", "Alerts", "Alert", "Power", "Damage", "Turrets", "Turret" })
            if (text.Equals(exact, StringComparison.OrdinalIgnoreCase)) return ItemTagResult.Known; // screen words, not items
        foreach (var reserved in new[] { "Cargo", "Unload", "NoUnload", "Lock", "NoSort", "NoTidy", "Make Ammo" })
            if (text.StartsWith(reserved, StringComparison.OrdinalIgnoreCase)) return ItemTagResult.Invalid; // "[Lock now]"
        var first = text.Split(' ')[0];
        if (OtherPluginWords.Contains(first)) return ItemTagResult.Known; // "[CAM]", "[CAM 2]" belong to another plugin
        if (CategoryWords.ContainsKey(first) || Groups.ContainsKey(first)) return ItemTagResult.Invalid; // "[Ore Main]"
        var priority = defaultPriority;
        if (m.Groups[2].Success) priority = m.Groups[2].Value[1] - '0';
        tag = new ItemTag(text, priority);
        return ItemTagResult.Item;
    }

    private static bool TryParsePriority(string modifier, out int priority)
    {
        priority = 0;
        if (modifier.Length != 2 || (modifier[0] != 'P' && modifier[0] != 'p'))
            return false;
        var digit = modifier[1] - '0';
        if (digit < 1 || digit > 9)
            return false;
        priority = digit;
        return true;
    }

    private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
