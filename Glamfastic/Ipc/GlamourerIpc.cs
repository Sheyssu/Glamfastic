using System;
using System.Collections.Generic;
using Dalamud.Plugin;
using Glamourer.Api.Enums;
using Glamourer.Api.IpcSubscribers;

namespace Glamfastic.Ipc;

/// <summary>Spricht über die offizielle Glamourer-IPC-Schnittstelle mit Glamourer.</summary>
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
            Plugin.Log.Debug(ex, "Glamourer: Designs konnten nicht gelesen werden.");
            return new Dictionary<Guid, string>();
        }
    }

    /// <summary>Wendet ein Design an. Gibt null bei Erfolg zurück, sonst eine Fehlermeldung.</summary>
    public string? ApplyDesign(Guid designId, int objectIndex)
    {
        try
        {
            var ec = applyDesign.Invoke(designId, objectIndex, 0, ApplyFlagEx.DesignDefault);
            return ec switch
            {
                GlamourerApiEc.Success or GlamourerApiEc.NothingDone => null,
                GlamourerApiEc.DesignNotFound => "Das Glamourer-Design existiert nicht mehr.",
                GlamourerApiEc.ActorNotFound => "Dein Charakter wurde nicht gefunden.",
                GlamourerApiEc.InvalidKey => "Der Charakter ist in Glamourer gesperrt (von einem anderen Plugin).",
                _ => $"Glamourer meldet: {ec}",
            };
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Glamourer: Design konnte nicht angewendet werden.");
            return "Glamourer ist nicht erreichbar.";
        }
    }
}
