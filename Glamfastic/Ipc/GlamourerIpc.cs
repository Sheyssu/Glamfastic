using System;
using System.Collections.Generic;
using Dalamud.Plugin;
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

    private DateTime lastCheck = DateTime.MinValue;
    private bool available;

    public GlamourerIpc(IDalamudPluginInterface pi)
    {
        apiVersion = new ApiVersion(pi);
        getDesignList = new GetDesignList(pi);
        applyDesign = new ApplyDesign(pi);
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

    /// <summary>Applies a design. Returns null on success, otherwise an error message.</summary>
    public string? ApplyDesign(Guid designId, int objectIndex)
    {
        try
        {
            var ec = applyDesign.Invoke(designId, objectIndex, 0, ApplyFlagEx.DesignDefault);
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
