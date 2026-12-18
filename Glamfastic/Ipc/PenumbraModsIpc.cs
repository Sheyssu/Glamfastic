using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Penumbra.Api.Enums;
using Penumbra.Api.IpcSubscribers;

namespace Glamfastic.Ipc;

/// <summary>
/// Single mods instead of whole collections: reads Penumbra's mod list and switches mods on through
/// Penumbra's temporary mod settings. Temporary settings are never saved into a collection, so your
/// collections stay exactly as they are.
/// </summary>
public sealed class PenumbraModsIpc
{
    /// <summary>Lock key for our temporary settings, so only Glamfastic removes them.</summary>
    private const int Key = 0x47464D53; // "GFMS"
    private const string Source = "Glamfastic";
    /// <summary>Outfit mods win against everything else in the collection.</summary>
    public const int Priority = 100000;

    private readonly GetModList getModList;
    private readonly GetChangedItems getChangedItems;
    private readonly GetAvailableModSettings getAvailableModSettings;
    private readonly GetCurrentModSettings getCurrentModSettings;
    private readonly GetAllModSettings getAllModSettings;
    private readonly SetTemporaryModSettings setTemporaryModSettings;
    private readonly RemoveAllTemporaryModSettings removeAllTemporaryModSettings;
    private readonly GetCollectionForObject getCollectionForObject;
    private readonly GetCollections getCollections;

    /// <summary>Collections we put temporary settings into (to clean them up again).</summary>
    private readonly HashSet<Guid> touchedCollections = new();

    public PenumbraModsIpc(IDalamudPluginInterface pi)
    {
        getModList = new GetModList(pi);
        getChangedItems = new GetChangedItems(pi);
        getAvailableModSettings = new GetAvailableModSettings(pi);
        getCurrentModSettings = new GetCurrentModSettings(pi);
        getAllModSettings = new GetAllModSettings(pi);
        setTemporaryModSettings = new SetTemporaryModSettings(pi);
        removeAllTemporaryModSettings = new RemoveAllTemporaryModSettings(pi);
        getCollectionForObject = new GetCollectionForObject(pi);
        getCollections = new GetCollections(pi);
    }

    /// <summary>
    /// The options a mod should use: taken from a collection where you actually use the mod (switched on).
    /// Looks at the preferred collection first, then your current one, then all others.
    /// Empty if the mod isn't switched on anywhere (then Penumbra's defaults are used).
    /// </summary>
    public Dictionary<string, List<string>> FindSettings(string directory, Guid? preferred = null)
    {
        var order = new List<Guid>();
        if (preferred is { } p)
            order.Add(p);
        if (CurrentCollection() is { } c && !order.Contains(c))
            order.Add(c);
        try
        {
            order.AddRange(getCollections.Invoke().Keys.Where(k => !order.Contains(k)));
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Penumbra: could not read collections.");
        }

        foreach (var collection in order)
        {
            try
            {
                var (ec, settings) = getCurrentModSettings.Invoke(collection, directory, string.Empty, false);
                if (ec != PenumbraApiEc.Success || settings is not { } s || !s.Item1)
                    continue;
                return s.Item3.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, "Penumbra: could not read mod settings.");
            }
        }

        return new Dictionary<string, List<string>>();
    }

    /// <summary>All installed mods: directory name → display name.</summary>
    public Dictionary<string, string> GetMods()
    {
        try
        {
            return getModList.Invoke();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Penumbra: could not read mod list.");
            return new Dictionary<string, string>();
        }
    }

    /// <summary>Names of the things a mod changes (items, emotes, …), regardless of its settings.</summary>
    public IReadOnlyCollection<string> GetChangedItems(string directory)
    {
        try
        {
            var items = getChangedItems.Invoke(directory, string.Empty);
            return items?.Keys.ToList() ?? new List<string>();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Penumbra: could not read changed items.");
            return Array.Empty<string>();
        }
    }

    /// <summary>Option groups of a mod: group name → (options, multi selection?).</summary>
    public Dictionary<string, (string[] Options, bool Multi)> GetOptionGroups(string directory)
    {
        var result = new Dictionary<string, (string[], bool)>();
        try
        {
            var groups = getAvailableModSettings.Invoke(directory, string.Empty);
            if (groups == null)
                return result;
            foreach (var (group, data) in groups)
                result[group] = (data.Item1, data.Item2 is GroupType.Multi or GroupType.Combining);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Penumbra: could not read mod options.");
        }

        return result;
    }

    /// <summary>The collection that is really used for your character right now.</summary>
    public Guid? CurrentCollection()
    {
        try
        {
            var data = getCollectionForObject.Invoke(0);
            return data.ObjectValid ? data.EffectiveCollection.Id : null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Penumbra: could not read the current collection.");
            return null;
        }
    }

    /// <summary>A mod's option settings in the current collection (to start from when you add it).</summary>
    public Dictionary<string, List<string>> GetCurrentSettings(string directory)
    {
        var result = new Dictionary<string, List<string>>();
        if (CurrentCollection() is not { } collection)
            return result;
        try
        {
            var (ec, settings) = getCurrentModSettings.Invoke(collection, directory, string.Empty, false);
            if (ec == PenumbraApiEc.Success && settings != null)
            {
                foreach (var (group, options) in settings.Value.Item3)
                    result[group] = options.ToList();
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Penumbra: could not read mod settings.");
        }

        return result;
    }

    /// <summary>Directories of all mods that are switched on in the current collection.</summary>
    public HashSet<string> GetEnabledMods(Guid? inCollection = null)
        => GetEnabledPriorities(inCollection).Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mods that are on in a collection, with their priority there.</summary>
    public Dictionary<string, int> GetEnabledPriorities(Guid? inCollection = null)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if ((inCollection ?? CurrentCollection()) is not { } collection)
            return result;
        try
        {
            var (ec, all) = getAllModSettings.Invoke(collection, false, false, 0);
            if (ec == PenumbraApiEc.Success && all != null)
            {
                foreach (var (dir, setting) in all)
                {
                    if (setting.Item1)
                        result[dir] = setting.Item2;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Penumbra: could not read enabled mods.");
        }

        return result;
    }

    /// <summary>
    /// Switches the given mods on in your current collection (temporarily, with top priority).
    /// Mods from the previous outfit are taken off first. Returns error messages, if any.
    /// </summary>
    public List<string> Apply(IReadOnlyList<ModLink> mods, IReadOnlyCollection<string>? turnOff = null)
    {
        var errors = new List<string>();
        ClearAll();
        if (mods.Count == 0)
            return errors;

        if (CurrentCollection() is not { } collection)
        {
            errors.Add("Couldn't find your character's collection for the mods.");
            return errors;
        }

        touchedCollections.Add(collection);
        for (var i = 0; i < mods.Count; i++)
        {
            var mod = mods[i];
            // Higher in the outfit's list = higher priority, so the top one wins if two change the same thing.
            var priority = Priority + (mods.Count - i);
            try
            {
                // No options saved yet: use the ones from a collection where you use this mod.
                var chosen = mod.Settings.Count > 0 ? mod.Settings : FindSettings(mod.Directory, collection);
                var settings = Clean(mod.Directory, chosen);
                var ec = setTemporaryModSettings.Invoke(collection, mod.Directory, false, true, priority, settings, Source, Key);
                if (ec is PenumbraApiEc.OptionGroupMissing or PenumbraApiEc.OptionMissing)
                {
                    // The mod's options changed since they were saved: fall back to your current ones.
                    settings = Clean(mod.Directory, FindSettings(mod.Directory, collection));
                    ec = setTemporaryModSettings.Invoke(collection, mod.Directory, false, true, priority, settings, Source, Key);
                }
                if (ec is not (PenumbraApiEc.Success or PenumbraApiEc.NothingChanged))
                {
                    errors.Add(ec switch
                    {
                        PenumbraApiEc.ModMissing => $"Mod \"{mod.Name}\" isn't installed anymore.",
                        PenumbraApiEc.TemporarySettingDisallowed =>
                            $"Mod \"{mod.Name}\" is held by another plugin (probably a Glamourer mod link). Remove that link in Glamourer or here.",
                        _ => $"Mod \"{mod.Name}\": Penumbra says {ec}.",
                    });
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Penumbra: could not set temporary mod settings.");
                errors.Add($"Mod \"{mod.Name}\" couldn't be switched on.");
            }
        }

        // Mods from your collection that get in the way: switched off while you wear the outfit.
        foreach (var dir in turnOff ?? Array.Empty<string>())
        {
            try
            {
                setTemporaryModSettings.Invoke(collection, dir, false, false, 0, new Dictionary<string, IReadOnlyList<string>>(), Source, Key);
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, "Penumbra: could not switch a mod off.");
            }
        }

        return errors;
    }

    /// <summary>
    /// Mods that are on in your current collection and change the same things (items, body parts …)
    /// as the outfit's mods. Returns (directory, name, what overlaps).
    /// </summary>
    public List<(string Directory, string Name, string What)> FindConflicts(IReadOnlyList<ModLink> mods)
    {
        var result = new List<(string, string, string)>();
        if (mods.Count == 0)
            return result;
        var own = mods.Select(m => m.Directory).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ownItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mods)
            ownItems.UnionWith(GetChangedItems(m.Directory));
        if (ownItems.Count == 0)
            return result;

        var names = GetMods();
        foreach (var dir in GetEnabledMods())
        {
            if (own.Contains(dir))
                continue;
            var overlap = GetChangedItems(dir).Where(ownItems.Contains).ToList();
            if (overlap.Count == 0)
                continue;
            var what = string.Join(", ", overlap.Take(3)) + (overlap.Count > 3 ? " …" : string.Empty);
            result.Add((dir, names.TryGetValue(dir, out var n) ? n : dir, what));
        }

        return result;
    }

    /// <summary>
    /// Keeps only groups and options the mod really has (exact spelling), so one outdated option can't make
    /// Penumbra ignore all of them. Groups without a choice are left to the mod's defaults.
    /// </summary>
    private Dictionary<string, IReadOnlyList<string>> Clean(string directory, Dictionary<string, List<string>> settings)
    {
        var groups = GetOptionGroups(directory);
        var result = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var (group, chosen) in settings)
        {
            var match = groups.Keys.FirstOrDefault(g => string.Equals(g, group, StringComparison.OrdinalIgnoreCase));
            if (match == null)
                continue;
            var (options, multi) = groups[match];
            var valid = chosen
                .Select(c => options.FirstOrDefault(o => string.Equals(o, c, StringComparison.OrdinalIgnoreCase)))
                .OfType<string>()
                .Distinct()
                .ToList();
            if (valid.Count == 0 && !multi)
                continue;
            result[match] = multi ? valid : new List<string> { valid[^1] };
        }

        return result;
    }

    /// <summary>Takes off all mods Glamfastic switched on. Your collections themselves were never changed.</summary>
    public void ClearAll()
    {
        foreach (var collection in touchedCollections)
        {
            try
            {
                removeAllTemporaryModSettings.Invoke(collection, Key);
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug(ex, "Penumbra: could not remove temporary mod settings.");
            }
        }

        touchedCollections.Clear();
    }
}
