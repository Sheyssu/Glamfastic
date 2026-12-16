using System;
using System.Collections.Generic;
using System.Linq;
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
    private readonly ICallGateSubscriber<string, uint, JObject[]> getCharacterTitleList;

    public HonorificIpc(IDalamudPluginInterface pi)
    {
        apiVersion = pi.GetIpcSubscriber<(uint, uint)>("Honorific.ApiVersion");
        setCharacterTitle = pi.GetIpcSubscriber<int, string, object>("Honorific.SetCharacterTitle");
        clearCharacterTitle = pi.GetIpcSubscriber<int, object>("Honorific.ClearCharacterTitle");
        getLocalCharacterTitle = pi.GetIpcSubscriber<string>("Honorific.GetLocalCharacterTitle");
        getCharacterTitleList = pi.GetIpcSubscriber<string, uint, JObject[]>("Honorific.GetCharacterTitleList");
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

    public sealed record TitleEntry(string Title, bool IsPrefix, string Json);

    /// <summary>The titles you set up in Honorific for this character.</summary>
    public List<TitleEntry> GetTitles(string playerName, uint homeWorld)
    {
        var result = new List<TitleEntry>();
        try
        {
            foreach (var data in getCharacterTitleList.InvokeFunc(playerName, homeWorld) ?? Array.Empty<JObject>())
            {
                var title = (string?)data["Title"];
                if (string.IsNullOrWhiteSpace(title))
                    continue;
                var json = data.ToString(Newtonsoft.Json.Formatting.None);
                if (result.Any(t => t.Json == json))
                    continue;
                result.Add(new TitleEntry(title, (bool?)data["IsPrefix"] ?? false, json));
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Honorific: could not read titles.");
        }

        return result;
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

    public void SetTitleJson(string json)
    {
        try
        {
            setCharacterTitle.InvokeAction(0, json);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Honorific: could not set title.");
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
