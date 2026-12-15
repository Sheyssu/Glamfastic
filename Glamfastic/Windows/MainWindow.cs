using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Glamfastic.Camera;

namespace Glamfastic.Windows;

public sealed class MainWindow : Window
{
    private static readonly Vector4 Green = new(0.45f, 0.85f, 0.45f, 1f);
    private static readonly Vector4 Red = new(0.95f, 0.45f, 0.45f, 1f);
    private static readonly Vector4 Grey = new(0.6f, 0.6f, 0.6f, 1f);

    private readonly Plugin plugin;

    private Guid? selectedId;
    private string search = string.Empty;
    private string collectionFilter = string.Empty;
    private string designFilter = string.Empty;
    private Dictionary<Guid, string> collections = new();
    private Dictionary<Guid, string> designs = new();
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
            MinimumSize = new Vector2(640, 420),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        Size = new Vector2(900, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void OnOpen() => RefreshLists();

    private void RefreshLists()
    {
        if (plugin.Penumbra.Available)
            collections = plugin.Penumbra.GetCollections();
        if (plugin.Glamourer.Available)
            designs = plugin.Glamourer.GetDesigns();

        // Namen aktualisieren, falls in Penumbra/Glamourer umbenannt wurde.
        var changed = false;
        foreach (var o in Plugin.Config.Outfits)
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
        }

        if (changed)
            Plugin.Config.Save();
    }

    public override void Draw()
    {
        DrawStatusBar();
        ImGui.Separator();

        if (ImGui.BeginTabBar("##tabs"))
        {
            if (ImGui.BeginTabItem("Outfits"))
            {
                DrawOutfitsTab();
                ImGui.EndTabItem();
            }

            var flags = ShowSettings ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
            ShowSettings = false;
            if (ImGui.BeginTabItem("Einstellungen", flags))
            {
                DrawSettingsTab();
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }
    }

    private void DrawStatusBar()
    {
        DrawPluginStatus("Penumbra", plugin.Penumbra.Available);
        ImGui.SameLine(0, 20);
        DrawPluginStatus("Glamourer", plugin.Glamourer.Available);
        ImGui.SameLine(0, 20);
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.SyncAlt, "Listen neu laden"))
            RefreshLists();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Lädt Collections und Designs neu aus Penumbra und Glamourer.");

        if (statusMessage.Length > 0 && DateTime.UtcNow - statusTime < TimeSpan.FromSeconds(8))
        {
            ImGui.SameLine(0, 20);
            ImGui.TextColored(statusIsError ? Red : Green, statusMessage);
        }
    }

    private static void DrawPluginStatus(string name, bool ok)
    {
        ImGui.TextColored(ok ? Green : Red, ok ? "●" : "○");
        ImGui.SameLine(0, 4);
        ImGui.TextUnformatted(ok ? name : $"{name} fehlt");
        if (!ok && ImGui.IsItemHovered())
            ImGui.SetTooltip($"{name} ist nicht installiert oder nicht geladen.");
    }

    private void SetStatus(string message, bool error)
    {
        statusMessage = message;
        statusIsError = error;
        statusTime = DateTime.UtcNow;
    }

    // ---------------------------------------------------------------- Outfits

    private void DrawOutfitsTab()
    {
        var cfg = Plugin.Config;

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, "Neues Outfit"))
        {
            var outfit = new Outfit { Name = $"Outfit {cfg.Outfits.Count + 1}" };
            cfg.Outfits.Add(outfit);
            cfg.Save();
            selectedId = outfit.Id;
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(220);
        ImGui.InputTextWithHint("##search", "Suchen …", ref search, 100);

        var detailWidth = 330f * ImGuiHelpers.GlobalScale;
        var listWidth = Math.Max(150f, ImGui.GetContentRegionAvail().X - detailWidth - ImGui.GetStyle().ItemSpacing.X);

        if (ImGui.BeginChild("##list", new Vector2(listWidth, 0), true))
            DrawOutfitGrid();
        ImGui.EndChild();

        ImGui.SameLine();

        if (ImGui.BeginChild("##details", new Vector2(0, 0), true))
        {
            var selected = cfg.Outfits.FirstOrDefault(o => o.Id == selectedId);
            if (selected == null)
                ImGui.TextColored(Grey, cfg.Outfits.Count == 0
                    ? "Noch keine Outfits. Klicke auf \"Neues Outfit\"."
                    : "Wähle links ein Outfit aus.");
            else
                DrawDetails(selected);
        }

        ImGui.EndChild();
    }

    private IEnumerable<Outfit> FilteredOutfits()
    {
        var term = search.Trim();
        return Plugin.Config.Outfits.Where(o => term.Length == 0
            || o.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || o.Category.Contains(term, StringComparison.OrdinalIgnoreCase)
            || o.CollectionName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || o.DesignName.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    private void DrawOutfitGrid()
    {
        var groups = FilteredOutfits()
            .GroupBy(o => string.IsNullOrWhiteSpace(o.Category) ? string.Empty : o.Category.Trim())
            .OrderBy(g => g.Key.Length == 0 ? 1 : 0)
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (groups.Count == 0)
        {
            ImGui.TextColored(Grey, "Keine Outfits gefunden.");
            return;
        }

        var showHeaders = groups.Count > 1 || groups[0].Key.Length > 0;
        foreach (var group in groups)
        {
            if (showHeaders)
            {
                var header = group.Key.Length == 0 ? "Ohne Kategorie" : group.Key;
                if (!ImGui.CollapsingHeader($"{header} ({group.Count()})###cat_{header}", ImGuiTreeNodeFlags.DefaultOpen))
                    continue;
            }

            DrawCards(group.ToList());
        }
    }

    private void DrawCards(List<Outfit> outfits)
    {
        var thumb = Plugin.Config.ThumbnailSize * ImGuiHelpers.GlobalScale;
        var cardSize = new Vector2(thumb, thumb * 4f / 3f + ImGui.GetTextLineHeightWithSpacing());
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var perRow = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + spacing) / (cardSize.X + spacing)));

        for (var i = 0; i < outfits.Count; i++)
        {
            if (i % perRow != 0)
                ImGui.SameLine();
            DrawCard(outfits[i], cardSize);
        }
    }

    private void DrawCard(Outfit outfit, Vector2 size)
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##card_{outfit.Id}", size);
        var hovered = ImGui.IsItemHovered();
        var doubleClicked = hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left);

        if (clicked)
            selectedId = outfit.Id;
        if (doubleClicked)
            ApplyOutfit(outfit);

        if (ImGui.BeginPopupContextItem($"##ctx_{outfit.Id}"))
        {
            if (ImGui.Selectable("Anwenden"))
                ApplyOutfit(outfit);
            if (ImGui.Selectable("Foto aufnehmen"))
                plugin.Camera.Begin(outfit);
            ImGui.EndPopup();
        }

        if (hovered)
            ImGui.SetTooltip($"{outfit.Name}\nCollection: {Display(outfit.CollectionName, outfit.CollectionId)}\nDesign: {Display(outfit.DesignName, outfit.DesignId)}\n\nDoppelklick: anwenden · Rechtsklick: Menü");

        var imageHeight = size.X * 4f / 3f;
        var imageMin = pos;
        var imageMax = pos + new Vector2(size.X, imageHeight);
        draw.AddRectFilled(imageMin, imageMax, ImGui.GetColorU32(ImGuiCol.FrameBg), 4f);
        if (!DrawImageFitted(draw, outfit, imageMin, imageMax))
        {
            var text = "Kein Foto";
            var ts = ImGui.CalcTextSize(text);
            draw.AddText(imageMin + (imageMax - imageMin - ts) / 2f, ImGui.GetColorU32(ImGuiCol.TextDisabled), text);
        }

        var isSelected = outfit.Id == selectedId;
        if (isSelected || hovered)
        {
            var color = isSelected ? ImGui.GetColorU32(ImGuiCol.CheckMark) : ImGui.GetColorU32(ImGuiCol.ButtonHovered);
            draw.AddRect(imageMin, imageMax, color, 4f, ImDrawFlags.None, isSelected ? 3f : 2f);
        }

        var name = Ellipsize(outfit.Name, size.X);
        var nameSize = ImGui.CalcTextSize(name);
        draw.AddText(new Vector2(pos.X + (size.X - nameSize.X) / 2f, imageMax.Y + 2), ImGui.GetColorU32(ImGuiCol.Text), name);
    }

    private static string Ellipsize(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width)
            return text;
        for (var len = text.Length - 1; len > 0; len--)
        {
            var candidate = text[..len] + "…";
            if (ImGui.CalcTextSize(candidate).X <= width)
                return candidate;
        }

        return "…";
    }

    /// <summary>Zeichnet das Vorschaubild, seitenverhältnisgetreu in den Bereich eingepasst.</summary>
    private static bool DrawImageFitted(ImDrawListPtr draw, Outfit outfit, Vector2 min, Vector2 max)
    {
        var path = ImagePath(outfit);
        if (path == null)
            return false;

        var wrap = Plugin.TextureProvider.GetFromFileAbsolute(path).GetWrapOrDefault();
        if (wrap == null)
            return false;

        var area = max - min;
        var scale = Math.Min(area.X / wrap.Width, area.Y / wrap.Height);
        var size = new Vector2(wrap.Width, wrap.Height) * scale;
        var p0 = min + (area - size) / 2f;
        draw.AddImageRounded(wrap.Handle, p0, p0 + size, Vector2.Zero, Vector2.One, 0xFFFFFFFF, 4f);
        return true;
    }

    private static string? ImagePath(Outfit outfit)
    {
        if (string.IsNullOrEmpty(outfit.ImageFile))
            return null;
        var path = Path.Combine(Plugin.PhotoDirectory, outfit.ImageFile);
        return File.Exists(path) ? path : null;
    }

    private static string Display(string name, Guid? id)
        => id == null ? "(keine)" : name.Length > 0 ? name : id.Value.ToString();

    // ---------------------------------------------------------------- Details

    private void DrawDetails(Outfit outfit)
    {
        var cfg = Plugin.Config;
        var width = ImGui.GetContentRegionAvail().X;

        // Großes Vorschaubild
        var previewSize = new Vector2(width, Math.Min(width * 4f / 3f, 320f * ImGuiHelpers.GlobalScale));
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + previewSize, ImGui.GetColorU32(ImGuiCol.FrameBg), 4f);
        if (!DrawImageFitted(draw, outfit, pos, pos + previewSize))
        {
            const string text = "Noch kein Foto – nimm eins mit der Kamera auf.";
            var ts = ImGui.CalcTextSize(text);
            draw.AddText(pos + (previewSize - ts) / 2f, ImGui.GetColorU32(ImGuiCol.TextDisabled), text);
        }

        ImGui.Dummy(previewSize);

        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Camera, "Foto aufnehmen"))
            plugin.Camera.Begin(outfit);
        if (ImagePath(outfit) is { } imagePath)
        {
            ImGui.SameLine();
            if (ImGuiComponents.IconButton(FontAwesomeIcon.FolderOpen))
                OpenInExplorer(imagePath);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Foto im Ordner anzeigen");
            ImGui.SameLine();
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Trash) && ImGui.GetIO().KeyCtrl)
            {
                CameraService.DeleteImageFile(outfit.ImageFile);
                outfit.ImageFile = null;
                cfg.Save();
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Foto entfernen (Strg gedrückt halten und klicken)");
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        var labelWidth = 90f * ImGuiHelpers.GlobalScale;

        Label("Name", labelWidth);
        var name = outfit.Name;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputText("##name", ref name, 100))
            outfit.Name = name;
        if (ImGui.IsItemDeactivatedAfterEdit())
            cfg.Save();

        Label("Kategorie", labelWidth);
        var category = outfit.Category;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##category", "optional, z. B. Alltag", ref category, 60))
            outfit.Category = category;
        if (ImGui.IsItemDeactivatedAfterEdit())
            cfg.Save();

        Label("Collection", labelWidth);
        DrawCollectionCombo(outfit);

        Label("Design", labelWidth);
        DrawDesignCombo(outfit);

        ImGui.TextUnformatted("Notizen");
        var notes = outfit.Notes;
        if (ImGui.InputTextMultiline("##notes", ref notes, 1000, new Vector2(-1, 60 * ImGuiHelpers.GlobalScale)))
            outfit.Notes = notes;
        if (ImGui.IsItemDeactivatedAfterEdit())
            cfg.Save();

        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.2f, 0.5f, 0.25f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.25f, 0.6f, 0.3f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.15f, 0.4f, 0.2f, 1f));
        if (ImGui.Button("Outfit anwenden", new Vector2(-1, 36 * ImGuiHelpers.GlobalScale)))
            ApplyOutfit(outfit);
        ImGui.PopStyleColor(3);

        ImGui.Spacing();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Copy, "Duplizieren"))
        {
            var copy = new Outfit
            {
                Name = outfit.Name + " (Kopie)",
                Category = outfit.Category,
                Notes = outfit.Notes,
                CollectionId = outfit.CollectionId,
                CollectionName = outfit.CollectionName,
                DesignId = outfit.DesignId,
                DesignName = outfit.DesignName,
            };
            cfg.Outfits.Insert(cfg.Outfits.IndexOf(outfit) + 1, copy);
            cfg.Save();
            selectedId = copy.Id;
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Trash, "Löschen") && ImGui.GetIO().KeyCtrl)
        {
            CameraService.DeleteImageFile(outfit.ImageFile);
            cfg.Outfits.Remove(outfit);
            cfg.Save();
            selectedId = null;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Strg gedrückt halten und klicken, um das Outfit zu löschen.");
    }

    private static void Label(string text, float width)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(text);
        ImGui.SameLine(width);
    }

    private void DrawCollectionCombo(Outfit outfit)
    {
        var cfg = Plugin.Config;
        ImGui.SetNextItemWidth(-1 - (ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X));
        var preview = Display(outfit.CollectionName, outfit.CollectionId);
        if (ImGui.BeginCombo("##collection", preview, ImGuiComboFlags.HeightLarge))
        {
            if (ImGui.IsWindowAppearing())
            {
                collectionFilter = string.Empty;
                if (plugin.Penumbra.Available)
                    collections = plugin.Penumbra.GetCollections();
                ImGui.SetKeyboardFocusHere();
            }

            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##cfilter", "Suchen …", ref collectionFilter, 100);

            if (ImGui.Selectable("(keine)", outfit.CollectionId == null))
            {
                outfit.CollectionId = null;
                outfit.CollectionName = string.Empty;
                cfg.Save();
            }

            if (!plugin.Penumbra.Available)
                ImGui.TextColored(Red, "Penumbra ist nicht geladen.");

            foreach (var (id, name) in collections.OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
            {
                if (collectionFilter.Length > 0 && !name.Contains(collectionFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (ImGui.Selectable($"{name}##{id}", outfit.CollectionId == id))
                {
                    outfit.CollectionId = id;
                    outfit.CollectionName = name;
                    cfg.Save();
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButton("##takecurrent", FontAwesomeIcon.Download))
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
                SetStatus("Konnte die aktuelle Collection nicht lesen.", true);
            }
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Die Collection übernehmen, die gerade auf deinem Charakter aktiv ist.");
    }

    private void DrawDesignCombo(Outfit outfit)
    {
        var cfg = Plugin.Config;
        ImGui.SetNextItemWidth(-1);
        var preview = Display(outfit.DesignName, outfit.DesignId);
        if (ImGui.BeginCombo("##design", preview, ImGuiComboFlags.HeightLarge))
        {
            if (ImGui.IsWindowAppearing())
            {
                designFilter = string.Empty;
                if (plugin.Glamourer.Available)
                    designs = plugin.Glamourer.GetDesigns();
                ImGui.SetKeyboardFocusHere();
            }

            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##dfilter", "Suchen …", ref designFilter, 100);

            if (ImGui.Selectable("(keine)", outfit.DesignId == null))
            {
                outfit.DesignId = null;
                outfit.DesignName = string.Empty;
                cfg.Save();
            }

            if (!plugin.Glamourer.Available)
                ImGui.TextColored(Red, "Glamourer ist nicht geladen.");

            foreach (var (id, name) in designs.OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
            {
                if (designFilter.Length > 0 && !name.Contains(designFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (ImGui.Selectable($"{name}##{id}", outfit.DesignId == id))
                {
                    outfit.DesignId = id;
                    outfit.DesignName = name;
                    cfg.Save();
                }
            }

            ImGui.EndCombo();
        }
    }

    private void ApplyOutfit(Outfit outfit)
    {
        var result = plugin.Outfits.Apply(outfit);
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
            Plugin.Log.Warning(ex, "Explorer konnte nicht geöffnet werden.");
        }
    }

    // ---------------------------------------------------------------- Einstellungen

    private void DrawSettingsTab()
    {
        var cfg = Plugin.Config;

        ImGui.TextUnformatted("Penumbra-Collection setzen für:");
        var target = (int)cfg.CollectionTarget;
        if (ImGui.RadioButton("\"Your Character\" (gilt für jeden Charakter, mit dem du eingeloggt bist)", ref target, 0)
            | ImGui.RadioButton("Nur den aktuell eingeloggten Charakter (individuelle Zuweisung)", ref target, 1))
        {
            cfg.CollectionTarget = (CollectionTarget)target;
            cfg.Save();
        }

        ImGui.TextColored(Grey, "Hinweis: Hat dein Charakter in Penumbra eine eigene individuelle Zuweisung,\nhat diese Vorrang vor \"Your Character\". Dann die zweite Option wählen.");

        ImGui.Spacing();
        var redraw = cfg.RedrawAfterCollectionChange;
        if (ImGui.Checkbox("Charakter nach Collection-Wechsel neu zeichnen", ref redraw))
        {
            cfg.RedrawAfterCollectionChange = redraw;
            cfg.Save();
        }

        var close = cfg.CloseWindowAfterApply;
        if (ImGui.Checkbox("Fenster nach dem Anwenden schließen", ref close))
        {
            cfg.CloseWindowAfterApply = close;
            cfg.Save();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextUnformatted("Kamera");

        var hideUi = cfg.HideGameUiForPhoto;
        if (ImGui.Checkbox("Spiel-UI beim Foto automatisch ausblenden", ref hideUi))
        {
            cfg.HideGameUiForPhoto = hideUi;
            cfg.Save();
        }

        var countdown = cfg.PhotoCountdownSeconds;
        ImGui.SetNextItemWidth(200);
        if (ImGui.SliderInt("Countdown (Sekunden)", ref countdown, 0, 10))
            cfg.PhotoCountdownSeconds = countdown;
        if (ImGui.IsItemDeactivatedAfterEdit())
            cfg.Save();

        var maxSize = cfg.PhotoMaxSize;
        ImGui.SetNextItemWidth(200);
        if (ImGui.SliderInt("Maximale Bildgröße (Pixel)", ref maxSize, 256, 2048))
            cfg.PhotoMaxSize = maxSize;
        if (ImGui.IsItemDeactivatedAfterEdit())
            cfg.Save();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextUnformatted("Ansicht");
        var thumb = cfg.ThumbnailSize;
        ImGui.SetNextItemWidth(200);
        if (ImGui.SliderFloat("Größe der Vorschaubilder", ref thumb, 60f, 220f, "%.0f"))
            cfg.ThumbnailSize = thumb;
        if (ImGui.IsItemDeactivatedAfterEdit())
            cfg.Save();

        ImGui.Spacing();
        ImGui.Separator();
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.FolderOpen, "Foto-Ordner öffnen"))
        {
            try
            {
                Process.Start(new ProcessStartInfo(Plugin.PhotoDirectory) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Ordner konnte nicht geöffnet werden.");
            }
        }

        ImGui.Spacing();
        ImGui.TextColored(Grey, "Befehle: /glamfastic (oder /gf) öffnet das Fenster.\n/glamfastic <Name> wendet ein Outfit direkt an – praktisch für Makros.");
    }
}
