using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Newtonsoft.Json.Linq;

namespace Glamfastic.Ipc;

/// <summary>Talks to Honorific (custom titles) through its IPC API.</summary>
public sealed class HonorificIpc : IpcBase
{
    private const uint RequiredMajorVersion = 3;

    private readonly ICallGateSubscriber<(uint, uint)> apiVersion;
    private readonly ICallGateSubscriber<int, string, object> setCharacterTitle;
    private readonly ICallGateSubscriber<int, object> clearCharacterTitle;
    private readonly ICallGateSubscriber<string> getLocalCharacterTitle;

    public HonorificIpc(IDalamudPluginInterface pi)
    {
        apiVersion = pi.GetIpcSubscriber<(uint, uint)>("Honorific.ApiVersion");
        setCharacterTitle = pi.GetIpcSubscriber<int, string, object>("Honorific.SetCharacterTitle");
        clearCharacterTitle = pi.GetIpcSubscriber<int, object>("Honorific.ClearCharacterTitle");
        getLocalCharacterTitle = pi.GetIpcSubscriber<string>("Honorific.GetLocalCharacterTitle");
    }

    protected override bool CheckVersion() => apiVersion.InvokeFunc().Item1 == RequiredMajorVersion;

    /// <summary>The title your character shows right now, as Honorific's JSON (with colours), or null.</summary>
    public string? GetCurrentTitleJson()
    {
        try
        {
            var json = getLocalCharacterTitle.InvokeFunc();
            return string.IsNullOrWhiteSpace(json) ? null : json;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Honorific: could not read the current title.");
            return null;
        }
    }

    /// <summary>Builds Honorific's title JSON from the outfit's fields (keeps saved colours).</summary>
    public static string BuildJson(Outfit outfit)
    {
        JObject data;
        try
        {
            data = string.IsNullOrWhiteSpace(outfit.TitleJson) ? new JObject() : JObject.Parse(outfit.TitleJson);
        }
        catch
        {
            data = new JObject();
        }

        data["Title"] = outfit.Title;
        data["IsPrefix"] = outfit.TitleIsPrefix;
        return data.ToString(Newtonsoft.Json.Formatting.None);
    }

    public string? SetTitle(Outfit outfit)
    {
        try
        {
            setCharacterTitle.InvokeAction(0, BuildJson(outfit));
            return null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Honorific: could not set title.");
            return "Honorific is not reachable.";
        }
    }

    public void ClearTitle()
    {
        try
        {
            clearCharacterTitle.InvokeAction(0);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Honorific: could not clear title.");
        }
    }
}
