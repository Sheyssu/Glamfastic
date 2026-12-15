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

    public OutfitService(Plugin plugin) => this.plugin = plugin;

    public ApplyResult Apply(Outfit outfit)
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return new ApplyResult(false, "You're not logged in with a character.");

        if (outfit.CollectionId == null && outfit.DesignId == null && outfit.ProfileId == null)
            return new ApplyResult(false, $"\"{outfit.Name}\" doesn't have a collection, design or Customize+ profile set.");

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

        if (outfit.ProfileId is { } profileId)
        {
            if (!plugin.CustomizePlus.Available)
            {
                errors.Add("Customize+ is not loaded.");
            }
            else
            {
                var player = Plugin.ObjectTable.LocalPlayer!;
                var otherProfiles = Plugin.Config.Outfits
                    .Where(o => o.ProfileId != null && o.ProfileId != profileId)
                    .Select(o => o.ProfileId!.Value);
                var error = plugin.CustomizePlus.ApplyProfile(
                    profileId, otherProfiles, player.Name.TextValue, (ushort)player.HomeWorld.RowId);
                if (error != null)
                    errors.Add(error);
                else
                    done.Add($"Customize+ \"{outfit.ProfileName}\"");
            }
        }

        if (errors.Count > 0)
        {
            var prefix = done.Count > 0 ? $"Partly applied ({string.Join(", ", done)}). " : string.Empty;
            return new ApplyResult(false, prefix + string.Join(" ", errors));
        }

        return new ApplyResult(true, $"Applied \"{outfit.Name}\": {string.Join(" + ", done)}.");
    }
}
