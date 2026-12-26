using System;
using System.Collections.Generic;
using System.Linq;
using Glamfastic.Ipc;

namespace Glamfastic;

public readonly record struct ApplyResult(bool Success, string Message);

/// <summary>Applies outfits: Penumbra collection first, then the Glamourer design.</summary>
public sealed class OutfitService
{
    /// <summary>Object table index of the GPose actor.</summary>
    private const int GPoseActorIndex = 201;

    private readonly Plugin plugin;
    private readonly Random random = new();
    private Guid? lastApplied;
    private bool titleSetByUs;
    private bool heelsSetByUs;
    private string? appliedTitleJson;
    private string? appliedHeels;
    private Snapshot? undo;

    /// <summary>Name of the last thing applied (shown in the server info bar).</summary>
    public string? CurrentName { get; private set; }

    public bool CanUndo => undo != null;
    public string? UndoName => undo?.Name;

    /// <summary>What your character looked like before the last apply.</summary>
    private sealed class Snapshot
    {
        public string? Name;
        public Newtonsoft.Json.Linq.JObject? Glamour;
        public bool Full;
        public Guid? Collection;
        public bool CPlusCaptured;
        public Guid? CPlusProfile;
        public bool TitleCaptured;
        public string? TitleJson;
        public bool HeelsCaptured;
        public string? Heels;
        public Guid? MoodleToRemove;
        public List<ModLink> Mods = new();
        public List<string> TurnedOff = new();
    }

    /// <summary>Mods Glamfastic switched on for the last outfit.</summary>
    private List<ModLink> appliedMods = new();

    /// <summary>Collection mods that change the same things as the last outfit's mods.</summary>
    public List<(string Directory, string Name, string What)> Conflicts { get; private set; } = new();

    /// <summary>Collection mods switched off for the current outfit.</summary>
    private List<string> turnedOff = new();

    public bool ConflictsTurnedOff => Conflicts.Count > 0 && Conflicts.All(c => turnedOff.Contains(c.Directory));

    /// <summary>Switches the conflicting collection mods off (or on again) while the outfit is worn.</summary>
    public void SetConflictsOff(bool off)
    {
        if (!plugin.Penumbra.Available)
            return;
        turnedOff = off ? Conflicts.Select(c => c.Directory).ToList() : new();
        plugin.PenumbraMods.Apply(appliedMods, turnedOff);
        if (!Plugin.ClientState.IsGPosing)
            plugin.Penumbra.RedrawPlayer();
    }

    public void DismissConflicts() => Conflicts = new();

    /// <summary>Glamfastic has mods switched on for the current outfit.</summary>
    public bool ModsActive => appliedMods.Count > 0 || turnedOff.Count > 0;

    /// <summary>
    /// Switches the outfit's mods off again (and the collection mods that were switched off come back).
    /// Your collection is exactly as before, and you can change those mods in Penumbra again.
    /// </summary>
    public void TurnModsOff()
    {
        if (!plugin.Penumbra.Available)
            return;
        plugin.PenumbraMods.ClearAll();
        appliedMods = new();
        turnedOff = new();
        Conflicts = new();
        if (!Plugin.ClientState.IsGPosing)
            plugin.Penumbra.RedrawPlayer();
    }

    /// <summary>
    /// Switches the outfit's mods on in whatever collection is active (and the previous outfit's off).
    /// Returns true if something changed, so the character needs a redraw.
    /// </summary>
    private bool ApplyMods(IReadOnlyList<ModLink> mods, List<string> done, List<string> errors)
    {
        if (mods.Count == 0 && appliedMods.Count == 0)
            return false;
        if (!plugin.Penumbra.Available)
        {
            if (mods.Count > 0)
                errors.Add("Penumbra is not loaded, so the mods couldn't be switched on.");
            return false;
        }

        var mode = Plugin.Config.ModConflicts;
        Conflicts = mode == ConflictMode.Ignore ? new() : plugin.PenumbraMods.FindConflicts(mods);
        turnedOff = mode == ConflictMode.TurnOff ? Conflicts.Select(c => c.Directory).ToList() : new();
        errors.AddRange(plugin.PenumbraMods.Apply(mods, turnedOff));
        appliedMods = mods.ToList();
        if (Conflicts.Count > 0)
        {
            var names = string.Join(", ", Conflicts.Select(c => c.Name));
            if (mode == ConflictMode.TurnOff)
                Plugin.ChatGui.Print($"[Glamfastic] Switched off while you wear this (same items): {names}");
            else
                Plugin.ChatGui.PrintError($"[Glamfastic] These mods in your collection change the same things and may get in the way: {names}. Use \"Turn them off\" in the Glamfastic window.");
        }

        if (mods.Count > 0)
            done.Add(mods.Count == 1 ? "1 mod" : $"{mods.Count} mods");
        return true;
    }

    public OutfitService(Plugin plugin) => this.plugin = plugin;

    /// <summary>Gives heels control back to Simple Heels (when Glamfastic is turned off).</summary>
    public void ReleaseHeels()
    {
        if (heelsSetByUs && plugin.Heels.Available)
            plugin.Heels.Clear();
        heelsSetByUs = false;
    }

    public ApplyResult Apply(Outfit outfit) => Apply(outfit, false);

    private ApplyResult Apply(Outfit outfit, bool clothesOnly, Guid? baseDesignId = null, string baseDesignName = "")
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return new ApplyResult(false, "You're not logged in with a character.");

        if (outfit.CollectionId == null && outfit.DesignId == null && outfit.ProfileId == null && !outfit.ProfileOff
            && outfit.Title.Length == 0 && outfit.HeelsData == null && outfit.MoodleId == null && outfit.Mods.Count == 0)
            return new ApplyResult(false, $"\"{outfit.Name}\" doesn't have anything set up yet.");

        var snapshot = TakeSnapshot(full: true, outfit.MoodleId);
        var errors = new List<string>();
        var done = new List<string>();
        var redraw = false;

        if (outfit.CollectionId is { } collectionId)
        {
            if (!plugin.Penumbra.Available)
            {
                errors.Add("Penumbra is not loaded.");
            }
            else
            {
                var error = plugin.Penumbra.SetCollection(collectionId, Plugin.Config.CollectionTarget, Plugin.Config.SelectInPenumbraWindow);
                if (error != null)
                {
                    errors.Add(error);
                }
                else
                {
                    done.Add($"Collection \"{outfit.CollectionName}\"");
                    // Penumbra doesn't always redraw on its own – redraw to be safe.
                    redraw |= Plugin.Config.RedrawAfterCollectionChange;
                }
            }
        }

        // Single mods go into whatever collection is active now (after switching it).
        redraw |= ApplyMods(outfit.Mods, done, errors);
        if (redraw && !Plugin.ClientState.IsGPosing)
            plugin.Penumbra.RedrawPlayer();

        if (outfit.DesignId is { } designId)
        {
            if (!plugin.Glamourer.Available)
            {
                errors.Add("Glamourer is not loaded.");
            }
            else
            {
                // Collection + outfit: first the collection's own design (your character's look),
                // then the outfit's clothes on top.
                if (baseDesignId is { } baseId && baseId != designId)
                {
                    if (plugin.Glamourer.ApplyDesign(baseId, 0, false) is { } baseError)
                    {
                        errors.Add(baseError);
                    }
                    else
                    {
                        done.Add($"Look \"{baseDesignName}\"");
                        if (Plugin.ClientState.IsGPosing && Plugin.ObjectTable[GPoseActorIndex] != null)
                            plugin.Glamourer.ApplyDesign(baseId, GPoseActorIndex, false);
                    }
                }

                var error = plugin.Glamourer.ApplyDesign(designId, 0, clothesOnly);
                if (error != null)
                {
                    errors.Add(error);
                }
                else
                {
                    done.Add($"Design \"{outfit.DesignName}\"");
                    // GPose has its own copy of the character – give it the design too.
                    if (Plugin.ClientState.IsGPosing && Plugin.ObjectTable[GPoseActorIndex] != null)
                        plugin.Glamourer.ApplyDesign(designId, GPoseActorIndex, clothesOnly);
                }
            }
        }

        if (outfit.ProfileId != null || outfit.ProfileOff)
        {
            if (!plugin.CustomizePlus.Available)
            {
                errors.Add("Customize+ is not loaded.");
            }
            else
            {
                var player = Plugin.ObjectTable.LocalPlayer!;
                var name = player.Name.TextValue;
                var world = (ushort)player.HomeWorld.RowId;
                var error = outfit.ProfileId is { } profileId
                    ? plugin.CustomizePlus.ApplyProfile(profileId, name, world)
                    : plugin.CustomizePlus.TurnOff(name, world);
                if (error != null)
                    errors.Add(error);
                else
                    done.Add(outfit.ProfileId != null ? $"Customize+ \"{outfit.ProfileName}\"" : "Customize+ off");
            }
        }

        ApplyExtras(outfit, done, errors);
        lastApplied = outfit.Id;
        if (done.Count > 0)
        {
            undo = snapshot;
            CurrentName = outfit.Name;
        }

        if (errors.Count > 0)
        {
            var prefix = done.Count > 0 ? $"Partly applied ({string.Join(", ", done)}). " : string.Empty;
            return new ApplyResult(false, prefix + string.Join(" ", errors));
        }

        return new ApplyResult(true, $"Applied \"{outfit.Name}\": {string.Join(" + ", done)}.");
    }

    /// <summary>Honorific title, Simple Heels and Moodles.</summary>
    private void ApplyExtras(Outfit outfit, List<string> done, List<string> errors)
    {
        var player = Plugin.ObjectTable.LocalPlayer!;

        // Honorific
        if (outfit.Title.Length > 0)
        {
            if (!plugin.Honorific.Available)
            {
                errors.Add("Honorific is not loaded.");
            }
            else if (plugin.Honorific.SetTitle(outfit) is { } error)
            {
                errors.Add(error);
            }
            else
            {
                titleSetByUs = true;
                appliedTitleJson = HonorificIpc.BuildJson(outfit);
                done.Add($"title \"{outfit.Title}\"");
            }
        }
        else if (titleSetByUs && plugin.Honorific.Available)
        {
            // The previous outfit had a title, this one doesn't – go back to your normal title.
            plugin.Honorific.ClearTitle();
            titleSetByUs = false;
        }

        // Simple Heels: Glamfastic doesn't set heels anymore. Simple Heels already picks the right heels for your
        // shoes on its own, and setting them from another plugin locks Simple Heels' own settings for your character.
        if (heelsSetByUs && plugin.Heels.Available)
        {
            plugin.Heels.Clear();
            heelsSetByUs = false;
        }

        // Moodles
        if (plugin.Moodles.Available)
        {
            var others = Plugin.Config.Outfits
                .Where(o => o.MoodleId != null && o.MoodleId != outfit.MoodleId)
                .Select(o => o.MoodleId!.Value)
                .ToList();
            if (outfit.MoodleId is { } moodleId)
            {
                if (plugin.Moodles.Apply(moodleId, others, player.Address) is { } error)
                    errors.Add(error);
                else
                    done.Add($"Moodles \"{outfit.MoodleName}\"");
            }
            else if (others.Count > 0)
            {
                plugin.Moodles.RemoveOutfitMoodles(others, player.Address);
            }
        }
        else if (outfit.MoodleId != null)
        {
            errors.Add("Moodles is not loaded.");
        }
    }

    /// <summary>
    /// "Save current look": builds a new entry from what you're wearing right now. The Glamourer look is saved
    /// as a new Glamourer design (named like the entry). For the Collections tab it also takes the active
    /// collection, Customize+ profile, Honorific title and Simple Heels setup.
    /// </summary>
    public (Outfit? Outfit, string Message) CaptureCurrentLook(bool designOnly, string name)
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return (null, "You're not logged in with a character.");

        var outfit = new Outfit { Name = name };
        var got = new List<string>();
        var missing = new List<string>();

        if (plugin.Glamourer.Available && plugin.Glamourer.GetStateBase64(0) is { } state
            && plugin.Glamourer.AddDesign(state, name) is { } designId)
        {
            outfit.DesignId = designId;
            outfit.DesignName = name;
            got.Add("outfit (new Glamourer design)");
        }
        else
        {
            missing.Add("Glamourer");
        }

        if (!designOnly)
        {
            if (plugin.Penumbra.Available && plugin.Penumbra.GetCurrentCollection() is { } collection)
            {
                outfit.CollectionId = collection.Id;
                outfit.CollectionName = collection.Name;
                got.Add("collection");
            }

            if (plugin.CustomizePlus.Available && plugin.CustomizePlus.GetActiveProfile() is { } profileId)
            {
                outfit.ProfileId = profileId;
                outfit.ProfileName = plugin.CustomizePlus.GetProfiles().FirstOrDefault(p => p.Id == profileId)?.Name ?? string.Empty;
                got.Add("Customize+");
            }

            if (plugin.Honorific.Available && plugin.Honorific.GetCurrentTitleJson() is { } titleJson)
            {
                try
                {
                    var data = Newtonsoft.Json.Linq.JObject.Parse(titleJson);
                    var title = (string?)data["Title"] ?? string.Empty;
                    if (title.Length > 0)
                    {
                        outfit.Title = title;
                        outfit.TitleIsPrefix = (bool?)data["IsPrefix"] ?? false;
                        outfit.TitleJson = titleJson;
                        got.Add("title");
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.Debug(ex, "Honorific: unexpected title data.");
                }
            }

        }


        if (got.Count == 0)
            return (null, "Couldn't read anything from your character. Are Glamourer/Penumbra loaded?");

        var message = $"Saved your current look: {string.Join(", ", got)}.";
        if (missing.Count > 0)
            message += $" Not saved: {string.Join(", ", missing)}.";
        return (outfit, message);
    }

    /// <summary>Picks a random outfit, optionally only ones with a tag, and tries not to repeat the last one.</summary>
    public Outfit? PickRandom(string? category)
    {
        var pool = Plugin.Config.Outfits
            .Where(o => string.IsNullOrWhiteSpace(category) || o.HasTag(category.Trim()))
            .ToList();
        if (pool.Count == 0)
            return null;
        if (pool.Count > 1)
            pool.RemoveAll(o => o.Id == lastApplied);
        return pool[random.Next(pool.Count)];
    }

    /// <summary>
    /// Puts on a Collections entry, but with one of its linked outfits instead of its own design.
    /// Mods of both are used.
    /// </summary>
    public ApplyResult ApplyWithCollection(Outfit collectionEntry, Outfit outfit)
    {
        var combined = collectionEntry.ShallowCopy();
        combined.Name = $"{collectionEntry.Name} · {outfit.Name}";
        combined.DesignId = outfit.DesignId ?? collectionEntry.DesignId;
        combined.DesignName = outfit.DesignId != null ? outfit.DesignName : collectionEntry.DesignName;
        combined.Mods = collectionEntry.Mods.Concat(outfit.Mods.Where(m => collectionEntry.Mods.All(c => c.Directory != m.Directory))).ToList();
        // The collection's own design brings your character's look, the outfit only brings its clothes.
        return Apply(combined, Plugin.Config.OutfitsClothesOnly, collectionEntry.DesignId, collectionEntry.DesignName);
    }

    /// <summary>
    /// The first time an outfit is worn (or after its design changed), the clear mods are found and added
    /// on their own: mods linked in the Glamourer design and the one mod that changes a piece of clothing.
    /// </summary>
    public void AutoDetectMods(Outfit outfit)
    {
        // Collection entries switch the whole collection anyway; only outfits look for their mods on their own.
        if (Plugin.Config.Outfits.Contains(outfit))
            return;
        if (outfit.ModsDetected || outfit.DesignId == null || !plugin.Penumbra.Available || !plugin.Glamourer.Available)
            return;
        try
        {
            foreach (var c in plugin.ModDetector.Detect(outfit).Where(c => c.Preselect))
                outfit.Mods.Add(plugin.ModDetector.ToLink(c));
            outfit.ModsDetected = true;
            Plugin.Config.Save();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Could not find mods automatically.");
        }
    }

    /// <summary>
    /// Overwrites the entry's Glamourer design with what you're wearing right now.
    /// The entry keeps its name, photo, links and rules.
    /// </summary>
    public ApplyResult OverwriteDesign(Outfit outfit, bool clothesOnly)
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return new ApplyResult(false, "You're not logged in with a character.");
        if (!plugin.Glamourer.Available)
            return new ApplyResult(false, "Glamourer is not loaded.");
        if (outfit.DesignId is not { } oldId)
            return new ApplyResult(false, $"\"{outfit.Name}\" doesn't have a design to overwrite.");
        if (plugin.Glamourer.GetStateBase64(0) is not { } state)
            return new ApplyResult(false, "Couldn't read your current look from Glamourer.");

        var (result, error) = plugin.Glamourer.UpdateDesign(oldId, state, clothesOnly);
        if (result == Ipc.GlamourerIpc.UpdateResult.Done)
            return new ApplyResult(true, $"Saved your current look into \"{outfit.DesignName}\".");
        if (result == Ipc.GlamourerIpc.UpdateResult.Failed)
            return new ApplyResult(false, error ?? "Couldn't overwrite the design.");

        // Older Glamourer: save the look as a design with the same name and swap it in everywhere.
        var name = outfit.DesignName.Length > 0 ? outfit.DesignName : outfit.Name;
        if (plugin.Glamourer.AddDesign(state, name) is not { } newId)
            return new ApplyResult(false, "Glamourer couldn't save your current look.");

        var cfg = Plugin.Config;
        foreach (var entry in cfg.Outfits.Concat(cfg.GlamourOutfits))
        {
            if (entry.DesignId == oldId)
            {
                entry.DesignId = newId;
                entry.ModsDetected = false;
            }

            if (entry.CollectionDesigns.Remove(oldId, out var designName))
                entry.CollectionDesigns[newId] = designName;
        }

        foreach (var rule in cfg.Rules.Where(r => r.DesignId == oldId))
            rule.DesignId = newId;
        cfg.Save();
        plugin.Glamourer.DeleteDesign(oldId);
        return new ApplyResult(true, $"Saved your current look into \"{name}\".");
    }

    /// <summary>Only switches to the Penumbra collection of an entry, nothing else.</summary>
    public ApplyResult ActivateCollection(Outfit entry)
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return new ApplyResult(false, "You're not logged in with a character.");
        if (entry.CollectionId is not { } collectionId)
            return new ApplyResult(false, $"\"{entry.Name}\" doesn't have a Penumbra collection set.");
        if (!plugin.Penumbra.Available)
            return new ApplyResult(false, "Penumbra is not loaded.");
        if (plugin.Penumbra.SetCollection(collectionId, Plugin.Config.CollectionTarget, Plugin.Config.SelectInPenumbraWindow) is { } error)
            return new ApplyResult(false, error);
        if (Plugin.Config.RedrawAfterCollectionChange && !Plugin.ClientState.IsGPosing)
            plugin.Penumbra.RedrawPlayer();
        return new ApplyResult(true, $"Switched to collection \"{entry.CollectionName}\".");
    }

    /// <summary>"Outfits" tab: only puts the Glamourer design on, nothing else gets touched.</summary>
    public ApplyResult ApplyDesignOnly(Outfit outfit, bool? clothesOnlyOverride = null)
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return new ApplyResult(false, "You're not logged in with a character.");
        if (outfit.DesignId is not { } designId)
            return new ApplyResult(false, $"\"{outfit.Name}\" doesn't have a design set yet.");
        if (!plugin.Glamourer.Available)
            return new ApplyResult(false, "Glamourer is not loaded.");

        var snapshot = TakeSnapshot(full: false, null);
        var modDone = new List<string>();
        var modErrors = new List<string>();
        if (ApplyMods(outfit.Mods, modDone, modErrors) && !Plugin.ClientState.IsGPosing)
            plugin.Penumbra.RedrawPlayer();
        var clothesOnly = clothesOnlyOverride ?? Plugin.Config.OutfitsClothesOnly;
        if (plugin.Glamourer.ApplyDesign(designId, 0, clothesOnly) is { } error)
            return new ApplyResult(false, error);
        undo = snapshot;
        CurrentName = outfit.Name;
        if (Plugin.ClientState.IsGPosing && Plugin.ObjectTable[GPoseActorIndex] != null)
            plugin.Glamourer.ApplyDesign(designId, GPoseActorIndex, clothesOnly);

        lastOutfit = outfit.Id;
        if (modErrors.Count > 0)
            return new ApplyResult(false, $"Applied \"{outfit.Name}\", but: {string.Join(" ", modErrors)}");
        return new ApplyResult(true, $"Applied \"{outfit.Name}\".");
    }

    private Guid? lastOutfit;

    /// <summary>Random entry from the "Outfits" tab, not the same as last time if possible.</summary>
    public Outfit? PickRandomOutfit()
    {
        var pool = Plugin.Config.GlamourOutfits.Where(o => o.DesignId != null).ToList();
        if (pool.Count == 0)
            return null;
        if (pool.Count > 1)
            pool.RemoveAll(o => o.Id == lastOutfit);
        return pool[random.Next(pool.Count)];
    }

    private Snapshot TakeSnapshot(bool full, Guid? moodleToRemove)
    {
        var snap = new Snapshot { Name = CurrentName, Full = full, MoodleToRemove = moodleToRemove, Mods = appliedMods.ToList(), TurnedOff = turnedOff.ToList() };
        if (plugin.Glamourer.Available)
            snap.Glamour = plugin.Glamourer.GetState(0);
        if (!full)
            return snap;

        if (plugin.Penumbra.Available)
            snap.Collection = plugin.Penumbra.GetCurrentCollection()?.Id;
        if (plugin.CustomizePlus.Available)
        {
            snap.CPlusCaptured = true;
            snap.CPlusProfile = plugin.CustomizePlus.GetActiveProfile();
        }

        snap.TitleCaptured = true;
        snap.TitleJson = titleSetByUs ? appliedTitleJson : null;
        snap.HeelsCaptured = true;
        snap.Heels = heelsSetByUs ? appliedHeels : null;
        return snap;
    }

    /// <summary>Goes back to the look from before the last apply. Pressing it again goes forward again.</summary>
    public ApplyResult Undo()
    {
        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null)
            return new ApplyResult(false, "You're not logged in with a character.");
        if (undo is not { } snap)
            return new ApplyResult(false, "There's nothing to go back to yet.");

        // Remember the current look, so "back" can be pressed again to return.
        var redo = TakeSnapshot(snap.Full, null);
        var errors = new List<string>();

        if (snap.Full && snap.Collection is { } collection && plugin.Penumbra.Available)
        {
            if (plugin.Penumbra.SetCollection(collection, Plugin.Config.CollectionTarget, Plugin.Config.SelectInPenumbraWindow) is { } error)
                errors.Add(error);
            else if (Plugin.Config.RedrawAfterCollectionChange && !Plugin.ClientState.IsGPosing)
                plugin.Penumbra.RedrawPlayer();
        }

        var modDone = new List<string>();
        if ((!snap.Mods.SequenceEqual(appliedMods) || !snap.TurnedOff.SequenceEqual(turnedOff)) && plugin.Penumbra.Available)
        {
            errors.AddRange(plugin.PenumbraMods.Apply(snap.Mods, snap.TurnedOff));
            appliedMods = snap.Mods.ToList();
            turnedOff = snap.TurnedOff.ToList();
            Conflicts = new();
            if (!Plugin.ClientState.IsGPosing)
                plugin.Penumbra.RedrawPlayer();
        }

        if (snap.Glamour != null && plugin.Glamourer.Available && plugin.Glamourer.ApplyState(snap.Glamour, 0) is { } glamourError)
            errors.Add(glamourError);

        if (snap.Full)
        {
            var name = player.Name.TextValue;
            var world = (ushort)player.HomeWorld.RowId;
            if (snap.CPlusCaptured && plugin.CustomizePlus.Available)
            {
                var error = snap.CPlusProfile is { } profile
                    ? plugin.CustomizePlus.ApplyProfile(profile, name, world)
                    : plugin.CustomizePlus.TurnOff(name, world);
                if (error != null)
                    errors.Add(error);
            }

            if (snap.TitleCaptured && plugin.Honorific.Available)
            {
                if (snap.TitleJson != null)
                {
                    plugin.Honorific.SetTitleJson(snap.TitleJson);
                    titleSetByUs = true;
                    appliedTitleJson = snap.TitleJson;
                }
                else if (titleSetByUs)
                {
                    plugin.Honorific.ClearTitle();
                    titleSetByUs = false;
                }
            }

            if (snap.HeelsCaptured && plugin.Heels.Available)
            {
                if (heelsSetByUs)
                {
                    plugin.Heels.Clear();
                    heelsSetByUs = false;
                }
            }

            if (snap.MoodleToRemove is { } moodle && plugin.Moodles.Available)
                plugin.Moodles.Remove(moodle, player.Address);
        }

        undo = redo;
        CurrentName = snap.Name;
        return errors.Count == 0
            ? new ApplyResult(true, "Back to your previous look.")
            : new ApplyResult(false, "Partly went back. " + string.Join(" ", errors));
    }
}
