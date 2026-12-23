using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel.Sheets;
using Newtonsoft.Json.Linq;

namespace Glamfastic;

/// <summary>A mod that might belong to an outfit, with why we think so.</summary>
public sealed class ModCandidate
{
    public string Directory { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    /// <summary>"From the design", "Clothes" or "Other active mods" – used to group the list.</summary>
    public string Group { get; init; } = string.Empty;
    public bool Preselect { get; set; }
    public Dictionary<string, List<string>>? Settings { get; init; }
}

/// <summary>
/// Finds the mods that belong to an outfit:
/// for outfits only mods that change the outfit's own pieces (gear, accessories and glasses), found through
/// Penumbra's "changed items" (body, hair and face mods are left alone). For collection entries: every
/// mod that is on in that collection.
/// </summary>
public sealed class ModDetector
{
    public const string FromDesign = "Linked in the Glamourer design";
    public const string FromItems = "Changes the clothes";
    public const string FromActive = "On in this collection";

    private readonly Plugin plugin;

    public ModDetector(Plugin plugin) => this.plugin = plugin;

    /// <summary>Equipment slots that count as "the outfit". Accessories, body, hair etc. are left alone.</summary>
    private static readonly string[] OutfitSlots =
        { "Head", "Body", "Hands", "Legs", "Feet", "Ears", "Neck", "Wrists", "RFinger", "LFinger" };

    public List<ModCandidate> Detect(Outfit outfit)
    {
        var result = new List<ModCandidate>();
        if (!plugin.Penumbra.Available)
            return result;

        var mods = plugin.PenumbraMods.GetMods();
        var priorities = plugin.PenumbraMods.GetEnabledPriorities();
        var enabled = priorities.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var already = outfit.Mods.Select(m => m.Directory).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Collections: everything that is on in that collection, all ticked, with its options there.
        if (Plugin.Config.Outfits.Contains(outfit))
        {
            var collectionId = outfit.CollectionId ?? plugin.PenumbraMods.CurrentCollection();
            foreach (var dir in plugin.PenumbraMods.GetEnabledMods(collectionId)
                         .Where(d => mods.ContainsKey(d) && !already.Contains(d))
                         .OrderBy(d => mods[d], StringComparer.OrdinalIgnoreCase))
            {
                result.Add(new ModCandidate
                {
                    Directory = dir,
                    Name = mods[dir],
                    Group = FromActive,
                    Reason = string.Empty,
                    Preselect = true,
                    Settings = plugin.PenumbraMods.FindSettings(dir, collectionId),
                });
            }

            return result;
        }

        JObject? look = null;
        if (plugin.Glamourer.Available)
        {
            look = outfit.DesignId is { } designId
                ? plugin.Glamourer.GetDesignJObject(designId)
                : plugin.Glamourer.GetState(0);
        }

        // Options saved in the Glamourer design for its linked mods (used if such a mod is found).
        var linked = new Dictionary<string, Dictionary<string, List<string>>?>(StringComparer.OrdinalIgnoreCase);
        if (look?["Mods"] is JArray designMods)
        {
            foreach (var m in designMods.OfType<JObject>())
            {
                var dir = (string?)m["Directory"] ?? string.Empty;
                if (dir.Length > 0)
                    linked[dir] = ReadSettings(m["Settings"] as JObject);
            }
        }

        var items = ItemNames(look);
        if (items.Count == 0)
            return result;

        var byItem = items.ToDictionary(i => i, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var dir in mods.Keys)
        {
            if (already.Contains(dir))
                continue;
            foreach (var changed in plugin.PenumbraMods.GetChangedItems(dir))
            {
                foreach (var item in items)
                {
                    if (changed.Equals(item, StringComparison.OrdinalIgnoreCase)
                        || changed.StartsWith(item + " (", StringComparison.OrdinalIgnoreCase))
                        byItem[item].Add(dir);
                }
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (item, dirs) in byItem.OrderBy(kv => kv.Key))
        {
            var distinct = dirs.Distinct().ToList();
            var enabledOnes = distinct.Where(enabled.Contains).ToList();
            var linkedOnes = distinct.Where(linked.ContainsKey).ToList();
            foreach (var dir in distinct)
            {
                if (!seen.Add(dir))
                    continue;
                // Ticked: the mods that are on for this outfit right now (or linked in the Glamourer design).
                // Several mods for the same piece (e.g. one per body like Rue and Lava): tick only one.
                // The one linked in the Glamourer design, otherwise the one that's on with the highest priority.
                string? pick = linkedOnes.Count > 0 ? linkedOnes[0]
                    : enabledOnes.OrderByDescending(d => priorities.GetValueOrDefault(d)).FirstOrDefault();
                var preselect = distinct.Count == 1 ? enabled.Contains(dir) || linked.ContainsKey(dir) : dir == pick;
                result.Add(new ModCandidate
                {
                    Directory = dir,
                    Name = mods[dir],
                    Group = FromItems,
                    Reason = distinct.Count == 1 ? item : $"{item} – {distinct.Count} mods change this, pick one",
                    Preselect = preselect,
                    Settings = linked.TryGetValue(dir, out var ls) ? ls : null,
                });
            }
        }

        return result;
    }

    /// <summary>
    /// For "Save my look": the mods that are on right now and change what you're wearing,
    /// but only where it's clear (exactly one active mod for a piece).
    /// </summary>
    public List<ModLink> DetectForCurrentLook()
    {
        var enabled = plugin.PenumbraMods.GetEnabledMods();
        return Detect(new Outfit())
            .Where(c => c.Group == FromItems && c.Preselect && enabled.Contains(c.Directory))
            .Select(ToLink)
            .ToList();
    }

    public ModLink ToLink(ModCandidate c) => new()
    {
        Directory = c.Directory,
        Name = c.Name,
        // The options as they are set right now (when the outfit is made), from the design link or Penumbra.
        Settings = c.Settings is { Count: > 0 } s ? s : plugin.PenumbraMods.FindSettings(c.Directory),
    };

    private static Dictionary<string, List<string>>? ReadSettings(JObject? settings)
    {
        if (settings == null)
            return null;
        var result = new Dictionary<string, List<string>>();
        foreach (var (group, value) in settings)
        {
            if (value is JArray array)
                result[group] = array.Select(v => (string?)v ?? string.Empty).Where(v => v.Length > 0).ToList();
            else if (value?.Type == JTokenType.String)
                result[group] = new List<string> { (string)value! };
        }

        return result;
    }

    /// <summary>Names of the clothes in a Glamourer design/state (skips empty slots).</summary>
    private static List<string> ItemNames(JObject? look)
    {
        var names = new List<string>();
        if (look?["Equipment"] is not JObject equipment)
            equipment = new JObject();

        var sheet = Plugin.DataManager.GetExcelSheet<Item>();
        foreach (var (slotName, slot) in equipment)
        {
            if (!OutfitSlots.Contains(slotName, StringComparer.OrdinalIgnoreCase))
                continue;
            if (slot is not JObject data || data["ItemId"] is not { } idToken)
                continue;
            if (data["Apply"]?.Type == JTokenType.Boolean && !(bool)data["Apply"]!)
                continue;
            ulong id;
            try
            {
                id = idToken.Value<ulong>();
            }
            catch
            {
                continue;
            }

            if (id == 0 || id > uint.MaxValue)
                continue;
            var row = sheet.GetRowOrDefault((uint)id);
            var name = row?.Name.ExtractText() ?? string.Empty;
            if (name.Length > 0 && !names.Contains(name))
                names.Add(name);
        }

        // Glasses and other face accessories are stored separately ("Bonus").
        if (look?["Bonus"] is JObject bonus)
        {
            var glasses = Plugin.DataManager.GetExcelSheet<Glasses>();
            foreach (var (_, slot) in bonus)
            {
                if (slot is not JObject data || data["BonusId"] is not { } idToken)
                    continue;
                if (data["Apply"]?.Type == JTokenType.Boolean && !(bool)data["Apply"]!)
                    continue;
                ulong id;
                try
                {
                    id = idToken.Value<ulong>();
                }
                catch
                {
                    continue;
                }

                if (id == 0 || id > uint.MaxValue)
                    continue;
                var name = glasses.GetRowOrDefault((uint)id)?.Name.ExtractText() ?? string.Empty;
                if (name.Length > 0 && !names.Contains(name))
                    names.Add(name);
            }
        }

        return names;
    }
}
