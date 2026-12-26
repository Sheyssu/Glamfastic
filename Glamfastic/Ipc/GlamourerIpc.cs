using System;
using System.Collections.Generic;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using Glamourer.Api.Enums;
using Glamourer.Api.IpcSubscribers;

namespace Glamfastic.Ipc;

/// <summary>Talks to Glamourer through its official IPC API.</summary>
public sealed class GlamourerIpc
{
    private const int RequiredMajorVersion = 1;

    private readonly ApiVersion apiVersion;
    private readonly GetDesignList getDesignList;
    private readonly ApplyDesign applyDesign;
    private readonly GetState getState;
    private readonly ApplyState applyState;
    private readonly GetStateBase64 getStateBase64;
    private readonly GetDesignBase64 getDesignBase64;
    private readonly AddDesign addDesign;
    private readonly GetDesignListExtended getDesignListExtended;
    private readonly GetDesignJObject getDesignJObject;
    private readonly DeleteDesign deleteDesign;

    // Newer Glamourer versions can overwrite a design in place (id, data, flags → error code).
    private readonly ICallGateSubscriber<Guid, string, ulong, int> updateDesign;

    private DateTime lastCheck = DateTime.MinValue;
    private bool available;

    public GlamourerIpc(IDalamudPluginInterface pi)
    {
        apiVersion = new ApiVersion(pi);
        getDesignList = new GetDesignList(pi);
        applyDesign = new ApplyDesign(pi);
        getState = new GetState(pi);
        applyState = new ApplyState(pi);
        getStateBase64 = new GetStateBase64(pi);
        getDesignBase64 = new GetDesignBase64(pi);
        addDesign = new AddDesign(pi);
        getDesignListExtended = new GetDesignListExtended(pi);
        getDesignJObject = new GetDesignJObject(pi);
        deleteDesign = new DeleteDesign(pi);
        updateDesign = pi.GetIpcSubscriber<Guid, string, ulong, int>("Glamourer.UpdateDesign");
    }

    /// <summary>Result of <see cref="UpdateDesign"/>.</summary>
    public enum UpdateResult
    {
        Done,
        NotSupported,
        Failed,
    }

    /// <summary>Overwrites a design with new data, keeping its id, name and folder.</summary>
    /// <param name="clothesOnly">Only clothes, glasses and dyes get overwritten; the design's race, face, hair etc. stay.</param>
    public (UpdateResult Result, string? Error) UpdateDesign(Guid designId, string data, bool clothesOnly)
    {
        // Flags from Glamourer's DesignUpdateFlag: SkipCustomize = 1 << 5, SkipParameters = 1 << 6.
        var flags = clothesOnly ? (1ul << 5) | (1ul << 6) : 0ul;
        try
        {
            var ec = updateDesign.InvokeFunc(designId, data, flags);
            return ec == (int)GlamourerApiEc.Success
                ? (UpdateResult.Done, null)
                : (UpdateResult.Failed, ec == (int)GlamourerApiEc.DesignNotFound ? "The design doesn't exist in Glamourer anymore." : $"Glamourer said: {(GlamourerApiEc)ec}.");
        }
        catch (IpcNotReadyError)
        {
            return (UpdateResult.NotSupported, null);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Glamourer: could not update design.");
            return (UpdateResult.Failed, "Couldn't overwrite the design in Glamourer.");
        }
    }

    public bool DeleteDesign(Guid designId)
    {
        try
        {
            return deleteDesign.Invoke(designId) == GlamourerApiEc.Success;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Glamourer: could not delete design.");
            return false;
        }
    }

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
                available = version.Major == RequiredMajorVersion;
            }
            catch
            {
                available = false;
            }

            return available;
        }
    }

    public Dictionary<Guid, string> GetDesigns()
    {
        try
        {
            return getDesignList.Invoke();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Glamourer: could not read designs.");
            return new Dictionary<Guid, string>();
        }
    }

    /// <summary>A design's full data (items, linked mods …).</summary>
    public Newtonsoft.Json.Linq.JObject? GetDesignJObject(Guid designId)
    {
        try
        {
            return getDesignJObject.Invoke(designId);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Glamourer: could not read design data.");
            return null;
        }
    }

    /// <summary>All designs with their folder path in Glamourer ("Folder/Sub/Name").</summary>
    public List<(Guid Id, string Name, string Path)> GetDesignsWithPaths()
    {
        var result = new List<(Guid, string, string)>();
        try
        {
            foreach (var (id, info) in getDesignListExtended.Invoke())
                result.Add((id, info.DisplayName, info.FullPath));
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Glamourer: extended design list not available, using the plain one.");
            foreach (var (id, name) in GetDesigns())
                result.Add((id, name, name));
        }

        return result;
    }

    /// <summary>Your character's whole current Glamourer state, to put it back later.</summary>
    public Newtonsoft.Json.Linq.JObject? GetState(int objectIndex)
    {
        try
        {
            var (ec, state) = getState.Invoke(objectIndex, 0);
            return ec == GlamourerApiEc.Success ? state : null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Glamourer: could not read state.");
            return null;
        }
    }

    public string? ApplyState(Newtonsoft.Json.Linq.JObject state, int objectIndex)
    {
        try
        {
            var ec = applyState.Invoke(state, objectIndex, 0, ApplyFlag.Equipment | ApplyFlag.Customization);
            return ec is GlamourerApiEc.Success or GlamourerApiEc.NothingDone ? null : $"Glamourer says: {ec}";
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Glamourer: could not restore state.");
            return "Glamourer is not reachable.";
        }
    }

    /// <summary>Your character's current look as Glamourer share data (Base64).</summary>
    public string? GetStateBase64(int objectIndex)
    {
        try
        {
            var (ec, data) = getStateBase64.Invoke(objectIndex, 0);
            return ec == GlamourerApiEc.Success ? data : null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Glamourer: could not read state.");
            return null;
        }
    }

    /// <summary>A design's data (Base64), e.g. for exporting.</summary>
    public string? GetDesignBase64(Guid designId)
    {
        try
        {
            return getDesignBase64.Invoke(designId);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Glamourer: could not read design.");
            return null;
        }
    }

    /// <summary>Creates a new Glamourer design from Base64 or JSON data. Returns its id, or null.</summary>
    public Guid? AddDesign(string data, string name)
    {
        try
        {
            var ec = addDesign.Invoke(data, name, out var id);
            return ec == GlamourerApiEc.Success ? id : null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Glamourer: could not create design.");
            return null;
        }
    }

    /// <summary>Applies a design. Returns null on success, otherwise an error message.</summary>
    /// <param name="clothesOnly">Only the equipment part of the design: race, face, hair etc. stay as they are.</param>
    public string? ApplyDesign(Guid designId, int objectIndex, bool clothesOnly = false)
    {
        try
        {
            var flags = clothesOnly ? ApplyFlag.Once | ApplyFlag.Equipment : ApplyFlagEx.DesignDefault;
            var ec = applyDesign.Invoke(designId, objectIndex, 0, flags);
            return ec switch
            {
                GlamourerApiEc.Success or GlamourerApiEc.NothingDone => null,
                GlamourerApiEc.DesignNotFound => "That Glamourer design doesn't exist anymore.",
                GlamourerApiEc.ActorNotFound => "Couldn't find your character.",
                GlamourerApiEc.InvalidKey => "Your character is locked in Glamourer (by another plugin).",
                _ => $"Glamourer says: {ec}",
            };
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Glamourer: could not apply design.");
            return "Glamourer is not reachable.";
        }
    }
}
