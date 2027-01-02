using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Windowing;
using Glamfastic.Camera;

namespace Glamfastic.Windows;

public sealed class MainWindow : Window
{
    private readonly Plugin plugin;

    private Guid? selectedCollectionsId;
    private Guid? selectedOutfitsId;
    private bool outfitsTab; // false = "Collections" tab, true = "Outfits" tab (Glamourer designs only)

    private Guid? selectedId
    {
        get => outfitsTab ? selectedOutfitsId : selectedCollectionsId;
        set
        {
            if (outfitsTab)
                selectedOutfitsId = value;
            else
                selectedCollectionsId = value;
        }
    }

    private List<Outfit> CurrentList => outfitsTab ? Plugin.Config.GlamourOutfits : Plugin.Config.Outfits;
    private string search = string.Empty;
    private string comboFilter = string.Empty;
    private Dictionary<Guid, string> collections = new();
    private Dictionary<Guid, string> designs = new();
    private Dictionary<Guid, string> profiles = new();
    private Dictionary<Guid, string> moodles = new();
    private Dictionary<string, string> modList = new();
    private List<Glamfastic.Ipc.HonorificIpc.TitleEntry> titles = new();
    private string statusMessage = string.Empty;
    private bool statusIsError;
    private DateTime statusTime;

    public bool ShowSettings { get; set; }

    public MainWindow(Plugin plugin)
        : base("Glamfastic###GlamfasticMain")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(720, 480),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        Size = new Vector2(980, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
        CameraService.PhotoAdded += OnPhotoAdded;
    }

    public void Dispose() => CameraService.PhotoAdded -= OnPhotoAdded;

    // Which picture each card is showing right now. Not saved: after reopening, the main picture shows first.
    private readonly Dictionary<Guid, int> photoIndex = new();

    private void OnPhotoAdded(Outfit outfit, string fileName)
    {
        var index = CameraService.AllImages(outfit).IndexOf(fileName);
        if (index >= 0)
            photoIndex[outfit.Id] = index;
    }

    public override void OnOpen()
    {
        photoIndex.Clear();
        RefreshLists();
    }

    public override void OnClose() => photoIndex.Clear();

    // Zooming the big picture: stops the details panel from scrolling while the mouse is over it.
    private bool blockDetailsScroll;
    private bool photoDragged;

    private static PhotoView? ViewFor(Outfit outfit, string? file)
        => file != null && outfit.PhotoViews.TryGetValue(file, out var view) ? view : null;

    /// <summary>The picture a card is showing (main picture unless you flipped through them).</summary>
    private string? CurrentImageFile(Outfit outfit, out int index, out int count)
    {
        var all = CameraService.AllImages(outfit);
        count = all.Count;
        index = 0;
        if (count == 0)
            return null;
        index = photoIndex.TryGetValue(outfit.Id, out var i) ? ((i % count) + count) % count : 0;
        return all[index];
    }

    private void FlipPhoto(Outfit outfit, int step)
    {
        CurrentImageFile(outfit, out var index, out var count);
        if (count > 1)
            photoIndex[outfit.Id] = (index + step + count) % count;
    }

    public override void PreDraw() => Theme.Push();

    public override void PostDraw() => Theme.Pop();

    private void RefreshLists()
    {
        if (plugin.Penumbra.Available)
        {
            collections = plugin.Penumbra.GetCollections();
            modList = plugin.PenumbraMods.GetMods();
        }
        if (plugin.Glamourer.Available)
            designs = plugin.Glamourer.GetDesigns();
        if (plugin.CustomizePlus.Available)
            profiles = plugin.CustomizePlus.GetProfiles().ToDictionary(p => p.Id, p => p.Name);
        if (plugin.Moodles.Available)
            moodles = LoadMoodles();

        // Update names in case they were renamed in the other plugins.
        var changed = false;
        foreach (var o in Plugin.Config.Outfits.Concat(Plugin.Config.GlamourOutfits))
        {
            if (o.CollectionId is { } c && collections.TryGetValue(c, out var cn) && cn != o.CollectionName)
            {
                o.CollectionName = cn;
                changed = true;
            }

            if (o.DesignId is { } d && designs.TryGetValue(d, out var dn) && dn != o.DesignName)
            {
                o.DesignName = dn;
                changed = true;
            }
            else if (o.DesignId is { } gone && designs.Count > 0 && !designs.ContainsKey(gone) && o.DesignName.Length > 0)
            {
                // The design got a new id (e.g. saved again in Glamourer): find it again by its name.
                var sameName = designs.Where(kv => kv.Value == o.DesignName).Select(kv => kv.Key).ToList();
                if (sameName.Count == 1)
                {
                    o.DesignId = sameName[0];
                    if (o.CollectionDesigns.Remove(gone, out var keep))
                        o.CollectionDesigns[sameName[0]] = keep;
                    changed = true;
                }
            }

            if (o.ProfileId is { } p && profiles.TryGetValue(p, out var pn) && pn != o.ProfileName)
            {
                o.ProfileName = pn;
                changed = true;
            }

            foreach (var mod in o.Mods)
            {
                if (modList.TryGetValue(mod.Directory, out var mn) && mn != mod.Name)
                {
                    mod.Name = mn;
                    changed = true;
                }
            }
        }

        if (changed)
            Plugin.Config.Save();
    }

    private List<Glamfastic.Ipc.HonorificIpc.TitleEntry> LoadTitles()
    {
        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null || !plugin.Honorific.Available)
            return new();
        return plugin.Honorific.GetTitles(player.Name.TextValue, player.HomeWorld.RowId);
    }

    private Dictionary<Guid, string> LoadMoodles()
        => plugin.Moodles.GetEntries()
            .GroupBy(e => e.Id)
            .ToDictionary(g => g.Key, g => (g.First().IsPreset ? "Preset: " : "Moodle: ") + g.First().Name);

    private void SetStatus(string message, bool error)
    {
        statusMessage = message;
        statusIsError = error;
        statusTime = DateTime.UtcNow;
    }

    private DateTime lastRefresh = DateTime.MinValue;

    public override void Draw()
    {
        // Keep the lists fresh so the warning icons stay up to date.
        if (DateTime.UtcNow - lastRefresh > TimeSpan.FromSeconds(15))
        {
            lastRefresh = DateTime.UtcNow;
            RefreshLists();
        }

        fileDialog.Draw();
        DrawNamePrompt();
        DrawTitleRow();
        ImGui.Spacing();

        if (!ImGui.BeginTabBar("##tabs"))
            return;

        if (ImGui.BeginTabItem("Collections"))
        {
            outfitsTab = false;
            DrawToolbar();
            DrawOutfits();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Outfits"))
        {
            outfitsTab = true;
            DrawToolbar();
            DrawOutfits();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Rules"))
        {
            DrawRules();
            ImGui.EndTabItem();
        }

        var flags = ShowSettings ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        ShowSettings = false;
        if (ImGui.BeginTabItem("Settings", flags))
        {
            DrawSettings();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    // ---------------------------------------------------------------- Rules

    private static readonly (RuleTrigger Trigger, string Label)[] TriggerLabels =
    {
        (RuleTrigger.EnterZone, "I enter a zone"),
        (RuleTrigger.GearsetChange, "I switch gearset"),
        (RuleTrigger.Login, "I log in"),
    };

    private void DrawRules()
    {
        var cfg = Plugin.Config;
        ImGui.Spacing();

        var on = cfg.RulesEnabled;
        if (ImGui.Checkbox("Rules are on", ref on))
        {
            cfg.RulesEnabled = on;
            cfg.Save();
        }

        ImGui.SameLine();
        var chat = cfg.RulesChatMessage;
        if (ImGui.Checkbox("Tell me in chat when a rule kicks in", ref chat))
        {
            cfg.RulesChatMessage = chat;
            cfg.Save();
        }

        var newLabel = "New rule";
        var newWidth = ImGui.CalcTextSize(newLabel).X + Theme.Scale(24);
        ImGui.SameLine(ImGui.GetContentRegionMax().X - newWidth);
        if (Theme.AccentButton(newLabel, new Vector2(newWidth, ImGui.GetFrameHeight())))
        {
            AskName("New rule", $"Rule {cfg.Rules.Count + 1}", name =>
            {
                var zone = AutomationService.ZoneName(Plugin.ClientState.TerritoryType);
                cfg.Rules.Add(new AutoRule
                {
                    Name = name,
                    Trigger = RuleTrigger.EnterZone,
                    ZoneName = zone,
                    TerritoryId = Plugin.ClientState.TerritoryType,
                });
                cfg.Save();
            });
        }


        if (cfg.Rules.Count == 0)
        {
            DrawCenteredHint(FontAwesomeIcon.Magic, "No rules yet",
                "Click \"New rule\" to put an outfit on automatically, e.g. when you enter your house or switch job.");
            return;
        }

        if (!ImGui.BeginChild("##rules", Vector2.Zero, false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            ImGui.EndChild();
            return;
        }

        AutoRule? remove = null;
        int moveFrom = -1, moveTo = -1;
        for (var i = 0; i < cfg.Rules.Count; i++)
        {
            var rule = cfg.Rules[i];
            ImGui.PushID(rule.Id.ToString());
            var rowHeight = ImGui.GetFrameHeight() * 3 + ImGui.GetStyle().ItemSpacing.Y * 2 + ImGui.GetStyle().WindowPadding.Y * 2;
            ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(1f, 1f, 1f, rule.Enabled ? 0.05f : 0.02f));
            if (ImGui.BeginChild("##rule", new Vector2(-1, rowHeight), false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar))
            {
                DrawRule(rule, i, ref remove, ref moveFrom, ref moveTo);
            }

            ImGui.EndChild();
            ImGui.PopStyleColor();
            ImGui.PopID();
            ImGui.Spacing();
        }

        if (remove != null)
        {
            cfg.Rules.Remove(remove);
            cfg.Save();
        }
        else if (moveFrom >= 0 && moveTo >= 0 && moveTo < cfg.Rules.Count)
        {
            (cfg.Rules[moveFrom], cfg.Rules[moveTo]) = (cfg.Rules[moveTo], cfg.Rules[moveFrom]);
            cfg.Save();
        }

        ImGui.EndChild();
    }

    private void DrawRule(AutoRule rule, int index, ref AutoRule? remove, ref int moveFrom, ref int moveTo)
    {
        var cfg = Plugin.Config;
        var labelWidth = Theme.Scale(60);

        // Name
        var ruleName = rule.Name;
        ImGui.SetNextItemWidth(Theme.Scale(260));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector4.Zero);
        if (ImGui.InputTextWithHint("##rulename", "Name this rule …", ref ruleName, 60))
            rule.Name = ruleName;
        ImGui.PopStyleColor();
        if (ImGui.IsItemDeactivatedAfterEdit())
            cfg.Save();
        if (ImGui.IsItemHovered() && !ImGui.IsItemActive())
            ImGui.SetTooltip("Click to rename");

        // Line 1: When ...
        var enabled = rule.Enabled;
        if (ImGui.Checkbox("##enabled", ref enabled))
        {
            rule.Enabled = enabled;
            cfg.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(rule.Enabled ? "Rule is on" : "Rule is off");
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("When");
        ImGui.SameLine(labelWidth + ImGui.GetFrameHeight());

        ImGui.SetNextItemWidth(Theme.Scale(150));
        var triggerLabel = rule.Trigger == RuleTrigger.JobChange
            ? "I switch job"
            : TriggerLabels.First(t => t.Trigger == rule.Trigger).Label;
        if (ImGui.BeginCombo("##trigger", triggerLabel))
        {
            foreach (var (trigger, label) in TriggerLabels)
            {
                if (ImGui.Selectable(label, trigger == rule.Trigger))
                {
                    rule.Trigger = trigger;
                    cfg.Save();
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        DrawRuleCondition(rule);

        // Buttons on the right of line 1
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var buttonsWidth = IconButtonWidth(FontAwesomeIcon.ArrowUp) + IconButtonWidth(FontAwesomeIcon.ArrowDown)
                           + IconButtonWidth(FontAwesomeIcon.Play) + IconButtonWidth(FontAwesomeIcon.Trash) + spacing * 3;
        ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), ImGui.GetContentRegionMax().X - buttonsWidth - Theme.Scale(2)));
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(index == 0))
        {
            if (ImGuiComponents.IconButton("##up", FontAwesomeIcon.ArrowUp))
            {
                moveFrom = index;
                moveTo = index - 1;
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Move up (checked earlier)");
        ImGui.SameLine();
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(index == cfg.Rules.Count - 1))
        {
            if (ImGuiComponents.IconButton("##down", FontAwesomeIcon.ArrowDown))
            {
                moveFrom = index;
                moveTo = index + 1;
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Move down");
        ImGui.SameLine();
        if (ImGuiComponents.IconButton("##try", FontAwesomeIcon.Play))
        {
            var result = plugin.Automation.Run(rule, false);
            if (result.Success)
                Plugin.ChatGui.Print($"[Glamfastic] {result.Message}");
            else
                Plugin.ChatGui.PrintError($"[Glamfastic] {result.Message}");
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Try it now");
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.Bad with { W = 0.5f });
        if (ImGuiComponents.IconButton("##delete", FontAwesomeIcon.Trash) && ImGui.GetIO().KeyCtrl)
            remove = rule;
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Hold Ctrl and click to delete this rule");

        // Line 2: put on ...
        ImGui.Dummy(new Vector2(ImGui.GetFrameHeight(), 0));
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Put on");
        ImGui.SameLine(labelWidth + ImGui.GetFrameHeight());
        DrawRuleEntryPicker(rule);
        DrawRuleWithPicker(rule);
    }

    /// <summary>Collections: pick a linked outfit or one of the collection's designs to go with it.</summary>
    private void DrawRuleWithPicker(AutoRule rule)
    {
        var cfg = Plugin.Config;
        if (rule.FromOutfitsTab)
            return;
        var entry = cfg.Outfits.FirstOrDefault(o => o.Id == rule.EntryId);
        if (entry == null)
            return;

        var linked = LinkedOutfits(entry);
        var others = cfg.GlamourOutfits.Where(o => o.ParentId != entry.Id).ToList();
        var outfit = rule.OutfitId is { } oid ? cfg.GlamourOutfits.FirstOrDefault(o => o.Id == oid) : null;
        var designName = rule.DesignId is { } did && entry.CollectionDesigns.TryGetValue(did, out var dn) ? dn : null;
        var preview = outfit != null ? outfit.Name : designName ?? "No outfit";
        ImGui.SameLine();
        ImGui.TextUnformatted("+");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Theme.Scale(220));
        var open = ImGui.BeginCombo("##with", preview, ImGuiComboFlags.HeightLarge);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Outfit to put on together with this collection (optional)");
        if (!open)
            return;

        if (ImGui.IsWindowAppearing())
        {
            comboFilter = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##filter", "Search …", ref comboFilter, 100);
        bool Show(string name) => comboFilter.Length == 0 || name.Contains(comboFilter, StringComparison.OrdinalIgnoreCase);

        if (ImGui.Selectable("No outfit (just the collection)", outfit == null && designName == null))
        {
            rule.OutfitId = null;
            rule.DesignId = null;
            cfg.Save();
        }

        void Outfits(string title, List<Outfit> list)
        {
            if (list.Count == 0)
                return;
            ImGui.TextColored(Theme.Accent, title);
            foreach (var o in list.Where(o => Show(o.Name)))
            {
                if (ImGui.Selectable($"   {o.Name}##o{o.Id}", rule.OutfitId == o.Id))
                {
                    rule.OutfitId = o.Id;
                    rule.DesignId = null;
                    cfg.Save();
                }
            }
        }

        Outfits("Linked to this collection", linked);
        Outfits(linked.Count > 0 ? "Other outfits" : "Outfits", others);

        if (entry.CollectionDesigns.Count > 1)
        {
            ImGui.TextColored(Theme.Accent, "Designs of this collection");
            foreach (var (key, name) in entry.CollectionDesigns.OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase).Where(kv => Show(kv.Value)))
            {
                if (ImGui.Selectable($"   {name}##d{key}", rule.OutfitId == null && rule.DesignId == key))
                {
                    rule.OutfitId = null;
                    rule.DesignId = key;
                    cfg.Save();
                }
            }
        }

        ImGui.EndCombo();
    }

    /// <summary>Real width of an icon button (icons have different widths).</summary>
    private static float IconButtonWidth(FontAwesomeIcon icon)
    {
        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
            return ImGui.CalcTextSize(icon.ToIconString()).X + ImGui.GetStyle().FramePadding.X * 2;
    }

    private void DrawRuleCondition(AutoRule rule)
    {
        var cfg = Plugin.Config;
        var width = Theme.Scale(260);
        switch (rule.Trigger)
        {
            case RuleTrigger.Login:
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Theme.Muted, "(with any character)");
                break;

            case RuleTrigger.JobChange:
            {
                var preview = rule.JobId == 0 ? "Any job" : rule.JobName;
                SearchCombo("##job", preview, width,
                    AutomationService.Jobs().Select(j => (j.Id.ToString(), j.Name)).Prepend(("0", "Any job")),
                    key => key == rule.JobId.ToString(),
                    (key, name) =>
                    {
                        rule.JobId = uint.Parse(key);
                        rule.JobName = rule.JobId == 0 ? string.Empty : name;
                        cfg.Save();
                    });
                break;
            }

            case RuleTrigger.GearsetChange:
            {
                var preview = rule.Gearset == 0 ? "Any gearset"
                    : rule.GearsetName.Length > 0 ? $"{rule.Gearset}: {rule.GearsetName}" : $"Gearset {rule.Gearset}";
                SearchCombo("##gearset", preview, width,
                    AutomationService.Gearsets().Select(g => (g.Number.ToString(), $"{g.Number}: {g.Name}")).Prepend(("0", "Any gearset")),
                    key => key == rule.Gearset.ToString(),
                    (key, name) =>
                    {
                        rule.Gearset = int.Parse(key);
                        var colon = name.IndexOf(": ", StringComparison.Ordinal);
                        rule.GearsetName = rule.Gearset == 0 || colon < 0 ? string.Empty : name[(colon + 2)..];
                        cfg.Save();
                    });
                break;
            }

            case RuleTrigger.EnterZone:
            {
                var preview = rule.ZoneName.Length > 0 ? rule.ZoneName : "Pick a zone …";
                SearchCombo("##zone", preview, width,
                    AutomationService.Zones().Select(z => (z, z)),
                    key => string.Equals(key, rule.ZoneName, StringComparison.OrdinalIgnoreCase),
                    (key, _) =>
                    {
                        rule.ZoneName = key;
                        cfg.Save();
                    });
                ImGui.SameLine();
                if (ImGuiComponents.IconButton("##herezone", FontAwesomeIcon.MapMarkerAlt))
                {
                    var here = AutomationService.ZoneName(Plugin.ClientState.TerritoryType);
                    if (here.Length > 0)
                    {
                        rule.ZoneName = here;
                        rule.TerritoryId = Plugin.ClientState.TerritoryType;
                        cfg.Save();
                    }
                }

                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Use the zone I'm in right now");
                break;
            }
        }
    }

    private void DrawRuleEntryPicker(AutoRule rule)
    {
        var cfg = Plugin.Config;
        var entry = (rule.FromOutfitsTab ? cfg.GlamourOutfits : cfg.Outfits).FirstOrDefault(o => o.Id == rule.EntryId);
        var preview = entry != null ? $"{entry.Name}  ({(rule.FromOutfitsTab ? "Outfits" : "Collections")})"
            : rule.EntryId != null ? "(deleted – pick another one)" : "Pick an entry …";
        if (entry == null)
            ImGui.PushStyleColor(ImGuiCol.Text, rule.EntryId != null ? Theme.Bad : Theme.Muted);
        ImGui.SetNextItemWidth(Theme.Scale(300));
        var open = ImGui.BeginCombo("##entry", preview, ImGuiComboFlags.HeightLarge);
        if (entry == null)
            ImGui.PopStyleColor();
        if (!open)
            return;

        if (ImGui.IsWindowAppearing())
        {
            comboFilter = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##filter", "Search …", ref comboFilter, 100);

        void Group(string title, List<Outfit> list, bool outfitsList)
        {
            ImGui.TextColored(Theme.Accent, title);
            var any = false;
            foreach (var o in list)
            {
                if (comboFilter.Length > 0 && !o.Name.Contains(comboFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                any = true;
                if (ImGui.Selectable($"   {o.Name}##{o.Id}", rule.EntryId == o.Id))
                {
                    if (rule.EntryId != o.Id)
                    {
                        rule.OutfitId = null;
                        rule.DesignId = null;
                    }

                    rule.EntryId = o.Id;
                    rule.FromOutfitsTab = outfitsList;
                    cfg.Save();
                }
            }

            if (!any)
                ImGui.TextColored(Theme.Muted, "   (nothing here)");
        }

        Group("Collections", cfg.Outfits, false);
        Group("Outfits", cfg.GlamourOutfits, true);
        ImGui.EndCombo();
    }

    /// <summary>Combo with a search field. Items are (key, label).</summary>
    private void SearchCombo(string id, string preview, float width, IEnumerable<(string Key, string Label)> items,
        Func<string, bool> isSelected, Action<string, string> pick)
    {
        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo(id, preview, ImGuiComboFlags.HeightLarge))
            return;

        if (ImGui.IsWindowAppearing())
        {
            comboFilter = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##filter", "Search …", ref comboFilter, 100);
        foreach (var (key, label) in items)
        {
            if (comboFilter.Length > 0 && !label.Contains(comboFilter, StringComparison.OrdinalIgnoreCase))
                continue;
            if (ImGui.Selectable($"{label}##{key}", isSelected(key)))
                pick(key, label);
        }

        ImGui.EndCombo();
    }

    // ---------------------------------------------------------------- Header

    private void DrawTitleRow()
    {
        ImGui.SetWindowFontScale(1.35f);
        ImGui.TextColored(Theme.Accent, "Glamfastic");
        ImGui.SetWindowFontScale(1f);

        ImGui.SameLine(0, Theme.Scale(18));
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + Theme.Scale(3));
        Theme.StatusPill("Penumbra", plugin.Penumbra.Available);
        ImGui.SameLine(0, 6);
        Theme.StatusPill("Glamourer", plugin.Glamourer.Available);
        ImGui.SameLine(0, 6);
        Theme.StatusPill("Customize+", plugin.CustomizePlus.Available);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(ExtrasTooltip());

        DrawKoFiButton();

        if (statusMessage.Length > 0 && DateTime.UtcNow - statusTime < TimeSpan.FromSeconds(8))
        {
            Theme.Icon(statusIsError ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.CheckCircle,
                statusIsError ? Theme.Bad : Theme.Good);
            ImGui.SameLine();
            ImGui.TextColored(statusIsError ? Theme.Bad : Theme.Good, statusMessage);
        }
    }

    /// <summary>Small Ko-fi button in the top right corner – visible but out of the way.</summary>
    private void DrawKoFiButton()
    {
        var label = "Ko-fi";
        var width = ImGui.CalcTextSize(label).X + ImGui.GetFrameHeight() + Theme.Scale(12);
        ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), ImGui.GetWindowContentRegionMax().X - width));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(1f, 0.37f, 0.36f, 0.18f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(1f, 0.37f, 0.36f, 0.45f));
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Heart, label) && Plugin.KoFiUrl.Length > 0)
            Dalamud.Utility.Util.OpenLink(Plugin.KoFiUrl);
        ImGui.PopStyleColor(2);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Plugin.KoFiUrl);
    }

    /// <summary>New / random / reload on the left, search takes the rest – nothing gets cut off.</summary>
    private void DrawToolbar()
    {
        ImGui.Spacing();
        var buttonSize = ImGui.GetFrameHeight();
        var newLabel = outfitsTab ? "New outfit" : "New collection";
        var newWidth = ImGui.CalcTextSize(newLabel).X + Theme.Scale(24);
        if (Theme.AccentButton(newLabel, new Vector2(newWidth, buttonSize)))
            AskName(newLabel, outfitsTab ? $"Outfit {CurrentList.Count + 1}" : $"Collection {CurrentList.Count + 1}", CreateOutfit);

        ImGui.SameLine();
        if (ImGuiComponents.IconButton("##savelook", FontAwesomeIcon.UserPlus))
            AskName("Save my look", $"My look {DateTime.Now:yyyy-MM-dd HH:mm}", SaveCurrentLook);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(outfitsTab
                ? "Save my look\nMake a new outfit from what you're wearing right now\n(saved as a new Glamourer design)"
                : "Save my look\nMake a new entry from what you're wearing right now:\ncollection, Glamourer look (as a new design), Customize+ and title");

        ImGui.SameLine();
        if (ImGuiComponents.IconButton("##glamimport", FontAwesomeIcon.FileImport))
        {
            if (outfitsTab)
                OpenGlamourerImport();
            else
                OpenCollectionImport();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(outfitsTab
                ? "Import from Glamourer\nAdd many (or all) of your Glamourer designs at once"
                : "Import from Penumbra\nAdd many (or all) of your Penumbra collections at once");
        DrawGlamourerImportPopup();

        if (plugin.Outfits.ModsActive)
        {
            ImGui.SameLine();
            if (ImGuiComponents.IconButton("##modsoff", FontAwesomeIcon.PuzzlePiece))
            {
                plugin.Outfits.TurnModsOff();
                SetStatus("The outfit's mods are off again. Your collection is back to normal.", false);
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Switch the outfit's mods off again\n(happens on its own when you put on something else from Glamfastic or press Back)");
        }

        ImGui.SameLine();
        var canUndo = plugin.Outfits.CanUndo;
        if (!canUndo)
            ImGui.BeginDisabled();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Undo, "Back"))
        {
            var result = plugin.Outfits.Undo();
            SetStatus(result.Message, !result.Success);
        }

        if (!canUndo)
            ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(canUndo
                ? "Go back to the look you had before the last apply\n(press again to return) · /gf undo"
                : "Apply something first, then you can go back here");

        ImGui.SameLine();
        ImGui.SetNextItemWidth(Math.Max(Theme.Scale(120), ImGui.GetContentRegionAvail().X));
        ImGui.InputTextWithHint("##search", "Search …", ref search, 100);
        ImGui.Spacing();
        DrawMissingPluginNotice();
        DrawConflictNotice();
    }

    /// <summary>A clear note at the top if Penumbra or Glamourer isn't there, so nothing fails silently.</summary>
    private void DrawMissingPluginNotice()
    {
        var missing = new List<string>();
        if (!outfitsTab && !plugin.Penumbra.Available)
            missing.Add("Penumbra isn't installed or not loaded, so collections can't be switched.");
        if (!plugin.Glamourer.Available)
            missing.Add(outfitsTab
                ? "Glamourer isn't installed or not loaded, so these outfits can't be applied."
                : "Glamourer isn't installed or not loaded, so designs can't be applied.");
        if (missing.Count == 0)
            return;

        var pad = Theme.Scale(8);
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var lineHeight = ImGui.GetTextLineHeightWithSpacing();
        var height = pad * 2 + lineHeight * (missing.Count + 1);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(start, start + new Vector2(width, height), Theme.U32(Theme.Bad with { W = 0.15f }), 6f);
        draw.AddRect(start, start + new Vector2(width, height), Theme.U32(Theme.Bad with { W = 0.6f }), 6f);
        ImGui.SetCursorScreenPos(start + new Vector2(pad, pad));
        ImGui.BeginGroup();
        Theme.Icon(FontAwesomeIcon.ExclamationTriangle, Theme.Bad);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Bad, string.Join("\n", missing));
        ImGui.TextColored(Theme.Muted, "Install it through /xlplugins and make sure it's turned on. This note goes away by itself.");
        ImGui.EndGroup();
        ImGui.SetCursorScreenPos(start + new Vector2(0, height + ImGui.GetStyle().ItemSpacing.Y));
    }

    /// <summary>After putting on an outfit: mods in your collection that change the same things.</summary>
    private void DrawConflictNotice()
    {
        var conflicts = plugin.Outfits.Conflicts;
        if (conflicts.Count == 0)
            return;

        var off = plugin.Outfits.ConflictsTurnedOff;
        var color = off ? Theme.Good : new Vector4(1f, 0.75f, 0.3f, 1f);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, color with { W = 0.12f });
        var lines = Math.Min(conflicts.Count, 4) + 2;
        if (ImGui.BeginChild("##conflicts", new Vector2(-1, ImGui.GetTextLineHeightWithSpacing() * lines + ImGui.GetFrameHeight() + Theme.Scale(16)), true))
        {
            Theme.Icon(off ? FontAwesomeIcon.CheckCircle : FontAwesomeIcon.ExclamationTriangle, color);
            ImGui.SameLine();
            ImGui.TextColored(color, off
                ? "These mods from your collection are switched off while you wear this:"
                : "These mods in your collection change the same things as this outfit:");
            foreach (var c in conflicts.Take(4))
                ImGui.TextColored(Theme.Muted, $"   {c.Name}  ({c.What})");
            if (conflicts.Count > 4)
                ImGui.TextColored(Theme.Muted, $"   … and {conflicts.Count - 4} more");

            if (off)
            {
                if (ImGui.Button("Switch them on again"))
                    plugin.Outfits.SetConflictsOff(false);
            }
            else if (Theme.AccentButton("Turn them off", new Vector2(ImGui.CalcTextSize("Turn them off").X + Theme.Scale(24), ImGui.GetFrameHeight())))
            {
                plugin.Outfits.SetConflictsOff(true);
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Only while you wear this outfit. Your collection itself doesn't change.");
            ImGui.SameLine();
            if (ImGui.Button("Hide"))
                plugin.Outfits.DismissConflicts();
        }

        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.Spacing();
    }

    private string ExtrasTooltip()
    {
        static string Line(string name, bool ok) => $"{(ok ? "●" : "○")} {name}{(ok ? string.Empty : " (not loaded)")}";
        return "Customize+ and the other optional plugins:\n"
               + Line("Customize+", plugin.CustomizePlus.Available) + "\n"
               + Line("Honorific", plugin.Honorific.Available) + "\n"
               + Line("Simple Heels", plugin.Heels.Available) + "\n"
               + Line("Moodles", plugin.Moodles.Available);
    }

    // ---------------------------------------------------------------- Glamourer bulk import

    private List<(Guid Id, string Name, string Path)> importDesigns = new();
    private readonly HashSet<Guid> importSelection = new();
    private string importFilter = string.Empty;
    private bool importFolderAsTag = true;
    private bool openImportPopup;
    private bool importCollections;

    private void OpenCollectionImport()
    {
        importCollections = true;
        importDesigns = plugin.Penumbra.Available
            ? plugin.Penumbra.GetCollections().Select(kv => (kv.Key, kv.Value, kv.Value))
                .OrderBy(c => c.Item2, StringComparer.OrdinalIgnoreCase).ToList()
            : new();
        var existing = ImportExisting();
        importSelection.Clear();
        foreach (var d in importDesigns.Where(d => !existing.Contains(d.Id)))
            importSelection.Add(d.Id);
        importFilter = string.Empty;
        openImportPopup = true;
    }

    /// <summary>Designs (Outfits tab) or collections (Collections tab) you already have an entry for.</summary>
    private HashSet<Guid> ImportExisting() => importCollections
        ? Plugin.Config.Outfits.Select(o => o.CollectionId).OfType<Guid>().ToHashSet()
        : Plugin.Config.GlamourOutfits.Select(o => o.DesignId).OfType<Guid>().ToHashSet();

    private void OpenGlamourerImport()
    {
        importCollections = false;
        importDesigns = plugin.Glamourer.Available
            ? plugin.Glamourer.GetDesignsWithPaths().OrderBy(d => d.Path, StringComparer.OrdinalIgnoreCase).ToList()
            : new();
        var existing = Plugin.Config.GlamourOutfits.Select(o => o.DesignId).OfType<Guid>().ToHashSet();
        importSelection.Clear();
        foreach (var d in importDesigns.Where(d => !existing.Contains(d.Id)))
            importSelection.Add(d.Id);
        importFilter = string.Empty;
        openImportPopup = true;
    }

    private void DrawGlamourerImportPopup()
    {
        if (openImportPopup)
        {
            openImportPopup = false;
            ImGui.OpenPopup("Import##glamimportpopup");
        }

        ImGui.SetNextWindowSize(new Vector2(Theme.Scale(460), Theme.Scale(480)), ImGuiCond.Appearing);
        if (!ImGui.BeginPopupModal("Import##glamimportpopup"))
            return;

        var source = importCollections ? "Penumbra" : "Glamourer";
        ImGui.TextColored(Theme.Accent, $"Import from {source}");
        if (!(importCollections ? plugin.Penumbra.Available : plugin.Glamourer.Available))
        {
            ImGui.TextColored(Theme.Bad, $"{source} isn't installed or not loaded.");
        }
        else if (importDesigns.Count == 0)
        {
            ImGui.TextColored(Theme.Muted, importCollections ? "You don't have any Penumbra collections." : "You don't have any Glamourer designs yet.");
        }
        else
        {
            var existing = ImportExisting();
            ImGui.TextWrapped(importCollections
                ? "Pick the collections you want as entries. New ones are already ticked."
                : "Pick the designs you want as outfits. New ones are already ticked.");
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##importfilter", "Search …", ref importFilter, 100);
            var visible = importDesigns.Where(d => !existing.Contains(d.Id)
                                                   && (importFilter.Length == 0 || d.Path.Contains(importFilter, StringComparison.OrdinalIgnoreCase)))
                                       .ToList();
            if (ImGui.SmallButton("Tick all"))
                foreach (var d in visible)
                    importSelection.Add(d.Id);
            ImGui.SameLine();
            if (ImGui.SmallButton("Untick all"))
                foreach (var d in visible)
                    importSelection.Remove(d.Id);
            if (!importCollections)
            {
                ImGui.SameLine();
                ImGui.Checkbox("Glamourer folder becomes a tag", ref importFolderAsTag);
            }

            var footer = ImGui.GetFrameHeightWithSpacing() * 1.6f;
            if (ImGui.BeginChild("##importlist", new Vector2(-1, -footer), true))
            {
                foreach (var d in importDesigns)
                {
                    if (importFilter.Length > 0 && !d.Path.Contains(importFilter, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (existing.Contains(d.Id))
                    {
                        ImGui.TextColored(Theme.Muted, $"   {d.Path}  (already added)");
                        continue;
                    }

                    var ticked = importSelection.Contains(d.Id);
                    if (ImGui.Checkbox($"{d.Path}##{d.Id}", ref ticked))
                    {
                        if (ticked)
                            importSelection.Add(d.Id);
                        else
                            importSelection.Remove(d.Id);
                    }
                }
            }

            ImGui.EndChild();
        }

        var already = ImportExisting();
        var count = importDesigns.Count(d => importSelection.Contains(d.Id) && !already.Contains(d.Id));
        var noun = importCollections ? "entr" : "outfit";
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(count == 0))
        {
            if (Theme.AccentButton(count == 1 ? $"Add 1 {noun}{(importCollections ? "y" : string.Empty)}" : $"Add {count} {noun}{(importCollections ? "ies" : "s")}", new Vector2(Theme.Scale(160), ImGui.GetFrameHeight() * 1.2f)))
            {
                AddImportedDesigns();
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel", new Vector2(Theme.Scale(90), ImGui.GetFrameHeight() * 1.2f)))
            ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    private void AddImportedDesigns()
    {
        var cfg = Plugin.Config;
        var existing = ImportExisting();
        var added = 0;
        if (importCollections)
        {
            foreach (var c in importDesigns.Where(d => importSelection.Contains(d.Id) && !existing.Contains(d.Id)))
            {
                cfg.Outfits.Add(new Outfit { Name = c.Name, CollectionId = c.Id, CollectionName = c.Name });
                added++;
            }

            cfg.Save();
            collections = plugin.Penumbra.GetCollections();
            SetStatus(added == 1 ? "Added 1 collection from Penumbra." : $"Added {added} collections from Penumbra.", false);
            return;
        }

        foreach (var d in importDesigns.Where(d => importSelection.Contains(d.Id) && !existing.Contains(d.Id)))
        {
            var outfit = new Outfit { Name = d.Name, DesignId = d.Id, DesignName = d.Name };
            if (importFolderAsTag)
            {
                var slash = d.Path.LastIndexOf('/');
                var folder = slash > 0 ? d.Path[..slash] : string.Empty;
                var top = folder.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
                if (!string.IsNullOrEmpty(top))
                    outfit.Tags.Add(top);
            }

            cfg.GlamourOutfits.Add(outfit);
            added++;
        }

        cfg.Save();
        designs = plugin.Glamourer.GetDesigns();
        SetStatus(added == 1 ? "Added 1 outfit from Glamourer." : $"Added {added} outfits from Glamourer.", false);
    }

    // ---------------------------------------------------------------- Name prompt

    private string namePromptTitle = string.Empty;
    private string namePromptText = string.Empty;
    private Action<string>? namePromptDone;
    private bool namePromptOpen;
    private bool namePromptTab;

    /// <summary>Asks for a name first, then runs <paramref name="done"/> with it.</summary>
    private void AskName(string title, string suggestion, Action<string> done)
    {
        namePromptTitle = title;
        namePromptText = suggestion;
        namePromptDone = done;
        namePromptTab = outfitsTab;
        namePromptOpen = true;
    }

    private void DrawNamePrompt()
    {
        if (namePromptOpen)
        {
            namePromptOpen = false;
            ImGui.OpenPopup("##nameprompt");
        }

        ImGui.SetNextWindowSize(new Vector2(Theme.Scale(340), 0), ImGuiCond.Appearing);
        if (!ImGui.BeginPopupModal("##nameprompt", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize))
            return;

        ImGui.TextColored(Theme.Accent, namePromptTitle);
        ImGui.TextUnformatted("Name:");
        ImGui.SetNextItemWidth(Theme.Scale(320));
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        var enter = ImGui.InputText("##namepromptinput", ref namePromptText, 100, ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
        var name = namePromptText.Trim();
        ImGui.Spacing();
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(name.Length == 0))
        {
            if ((Theme.AccentButton("Save", new Vector2(Theme.Scale(100), ImGui.GetFrameHeight())) || enter) && name.Length > 0)
            {
                var done = namePromptDone;
                namePromptDone = null;
                ImGui.CloseCurrentPopup();
                var tab = outfitsTab;
                outfitsTab = namePromptTab;
                done?.Invoke(name);
                outfitsTab = tab;
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel", new Vector2(Theme.Scale(100), ImGui.GetFrameHeight())) || ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            namePromptDone = null;
            ImGui.CloseCurrentPopup();
        }

        ImGui.EndPopup();
    }

    private void SaveCurrentLook(string name)
    {
        var list = CurrentList;
        var (outfit, message) = plugin.Outfits.CaptureCurrentLook(outfitsTab, name);
        SetStatus(message, outfit == null);
        if (outfit == null)
            return;
        if (TagFilter != null)
            outfit.Tags.Add(TagFilter);
        list.Add(outfit);
        Plugin.Config.Save();
        selectedId = outfit.Id;
        designs = plugin.Glamourer.GetDesigns();
    }

    private void CreateOutfit(string name)
    {
        var cfg = Plugin.Config;
        var list = CurrentList;
        var outfit = new Outfit { Name = name };
        list.Add(outfit);
        cfg.Save();
        selectedId = outfit.Id;
    }

    // ---------------------------------------------------------------- Outfits

    private void DrawOutfits()
    {
        var cfg = Plugin.Config;
        var detailWidth = Theme.Scale(340);
        var listWidth = Math.Max(Theme.Scale(180), ImGui.GetContentRegionAvail().X - detailWidth - ImGui.GetStyle().ItemSpacing.X);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12, 12));
        if (ImGui.BeginChild("##list", new Vector2(listWidth, 0), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (CurrentList.Count == 0)
                DrawEmptyState();
            else
                DrawOutfitGrid();

            if (draggingId != null)
            {
                if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
                    draggingId = null;
                else if (CurrentList.FirstOrDefault(o => o.Id == draggingId) is { } dragged)
                    ImGui.SetTooltip($"Moving \"{dragged.Name}\" – drop it on another card");
            }
        }

        ImGui.EndChild();
        ImGui.SameLine();

        var detailsFlags = ImGuiWindowFlags.AlwaysUseWindowPadding | (blockDetailsScroll ? ImGuiWindowFlags.NoScrollWithMouse : ImGuiWindowFlags.None);
        blockDetailsScroll = false;
        if (ImGui.BeginChild("##details", new Vector2(0, 0), false, detailsFlags))
        {
            var chosen = CurrentList.Where(o => Multi.Contains(o.Id)).ToList();
            var selected = CurrentList.FirstOrDefault(o => o.Id == selectedId);
            if (chosen.Count > 1)
                DrawBulkActions(chosen);
            else if (selected == null)
                DrawCenteredHint(FontAwesomeIcon.HandPointer, "Pick an outfit on the left", "or create a new one.");
            else
                DrawDetails(selected);
        }

        ImGui.EndChild();
        ImGui.PopStyleVar();
    }

    private void DrawEmptyState()
    {
        if (outfitsTab)
            DrawCenteredHint(FontAwesomeIcon.Tshirt, "No outfits yet", "Save your Glamourer designs here, each with a photo.");
        else
            DrawCenteredHint(FontAwesomeIcon.LayerGroup, "Nothing here yet", "Link a Penumbra collection, a design and more, with a photo.");
        var width = Theme.Scale(180);
        ImGui.SetCursorPosX((ImGui.GetContentRegionAvail().X - width) / 2f + ImGui.GetStyle().WindowPadding.X);
        if (Theme.AccentButton(outfitsTab ? "Create first outfit" : "Create first entry", new Vector2(width, ImGui.GetFrameHeight() * 1.3f)))
            AskName(outfitsTab ? "New outfit" : "New collection", outfitsTab ? "Outfit 1" : "Collection 1", CreateOutfit);
        ImGui.SetCursorPosX((ImGui.GetContentRegionAvail().X - width) / 2f + ImGui.GetStyle().WindowPadding.X);
        if (ImGui.Button(outfitsTab ? "Import from Glamourer" : "Import from Penumbra", new Vector2(width, ImGui.GetFrameHeight() * 1.3f)))
        {
            if (outfitsTab)
                OpenGlamourerImport();
            else
                OpenCollectionImport();
        }
    }

    private static void DrawCenteredHint(FontAwesomeIcon icon, string title, string text)
    {
        var avail = ImGui.GetContentRegionAvail();
        var start = ImGui.GetCursorScreenPos();
        var center = start + new Vector2(avail.X / 2f, avail.Y * 0.38f);
        var draw = ImGui.GetWindowDrawList();
        Theme.DrawIcon(draw, icon, center, Theme.U32(Theme.AccentSoft with { W = 0.6f }), big: true);

        var titleSize = ImGui.CalcTextSize(title);
        draw.AddText(Theme.Snap(center + new Vector2(-titleSize.X / 2f, Theme.Scale(40))), Theme.U32(new Vector4(0.92f, 0.9f, 0.95f, 1f)), title);
        var textSize = ImGui.CalcTextSize(text);
        draw.AddText(Theme.Snap(center + new Vector2(-textSize.X / 2f, Theme.Scale(40) + titleSize.Y + 4)), Theme.U32(Theme.Muted), text);
        ImGui.SetCursorScreenPos(new Vector2(start.X, center.Y + Theme.Scale(40) + titleSize.Y * 2 + 20));
    }

    private IEnumerable<Outfit> FilteredOutfits()
    {
        var term = search.Trim();
        return CurrentList.Where(o => term.Length == 0
            || o.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || o.Tags.Any(t => t.Contains(term, StringComparison.OrdinalIgnoreCase))
            || o.CollectionName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || o.DesignName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || o.ProfileName.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    // Tag filter per tab (null = show everything).
    private string? tagFilterCollections;
    private string? tagFilterOutfits;

    private string? TagFilter
    {
        get => outfitsTab ? tagFilterOutfits : tagFilterCollections;
        set
        {
            if (outfitsTab)
                tagFilterOutfits = value;
            else
                tagFilterCollections = value;
        }
    }

    /// <summary>Clickable tag chips above the cards. Only shown if there are tags.</summary>
    private void DrawTagChips()
    {
        var tags = CurrentList.SelectMany(o => o.Tags)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (tags.Count == 0)
        {
            TagFilter = null;
            return;
        }

        if (TagFilter != null && !tags.Contains(TagFilter, StringComparer.OrdinalIgnoreCase))
            TagFilter = null;

        var maxX = ImGui.GetWindowPos().X + ImGui.GetContentRegionMax().X;
        var first = true;
        foreach (var tag in tags.Prepend(null))
        {
            var text = tag ?? "All";
            var width = ImGui.CalcTextSize(text).X + ImGui.GetStyle().FramePadding.X * 2;
            if (!first)
            {
                if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width < maxX)
                    ImGui.SameLine();
            }

            first = false;
            var active = string.Equals(TagFilter, tag, StringComparison.OrdinalIgnoreCase);
            ImGui.PushStyleColor(ImGuiCol.Button, active ? Theme.Accent : new Vector4(1f, 1f, 1f, 0.07f));
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 12f);
            if (ImGui.SmallButton($"{text}##chip_{tag}"))
                TagFilter = active || tag == null ? null : tag;
            ImGui.PopStyleVar();
            ImGui.PopStyleColor();
        }

        ImGui.Spacing();
        ImGui.Spacing();
    }

    private void DrawOutfitGrid()
    {
        DrawTagChips();
        var tag = TagFilter;
        var outfits = FilteredOutfits().Where(o => tag == null || o.HasTag(tag)).ToList();
        if (outfits.Count == 0)
        {
            DrawCenteredHint(FontAwesomeIcon.Search, "Nothing found", "Try a different search or tag.");
            return;
        }

        DrawCards(outfits);
    }

    private Guid? draggingId;

    /// <summary>Moves a card to the place of another one.</summary>
    // ---------------------------------------------------------------- Multi-select

    private readonly HashSet<Guid> multiCollections = new();
    private readonly HashSet<Guid> multiOutfits = new();
    private HashSet<Guid> Multi => outfitsTab ? multiOutfits : multiCollections;
    private List<Outfit> lastShown = new();
    private string bulkTag = string.Empty;

    /// <summary>Ctrl+click adds/removes a card, Shift+click selects everything between. Plain click = just this one.</summary>
    private void SelectCard(Outfit outfit)
    {
        var io = ImGui.GetIO();
        var multi = Multi;
        if (io.KeyCtrl)
        {
            if (multi.Count == 0 && selectedId is { } current && current != outfit.Id)
                multi.Add(current);
            if (!multi.Add(outfit.Id))
                multi.Remove(outfit.Id);
            selectedId = outfit.Id;
        }
        else if (io.KeyShift && selectedId is { } anchor)
        {
            var a = lastShown.FindIndex(o => o.Id == anchor);
            var b = lastShown.FindIndex(o => o.Id == outfit.Id);
            if (a >= 0 && b >= 0)
            {
                foreach (var o in lastShown.Skip(Math.Min(a, b)).Take(Math.Abs(a - b) + 1))
                    multi.Add(o.Id);
            }
        }
        else
        {
            multi.Clear();
            selectedId = outfit.Id;
        }
    }

    /// <summary>Right side when several cards are selected: do things with all of them at once.</summary>
    private void DrawBulkActions(List<Outfit> chosen)
    {
        var cfg = Plugin.Config;
        ImGui.SetWindowFontScale(1.2f);
        ImGui.TextUnformatted($"{chosen.Count} selected");
        ImGui.SetWindowFontScale(1f);
        ImGui.TextColored(Theme.Muted, "Ctrl+click adds or removes cards, Shift+click selects a range.\nDrag one of them to move them all.");
        ImGui.Spacing();

        foreach (var o in chosen.Take(12))
            ImGui.TextColored(Theme.Muted, $"   {o.Name}");
        if (chosen.Count > 12)
            ImGui.TextColored(Theme.Muted, $"   … and {chosen.Count - 12} more");
        ImGui.Spacing();

        var allFav = chosen.All(o => o.Favorite);
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Star, allFav ? "Remove from favorites" : "Make favorites"))
        {
            foreach (var o in chosen)
                o.Favorite = !allFav;
            cfg.Save();
        }

        ImGui.SetNextItemWidth(Theme.Scale(180));
        ImGui.InputTextWithHint("##bulktag", "Tag, e.g. Casual", ref bulkTag, 40);
        ImGui.SameLine();
        if (ImGui.Button("Add tag") && bulkTag.Trim().Length > 0)
        {
            foreach (var o in chosen.Where(o => !o.HasTag(bulkTag.Trim())))
                o.Tags.Add(bulkTag.Trim());
            cfg.Save();
        }

        ImGui.SameLine();
        if (ImGui.Button("Remove tag") && bulkTag.Trim().Length > 0)
        {
            foreach (var o in chosen)
                o.Tags.RemoveAll(t => string.Equals(t, bulkTag.Trim(), StringComparison.OrdinalIgnoreCase));
            cfg.Save();
        }

        if (outfitsTab)
        {
            ImGui.SetNextItemWidth(Theme.Scale(260));
            if (ImGui.BeginCombo("##bulkparent", "Put under a collection …", ImGuiComboFlags.HeightLarge))
            {
                if (ImGui.Selectable("(none)"))
                {
                    foreach (var o in chosen)
                        o.ParentId = null;
                    cfg.Save();
                }

                foreach (var entry in cfg.Outfits)
                {
                    if (ImGui.Selectable($"{entry.Name}##{entry.Id}"))
                    {
                        foreach (var o in chosen)
                            o.ParentId = entry.Id;
                        cfg.Save();
                    }
                }

                ImGui.EndCombo();
            }
        }

        ImGui.Spacing();
        if (ImGui.Button("Clear selection"))
            Multi.Clear();
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.Bad with { W = 0.5f });
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Trash, $"Delete {chosen.Count}") && ImGui.GetIO().KeyCtrl)
        {
            foreach (var o in chosen)
            {
                CameraService.RemoveAllImages(o);
                CurrentList.Remove(o);
                foreach (var child in cfg.GlamourOutfits.Where(c => c.ParentId == o.Id))
                    child.ParentId = null;
            }

            Multi.Clear();
            selectedId = null;
            cfg.Save();
        }

        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Hold Ctrl and click to delete all selected");
    }

    private void MoveCard(Guid sourceId, Outfit target)
    {
        var list = CurrentList;
        var source = list.FirstOrDefault(o => o.Id == sourceId);
        if (source == null || source == target)
            return;

        // Several selected: move all of them (in their order) to the target.
        if (Multi.Count > 1 && Multi.Contains(sourceId) && !Multi.Contains(target.Id))
        {
            var moving = list.Where(o => Multi.Contains(o.Id)).ToList();
            var targetFrom = list.IndexOf(target);
            var sourceBefore = list.IndexOf(source) < targetFrom;
            list.RemoveAll(o => Multi.Contains(o.Id));
            var at = list.IndexOf(target) + (sourceBefore ? 1 : 0);
            list.InsertRange(at, moving);
            Plugin.Config.Save();
            return;
        }

        var from = list.IndexOf(source);
        var to = list.IndexOf(target);
        list.RemoveAt(from);
        to = list.IndexOf(target);
        list.Insert(from < to + 1 ? to + 1 : to, source);
        Plugin.Config.Save();
    }

    /// <summary>Linked things that don't exist anymore (deleted in the other plugin).</summary>
    private List<string> BrokenLinks(Outfit outfit)
    {
        var list = new List<string>();
        if (outfit.CollectionId is { } c && plugin.Penumbra.Available && collections.Count > 0 && !collections.ContainsKey(c))
            list.Add($"• Collection \"{outfit.CollectionName}\" doesn't exist in Penumbra anymore");
        if (outfit.DesignId is { } d && plugin.Glamourer.Available && designs.Count > 0 && !designs.ContainsKey(d))
            list.Add($"• Design \"{outfit.DesignName}\" doesn't exist in Glamourer anymore");
        if (outfit.ProfileId is { } p && plugin.CustomizePlus.Available && profiles.Count > 0 && !profiles.ContainsKey(p))
            list.Add($"• Customize+ profile \"{outfit.ProfileName}\" doesn't exist anymore");
        if (outfit.MoodleId is { } m && plugin.Moodles.Available && moodles.Count > 0 && !moodles.ContainsKey(m))
            list.Add($"• Moodles \"{outfit.MoodleName}\" doesn't exist anymore");
        if (plugin.Penumbra.Available && modList.Count > 0)
        {
            foreach (var mod in outfit.Mods.Where(m => !modList.ContainsKey(m.Directory)))
                list.Add($"• Mod \"{mod.Name}\" isn't installed anymore");
        }

        return list;
    }

    private void DrawCards(List<Outfit> outfits)
    {
        var width = Plugin.Config.ThumbnailSize * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;
        var cardSize = new Vector2(width, width * 4f / 3f);
        var spacing = Theme.Scale(10);
        var perRow = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + spacing) / (cardSize.X + spacing)));

        // Favorites always on top. Stable sort, so your own order stays otherwise.
        outfits = outfits.OrderByDescending(o => o.Favorite).ToList();
        lastShown = outfits;

        for (var i = 0; i < outfits.Count; i++)
        {
            if (i % perRow != 0)
                ImGui.SameLine(0, spacing);
            DrawCard(outfits[i], cardSize);
        }
    }

    private static List<FontAwesomeIcon> CardBadges(Outfit outfit)
    {
        var list = new List<FontAwesomeIcon>();
        if (outfit.CollectionId != null)
            list.Add(FontAwesomeIcon.LayerGroup);
        if (outfit.DesignId != null)
            list.Add(FontAwesomeIcon.Tshirt);
        if (outfit.ProfileId != null || outfit.ProfileOff)
            list.Add(FontAwesomeIcon.User);
        if (outfit.Title.Length > 0)
            list.Add(FontAwesomeIcon.Crown);
        if (outfit.Mods.Count > 0)
            list.Add(FontAwesomeIcon.PuzzlePiece);
        if (Plugin.Config.Outfits.Contains(outfit) && Plugin.Config.GlamourOutfits.Any(o => o.ParentId == outfit.Id))
            list.Add(FontAwesomeIcon.FolderOpen);
        if (outfit.MoodleId != null)
            list.Add(FontAwesomeIcon.Smile);
        return list;
    }

    /// <summary>Right-click menu on a card: quick edits and actions.</summary>
    private void DrawCardMenu(Outfit outfit)
    {
        var cfg = Plugin.Config;
        var fieldWidth = Theme.Scale(240);

        ImGui.TextColored(Theme.Muted, "Name");
        var name = outfit.Name;
        ImGui.SetNextItemWidth(fieldWidth);
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        if (ImGui.InputText("##ctxname", ref name, 100))
            outfit.Name = name;
        if (ImGui.IsItemDeactivatedAfterEdit())
            cfg.Save();

        if (!outfitsTab)
        {
            ImGui.TextColored(Theme.Muted, "Collection");
            DrawPicker("ctxcollection", outfit.CollectionId, outfit.CollectionName, fieldWidth,
                plugin.Penumbra.Available, "Penumbra",
                () => collections = plugin.Penumbra.GetCollections(), () => collections,
                (id, n) =>
                {
                    outfit.CollectionId = id;
                    outfit.CollectionName = n;
                });
        }

        ImGui.TextColored(Theme.Muted, "Outfit (Glamourer design)");
        DrawPicker("ctxdesign", outfit.DesignId, outfit.DesignName, fieldWidth,
            plugin.Glamourer.Available, "Glamourer",
            () => designs = plugin.Glamourer.GetDesigns(), () => designs,
            (id, n) =>
            {
                outfit.DesignId = id;
                outfit.ModsDetected = false;
                outfit.DesignName = n;
            });

        ImGui.Separator();
        if (ImGui.Selectable("Apply"))
            ApplyOutfit(outfit);
        if (ImGui.Selectable("Take photo"))
            plugin.Camera.Begin(outfit);
        if (ImGui.Selectable("Upload picture …"))
            OpenUpload(outfit);
        var shownFile = CurrentImageFile(outfit, out var shownIndex, out _);
        if (shownIndex > 0 && shownFile != null && ImGui.Selectable("Make this the main picture"))
        {
            CameraService.MakeMainImage(outfit, shownFile);
            photoIndex[outfit.Id] = 0;
        }
        if (ImGui.Selectable("Duplicate"))
            Duplicate(outfit);
        if (ImGui.Selectable("Put on a random one"))
        {
            var random = outfitsTab ? plugin.Outfits.PickRandomOutfit() : plugin.Outfits.PickRandom(TagFilter);
            if (random != null)
            {
                selectedId = random.Id;
                ApplyOutfit(random);
            }
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(TagFilter != null && !outfitsTab ? $"Random entry with the tag \"{TagFilter}\"" : "Random entry from this tab\n/gf random does the same");
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Bad);
        if (ImGui.Selectable("Delete (hold Ctrl)", false, ImGuiSelectableFlags.DontClosePopups) && ImGui.GetIO().KeyCtrl)
        {
            CameraService.RemoveAllImages(outfit);
            CurrentList.Remove(outfit);
            cfg.Save();
            if (selectedId == outfit.Id)
                selectedId = null;
            ImGui.CloseCurrentPopup();
        }

        ImGui.PopStyleColor();
    }

    private readonly Dalamud.Interface.ImGuiFileDialog.FileDialogManager fileDialog = new();

    private void OpenUpload(Outfit outfit)
    {
        fileDialog.OpenFileDialog("Pick a picture for " + outfit.Name, "Pictures{.png,.jpg,.jpeg}", (ok, path) =>
        {
            if (!ok || string.IsNullOrEmpty(path))
                return;
            var error = CameraService.ImportImage(outfit, path);
            SetStatus(error ?? $"Picture added to \"{outfit.Name}\".", error != null);
        });
    }

    /// <summary>Picture height for a given width: follows the photo so it's never cut off.</summary>
    private static float PictureHeight(Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap? wrap, float width)
    {
        if (wrap == null || wrap.Width == 0)
            return width * 4f / 3f;
        return Math.Clamp(width * wrap.Height / wrap.Width, width * 0.5f, width * 2.2f);
    }

    private void DrawCard(Outfit outfit, Vector2 baseSize)
    {
        var draw = ImGui.GetWindowDrawList();
        var wrap = GetImage(outfit);
        var pictureHeight = PictureHeight(wrap, baseSize.X);
        var badges = CardBadges(outfit);
        var lineHeight = ImGui.GetTextLineHeight();
        var barHeight = lineHeight + Theme.Scale(10) + (badges.Count > 0 ? lineHeight + Theme.Scale(4) : 0);
        var size = new Vector2(baseSize.X, pictureHeight + barHeight);
        var min = ImGui.GetCursorScreenPos();
        var max = min + size;
        var pictureMax = new Vector2(max.X, min.Y + pictureHeight);
        const float rounding = 8f;

        var clicked = ImGui.InvisibleButton($"##card_{outfit.Id}", size);
        var hovered = ImGui.IsItemHovered();
        var cardFile = CurrentImageFile(outfit, out var photoIdx, out var photoCount);
        var arrow = DrawPhotoArrowsHitTest(min, pictureMax, photoCount, hovered && draggingId == null);

        // Star (favorite) sits at the left of the name bar.
        var starCenter = new Vector2(min.X + Theme.Scale(14), min.Y + pictureHeight + Theme.Scale(5) + lineHeight / 2f);
        var starHalf = new Vector2(Theme.Scale(10));
        var starHovered = hovered && ImGui.IsMouseHoveringRect(starCenter - starHalf, starCenter + starHalf);

        if (clicked && arrow != 0 && draggingId == null)
        {
            FlipPhoto(outfit, arrow);
        }
        else if (clicked && starHovered && draggingId == null)
        {
            outfit.Favorite = !outfit.Favorite;
            Plugin.Config.Save();
        }
        else if (clicked && draggingId == null)
        {
            SelectCard(outfit);
        }

        if (hovered && !starHovered && arrow == 0 && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            ApplyOutfit(outfit);

        // Drag & drop: hold the mouse on a card and drag it onto another one.
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 8f))
            draggingId = outfit.Id;
        var dropTarget = draggingId != null && draggingId != outfit.Id
                         && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
        if (dropTarget && ImGui.IsMouseReleased(ImGuiMouseButton.Left))
            MoveCard(draggingId!.Value, outfit);

        if (ImGui.BeginPopupContextItem($"##ctx_{outfit.Id}"))
        {
            DrawCardMenu(outfit);
            ImGui.EndPopup();
        }

        // Card background + picture (the whole photo, sized to fit exactly)
        draw.AddRectFilled(min, max, Theme.U32(new Vector4(1f, 1f, 1f, 0.05f)), rounding);
        if (wrap != null)
            Theme.ImageCover(draw, wrap.Handle, new Vector2(wrap.Width, wrap.Height), min, pictureMax, rounding, ImDrawFlags.RoundCornersTop, ViewFor(outfit, cardFile));
        else
            Theme.DrawIcon(draw, FontAwesomeIcon.Camera, min + new Vector2(baseSize.X / 2f, pictureHeight / 2f), Theme.U32(Theme.Muted with { W = 0.5f }), big: true);

        // Name below the picture, so nothing covers the photo
        var barMin = new Vector2(min.X, pictureMax.Y);
        draw.AddRectFilled(barMin, max, Theme.U32(new Vector4(0.05f, 0.04f, 0.07f, 0.85f)), rounding, ImDrawFlags.RoundCornersBottom);
        var name = Theme.Ellipsize(outfit.Name, size.X - Theme.Scale(60));
        var nameSize = ImGui.CalcTextSize(name);
        var nameY = barMin.Y + Theme.Scale(5);
        draw.AddText(Theme.Snap(new Vector2(min.X + (size.X - nameSize.X) / 2f, nameY)), 0xFFFFFFFF, name);

        var starColor = outfit.Favorite ? new Vector4(1f, 0.82f, 0.3f, 1f) : Theme.Muted with { W = starHovered ? 0.9f : 0.45f };
        Theme.DrawIcon(draw, FontAwesomeIcon.Star, starCenter, Theme.U32(starColor));
        if (starHovered)
            ImGui.SetTooltip(outfit.Favorite ? "Remove from favorites" : "Add to favorites");

        var broken = BrokenLinks(outfit);
        var warnCenter = new Vector2(max.X - Theme.Scale(14), starCenter.Y);
        var warnHovered = false;
        if (broken.Count > 0)
        {
            Theme.DrawIcon(draw, FontAwesomeIcon.ExclamationTriangle, warnCenter, Theme.U32(Theme.Bad));
            warnHovered = hovered && ImGui.IsMouseHoveringRect(warnCenter - starHalf, warnCenter + starHalf);
            if (warnHovered)
                ImGui.SetTooltip("This won't fully work:\n" + string.Join("\n", broken));
        }

        // Little icons for what's linked – in the bar below the photo, so they don't cover it
        if (badges.Count > 0)
        {
            var step = ImGui.GetFontSize() * 1.4f;
            var y = nameY + lineHeight + Theme.Scale(4) + lineHeight / 2f;
            var x = min.X + (size.X - step * (badges.Count - 1)) / 2f;
            foreach (var icon in badges)
            {
                Theme.DrawIcon(draw, icon, new Vector2(x, y), Theme.U32(Theme.Accent));
                x += step;
            }
        }

        // Hover / selection
        var selected = outfit.Id == selectedId || Multi.Contains(outfit.Id);
        if (dropTarget)
        {
            draw.AddRectFilled(new Vector2(min.X - Theme.Scale(6), min.Y), new Vector2(min.X - Theme.Scale(3), max.Y), Theme.U32(Theme.Accent), 2f);
        }
        else if (hovered && draggingId == null && !starHovered && !warnHovered)
        {
            draw.AddRectFilled(min, pictureMax, Theme.U32(new Vector4(0f, 0f, 0f, 0.25f)), rounding, ImDrawFlags.RoundCornersTop);
            var center = min + new Vector2(size.X / 2f, pictureHeight / 2f);
            draw.AddCircleFilled(center, Theme.Scale(20), Theme.U32(Theme.AccentDark with { W = 0.9f }));
            Theme.DrawIcon(draw, FontAwesomeIcon.Play, center + new Vector2(1, 0), 0xFFFFFFFF);
            if (arrow != 0)
                ImGui.SetTooltip(arrow < 0 ? "Previous picture" : "Next picture");
            else
            {
                var linkedNames = outfitsTab ? new List<string>() : LinkedOutfits(outfit).Select(o => o.Name).ToList();
                var extra = linkedNames.Count > 0 ? $"\nOutfits: {string.Join(", ", linkedNames)}" : string.Empty;
                ImGui.SetTooltip($"{outfit.Name}{extra}\n\nDouble-click to apply · Right-click for more\nCtrl+click to select several, Shift+click to select a range");
            }
        }

        DrawPhotoArrows(draw, min, pictureMax, photoIdx, photoCount, hovered && draggingId == null);

        if (selected)
            draw.AddRect(min, max, Theme.U32(Theme.Accent), rounding, ImDrawFlags.None, 2.5f);
        else if (hovered)
            draw.AddRect(min, max, Theme.U32(Theme.AccentSoft), rounding, ImDrawFlags.None, 1.5f);
    }

    private Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap? GetImage(Outfit outfit)
    {
        var path = ImagePath(outfit);
        return path == null ? null : Plugin.TextureProvider.GetFromFileAbsolute(path).GetWrapOrDefault();
    }

    private string? ImagePath(Outfit outfit)
    {
        var path = CameraService.PhotoPath(CurrentImageFile(outfit, out _, out _));
        return path != null && File.Exists(path) ? path : null;
    }

    private static int DrawPhotoArrowsHitTest(Vector2 min, Vector2 max, int count, bool hovered)
    {
        if (count < 2 || !hovered)
            return 0;
        var radius = Theme.Scale(13);
        var midY = (min.Y + max.Y) / 2f;
        var mouse = ImGui.GetMousePos();
        if (Vector2.Distance(mouse, new Vector2(min.X + radius + Theme.Scale(4), midY)) <= radius + 2)
            return -1;
        if (Vector2.Distance(mouse, new Vector2(max.X - radius - Theme.Scale(4), midY)) <= radius + 2)
            return 1;
        return 0;
    }

    /// <summary>Arrows left/right on a picture plus "2 / 3". Returns -1/+1 if an arrow is hovered.</summary>
    private static int DrawPhotoArrows(ImDrawListPtr draw, Vector2 min, Vector2 max, int index, int count, bool hovered)
    {
        if (count < 2)
            return 0;

        var radius = Theme.Scale(13);
        var midY = (min.Y + max.Y) / 2f;
        var left = new Vector2(min.X + radius + Theme.Scale(4), midY);
        var right = new Vector2(max.X - radius - Theme.Scale(4), midY);
        var mouse = ImGui.GetMousePos();
        var overLeft = hovered && Vector2.Distance(mouse, left) <= radius + 2;
        var overRight = hovered && Vector2.Distance(mouse, right) <= radius + 2;

        if (hovered)
        {
            draw.AddCircleFilled(left, radius, Theme.U32(new Vector4(0f, 0f, 0f, overLeft ? 0.8f : 0.5f)));
            draw.AddCircleFilled(right, radius, Theme.U32(new Vector4(0f, 0f, 0f, overRight ? 0.8f : 0.5f)));
            Theme.DrawIcon(draw, FontAwesomeIcon.ChevronLeft, left, 0xFFFFFFFF);
            Theme.DrawIcon(draw, FontAwesomeIcon.ChevronRight, right, 0xFFFFFFFF);
        }

        // Little counter at the bottom, always visible so you know there are more pictures.
        var label = index == 0 ? $"\u2605 1 / {count}" : $"{index + 1} / {count}";
        var size = ImGui.CalcTextSize(label);
        var pos = new Vector2((min.X + max.X - size.X) / 2f, max.Y - size.Y - Theme.Scale(8));
        draw.AddRectFilled(pos - new Vector2(Theme.Scale(6), Theme.Scale(2)), pos + size + new Vector2(Theme.Scale(6), Theme.Scale(2)),
            Theme.U32(new Vector4(0f, 0f, 0f, 0.6f)), Theme.Scale(8));
        draw.AddText(Theme.Snap(pos), 0xFFFFFFFF, label);

        return overLeft ? -1 : overRight ? 1 : 0;
    }

    // ---------------------------------------------------------------- Details

    private void DrawDetails(Outfit outfit)
    {
        var cfg = Plugin.Config;
        var width = ImGui.GetContentRegionAvail().X;

        // Name
        ImGui.SetWindowFontScale(1.2f);
        var name = outfit.Name;
        ImGui.SetNextItemWidth(-1);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector4.Zero);
        if (ImGui.InputText("##name", ref name, 100))
            outfit.Name = name;
        ImGui.PopStyleColor();
        if (ImGui.IsItemDeactivatedAfterEdit())
            cfg.Save();
        if (ImGui.IsItemHovered() && !ImGui.IsItemActive())
            ImGui.SetTooltip("Click to rename");
        ImGui.SetWindowFontScale(1f);

        var brokenLinks = BrokenLinks(outfit);
        if (brokenLinks.Count > 0)
        {
            Theme.Icon(FontAwesomeIcon.ExclamationTriangle, Theme.Bad);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Bad, "This won't fully work:");
            foreach (var line in brokenLinks)
                ImGui.TextColored(Theme.Bad, line);
            ImGui.Spacing();
        }

        // Preview: sized to the photo, so the whole picture shows and there's no border.
        var wrap = GetImage(outfit);
        var maxPreviewHeight = Theme.Scale(380);
        var previewSize = new Vector2(width, PictureHeight(wrap, width));
        if (previewSize.Y > maxPreviewHeight)
            previewSize = new Vector2(previewSize.X * maxPreviewHeight / previewSize.Y, maxPreviewHeight);
        var start = ImGui.GetCursorScreenPos();
        var min = start + new Vector2((width - previewSize.X) / 2f, 0);
        var max = min + previewSize;
        var draw = ImGui.GetWindowDrawList();
        var currentFile = CurrentImageFile(outfit, out var photoIdx, out var photoCount);
        if (wrap != null)
        {
            Theme.ImageCover(draw, wrap.Handle, new Vector2(wrap.Width, wrap.Height), min, max, 8f, ImDrawFlags.RoundCornersAll, ViewFor(outfit, currentFile));
        }
        else
        {
            draw.AddRectFilled(min, max, Theme.U32(new Vector4(0f, 0f, 0f, 0.25f)), 8f);
            Theme.DrawIcon(draw, FontAwesomeIcon.Camera, min + previewSize / 2f - new Vector2(0, Theme.Scale(14)), Theme.U32(Theme.Muted with { W = 0.5f }), big: true);
            const string hint = "No photo yet";
            var hs = ImGui.CalcTextSize(hint);
            draw.AddText(Theme.Snap(min + new Vector2((previewSize.X - hs.X) / 2f, previewSize.Y / 2f + Theme.Scale(16))), Theme.U32(Theme.Muted), hint);
        }

        ImGui.SetCursorScreenPos(min);
        var previewClicked = ImGui.InvisibleButton("##preview", previewSize);
        var previewHovered = ImGui.IsItemHovered();
        var canZoom = wrap != null && currentFile != null;
        if (canZoom)
            ZoomPreview(outfit, currentFile!, new Vector2(wrap!.Width, wrap.Height), previewSize, previewHovered);
        if (previewClicked)
        {
            if (!photoDragged)
            {
                var step = DrawPhotoArrowsHitTest(min, max, photoCount, true);
                if (step != 0)
                    FlipPhoto(outfit, step);
            }
            else
            {
                Plugin.Config.Save();
            }
        }

        if (!ImGui.IsItemActive())
            photoDragged = false;

        var overArrow = DrawPhotoArrowsHitTest(min, max, photoCount, previewHovered);
        DrawPhotoArrows(draw, min, max, photoIdx, photoCount, previewHovered);
        if (overArrow != 0)
            ImGui.SetTooltip(overArrow < 0 ? "Previous picture" : "Next picture");
        else if (previewHovered && !photoDragged && canZoom)
            ImGui.SetTooltip("Scroll to zoom in, drag to move. The card shows this part." + (photoCount > 1 ? (photoIdx == 0 ? "\nThis is the main picture." : "\nUse the star button below to make this the main picture.") : string.Empty));
        else if (previewHovered && photoCount > 1)
            ImGui.SetTooltip(photoIdx == 0 ? "This is the main picture" : "Use the star button below to make this the main picture");
        ImGui.SetCursorScreenPos(start + new Vector2(0, previewSize.Y + ImGui.GetStyle().ItemSpacing.Y));

        // Photo buttons below the picture, so they don't cover it
        var photoLabel = wrap == null ? "Take photo" : "Add photo";
        if (Theme.AccentButton(photoLabel, new Vector2(ImGui.CalcTextSize(photoLabel).X + Theme.Scale(24), ImGui.GetFrameHeight())))
            plugin.Camera.Begin(outfit);
        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Upload, "Upload"))
            OpenUpload(outfit);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Use a picture from your PC (PNG or JPG)");
        if (ImagePath(outfit) is { } imagePath)
        {
            if (ViewFor(outfit, currentFile) is { IsDefault: false })
            {
                ImGui.SameLine();
                if (ImGuiComponents.IconButton("##resetview", FontAwesomeIcon.SearchMinus))
                {
                    outfit.PhotoViews.Remove(currentFile!);
                    Plugin.Config.Save();
                }

                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Show the whole picture again (no zoom)");
            }

            ImGui.SameLine();
            if (ImGuiComponents.IconButton("##openphoto", FontAwesomeIcon.FolderOpen))
                OpenInExplorer(imagePath);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Show photo in folder");
            ImGui.SameLine();
            if (photoCount > 1 && currentFile != null)
            {
                ImGui.SameLine();
                using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(photoIdx == 0))
                {
                    if (ImGuiComponents.IconButton("##mainphoto", FontAwesomeIcon.Star))
                    {
                        CameraService.MakeMainImage(outfit, currentFile);
                        photoIndex[outfit.Id] = 0;
                    }
                }

                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip(photoIdx == 0 ? "This is the main picture (shown first)" : "Make this the main picture (shown first)");
            }

            ImGui.SameLine();
            if (ImGuiComponents.IconButton("##deletephoto", FontAwesomeIcon.Trash) && ImGui.GetIO().KeyCtrl && currentFile != null)
            {
                CameraService.RemoveImage(outfit, currentFile);
                photoIndex[outfit.Id] = Math.Max(0, photoIdx - 1);
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Remove this picture (hold Ctrl and click)");
        }

        DrawEntryButtons(outfit);

        ImGui.Spacing();

        // Fields
        var labelWidth = Theme.Scale(112);

        FieldLabel(FontAwesomeIcon.Tags, "Tags", labelWidth);
        DrawTagEditor(outfit);

        if (!outfitsTab)
        {
            FieldLabel(FontAwesomeIcon.LayerGroup, "Collection", labelWidth);
            var takeCurrentWidth = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X;
            DrawPicker("collection", outfit.CollectionId, outfit.CollectionName, -takeCurrentWidth,
                plugin.Penumbra.Available, "Penumbra",
                () => collections = plugin.Penumbra.GetCollections(), () => collections,
                (id, n) =>
                {
                    outfit.CollectionId = id;
                    outfit.CollectionName = n;
                });
            ImGui.SameLine();
            if (ImGuiComponents.IconButton("##takecurrent", FontAwesomeIcon.Crosshairs))
            {
                var current = plugin.Penumbra.GetCurrentCollection();
                if (current is { } c && c.Id != Guid.Empty)
                {
                    outfit.CollectionId = c.Id;
                    outfit.CollectionName = c.Name;
                    cfg.Save();
                }
                else
                {
                    SetStatus("Couldn't read the current collection.", true);
                }
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Use the collection that's currently active on your character");
        }

        FieldLabel(FontAwesomeIcon.Tshirt, "Design", labelWidth);
        if (!outfitsTab)
            DrawCollectionDesignPicker(outfit);
        else
            DrawPicker("design", outfit.DesignId, outfit.DesignName, -1,
                plugin.Glamourer.Available, "Glamourer",
                () => designs = plugin.Glamourer.GetDesigns(), () => designs,
                (id, n) =>
                {
                    outfit.DesignId = id;
                    outfit.ModsDetected = false;
                    outfit.DesignName = n;
                });

        if (outfitsTab)
            DrawParentPicker(outfit, labelWidth);

        // Single mods only make sense for outfits; collections already switch everything.
        // Old collection entries that still have mods keep the section, so they can be removed.
        DrawModsSection(outfit);
        if (!outfitsTab)
            DrawLinkedOutfits(outfit);

        if (!outfitsTab)
        {
            FieldLabel(FontAwesomeIcon.User, "Customize+", labelWidth);
            var powerWidth = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X;
            DrawPicker("profile", outfit.ProfileId, outfit.ProfileName, -powerWidth,
                plugin.CustomizePlus.Available, "Customize+",
                () => profiles = plugin.CustomizePlus.GetProfiles().ToDictionary(p => p.Id, p => p.Name), () => profiles,
                (id, n) =>
                {
                    outfit.ProfileId = id;
                    outfit.ProfileName = n;
                    outfit.ProfileOff = false;
                },
                offLabel: "Turn Customize+ off",
                isOff: outfit.ProfileOff,
                setOff: () =>
                {
                    outfit.ProfileId = null;
                    outfit.ProfileName = string.Empty;
                    outfit.ProfileOff = true;
                });
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.Bad with { W = 0.5f });
            if (ImGuiComponents.IconButton("##cplusoff", FontAwesomeIcon.PowerOff))
            {
                var player = Plugin.ObjectTable.LocalPlayer;
                if (player == null || !plugin.CustomizePlus.Available)
                    SetStatus("Customize+ is not loaded.", true);
                else if (plugin.CustomizePlus.TurnOff(player.Name.TextValue, (ushort)player.HomeWorld.RowId) is { } error)
                    SetStatus(error, true);
                else
                    SetStatus("Customize+ is off on your character.", false);
            }

            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Turn Customize+ off on your character right now");

            var hasExtras = plugin.Honorific.Available || plugin.Moodles.Available
                            || outfit.Title.Length > 0 || outfit.MoodleId != null;
            if (hasExtras)
            {
                ImGui.Spacing();
                var used = (outfit.Title.Length > 0 ? 1 : 0) + (outfit.MoodleId != null ? 1 : 0);
                if (ImGui.CollapsingHeader(used > 0 ? $"Extras ({used})###extras" : "Extras###extras"))
                    DrawExtras(outfit, labelWidth);
            }
        }

        ImGui.Spacing();
        if (Theme.AccentButton(outfitsTab ? "Apply outfit" : "Apply", new Vector2(-1, Theme.Scale(40))))
            ApplyOutfit(outfit);

    }

    /// <summary>Duplicate and Delete, at the top of the details next to the photo buttons.</summary>
    private void DrawEntryButtons(Outfit outfit)
    {
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(outfit.DesignId == null))
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Save, "Overwrite"))
                ImGui.OpenPopup("##overwrite");
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(outfit.DesignId == null
                ? "Pick a design first"
                : $"Save what you're wearing right now into \"{outfit.DesignName}\".\nNo new outfit gets made: name, photo, links and rules stay.");
        if (ImGui.BeginPopup("##overwrite"))
        {
            ImGui.TextUnformatted($"Overwrite \"{outfit.DesignName}\" with your current look?");
            ImGui.TextColored(Theme.Muted, outfitsTab && Plugin.Config.OutfitsClothesOnly
                ? "Only the clothes get replaced, the design's look stays."
                : "The whole design gets replaced.");
            if (Theme.AccentButton("Overwrite", new Vector2(Theme.Scale(110), ImGui.GetFrameHeight())))
            {
                var result = plugin.Outfits.OverwriteDesign(outfit, outfitsTab && Plugin.Config.OutfitsClothesOnly);
                RefreshLists();
                SetStatus(result.Message, !result.Success);
                ImGui.CloseCurrentPopup();
            }

            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
                ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Copy, "Duplicate"))
            Duplicate(outfit);
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Theme.Bad with { W = 0.5f });
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Trash, "Delete") && ImGui.GetIO().KeyCtrl)
        {
            CameraService.RemoveAllImages(outfit);
            CurrentList.Remove(outfit);
            foreach (var child in Plugin.Config.GlamourOutfits.Where(c => c.ParentId == outfit.Id))
                child.ParentId = null;
            Plugin.Config.Save();
            selectedId = null;
        }

        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(outfitsTab ? "Hold Ctrl and click to delete this outfit" : "Hold Ctrl and click to delete this entry");
    }

    private void DrawExtras(Outfit outfit, float labelWidth)
    {
        var cfg = Plugin.Config;
        var iconButton = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X;

        if (plugin.Honorific.Available || outfit.Title.Length > 0)
        {
            // Honorific title
            FieldLabel(FontAwesomeIcon.Crown, "Title", labelWidth);
            ImGui.SetNextItemWidth(-iconButton);
            var titlePreview = outfit.Title.Length == 0 ? "(none)" : $"{outfit.Title}  ({(outfit.TitleIsPrefix ? "above name" : "below name")})";
            if (ImGui.BeginCombo("##title", titlePreview, ImGuiComboFlags.HeightLarge))
            {
                if (ImGui.IsWindowAppearing())
                {
                    comboFilter = string.Empty;
                    titles = LoadTitles();
                }

                if (ImGui.Selectable("(none)", outfit.Title.Length == 0))
                {
                    outfit.Title = string.Empty;
                    outfit.TitleJson = null;
                    cfg.Save();
                }

                if (!plugin.Honorific.Available)
                    ImGui.TextColored(Theme.Bad, "Honorific is not loaded.");
                else if (titles.Count == 0)
                    ImGui.TextColored(Theme.Muted, "No titles set up in Honorific for this character.");

                foreach (var t in titles)
                {
                    var label = $"{t.Title}  ({(t.IsPrefix ? "above name" : "below name")})##{t.Json.GetHashCode()}";
                    if (ImGui.Selectable(label, outfit.TitleJson == t.Json))
                    {
                        outfit.Title = t.Title;
                        outfit.TitleIsPrefix = t.IsPrefix;
                        outfit.TitleJson = t.Json;
                        cfg.Save();
                    }
                }

                ImGui.EndCombo();
            }

            ImGui.SameLine();
            if (ImGuiComponents.IconButton("##taketitle", FontAwesomeIcon.Crosshairs))
            {
                var json = plugin.Honorific.Available ? plugin.Honorific.GetCurrentTitleJson() : null;
                if (json == null)
                {
                    SetStatus("Couldn't read your current Honorific title.", true);
                }
                else
                {
                    try
                    {
                        var data = Newtonsoft.Json.Linq.JObject.Parse(json);
                        outfit.Title = (string?)data["Title"] ?? string.Empty;
                        outfit.TitleIsPrefix = (bool?)data["IsPrefix"] ?? false;
                        outfit.TitleJson = json;
                        cfg.Save();
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.Warning(ex, "Honorific: unexpected title data.");
                        SetStatus("Couldn't read your current Honorific title.", true);
                    }
                }
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Use the title you're wearing right now");
        }

        if (plugin.Moodles.Available || outfit.MoodleId != null)
        {
            // Moodles
            FieldLabel(FontAwesomeIcon.Smile, "Moodles", labelWidth);
            DrawPicker("moodles", outfit.MoodleId, outfit.MoodleName, -1,
                plugin.Moodles.Available, "Moodles",
                () => moodles = LoadMoodles(), () => moodles,
                (id, n) =>
                {
                    outfit.MoodleId = id;
                    outfit.MoodleName = n;
                });
        }
    }

    // ---------------------------------------------------------------- Outfits under a collection

    private List<Outfit> LinkedOutfits(Outfit collectionEntry)
        => Plugin.Config.GlamourOutfits.Where(o => o.ParentId == collectionEntry.Id).ToList();

    /// <summary>Outfits tab: which collection entry this outfit belongs to.</summary>
    private void DrawParentPicker(Outfit outfit, float labelWidth)
    {
        var cfg = Plugin.Config;
        var parent = cfg.Outfits.FirstOrDefault(o => o.Id == outfit.ParentId);
        FieldLabel(FontAwesomeIcon.FolderOpen, "Collection", labelWidth);
        var activateWidth = IconButtonWidth(FontAwesomeIcon.Play) + ImGui.GetStyle().ItemSpacing.X;
        ImGui.SetNextItemWidth(-activateWidth);
        var comboOpen = ImGui.BeginCombo("##parent", parent?.Name ?? "(none)", ImGuiComboFlags.HeightLarge);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Which entry from the Collections tab this outfit belongs to.\nIt then shows up under that entry.");
        if (comboOpen)
        {
            if (ImGui.IsWindowAppearing())
            {
                comboFilter = string.Empty;
                ImGui.SetKeyboardFocusHere();
            }

            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##filter", "Search …", ref comboFilter, 100);
            if (ImGui.Selectable("(none)", parent == null))
            {
                outfit.ParentId = null;
                cfg.Save();
            }

            foreach (var entry in cfg.Outfits)
            {
                if (comboFilter.Length > 0 && !entry.Name.Contains(comboFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (ImGui.Selectable($"{entry.Name}##{entry.Id}", entry.Id == outfit.ParentId))
                {
                    outfit.ParentId = entry.Id;
                    cfg.Save();
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        var canActivate = parent?.CollectionId != null;
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(!canActivate))
        {
            if (ImGuiComponents.IconButton("##activatecollection", FontAwesomeIcon.Play) && parent != null)
            {
                var result = plugin.Outfits.ActivateCollection(parent);
                SetStatus(result.Message, !result.Success);
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(parent == null ? "Pick a collection first"
                : canActivate ? $"Switch to the Penumbra collection of \"{parent.Name}\" ({parent.CollectionName})"
                : $"\"{parent.Name}\" has no Penumbra collection set");
    }

    /// <summary>Collections tab: the outfits that belong to this entry, like a little sub-folder.</summary>
    private void DrawLinkedOutfits(Outfit entry)
    {
        var cfg = Plugin.Config;
        var linked = LinkedOutfits(entry);
        ImGui.Spacing();
        var header = linked.Count > 0 ? $"Outfits for this collection ({linked.Count})###linked" : "Outfits for this collection###linked";
        if (!ImGui.CollapsingHeader(header, linked.Count > 0 ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None))
            return;

        if (linked.Count == 0)
        {
            ImGui.PushTextWrapPos();
            ImGui.TextColored(Theme.Muted, "Link outfits from the Outfits tab here, so you know which ones go with this collection.");
            ImGui.PopTextWrapPos();
        }

        Outfit? unlink = null;
        var buttonsWidth = IconButtonWidth(FontAwesomeIcon.Play) + IconButtonWidth(FontAwesomeIcon.Times) + ImGui.GetStyle().ItemSpacing.X;
        foreach (var o in linked)
        {
            ImGui.PushID(o.Id.ToString());
            ImGui.AlignTextToFramePadding();
            Theme.Icon(FontAwesomeIcon.Tshirt, Theme.Accent);
            ImGui.SameLine();
            ImGui.TextUnformatted(Theme.Ellipsize(o.Name, ImGui.GetContentRegionAvail().X - buttonsWidth - ImGui.GetStyle().ItemSpacing.X));
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(o.DesignName.Length > 0 ? $"Glamourer design: {o.DesignName}" : o.Name);
            ImGui.SameLine(ImGui.GetContentRegionMax().X - buttonsWidth);
            if (ImGuiComponents.IconButton("##wear", FontAwesomeIcon.Play))
            {
                var result = plugin.Outfits.ApplyWithCollection(entry, o);
                SetStatus(result.Message, !result.Success);
                if (result.Success && cfg.CloseWindowAfterApply)
                    IsOpen = false;
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Put this on with this collection");
            ImGui.SameLine();
            if (ImGuiComponents.IconButton("##unlink", FontAwesomeIcon.Times))
                unlink = o;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Take it out of this collection (the outfit stays in the Outfits tab)");
            ImGui.PopID();
        }

        if (unlink != null)
        {
            unlink.ParentId = null;
            cfg.Save();
        }

        var candidates = cfg.GlamourOutfits.Where(o => o.ParentId != entry.Id).ToList();
        ImGui.SetNextItemWidth(-1);
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(candidates.Count == 0))
        {
            if (ImGui.BeginCombo("##linkoutfit", candidates.Count == 0 ? "No outfits in the Outfits tab yet" : "Link an outfit …", ImGuiComboFlags.HeightLarge))
            {
                if (ImGui.IsWindowAppearing())
                {
                    comboFilter = string.Empty;
                    ImGui.SetKeyboardFocusHere();
                }

                ImGui.SetNextItemWidth(-1);
                ImGui.InputTextWithHint("##filter", "Search …", ref comboFilter, 100);
                foreach (var o in candidates)
                {
                    if (comboFilter.Length > 0 && !o.Name.Contains(comboFilter, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var other = o.ParentId is { } pid ? cfg.Outfits.FirstOrDefault(e => e.Id == pid) : null;
                    var label = other != null ? $"{o.Name}  (now in {other.Name})" : o.Name;
                    if (ImGui.Selectable($"{label}##{o.Id}"))
                    {
                        o.ParentId = entry.Id;
                        cfg.Save();
                    }
                }

                ImGui.EndCombo();
            }
        }
    }

    // ---------------------------------------------------------------- Single mods

    private string modFilter = string.Empty;
    private Dictionary<string, (string[] Options, bool Multi)> modGroups = new();
    private List<ModCandidate> detectResults = new();
    private readonly HashSet<string> detectChecked = new(StringComparer.OrdinalIgnoreCase);
    private Guid detectFor;
    private readonly Dictionary<string, ModLink> detectLinks = new(StringComparer.OrdinalIgnoreCase);

    private ModLink DetectLink(ModCandidate c)
    {
        if (!detectLinks.TryGetValue(c.Directory, out var link))
            detectLinks[c.Directory] = link = plugin.ModDetector.ToLink(c);
        return link;
    }
    private bool openDetectPopup;

    private void DrawModsSection(Outfit outfit)
    {
        var cfg = Plugin.Config;
        if (!plugin.Penumbra.Available && outfit.Mods.Count == 0)
            return;

        ImGui.Spacing();
        var header = outfit.Mods.Count > 0 ? $"Mods ({outfit.Mods.Count})###mods" : "Mods###mods";
        if (!ImGui.CollapsingHeader(header))
        {
            DrawDetectPopup();
            return;
        }

        ImGui.PushTextWrapPos();
        ImGui.TextColored(Theme.Muted, "These Penumbra mods get switched on while you wear this, in whatever collection is active. Your collections themselves stay unchanged.");
        ImGui.PopTextWrapPos();

        ModLink? remove = null;
        int moveFrom = -1, moveTo = -1;
        var buttonsWidth = IconButtonWidth(FontAwesomeIcon.ArrowUp) + IconButtonWidth(FontAwesomeIcon.ArrowDown)
                           + IconButtonWidth(FontAwesomeIcon.Cog) + IconButtonWidth(FontAwesomeIcon.Times) + ImGui.GetStyle().ItemSpacing.X * 3;
        for (var i = 0; i < outfit.Mods.Count; i++)
        {
            var mod = outfit.Mods[i];
            ImGui.PushID($"mod{i}");
            var missing = plugin.Penumbra.Available && modList.Count > 0 && !modList.ContainsKey(mod.Directory);
            ImGui.AlignTextToFramePadding();
            Theme.Icon(missing ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.PuzzlePiece, missing ? Theme.Bad : Theme.Accent);
            ImGui.SameLine();
            var nameWidth = ImGui.GetContentRegionAvail().X - buttonsWidth - ImGui.GetStyle().ItemSpacing.X;
            var text = Theme.Ellipsize(mod.Name.Length > 0 ? mod.Name : mod.Directory, nameWidth);
            if (missing)
                ImGui.TextColored(Theme.Bad, text);
            else
                ImGui.TextUnformatted(text);
            if (ImGui.IsItemHovered())
            {
                var opts = mod.Settings.Where(kv => kv.Value.Count > 0).Select(kv => $"{kv.Key}: {string.Join(", ", kv.Value)}").ToList();
                ImGui.SetTooltip((missing ? "This mod isn't installed anymore.\n" : string.Empty)
                                 + mod.Name + (opts.Count > 0 ? "\n\n" + string.Join("\n", opts) : string.Empty));
            }

            ImGui.SameLine(ImGui.GetContentRegionMax().X - buttonsWidth);
            using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(i == 0))
            {
                if (ImGuiComponents.IconButton("##up", FontAwesomeIcon.ArrowUp))
                {
                    moveFrom = i;
                    moveTo = i - 1;
                }
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("Higher priority");
            ImGui.SameLine();
            using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(i == outfit.Mods.Count - 1))
            {
                if (ImGuiComponents.IconButton("##down", FontAwesomeIcon.ArrowDown))
                {
                    moveFrom = i;
                    moveTo = i + 1;
                }
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("Lower priority");
            ImGui.SameLine();
            if (ImGuiComponents.IconButton("##opts", FontAwesomeIcon.Cog))
            {
                modGroups = plugin.PenumbraMods.GetOptionGroups(mod.Directory);
                ImGui.OpenPopup("##modoptions");
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Pick the mod's options");
            DrawModOptionsPopup(mod);
            ImGui.SameLine();
            if (ImGuiComponents.IconButton("##remove", FontAwesomeIcon.Times))
                remove = mod;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Remove this mod from the outfit");
            ImGui.PopID();
        }

        if (remove != null)
        {
            outfit.Mods.Remove(remove);
            cfg.Save();
        }
        else if (moveFrom >= 0)
        {
            (outfit.Mods[moveFrom], outfit.Mods[moveTo]) = (outfit.Mods[moveTo], outfit.Mods[moveFrom]);
            cfg.Save();
        }

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Search, "Find mods"))
        {
            detectFor = outfit.Id;
            detectResults = plugin.ModDetector.Detect(outfit);
            detectLinks.Clear();
            detectChecked.Clear();
            foreach (var c in detectResults.Where(c => c.Preselect))
                detectChecked.Add(c.Directory);
            openDetectPopup = true;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(outfitsTab
                ? "Looks at the outfit's gear, accessories and glasses and finds the mods that change them.\nThe ones that are on right now are ticked."
                : "Lists every mod that is on in this entry's collection, with its options.");

        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##addmod", "Add a mod …", ImGuiComboFlags.HeightLarge))
        {
            if (ImGui.IsWindowAppearing())
            {
                modFilter = string.Empty;
                modList = plugin.PenumbraMods.GetMods();
                ImGui.SetKeyboardFocusHere();
            }

            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##modfilter", "Search …", ref modFilter, 100);
            foreach (var (dir, name) in modList.OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
            {
                if (outfit.Mods.Any(m => m.Directory == dir))
                    continue;
                if (modFilter.Length > 0 && !name.Contains(modFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (ImGui.Selectable($"{name}##{dir}"))
                {
                    outfit.Mods.Add(new ModLink { Directory = dir, Name = name, Settings = plugin.PenumbraMods.FindSettings(dir) });
                    cfg.Save();
                }
            }

            ImGui.EndCombo();
        }

        DrawDetectPopup();
    }

    private void DrawModOptionsPopup(ModLink mod)
    {
        if (!ImGui.BeginPopup("##modoptions"))
            return;

        ImGui.TextColored(Theme.Accent, mod.Name);
        if (modGroups.Count > 0 && ImGui.SmallButton("Take my current Penumbra settings"))
        {
            mod.Settings = plugin.PenumbraMods.FindSettings(mod.Directory);
            Plugin.Config.Save();
        }

        if (modGroups.Count > 0 && ImGui.IsItemHovered())
            ImGui.SetTooltip("Copies the options you use for this mod in Penumbra\n(current collection first, otherwise one where the mod is on)");
        if (modGroups.Count == 0)
            ImGui.TextColored(Theme.Muted, "This mod has no options.");

        foreach (var (group, (options, multi)) in modGroups.OrderBy(g => g.Key))
        {
            mod.Settings.TryGetValue(group, out var chosen);
            chosen ??= new List<string>();
            ImGui.Spacing();
            ImGui.TextUnformatted(group);
            if (multi)
            {
                foreach (var option in options)
                {
                    var on = chosen.Contains(option);
                    if (ImGui.Checkbox($"{option}##{group}", ref on))
                    {
                        if (on)
                            chosen.Add(option);
                        else
                            chosen.Remove(option);
                        mod.Settings[group] = chosen;
                        Plugin.Config.Save();
                    }
                }
            }
            else
            {
                ImGui.SetNextItemWidth(Theme.Scale(240));
                var current = chosen.FirstOrDefault() ?? (options.Length > 0 ? options[0] : string.Empty);
                if (ImGui.BeginCombo($"##{group}", current))
                {
                    foreach (var option in options)
                    {
                        if (ImGui.Selectable(option, option == current))
                        {
                            mod.Settings[group] = new List<string> { option };
                            Plugin.Config.Save();
                        }
                    }

                    ImGui.EndCombo();
                }
            }
        }

        ImGui.EndPopup();
    }

    private void DrawDetectPopup()
    {
        if (openDetectPopup)
        {
            openDetectPopup = false;
            ImGui.OpenPopup("Find mods##detectmods");
        }

        ImGui.SetNextWindowSize(new Vector2(Theme.Scale(520), Theme.Scale(520)), ImGuiCond.Appearing);
        if (!ImGui.BeginPopupModal("Find mods##detectmods"))
            return;

        var outfit = CurrentList.FirstOrDefault(o => o.Id == detectFor);
        if (outfit == null)
        {
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        ImGui.PushTextWrapPos();
        ImGui.TextUnformatted("Tick the mods that belong to this outfit. Where only one mod changes a piece of clothing, it's ticked already. "
                              + "If several mods change the same piece, pick the one you want.");
        ImGui.PopTextWrapPos();

        var footer = ImGui.GetFrameHeightWithSpacing() * 1.6f;
        if (ImGui.BeginChild("##detectlist", new Vector2(-1, -footer), true))
        {
            if (detectResults.Count == 0)
                ImGui.TextColored(Theme.Muted, "No mods found for this outfit.");

            foreach (var group in new[] { ModDetector.FromDesign, ModDetector.FromItems, ModDetector.FromActive })
            {
                var items = detectResults.Where(c => c.Group == group).ToList();
                if (items.Count == 0)
                    continue;
                var flags = ImGuiTreeNodeFlags.DefaultOpen;
                if (!ImGui.CollapsingHeader($"{group} ({items.Count})", flags))
                    continue;
                foreach (var c in items)
                {
                    var on = detectChecked.Contains(c.Directory);
                    if (ImGui.Checkbox($"{c.Name}##{c.Directory}", ref on))
                    {
                        if (on)
                            detectChecked.Add(c.Directory);
                        else
                            detectChecked.Remove(c.Directory);
                    }

                    if (c.Reason.Length > 0)
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(Theme.Muted, c.Reason);
                    }

                    ImGui.SameLine(ImGui.GetContentRegionMax().X - IconButtonWidth(FontAwesomeIcon.Cog));
                    ImGui.PushID(c.Directory);
                    if (ImGuiComponents.IconButton("##detectopts", FontAwesomeIcon.Cog))
                    {
                        modGroups = plugin.PenumbraMods.GetOptionGroups(c.Directory);
                        ImGui.OpenPopup("##modoptions");
                    }

                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Pick the mod's options");
                    DrawModOptionsPopup(DetectLink(c));
                    ImGui.PopID();
                }
            }
        }

        ImGui.EndChild();

        var count = detectResults.Count(c => detectChecked.Contains(c.Directory));
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(count == 0))
        {
            if (Theme.AccentButton(count == 1 ? "Add 1 mod" : $"Add {count} mods", new Vector2(Theme.Scale(140), ImGui.GetFrameHeight() * 1.2f)))
            {
                foreach (var c in detectResults.Where(c => detectChecked.Contains(c.Directory)))
                {
                    if (outfit.Mods.All(m => m.Directory != c.Directory))
                        outfit.Mods.Add(DetectLink(c));
                }

                Plugin.Config.Save();
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("Cancel", new Vector2(Theme.Scale(90), ImGui.GetFrameHeight() * 1.2f)))
            ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    private string newTag = string.Empty;

    /// <summary>Tags of an entry as little chips (click to remove) plus a field to add more.</summary>
    private void DrawTagEditor(Outfit outfit)
    {
        var cfg = Plugin.Config;
        string? removeTag = null;
        var startX = ImGui.GetCursorPosX();
        var maxX = ImGui.GetContentRegionMax().X;
        foreach (var tag in outfit.Tags)
        {
            var label = $"{tag}  \u00d7##tag_{tag}";
            var w = ImGui.CalcTextSize($"{tag}  \u00d7").X + ImGui.GetStyle().FramePadding.X * 2;
            if (ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + w + ImGui.GetStyle().ItemSpacing.X < maxX && tag != outfit.Tags[0])
                ImGui.SameLine();
            else if (tag != outfit.Tags[0])
                ImGui.SetCursorPosX(startX);
            ImGui.PushStyleColor(ImGuiCol.Button, Theme.AccentDark);
            if (ImGui.SmallButton(label))
                removeTag = tag;
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Click to remove this tag");
        }

        if (outfit.Tags.Count > 0)
            ImGui.SetCursorPosX(startX);

        if (removeTag != null)
        {
            outfit.Tags.Remove(removeTag);
            cfg.Save();
        }

        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##newtag", "add a tag, e.g. Casual (Enter)", ref newTag, 40, ImGuiInputTextFlags.EnterReturnsTrue))
        {
            foreach (var part in newTag.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!outfit.HasTag(part))
                    outfit.Tags.Add(part);
            }

            newTag = string.Empty;
            cfg.Save();
            ImGui.SetKeyboardFocusHere(-1);
        }
    }

    private static void FieldLabel(FontAwesomeIcon icon, string text, float width)
    {
        ImGui.AlignTextToFramePadding();
        Theme.Icon(icon, Theme.Accent);
        ImGui.SameLine(Theme.Scale(30));
        ImGui.TextUnformatted(text);
        ImGui.SameLine(width);
    }

    /// <summary>Searchable dropdown for collections, designs and profiles.</summary>
    private void DrawPicker(
        string id, Guid? currentId, string currentName, float width, bool available, string pluginName,
        Action refresh, Func<Dictionary<Guid, string>> items, Action<Guid?, string> set,
        string? offLabel = null, bool isOff = false, Action? setOff = null)
    {
        var preview = isOff && offLabel != null ? offLabel
            : currentId == null ? "(none)"
            : currentName.Length > 0 ? currentName : currentId.Value.ToString();
        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo($"##{id}", preview, ImGuiComboFlags.HeightLarge))
            return;

        if (ImGui.IsWindowAppearing())
        {
            comboFilter = string.Empty;
            if (available)
                refresh();
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##filter", "Search …", ref comboFilter, 100);

        if (ImGui.Selectable("(none)", currentId == null && !isOff))
        {
            set(null, string.Empty);
            Plugin.Config.Save();
        }

        if (offLabel != null && setOff != null && ImGui.Selectable(offLabel, isOff))
        {
            setOff();
            Plugin.Config.Save();
        }

        if (!available)
            ImGui.TextColored(Theme.Bad, $"{pluginName} is not loaded.");

        foreach (var (key, name) in items().OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
        {
            if (comboFilter.Length > 0 && !name.Contains(comboFilter, StringComparison.OrdinalIgnoreCase))
                continue;
            if (ImGui.Selectable($"{name}##{key}", currentId == key))
            {
                set(key, name);
                Plugin.Config.Save();
            }
        }

        ImGui.EndCombo();
    }

    /// <summary>
    /// Collections tab: the design list only shows the designs you added to this collection.
    /// Picking one puts it on right away. Search to add more from Glamourer.
    /// </summary>
    private void DrawCollectionDesignPicker(Outfit entry)
    {
        var cfg = Plugin.Config;
        if (entry.DesignId is { } currentId && !entry.CollectionDesigns.ContainsKey(currentId))
        {
            entry.CollectionDesigns[currentId] = entry.DesignName;
            cfg.Save();
        }

        var preview = entry.DesignId == null ? "(none)" : entry.DesignName.Length > 0 ? entry.DesignName : entry.DesignId.Value.ToString();
        if (entry.CollectionDesigns.Count > 1)
            preview += $"   ({entry.CollectionDesigns.Count} designs)";
        var addWidth = IconButtonWidth(FontAwesomeIcon.Plus) + ImGui.GetStyle().ItemSpacing.X;
        ImGui.SetNextItemWidth(-addWidth);
        var open = ImGui.BeginCombo("##design", preview, ImGuiComboFlags.HeightLarge);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Designs you added to this collection. Pick one to put it on right away.\nUse the + button to add more designs.");
        if (open)
            DrawCollectionDesignList(entry);

        ImGui.SameLine();
        if (ImGuiComponents.IconButton("##adddesigns", FontAwesomeIcon.Plus))
        {
            designAddFilter = string.Empty;
            if (plugin.Glamourer.Available)
                designs = plugin.Glamourer.GetDesigns();
            ImGui.OpenPopup("Add designs##gfadddesigns");
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Add designs to this collection");
        DrawAddDesignsPopup(entry);
    }

    private string designAddFilter = string.Empty;

    /// <summary>Popup with all Glamourer designs: tick the ones that belong to this collection.</summary>
    private void DrawAddDesignsPopup(Outfit entry)
    {
        var cfg = Plugin.Config;
        ImGui.SetNextWindowSize(new Vector2(Theme.Scale(340), Theme.Scale(420)), ImGuiCond.Appearing);
        if (!ImGui.BeginPopup("Add designs##gfadddesigns"))
            return;

        ImGui.TextUnformatted("Tick the designs that belong to this collection");
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##adddesignfilter", "Search …", ref designAddFilter, 100);
        if (!plugin.Glamourer.Available)
            ImGui.TextColored(Theme.Bad, "Glamourer is not loaded.");

        var footer = ImGui.GetFrameHeightWithSpacing();
        if (ImGui.BeginChild("##adddesignlist", new Vector2(-1, -footer), true))
        {
            foreach (var (key, name) in designs.OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
            {
                if (designAddFilter.Length > 0 && !name.Contains(designAddFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                var on = entry.CollectionDesigns.ContainsKey(key);
                if (ImGui.Checkbox($"{name}##chk{key}", ref on))
                {
                    if (on)
                    {
                        entry.CollectionDesigns[key] = name;
                        if (entry.DesignId == null)
                        {
                            entry.DesignId = key;
                            entry.DesignName = name;
                        }
                    }
                    else
                    {
                        entry.CollectionDesigns.Remove(key);
                        if (entry.DesignId == key)
                        {
                            entry.DesignId = null;
                            entry.DesignName = string.Empty;
                        }
                    }

                    cfg.Save();
                }
            }
        }

        ImGui.EndChild();
        ImGui.TextColored(Theme.Muted, $"{entry.CollectionDesigns.Count} in this collection");
        ImGui.SameLine(ImGui.GetContentRegionMax().X - ImGui.CalcTextSize("Done").X - ImGui.GetStyle().FramePadding.X * 2);
        if (ImGui.Button("Done"))
            ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    private void DrawCollectionDesignList(Outfit entry)
    {
        var cfg = Plugin.Config;
        if (ImGui.IsWindowAppearing())
        {
            comboFilter = string.Empty;
            if (plugin.Glamourer.Available)
                designs = plugin.Glamourer.GetDesigns();
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##filter", "Search …", ref comboFilter, 100);
        if (!plugin.Glamourer.Available)
            ImGui.TextColored(Theme.Bad, "Glamourer is not loaded.");

        // Keep names up to date when a design was renamed in Glamourer.
        foreach (var key in entry.CollectionDesigns.Keys.ToList())
        {
            if (designs.TryGetValue(key, out var fresh) && fresh != entry.CollectionDesigns[key])
                entry.CollectionDesigns[key] = fresh;
        }

        ImGui.TextColored(Theme.Muted, "This collection's designs");
        if (entry.CollectionDesigns.Count == 0)
            ImGui.TextColored(Theme.Muted, "  None yet. Use the + button next to this list.");

        Guid? remove = null;
        var removeWidth = ImGui.GetFrameHeight();
        foreach (var (key, name) in entry.CollectionDesigns.OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
        {
            if (comboFilter.Length > 0 && !name.Contains(comboFilter, StringComparison.OrdinalIgnoreCase))
                continue;
            ImGui.PushID(key.ToString());
            var label = designs.Count > 0 && !designs.ContainsKey(key) ? $"{name} (not found in Glamourer)" : name;
            if (ImGui.Selectable(label, entry.DesignId == key, ImGuiSelectableFlags.None, new Vector2(ImGui.GetContentRegionAvail().X - removeWidth - ImGui.GetStyle().ItemSpacing.X, 0)))
            {
                entry.DesignId = key;
                entry.DesignName = name;
                entry.ModsDetected = false;
                cfg.Save();
                // Collections: the whole entry with the picked design – Penumbra collection plus the whole
                // design (hair, face, body and clothes). "Back" brings the previous collection and look back.
                var result = plugin.Outfits.Apply(entry);
                SetStatus(result.Message, !result.Success);
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Put this design on now, together with this collection");
            ImGui.SameLine();
            if (ImGui.SmallButton("x"))
                remove = key;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Take it out of this list (stays in Glamourer)");
            ImGui.PopID();
        }

        if (remove is { } r)
        {
            entry.CollectionDesigns.Remove(r);
            if (entry.DesignId == r)
            {
                entry.DesignId = null;
                entry.DesignName = string.Empty;
            }

            cfg.Save();
        }

        ImGui.Separator();
        if (comboFilter.Length == 0)
        {
            ImGui.TextColored(Theme.Muted, "Use the + button to add more designs.");
        }
        else
        {
            ImGui.TextColored(Theme.Muted, "Add from Glamourer");
            var shown = 0;
            foreach (var (key, name) in designs.OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
            {
                if (entry.CollectionDesigns.ContainsKey(key) || !name.Contains(comboFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                shown++;
                if (ImGui.Selectable($"+ {name}##add{key}", false, ImGuiSelectableFlags.DontClosePopups))
                {
                    entry.CollectionDesigns[key] = name;
                    if (entry.DesignId == null)
                    {
                        entry.DesignId = key;
                        entry.DesignName = name;
                    }

                    cfg.Save();
                }
            }

            if (shown == 0)
                ImGui.TextColored(Theme.Muted, "  Nothing found.");
        }

        ImGui.EndCombo();
    }

    /// <summary>Mouse wheel zooms the big picture, dragging moves it. Saved per picture.</summary>
    private void ZoomPreview(Outfit outfit, string file, Vector2 imageSize, Vector2 area, bool hovered)
    {
        var io = ImGui.GetIO();
        if (hovered)
            blockDetailsScroll = true;

        var changed = false;
        if (hovered && io.MouseWheel != 0)
        {
            var view = GetView(outfit, file);
            view.Zoom = Math.Clamp(view.Zoom * (io.MouseWheel > 0 ? 1.15f : 1f / 1.15f), 1f, 6f);
            changed = true;
        }

        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 3f) && io.MouseDelta != Vector2.Zero)
        {
            var view = GetView(outfit, file);
            var (uv0, uv1) = Theme.CoverUv(imageSize, area, view);
            var visible = uv1 - uv0;
            view.X -= io.MouseDelta.X / area.X * visible.X;
            view.Y -= io.MouseDelta.Y / area.Y * visible.Y;
            photoDragged = true;
            changed = true;
        }

        if (ImGui.IsItemActive() && photoDragged)
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);

        if (!changed || !outfit.PhotoViews.TryGetValue(file, out var current))
            return;

        // Keep the stored center inside the picture.
        var (a, b) = Theme.CoverUv(imageSize, area, current);
        current.X = (a.X + b.X) / 2f;
        current.Y = (a.Y + b.Y) / 2f;
        if (current.IsDefault)
            outfit.PhotoViews.Remove(file);
        if (io.MouseWheel != 0)
            Plugin.Config.Save();
    }

    private static PhotoView GetView(Outfit outfit, string file)
    {
        if (!outfit.PhotoViews.TryGetValue(file, out var view))
            outfit.PhotoViews[file] = view = new PhotoView();
        return view;
    }

    private void Duplicate(Outfit outfit)
    {
        var cfg = Plugin.Config;
        var copy = new Outfit
        {
            Name = outfit.Name + " (copy)",
            Tags = new List<string>(outfit.Tags),
            ParentId = outfit.ParentId,
            Mods = outfit.Mods.Select(m => new ModLink
            {
                Directory = m.Directory,
                Name = m.Name,
                Settings = m.Settings.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()),
            }).ToList(),
            Notes = outfit.Notes,
            CollectionId = outfit.CollectionId,
            CollectionName = outfit.CollectionName,
            DesignId = outfit.DesignId,
            DesignName = outfit.DesignName,
            ProfileId = outfit.ProfileId,
            ProfileName = outfit.ProfileName,
            ProfileOff = outfit.ProfileOff,
            Title = outfit.Title,
            TitleIsPrefix = outfit.TitleIsPrefix,
            TitleJson = outfit.TitleJson,
            HeelsData = outfit.HeelsData,
            HeelsLabel = outfit.HeelsLabel,
            MoodleId = outfit.MoodleId,
            MoodleName = outfit.MoodleName,
            CollectionDesigns = new Dictionary<Guid, string>(outfit.CollectionDesigns),
        };
        CurrentList.Insert(CurrentList.IndexOf(outfit) + 1, copy);
        cfg.Save();
        selectedId = copy.Id;
    }

    private void ApplyOutfit(Outfit outfit)
    {
        var result = outfitsTab ? plugin.Outfits.ApplyDesignOnly(outfit) : plugin.Outfits.Apply(outfit);
        SetStatus(result.Message, !result.Success);
        if (result.Success && Plugin.Config.CloseWindowAfterApply)
            IsOpen = false;
    }

    private static void OpenInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Could not open Explorer.");
        }
    }

    // ---------------------------------------------------------------- Settings

    private void DrawSettings()
    {
        var cfg = Plugin.Config;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12));
        if (!ImGui.BeginChild("##settings", Vector2.Zero, false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            ImGui.EndChild();
            ImGui.PopStyleVar();
            return;
        }

        Theme.SectionTitle(FontAwesomeIcon.Camera, "Camera");
        var hideUi = cfg.HideGameUiForPhoto;
        if (ImGui.Checkbox("Automatically hide the game UI for photos", ref hideUi))
        {
            cfg.HideGameUiForPhoto = hideUi;
            cfg.Save();
        }

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.FolderOpen, "Open photo folder"))
        {
            try
            {
                Process.Start(new ProcessStartInfo(Plugin.PhotoDirectory) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Could not open folder.");
            }
        }

        ImGui.Spacing();
        ImGui.Spacing();
        Theme.SectionTitle(FontAwesomeIcon.Palette, "Look");
        var thumb = cfg.ThumbnailSize;
        ImGui.SetNextItemWidth(Theme.Scale(220));
        if (ImGui.SliderFloat("Card size", ref thumb, 80f, 240f, "%.0f"))
            cfg.ThumbnailSize = thumb;
        if (ImGui.IsItemDeactivatedAfterEdit())
            cfg.Save();

        var serverBar = cfg.ShowInServerBar;
        if (ImGui.Checkbox("Show the current look in the server info bar (top right)", ref serverBar))
        {
            cfg.ShowInServerBar = serverBar;
            cfg.Save();
        }

        var clothesOnly = cfg.OutfitsClothesOnly;
        if (ImGui.Checkbox("Outfits only change clothes (keep race, face and body)", ref clothesOnly))
        {
            cfg.OutfitsClothesOnly = clothesOnly;
            cfg.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("For the Outfits tab and outfits under a collection.\nTurn off if your outfits should also change race, face, hair etc.");

        ImGui.SetNextItemWidth(Theme.Scale(220));
        var conflictLabels = new[] { "Do nothing", "Warn me", "Switch them off" };
        var conflictMode = (int)cfg.ModConflicts;
        if (ImGui.Combo("When mods in my collection get in the way of an outfit's mods", ref conflictMode, conflictLabels, conflictLabels.Length))
        {
            cfg.ModConflicts = (ConflictMode)conflictMode;
            cfg.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("\"Get in the way\" = they change the same items or body parts.\nSwitched off only while you wear the outfit, your collection stays the same.");

        var close = cfg.CloseWindowAfterApply;
        if (ImGui.Checkbox("Close window after applying an outfit", ref close))
        {
            cfg.CloseWindowAfterApply = close;
            cfg.Save();
        }

        ImGui.Spacing();
        ImGui.Spacing();
        Theme.SectionTitle(FontAwesomeIcon.ExchangeAlt, "Move to another PC");
        ImGui.TextColored(Theme.Muted, "Export puts all entries, rules, settings, pictures and the Glamourer designs\nthey use into one file. Import it on the other PC. Penumbra collections,\nCustomize+ profiles and Moodles are found again by name there.");
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.FileExport, "Export …"))
        {
            fileDialog.SaveFileDialog("Export Glamfastic", ".zip", $"Glamfastic-{DateTime.Now:yyyy-MM-dd}", ".zip", (ok, path) =>
            {
                if (!ok || string.IsNullOrEmpty(path))
                    return;
                var (success, message) = plugin.Backup.Export(path);
                SetStatus(message, !success);
                if (success)
                    Plugin.ChatGui.Print($"[Glamfastic] {message}");
                else
                    Plugin.ChatGui.PrintError($"[Glamfastic] {message}");
            });
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.FileImport, "Import …"))
        {
            fileDialog.OpenFileDialog("Import Glamfastic", ".zip", (ok, path) =>
            {
                if (!ok || string.IsNullOrEmpty(path))
                    return;
                var (success, message) = plugin.Backup.Import(path);
                photoIndex.Clear();
                RefreshLists();
                if (success)
                    Plugin.ChatGui.Print($"[Glamfastic] {message}");
                else
                    Plugin.ChatGui.PrintError($"[Glamfastic] {message}");
            });
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Entries you already have stay. Same entries get updated.\nA backup of your current setup is saved first.");

        ImGui.Spacing();
        ImGui.Spacing();
        if (ImGui.CollapsingHeader("Commands and help"))
        {
            ImGui.Indent();
            ImGui.TextColored(Theme.Muted, "/gf or /glamfastic opens this window.\n/gf <name> applies an outfit right away, handy for macros.\n/gf undo goes back to your previous look.\n/gf random picks a random outfit, /gf random <tag> one with that tag.");
            ImGui.Unindent();
        }

        if (ImGui.CollapsingHeader("Advanced"))
        {
            ImGui.Indent();
            ImGui.TextColored(Theme.Accent, "Penumbra");
            ImGui.TextUnformatted("Where should the collection go when you apply an outfit?");
            var target = (int)cfg.CollectionTarget;
            if (ImGui.RadioButton("Automatic (recommended) – makes sure it really lands on your character", ref target, (int)CollectionTarget.Automatic)
                | ImGui.RadioButton("\"Your Character\" only", ref target, (int)CollectionTarget.YourCharacter)
                | ImGui.RadioButton("Only the character you're logged in with right now (individual assignment)", ref target, (int)CollectionTarget.CurrentCharacterOnly))
            {
                cfg.CollectionTarget = (CollectionTarget)target;
                cfg.Save();
            }

            ImGui.TextColored(Theme.Muted, "Automatic uses your character's own assignment in Penumbra if it has one, otherwise \"Your Character\".");

            var selectInWindow = cfg.SelectInPenumbraWindow;
            if (ImGui.Checkbox("Also select the collection in Penumbra's window", ref selectInWindow))
            {
                cfg.SelectInPenumbraWindow = selectInWindow;
                cfg.Save();
            }

            var redraw = cfg.RedrawAfterCollectionChange;
            if (ImGui.Checkbox("Redraw character after switching collections", ref redraw))
            {
                cfg.RedrawAfterCollectionChange = redraw;
                cfg.Save();
            }

            ImGui.Spacing();
            ImGui.TextColored(Theme.Accent, "Photos");
            var maxSize = cfg.PhotoMaxSize;
            ImGui.SetNextItemWidth(Theme.Scale(220));
            if (ImGui.SliderInt("Max picture size (pixels)", ref maxSize, 256, 2048))
                cfg.PhotoMaxSize = maxSize;
            if (ImGui.IsItemDeactivatedAfterEdit())
                cfg.Save();
            ImGui.Unindent();
        }

        ImGui.EndChild();
        ImGui.PopStyleVar();
    }
}
