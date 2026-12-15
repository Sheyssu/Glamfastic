using System;
using System.Collections.Generic;
using System.Linq;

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

    public OutfitService(Plugin plugin) => this.plugin = plugin;

    public ApplyResult Apply(Outfit outfit)
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return new ApplyResult(false, "You're not logged in with a character.");

        if (outfit.CollectionId == null && outfit.DesignId == null && outfit.ProfileId == null && !outfit.ProfileOff
            && outfit.Title.Length == 0 && outfit.HeelsData == null && outfit.MoodleId == null)
            return new ApplyResult(false, $"\"{outfit.Name}\" doesn't have anything set up yet.");

        var errors = new List<string>();
        var done = new List<string>();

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
                    if (Plugin.Config.RedrawAfterCollectionChange && !Plugin.ClientState.IsGPosing)
                        plugin.Penumbra.RedrawPlayer();
                }
            }
        }

        if (outfit.DesignId is { } designId)
        {
            if (!plugin.Glamourer.Available)
            {
                errors.Add("Glamourer is not loaded.");
            }
            else
            {
                var error = plugin.Glamourer.ApplyDesign(designId, 0);
                if (error != null)
                {
                    errors.Add(error);
                }
                else
                {
                    done.Add($"Design \"{outfit.DesignName}\"");
                    // GPose has its own copy of the character – give it the design too.
                    if (Plugin.ClientState.IsGPosing && Plugin.ObjectTable[GPoseActorIndex] != null)
                        plugin.Glamourer.ApplyDesign(designId, GPoseActorIndex);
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
                done.Add($"title \"{outfit.Title}\"");
            }
        }
        else if (titleSetByUs && plugin.Honorific.Available)
        {
            // The previous outfit had a title, this one doesn't – go back to your normal title.
            plugin.Honorific.ClearTitle();
            titleSetByUs = false;
        }

        // Simple Heels
        if (outfit.HeelsData != null)
        {
            if (!plugin.Heels.Available)
            {
                errors.Add("Simple Heels is not loaded.");
            }
            else if (plugin.Heels.Apply(outfit.HeelsData) is { } error)
            {
                errors.Add(error);
            }
            else
            {
                heelsSetByUs = true;
                done.Add("heels");
            }
        }
        else if (heelsSetByUs && plugin.Heels.Available)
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

    /// <summary>Picks a random outfit, optionally from one category, and tries not to repeat the last one.</summary>
    public Outfit? PickRandom(string? category)
    {
        var pool = Plugin.Config.Outfits
            .Where(o => string.IsNullOrWhiteSpace(category)
                        || string.Equals(o.Category.Trim(), category.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (pool.Count == 0)
            return null;
        if (pool.Count > 1)
            pool.RemoveAll(o => o.Id == lastApplied);
        return pool[random.Next(pool.Count)];
    }

    /// <summary>"Outfits" tab: only puts the Glamourer design on, nothing else gets touched.</summary>
    public ApplyResult ApplyDesignOnly(Outfit outfit)
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return new ApplyResult(false, "You're not logged in with a character.");
        if (outfit.DesignId is not { } designId)
            return new ApplyResult(false, $"\"{outfit.Name}\" doesn't have a design set yet.");
        if (!plugin.Glamourer.Available)
            return new ApplyResult(false, "Glamourer is not loaded.");

        if (plugin.Glamourer.ApplyDesign(designId, 0) is { } error)
            return new ApplyResult(false, error);
        if (Plugin.ClientState.IsGPosing && Plugin.ObjectTable[GPoseActorIndex] != null)
            plugin.Glamourer.ApplyDesign(designId, GPoseActorIndex);

        lastOutfit = outfit.Id;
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
}
