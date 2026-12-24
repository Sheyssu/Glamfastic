using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace Glamfastic;

/// <summary>
/// Runs the rules from the "Rules" tab: when you log in, change job or gearset, or enter a zone,
/// the first matching rule puts its entry on. Events that happen close together (e.g. login + zone)
/// are collected for a moment and handled once, after the game has finished loading.
/// </summary>
public sealed class AutomationService : IDisposable
{
    private readonly Plugin plugin;

    private bool pendingLogin;
    private bool pendingJob;
    private bool pendingGearset;
    private bool pendingZone;
    private DateTime pendingSince = DateTime.MinValue;
    private int lastGearset = -1;
    private bool jobRulesChecked;

    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(2);

    public AutomationService(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.ClientState.Login += OnLogin;
        Plugin.ClientState.Logout += OnLogout;
        Plugin.ClientState.ClassJobChanged += OnClassJobChanged;
        Plugin.ClientState.TerritoryChanged += OnTerritoryChanged;
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Plugin.ClientState.Login -= OnLogin;
        Plugin.ClientState.Logout -= OnLogout;
        Plugin.ClientState.ClassJobChanged -= OnClassJobChanged;
        Plugin.ClientState.TerritoryChanged -= OnTerritoryChanged;
        Plugin.Framework.Update -= OnUpdate;
    }

    private void Touch() => pendingSince = DateTime.UtcNow;

    private void OnLogin()
    {
        pendingLogin = true;
        pendingZone = true;
        lastGearset = -1;
        Touch();
    }

    private void OnLogout(int type, int code)
    {
        pendingLogin = pendingJob = pendingGearset = pendingZone = false;
        lastGearset = -1;
    }

    private void OnClassJobChanged(uint classJobId)
    {
        pendingJob = true;
        Touch();
    }

    private void OnTerritoryChanged(uint territoryId)
    {
        pendingZone = true;
        Touch();
    }

    private void OnUpdate(IFramework framework)
    {
        if (!Plugin.ClientState.IsLoggedIn)
            return;

        // Gearset changes have no event, so watch the current gearset number.
        var gearset = CurrentGearset();
        if (gearset > 0 && gearset != lastGearset)
        {
            if (lastGearset > 0)
            {
                pendingGearset = true;
                Touch();
            }

            lastGearset = gearset;
        }

        if (!jobRulesChecked && gearset > 0)
            ConvertJobRules();

        if (!(pendingLogin || pendingJob || pendingGearset || pendingZone))
            return;
        if (DateTime.UtcNow - pendingSince < Delay || !Ready())
            return;

        var login = pendingLogin;
        var job = pendingJob;
        var gear = pendingGearset;
        var zone = pendingZone;
        pendingLogin = pendingJob = pendingGearset = pendingZone = false;

        var cfg = Plugin.Config;
        if (!cfg.RulesEnabled)
            return;

        var rule = cfg.Rules.FirstOrDefault(r => r.Enabled && Matches(r, login, job, gear, zone));
        if (rule != null)
            Run(rule, true);
    }

    /// <summary>
    /// The "switch job" trigger was replaced by "switch gearset". Old job rules become a rule for the
    /// gearset of that job. Rules whose job has no gearset keep working as they are.
    /// </summary>
    private unsafe void ConvertJobRules()
    {
        jobRulesChecked = true;
        var cfg = Plugin.Config;
        var module = RaptureGearsetModule.Instance();
        if (module == null)
            return;
        var changed = false;
        foreach (var rule in cfg.Rules.Where(r => r.Trigger == RuleTrigger.JobChange && r.JobId != 0))
        {
            for (var i = 0; i < 100; i++)
            {
                if (!module->IsValidGearset(i))
                    continue;
                var entry = module->GetGearset(i);
                if (entry == null || entry->ClassJob != rule.JobId)
                    continue;
                rule.Trigger = RuleTrigger.GearsetChange;
                rule.Gearset = i + 1;
                rule.GearsetName = entry->NameString;
                changed = true;
                break;
            }
        }

        if (changed)
            cfg.Save();
    }

    /// <summary>The game is done loading and you're not in a cutscene or GPose.</summary>
    private static bool Ready()
    {
        if (Plugin.ObjectTable.LocalPlayer == null || Plugin.ClientState.IsGPosing)
            return false;
        var c = Plugin.Condition;
        return !(c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51]
                 || c[ConditionFlag.OccupiedInCutSceneEvent] || c[ConditionFlag.WatchingCutscene]
                 || c[ConditionFlag.WatchingCutscene78] || c[ConditionFlag.CreatingCharacter]);
    }

    private static bool Matches(AutoRule rule, bool login, bool job, bool gear, bool zone)
    {
        switch (rule.Trigger)
        {
            case RuleTrigger.Login:
                return login;
            case RuleTrigger.JobChange:
                return (job || login) && (rule.JobId == 0 || rule.JobId == CurrentJob());
            case RuleTrigger.GearsetChange:
                return (gear || login) && (rule.Gearset == 0 || rule.Gearset == CurrentGearset());
            case RuleTrigger.EnterZone:
                return zone && !string.IsNullOrEmpty(rule.ZoneName)
                       && string.Equals(rule.ZoneName, ZoneName(Plugin.ClientState.TerritoryType), StringComparison.OrdinalIgnoreCase);
            default:
                return false;
        }
    }

    /// <summary>Puts the rule's entry on. Also used by the "Try" button.</summary>
    public ApplyResult Run(AutoRule rule, bool automatic)
    {
        var cfg = Plugin.Config;
        var list = rule.FromOutfitsTab ? cfg.GlamourOutfits : cfg.Outfits;
        var entry = list.FirstOrDefault(o => o.Id == rule.EntryId);
        if (entry == null)
        {
            var missing = new ApplyResult(false, "A rule points to an entry that doesn't exist anymore.");
            if (automatic && cfg.RulesChatMessage)
                Plugin.ChatGui.PrintError($"[Glamfastic] {missing.Message}");
            return missing;
        }

        ApplyResult result;
        var linked = rule.FromOutfitsTab || rule.OutfitId == null ? null : cfg.GlamourOutfits.FirstOrDefault(o => o.Id == rule.OutfitId);
        if (rule.FromOutfitsTab)
        {
            result = plugin.Outfits.ApplyDesignOnly(entry);
        }
        else if (linked != null)
        {
            result = plugin.Outfits.ApplyWithCollection(entry, linked);
        }
        else if (rule.DesignId is { } designId && entry.CollectionDesigns.TryGetValue(designId, out var designName))
        {
            var withDesign = entry.ShallowCopy();
            withDesign.DesignId = designId;
            withDesign.DesignName = designName;
            result = plugin.Outfits.Apply(withDesign);
        }
        else
        {
            result = plugin.Outfits.Apply(entry);
        }

        if (automatic && cfg.RulesChatMessage)
        {
            if (result.Success)
                Plugin.ChatGui.Print($"[Glamfastic] Rule: {Describe(rule)} → {entry.Name}");
            else
                Plugin.ChatGui.PrintError($"[Glamfastic] Rule for {entry.Name}: {result.Message}");
        }

        return result;
    }

    public static string Describe(AutoRule rule) => rule.Trigger switch
    {
        RuleTrigger.Login => "logged in",
        RuleTrigger.JobChange => rule.JobId == 0 ? "changed job" : $"switched to {rule.JobName}",
        RuleTrigger.GearsetChange => rule.Gearset == 0 ? "changed gearset" : $"gearset {rule.Gearset}",
        RuleTrigger.EnterZone => $"entered {rule.ZoneName}",
        _ => "rule",
    };

    // ------------------------------------------------------------ game data

    public static uint CurrentJob() => Plugin.ObjectTable.LocalPlayer?.ClassJob.RowId ?? 0;

    /// <summary>Current gearset number, 1-based like in game. 0 = none.</summary>
    public static unsafe int CurrentGearset()
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null)
            return 0;
        var index = module->CurrentGearsetIndex;
        return index < 0 ? 0 : index + 1;
    }

    /// <summary>Your gearsets: (1-based number, name).</summary>
    public static unsafe List<(int Number, string Name)> Gearsets()
    {
        var list = new List<(int, string)>();
        var module = RaptureGearsetModule.Instance();
        if (module == null)
            return list;
        for (var i = 0; i < 100; i++)
        {
            if (!module->IsValidGearset(i))
                continue;
            var entry = module->GetGearset(i);
            if (entry == null)
                continue;
            list.Add((i + 1, entry->NameString));
        }

        return list;
    }

    private static List<(uint Id, string Name)>? jobs;

    public static List<(uint Id, string Name)> Jobs()
    {
        if (jobs != null)
            return jobs;
        jobs = Plugin.DataManager.GetExcelSheet<ClassJob>()
            .Where(j => j.RowId > 0 && !j.Abbreviation.IsEmpty)
            .Select(j => (j.RowId, $"{j.Abbreviation.ExtractText()} – {Capitalize(j.Name.ExtractText())}"))
            .OrderBy(j => j.Item2)
            .ToList();
        return jobs;
    }

    private static List<string>? zones;

    /// <summary>All zone names (one entry per name, so e.g. all housing wards of a district are one zone).</summary>
    public static List<string> Zones()
    {
        if (zones != null)
            return zones;
        zones = Plugin.DataManager.GetExcelSheet<TerritoryType>()
            .Select(t => t.PlaceName.ValueNullable?.Name.ExtractText() ?? string.Empty)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n)
            .ToList();
        return zones;
    }

    public static string ZoneName(uint territoryId)
    {
        var row = Plugin.DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(territoryId);
        return row?.PlaceName.ValueNullable?.Name.ExtractText() ?? string.Empty;
    }

    private static string Capitalize(string s)
        => string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
}
