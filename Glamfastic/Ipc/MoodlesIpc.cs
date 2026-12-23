using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace Glamfastic.Ipc;

/// <summary>Talks to Moodles (custom status icons) through its IPC API.</summary>
public sealed class MoodlesIpc : IpcBase
{
    private const int MinimumVersion = 4;

    private readonly ICallGateSubscriber<int> version;
    private readonly ICallGateSubscriber<List<(int Ver, Guid GUID, int IconID, string Title, string Desc, string Vfx, long ExpireTicks,
        int Type, int Stacks, int Steps, uint Mods, Guid ChainedStatus, int ChainCond, string Applier, string Dispeller, bool Perma)>> getStatuses;
    private readonly ICallGateSubscriber<List<(Guid GUID, List<Guid> Statuses, byte ApplicationType, string Title)>> getPresets;
    private readonly ICallGateSubscriber<Guid, nint, object> applyStatus;
    private readonly ICallGateSubscriber<List<Guid>, nint, object> removeStatuses;

    public MoodlesIpc(IDalamudPluginInterface pi)
    {
        version = pi.GetIpcSubscriber<int>("Moodles.Version");
        getStatuses = pi.GetIpcSubscriber<List<(int, Guid, int, string, string, string, long, int, int, int, uint, Guid, int, string, string, bool)>>("Moodles.GetStatusInfoListV2");
        getPresets = pi.GetIpcSubscriber<List<(Guid, List<Guid>, byte, string)>>("Moodles.GetPresetsInfoListV2");
        applyStatus = pi.GetIpcSubscriber<Guid, nint, object>("Moodles.AddOrUpdateMoodleByPtrV2");
        removeStatuses = pi.GetIpcSubscriber<List<Guid>, nint, object>("Moodles.RemoveMoodlesByPtrV2");
    }

    protected override bool CheckVersion() => version.InvokeFunc() >= MinimumVersion;

    public sealed record Entry(Guid Id, string Name, bool IsPreset, List<Guid> Statuses);

    /// <summary>All presets and single moodles, presets first.</summary>
    public List<Entry> GetEntries()
    {
        var result = new List<Entry>();
        try
        {
            foreach (var p in getPresets.InvokeFunc())
                result.Add(new Entry(p.GUID, CleanTitle(p.Title, "Preset"), true, p.Statuses));
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Moodles: could not read presets.");
        }

        try
        {
            foreach (var s in getStatuses.InvokeFunc())
                result.Add(new Entry(s.GUID, CleanTitle(s.Title, "Moodle"), false, new List<Guid> { s.GUID }));
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Moodles: could not read moodles.");
        }

        return result;
    }

    // Moodles titles can carry formatting tags like [color=…] – strip them for display.
    private static string CleanTitle(string title, string fallback)
    {
        var clean = System.Text.RegularExpressions.Regex.Replace(title ?? string.Empty, @"\[/?[a-zA-Z]+(=[^\]]*)?\]", string.Empty).Trim();
        return clean.Length == 0 ? fallback : clean;
    }

    /// <summary>
    /// Puts the outfit's moodles on your character and takes off the ones that belong to your other outfits.
    /// </summary>
    public string? Apply(Guid id, IEnumerable<Guid> otherOutfitEntries, nint playerAddress)
    {
        try
        {
            var entries = GetEntries();
            var entry = entries.FirstOrDefault(e => e.Id == id);
            if (entry == null)
                return "That Moodles preset or moodle doesn't exist anymore.";

            RemoveOthers(entries, otherOutfitEntries, entry.Statuses, playerAddress);

            foreach (var status in entry.Statuses)
                applyStatus.InvokeAction(status, playerAddress);
            return null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Moodles: could not apply.");
            return "Moodles is not reachable.";
        }
    }

    /// <summary>Takes off the moodles that belong to your outfits (used when an outfit has none set).</summary>
    public void RemoveOutfitMoodles(IEnumerable<Guid> outfitEntries, nint playerAddress)
    {
        try
        {
            RemoveOthers(GetEntries(), outfitEntries, new List<Guid>(), playerAddress);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Moodles: could not remove moodles.");
        }
    }

    /// <summary>Takes the moodles of one preset/moodle off your character.</summary>
    public void Remove(Guid id, nint playerAddress)
    {
        try
        {
            var entry = GetEntries().FirstOrDefault(e => e.Id == id);
            if (entry != null && entry.Statuses.Count > 0)
                removeStatuses.InvokeAction(entry.Statuses, playerAddress);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Moodles: could not remove moodles.");
        }
    }

    private void RemoveOthers(List<Entry> entries, IEnumerable<Guid> otherIds, List<Guid> keep, nint playerAddress)
    {
        var ids = otherIds.ToHashSet();
        var remove = entries.Where(e => ids.Contains(e.Id))
            .SelectMany(e => e.Statuses)
            .Where(s => !keep.Contains(s))
            .Distinct()
            .ToList();
        if (remove.Count > 0)
            removeStatuses.InvokeAction(remove, playerAddress);
    }
}
