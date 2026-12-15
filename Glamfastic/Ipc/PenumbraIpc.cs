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
    public string? SetCollection(Guid collectionId, CollectionTarget target)
    {
        try
        {
            PenumbraApiEc ec;
            if (target == CollectionTarget.YourCharacter)
                (ec, _) = setCollection.Invoke(ApiCollectionType.Yourself, collectionId, true, false);
            else
                (ec, _) = setCollectionForObject.Invoke(0, collectionId, true, false);

            return ec is PenumbraApiEc.Success or PenumbraApiEc.NothingChanged
                ? null
                : $"Penumbra says: {ec}";
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Penumbra: could not set collection.");
            return "Penumbra is not reachable.";
        }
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
