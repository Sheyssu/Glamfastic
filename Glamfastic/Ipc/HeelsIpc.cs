using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace Glamfastic.Ipc;

/// <summary>Talks to Simple Heels through its IPC API.</summary>
public sealed class HeelsIpc : IpcBase
{
    private const int RequiredMajorVersion = 2;

    private readonly ICallGateSubscriber<(int, int)> apiVersion;
    private readonly ICallGateSubscriber<string> getLocalPlayer;
    private readonly ICallGateSubscriber<int, string, object?> registerPlayer;
    private readonly ICallGateSubscriber<int, object?> unregisterPlayer;

    public HeelsIpc(IDalamudPluginInterface pi)
    {
        apiVersion = pi.GetIpcSubscriber<(int, int)>("SimpleHeels.ApiVersion");
        getLocalPlayer = pi.GetIpcSubscriber<string>("SimpleHeels.GetLocalPlayer");
        registerPlayer = pi.GetIpcSubscriber<int, string, object?>("SimpleHeels.RegisterPlayer");
        unregisterPlayer = pi.GetIpcSubscriber<int, object?>("SimpleHeels.UnregisterPlayer");
    }

    protected override bool CheckVersion() => apiVersion.InvokeFunc().Item1 == RequiredMajorVersion;

    /// <summary>Your character's current heels setup, in Simple Heels' own format.</summary>
    public string? GetCurrent()
    {
        try
        {
            var data = getLocalPlayer.InvokeFunc();
            return string.IsNullOrWhiteSpace(data) ? null : data;
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Simple Heels: could not read the current setup.");
            return null;
        }
    }

    public string? Apply(string data)
    {
        try
        {
            registerPlayer.InvokeAction(0, data);
            return null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Simple Heels: could not apply setup.");
            return "Simple Heels is not reachable.";
        }
    }

    public void Clear()
    {
        try
        {
            unregisterPlayer.InvokeAction(0);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Simple Heels: could not clear setup.");
        }
    }
}
