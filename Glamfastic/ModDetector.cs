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
/// 1. mods the Glamourer design already links to,
/// 2. mods that change the clothes in the design (or on your character), found through Penumbra's
///    "changed items" – if exactly one mod changes a piece, it's ticked right away,
/// 3. every other mod that is on in your current collection (hair, face, body …), not ticked.
/// </summary>
public sealed class ModDetector
{
    public const string FromDesign = "Linked in the Glamourer design";
    public const string FromItems = "Changes the clothes";
    public const string FromActive = "Other mods that are on right now (hair, body …)";

    private readonly Plugin plugin;

    public ModDetector(Plugin plugin) => this.plugin = plugin;

    public List<ModCandidate> Detect(Outfit outfit)
    {
        var result = new List<ModCandidate>();
        if (!plugin.Penumbra.Available)
            return result;

        var mods = plugin.PenumbraMods.GetMods();
        var enabled = plugin.PenumbraMods.GetEnabledMods();
        var already = outfit.Mods.Select(m => m.Directory).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        JObject? look = null;
        if (plugin.Glamourer.Available)
        {
            look = outfit.DesignId is { } designId
                ? plugin.Glamourer.GetDesignJObject(designId)
                : plugin.Glamourer.GetState(0);
        }

        // 1. Mods linked in the Glamourer design
        if (look?["Mods"] is JArray designMods)
        {
            foreach (var m in designMods.OfType<JObject>())
            {
                var dir = (string?)m["Directory"] ?? string.Empty;
                if (dir.Length == 0 || !mods.ContainsKey(dir) || already.Contains(dir) || !seen.Add(dir))
                    continue;
                if (m["Remove"]?.Type == JTokenType.Boolean && (bool)m["Remove"]!)
                    continue;
                if (m["Enabled"]?.Type == JTokenType.Boolean && !(bool)m["Enabled"]!)
                    continue;
                result.Add(new ModCandidate
                {
                    Directory = dir,
                    Name = mods[dir],
                    Group = FromDesign,
                    Reason = "linked in Glamourer",
                    Preselect = true,
                    Settings = ReadSettings(m["Settings"] as JObject),
                });
            }
        }

        // 2. Mods that change the clothes
        var items = ItemNames(look);
        if (items.Count > 0)
        {
            var byItem = items.ToDictionary(i => i, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var dir in mods.Keys)
            {
                if (already.Contains(dir) || seen.Contains(dir))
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

            foreach (var (item, dirs) in byItem.OrderBy(kv => kv.Key))
            {
                var distinct = dirs.Distinct().ToList();
                var enabledOnes = distinct.Where(enabled.Contains).ToList();
                foreach (var dir in distinct)
                {
                    if (!seen.Add(dir))
                        continue;
                    // Only one mod changes this piece (or only one of them is on right now) → tick it.
                    var preselect = distinct.Count == 1 || (enabledOnes.Count == 1 && enabledOnes[0] == dir);
                    result.Add(new ModCandidate
                    {
                        Directory = dir,
                        Name = mods[dir],
                        Group = FromItems,
                        Reason = distinct.Count == 1 ? item : $"{item} – one of {distinct.Count} mods",
                        Preselect = preselect,
                    });
                }
            }
        }

        // 3. Everything else that's on right now
        foreach (var dir in enabled.OrderBy(d => mods.TryGetValue(d, out var n) ? n : d, StringComparer.OrdinalIgnoreCase))
        {
            if (!mods.ContainsKey(dir) || already.Contains(dir) || !seen.Add(dir))
                continue;
            result.Add(new ModCandidate { Directory = dir, Name = mods[dir], Group = FromActive, Reason = "on in your collection" });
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
        // Empty = the options you use for this mod in Penumbra are looked up each time it's applied.
        Settings = c.Settings is { Count: > 0 } s ? s : new Dictionary<string, List<string>>(),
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
        foreach (var (_, slot) in equipment)
        {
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
