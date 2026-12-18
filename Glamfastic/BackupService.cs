using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Glamfastic.Camera;
using Newtonsoft.Json;

namespace Glamfastic;

/// <summary>
/// Export/Import: puts everything (entries from both tabs, rules, settings, pictures and the Glamourer designs
/// they use) into one .zip file, and reads it back on another PC. Penumbra collections, Customize+ profiles and
/// Moodles can't be packed – on import they are found again by name. Whatever is missing shows the warning sign.
/// </summary>
public sealed class BackupService
{
    private const string DataEntry = "glamfastic.json";
    private const string PhotoFolder = "photos/";
    private const long MaxPhotoBytes = 25 * 1024 * 1024;
    private const long MaxDataBytes = 50 * 1024 * 1024;
    private static readonly string[] PhotoExtensions = { ".png", ".jpg", ".jpeg" };

    private readonly Plugin plugin;

    public BackupService(Plugin plugin) => this.plugin = plugin;

    private sealed class Package
    {
        public int Version { get; set; } = 1;
        public Configuration Config { get; set; } = new();
        public List<DesignData> Designs { get; set; } = new();
    }

    private sealed class DesignData
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Data { get; set; } = string.Empty;
    }

    private static IEnumerable<Outfit> AllEntries(Configuration c) => c.Outfits.Concat(c.GlamourOutfits);

    /// <summary>Writes everything to a zip file. Returns a message for the user.</summary>
    public (bool Ok, string Message) Export(string path)
    {
        try
        {
            var cfg = Plugin.Config;
            var package = new Package { Config = cfg };

            var designNames = plugin.Glamourer.Available ? plugin.Glamourer.GetDesigns() : new Dictionary<Guid, string>();
            var missingDesigns = 0;
            foreach (var id in AllEntries(cfg).SelectMany(o => o.CollectionDesigns.Keys.Select(k => (Guid?)k).Append(o.DesignId)).OfType<Guid>().Distinct())
            {
                var data = plugin.Glamourer.Available ? plugin.Glamourer.GetDesignBase64(id) : null;
                if (data == null)
                {
                    missingDesigns++;
                    continue;
                }

                package.Designs.Add(new DesignData
                {
                    Id = id,
                    Name = designNames.TryGetValue(id, out var n) ? n : AllEntries(cfg).Select(o => o.DesignId == id ? o.DesignName : o.CollectionDesigns.GetValueOrDefault(id)).FirstOrDefault(x => !string.IsNullOrEmpty(x)) ?? "Design",
                    Data = data,
                });
            }

            var tmp = path + ".tmp";
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry(DataEntry);
                using (var writer = new StreamWriter(entry.Open()))
                    writer.Write(JsonConvert.SerializeObject(package, Formatting.Indented));

                var photos = 0;
                foreach (var file in AllEntries(cfg).SelectMany(CameraService.AllImages).Distinct())
                {
                    var source = CameraService.PhotoPath(file);
                    if (source == null || !File.Exists(source))
                        continue;
                    zip.CreateEntryFromFile(source, PhotoFolder + Path.GetFileName(file), CompressionLevel.Fastest);
                    photos++;
                }
            }

            File.Move(tmp, path, true);
            var message = $"Exported {cfg.Outfits.Count + cfg.GlamourOutfits.Count} entries, {cfg.Rules.Count} rules and {package.Designs.Count} Glamourer designs.";
            if (missingDesigns > 0)
                message += $" {missingDesigns} design(s) couldn't be read from Glamourer.";
            return (true, message);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Export failed.");
            return (false, "Export didn't work. Is the folder writable?");
        }
    }

    /// <summary>
    /// Reads a zip made by Export. Entries and rules with the same id are replaced, everything else is added,
    /// settings are taken over. Your current setup is saved as a backup first.
    /// </summary>
    public (bool Ok, string Message) Import(string path)
    {
        Package? package;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var dataEntry = zip.GetEntry(DataEntry);
            if (dataEntry == null || dataEntry.Length > MaxDataBytes)
                return (false, "That's not a Glamfastic export file.");
            using (var reader = new StreamReader(dataEntry.Open()))
                package = JsonConvert.DeserializeObject<Package>(reader.ReadToEnd());
            if (package?.Config == null)
                return (false, "That's not a Glamfastic export file.");

            // Safety net: keep a copy of the current setup.
            Export(Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "backup-before-import.zip"));

            // Pictures: only plain file names with picture extensions, never outside the photo folder.
            foreach (var entry in zip.Entries)
            {
                if (!entry.FullName.StartsWith(PhotoFolder, StringComparison.Ordinal) || entry.Length > MaxPhotoBytes)
                    continue;
                var name = Path.GetFileName(entry.FullName);
                if (string.IsNullOrEmpty(name) || !PhotoExtensions.Contains(Path.GetExtension(name).ToLowerInvariant()))
                    continue;
                entry.ExtractToFile(Path.Combine(Plugin.PhotoDirectory, name), true);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Import failed.");
            return (false, "Couldn't read that file.");
        }

        var imported = package.Config;
        imported.Outfits ??= new();
        imported.GlamourOutfits ??= new();
        imported.Rules ??= new();
        foreach (var o in AllEntries(imported))
        {
            o.Tags ??= new();
            o.ExtraImages ??= new();
            o.PhotoViews ??= new();
            o.CollectionDesigns ??= new();
            o.ImageFile = string.IsNullOrEmpty(o.ImageFile) ? null : Path.GetFileName(o.ImageFile);
            o.ExtraImages = o.ExtraImages.Where(f => !string.IsNullOrEmpty(f)).Select(Path.GetFileName).OfType<string>().ToList();
        }

        if (imported.Version < 5)
            Plugin.MigrateCategories(imported);
        imported.Version = Math.Max(imported.Version, Plugin.Config.Version);

        var notes = new List<string>();
        var designsAdded = RelinkDesigns(imported, package.Designs ?? new());
        if (designsAdded > 0)
            notes.Add($"{designsAdded} Glamourer design(s) added");
        var relinked = RelinkByName(imported);
        if (relinked > 0)
            notes.Add($"{relinked} link(s) found again by name");

        // Keep entries and rules that only exist on this PC.
        var current = Plugin.Config;
        Merge(imported.Outfits, current.Outfits, o => o.Id);
        Merge(imported.GlamourOutfits, current.GlamourOutfits, o => o.Id);
        Merge(imported.Rules, current.Rules, r => r.Id);

        Plugin.ReplaceConfig(imported);
        var message = $"Imported {imported.Outfits.Count + imported.GlamourOutfits.Count} entries and {imported.Rules.Count} rules.";
        if (notes.Count > 0)
            message += " " + string.Join(", ", notes) + ".";
        return (true, message);
    }

    private static void Merge<T>(List<T> target, List<T> local, Func<T, Guid> id)
    {
        var known = target.Select(id).ToHashSet();
        target.AddRange(local.Where(x => !known.Contains(id(x))));
    }

    /// <summary>Uses existing designs (same id or same name), otherwise creates them in Glamourer.</summary>
    private int RelinkDesigns(Configuration imported, List<DesignData> designs)
    {
        if (!plugin.Glamourer.Available)
            return 0;
        var existing = plugin.Glamourer.GetDesigns();
        var map = new Dictionary<Guid, Guid>();
        var added = 0;
        foreach (var design in designs)
        {
            if (existing.ContainsKey(design.Id))
                continue;
            var byName = existing.FirstOrDefault(kv => string.Equals(kv.Value, design.Name, StringComparison.OrdinalIgnoreCase));
            if (byName.Value != null)
            {
                map[design.Id] = byName.Key;
                continue;
            }

            if (design.Data.Length > 0 && plugin.Glamourer.AddDesign(design.Data, design.Name) is { } newId)
            {
                map[design.Id] = newId;
                added++;
            }
        }

        foreach (var o in AllEntries(imported))
        {
            if (o.DesignId is { } id && map.TryGetValue(id, out var newDesign))
                o.DesignId = newDesign;
            var relinked = new Dictionary<Guid, string>();
            foreach (var (key, name) in o.CollectionDesigns ?? new())
                relinked[map.TryGetValue(key, out var mapped) ? mapped : key] = name;
            o.CollectionDesigns = relinked;
        }

        return added;
    }

    /// <summary>Collections, Customize+ profiles, Moodles and mods that don't exist with the same id are looked up by name.</summary>
    private int RelinkByName(Configuration imported)
    {
        var count = 0;
        var collections = plugin.Penumbra.Available ? plugin.Penumbra.GetCollections() : new();
        var mods = plugin.Penumbra.Available ? plugin.PenumbraMods.GetMods() : new();
        var profiles = plugin.CustomizePlus.Available
            ? plugin.CustomizePlus.GetProfiles().GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First().Name)
            : new();
        var moodles = plugin.Moodles.Available
            ? plugin.Moodles.GetEntries().GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First().Name)
            : new();

        foreach (var o in AllEntries(imported))
        {
            if (Relink(o.CollectionId, o.CollectionName, collections) is { } c)
            {
                o.CollectionId = c;
                count++;
            }

            if (Relink(o.ProfileId, o.ProfileName, profiles) is { } p)
            {
                o.ProfileId = p;
                count++;
            }

            if (Relink(o.MoodleId, o.MoodleName, moodles) is { } m)
            {
                o.MoodleId = m;
                count++;
            }

            o.Mods ??= new();
            foreach (var mod in o.Mods)
            {
                if (mods.Count == 0 || mods.ContainsKey(mod.Directory))
                    continue;
                var match = mods.FirstOrDefault(kv => string.Equals(kv.Value, mod.Name, StringComparison.OrdinalIgnoreCase));
                if (match.Key != null)
                {
                    mod.Directory = match.Key;
                    count++;
                }
            }
        }

        return count;
    }

    private static Guid? Relink(Guid? id, string name, Dictionary<Guid, string> available)
    {
        if (id == null || available.Count == 0 || available.ContainsKey(id.Value) || string.IsNullOrEmpty(name))
            return null;
        var match = available.FirstOrDefault(kv => string.Equals(kv.Value, name, StringComparison.OrdinalIgnoreCase));
        return match.Value != null ? match.Key : null;
    }
}
