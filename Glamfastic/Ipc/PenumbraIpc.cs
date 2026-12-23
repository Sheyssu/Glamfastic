using System;
using System.Collections.Generic;
using Dalamud.Plugin;
using Penumbra.Api.Enums;
using Penumbra.Api.IpcSubscribers;

namespace Glamfastic.Ipc;

/// <summary>Talks to Penumbra through its official IPC API.</summary>
public sealed class PenumbraIpc
{
    private const int RequiredBreakingVersion = 5;

    private readonly ApiVersion apiVersion;
    private readonly GetCollections getCollections;
    private readonly GetCollection getCollection;
    private readonly GetCollectionForObject getCollectionForObject;
    private readonly SetCollection setCollection;
    private readonly SetCollectionForObject setCollectionForObject;
    private readonly RedrawObject redrawObject;

    private DateTime lastCheck = DateTime.MinValue;
    private bool available;

    public PenumbraIpc(IDalamudPluginInterface pi)
    {
        apiVersion = new ApiVersion(pi);
        getCollections = new GetCollections(pi);
        getCollection = new GetCollection(pi);
        getCollectionForObject = new GetCollectionForObject(pi);
        setCollection = new SetCollection(pi);
        setCollectionForObject = new SetCollectionForObject(pi);
        redrawObject = new RedrawObject(pi);
    }

    /// <summary>Whether Penumbra is installed, loaded and compatible (re-checked every few seconds).</summary>
    public bool Available
    {
        get
        {
            if (DateTime.UtcNow - lastCheck < TimeSpan.FromSeconds(3))
                return available;
            lastCheck = DateTime.UtcNow;
            try
            {
                var version = apiVersion.Invoke();
                available = version.Breaking == RequiredBreakingVersion;
            }
            catch
            {
                available = false;
            }

            return available;
        }
    }

    public Dictionary<Guid, string> GetCollections()
    {
        try
        {
            return getCollections.Invoke();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Penumbra: could not read collections.");
            return new Dictionary<Guid, string>();
        }
    }

    /// <summary>Returns the collection currently active on your own character.</summary>
    public (Guid Id, string Name)? GetCurrentCollection()
    {
        try
        {
            var forObject = getCollectionForObject.Invoke(0);
            if (forObject.ObjectValid)
                return (forObject.EffectiveCollection.Id, forObject.EffectiveCollection.Name);
            return getCollection.Invoke(ApiCollectionType.Yourself);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Penumbra: could not read the current collection.");
            return null;
        }
    }

    /// <summary>Sets the collection. Returns null on success, otherwise an error message.</summary>
    public string? SetCollection(Guid collectionId, CollectionTarget target, bool selectInPenumbraWindow)
    {
        try
        {
            if (selectInPenumbraWindow)
            {
                // "Current" is the collection Penumbra's own window shows as selected.
                var (currentEc, _) = setCollection.Invoke(ApiCollectionType.Current, collectionId, true, false);
                if (!Ok(currentEc))
                    Plugin.Log.Warning($"Penumbra: could not select collection in Penumbra's window: {currentEc}");
            }

            PenumbraApiEc ec;
            switch (target)
            {
                case CollectionTarget.YourCharacter:
                    (ec, _) = setCollection.Invoke(ApiCollectionType.Yourself, collectionId, true, false);
                    break;
                case CollectionTarget.CurrentCharacterOnly:
                    (ec, _) = setCollectionForObject.Invoke(0, collectionId, true, false);
                    break;
                default:
                    ec = SetAutomatic(collectionId);
                    break;
            }

            if (!Ok(ec))
                return $"Penumbra says: {ec}";

            var effective = getCollectionForObject.Invoke(0);
            if (effective.ObjectValid && effective.EffectiveCollection.Id != collectionId)
                return $"Penumbra still uses \"{effective.EffectiveCollection.Name}\" on your character. "
                     + "Something else in Penumbra has priority – try \"Automatic\" in the settings.";

            return null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Penumbra: could not set collection.");
            return "Penumbra is not reachable.";
        }
    }

    private static bool Ok(PenumbraApiEc ec) => ec is PenumbraApiEc.Success or PenumbraApiEc.NothingChanged;

    /// <summary>
    /// Puts the collection wherever it really takes effect for your character:
    /// your individual assignment if you have one, otherwise "Your Character".
    /// If something still overrides it afterwards, an individual assignment is created.
    /// </summary>
    private PenumbraApiEc SetAutomatic(Guid collectionId)
    {
        var before = getCollectionForObject.Invoke(0);
        PenumbraApiEc ec;
        if (before.ObjectValid && before.IndividualSet)
            (ec, _) = setCollectionForObject.Invoke(0, collectionId, true, false);
        else
            (ec, _) = setCollection.Invoke(ApiCollectionType.Yourself, collectionId, true, false);

        if (!Ok(ec))
            return ec;

        var after = getCollectionForObject.Invoke(0);
        if (after.ObjectValid && after.EffectiveCollection.Id != collectionId)
            (ec, _) = setCollectionForObject.Invoke(0, collectionId, true, false);

        return ec;
    }

    public void RedrawPlayer()
    {
        try
        {
            redrawObject.Invoke(0, RedrawType.Redraw);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Penumbra: redraw failed.");
        }
    }
}
