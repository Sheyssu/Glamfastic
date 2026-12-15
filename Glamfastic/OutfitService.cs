using System.Collections.Generic;

namespace Glamfastic;

public readonly record struct ApplyResult(bool Success, string Message);

/// <summary>Wendet Outfits an: erst Penumbra-Collection, dann Glamourer-Design.</summary>
public sealed class OutfitService
{
    /// <summary>Index des GPose-Charakters in der Objekttabelle.</summary>
    private const int GPoseActorIndex = 201;

    private readonly Plugin plugin;

    public OutfitService(Plugin plugin) => this.plugin = plugin;

    public ApplyResult Apply(Outfit outfit)
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return new ApplyResult(false, "Du bist mit keinem Charakter eingeloggt.");

        if (outfit.CollectionId == null && outfit.DesignId == null)
            return new ApplyResult(false, $"\"{outfit.Name}\" hat weder eine Collection noch ein Design hinterlegt.");

        var errors = new List<string>();
        var done = new List<string>();

        if (outfit.CollectionId is { } collectionId)
        {
            if (!plugin.Penumbra.Available)
            {
                errors.Add("Penumbra ist nicht geladen.");
            }
            else
            {
                var error = plugin.Penumbra.SetCollection(collectionId, Plugin.Config.CollectionTarget);
                if (error != null)
                {
                    errors.Add(error);
                }
                else
                {
                    done.Add($"Collection \"{outfit.CollectionName}\"");
                    // Penumbra zeichnet nicht immer selbst neu – sicherheitshalber neu zeichnen.
                    if (Plugin.Config.RedrawAfterCollectionChange && !Plugin.ClientState.IsGPosing)
                        plugin.Penumbra.RedrawPlayer();
                }
            }
        }

        if (outfit.DesignId is { } designId)
        {
            if (!plugin.Glamourer.Available)
            {
                errors.Add("Glamourer ist nicht geladen.");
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
                    // In GPose gibt es eine eigene Kopie des Charakters – die bekommt das Design auch.
                    if (Plugin.ClientState.IsGPosing && Plugin.ObjectTable[GPoseActorIndex] != null)
                        plugin.Glamourer.ApplyDesign(designId, GPoseActorIndex);
                }
            }
        }

        if (errors.Count > 0)
        {
            var prefix = done.Count > 0 ? $"Teilweise angewendet ({string.Join(", ", done)}). " : string.Empty;
            return new ApplyResult(false, prefix + string.Join(" ", errors));
        }

        return new ApplyResult(true, $"\"{outfit.Name}\" angewendet: {string.Join(" + ", done)}.");
    }
}
