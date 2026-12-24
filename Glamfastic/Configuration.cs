using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Configuration;

namespace Glamfastic;

/// <summary>A saved outfit: Penumbra collection + Glamourer design + Customize+ profile + preview picture.</summary>
[Serializable]
public sealed class Outfit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New outfit";
    /// <summary>Old single category, only read once to turn it into a tag.</summary>
    public string Category { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = new();

    public bool HasTag(string tag) => Tags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
    public string Notes { get; set; } = string.Empty;
    public bool Favorite { get; set; }

    public Guid? CollectionId { get; set; }
    public string CollectionName { get; set; } = string.Empty;

    public Guid? DesignId { get; set; }
    public string DesignName { get; set; } = string.Empty;

    public Guid? ProfileId { get; set; }
    public string ProfileName { get; set; } = string.Empty;
    /// <summary>Applying this entry turns Customize+ off for your character.</summary>
    public bool ProfileOff { get; set; }

    /// <summary>Honorific title. Empty = don't touch the title.</summary>
    public string Title { get; set; } = string.Empty;
    public bool TitleIsPrefix { get; set; }
    /// <summary>Full Honorific title data (with colours) if it was taken from your current title.</summary>
    public string? TitleJson { get; set; }

    /// <summary>Simple Heels setup, saved from your character.</summary>
    public string? HeelsData { get; set; }
    public string HeelsLabel { get; set; } = string.Empty;

    /// <summary>Moodles preset or single moodle.</summary>
    public Guid? MoodleId { get; set; }
    public string MoodleName { get; set; } = string.Empty;

    /// <summary>File name of the preview picture inside the plugin's photo folder.</summary>
    public string? ImageFile { get; set; }

    /// <summary>Single Penumbra mods that get switched on (in whatever collection is active) when this is applied.</summary>
    public List<ModLink> Mods { get; set; } = new();
    /// <summary>The mods were found automatically once for the current design.</summary>
    public bool ModsDetected { get; set; }

    /// <summary>Outfits tab: the Collections entry this outfit belongs to (shown under that collection).</summary>
    public Guid? ParentId { get; set; }

    public Outfit ShallowCopy() => (Outfit)MemberwiseClone();

    /// <summary>More pictures besides the main one (file names inside the photo folder).</summary>
    public List<string> ExtraImages { get; set; } = new();

    /// <summary>Zoom and position per picture (file name), so the card shows the part you picked.</summary>
    public Dictionary<string, PhotoView> PhotoViews { get; set; } = new();

    /// <summary>Collections tab: the designs you picked for this collection (id → name), to switch between them quickly.</summary>
    public Dictionary<Guid, string> CollectionDesigns { get; set; } = new();
}

/// <summary>Which part of a picture is shown: zoom (1 = whole picture) and the center (0..1).</summary>
[Serializable]
public sealed class PhotoView
{
    public float Zoom { get; set; } = 1f;
    public float X { get; set; } = 0.5f;
    public float Y { get; set; } = 0.5f;

    public bool IsDefault => Zoom <= 1.001f && Math.Abs(X - 0.5f) < 0.001f && Math.Abs(Y - 0.5f) < 0.001f;
}

/// <summary>A Penumbra mod with the options it should use.</summary>
[Serializable]
public sealed class ModLink
{
    /// <summary>Mod folder name – this is how Penumbra knows the mod, it stays the same when you rename it.</summary>
    public string Directory { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>Option group → chosen options.</summary>
    public Dictionary<string, List<string>> Settings { get; set; } = new();
}

public enum ConflictMode
{
    Ignore,
    Warn,
    TurnOff,
}

public enum RuleTrigger
{
    Login,
    JobChange,
    GearsetChange,
    EnterZone,
}

/// <summary>"When X happens, put on Y."</summary>
[Serializable]
public sealed class AutoRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public bool Enabled { get; set; } = true;
    public string Name { get; set; } = string.Empty;
    public RuleTrigger Trigger { get; set; } = RuleTrigger.EnterZone;

    /// <summary>Job for <see cref="RuleTrigger.JobChange"/>. 0 = any job.</summary>
    public uint JobId { get; set; }
    public string JobName { get; set; } = string.Empty;

    /// <summary>Gearset number (1-based, like in game) for <see cref="RuleTrigger.GearsetChange"/>. 0 = any gearset.</summary>
    public int Gearset { get; set; }
    public string GearsetName { get; set; } = string.Empty;

    /// <summary>Zone for <see cref="RuleTrigger.EnterZone"/>. Matched by name, so all wards/instances of a zone count.</summary>
    public uint TerritoryId { get; set; }
    public string ZoneName { get; set; } = string.Empty;

    /// <summary>true = entry from the Outfits tab, false = entry from the Collections tab.</summary>
    public bool FromOutfitsTab { get; set; }
    public Guid? EntryId { get; set; }

    /// <summary>Collections only: an outfit linked to that collection to put on with it.</summary>
    public Guid? OutfitId { get; set; }

    /// <summary>Collections only: a design from that collection's design list to put on with it.</summary>
    public Guid? DesignId { get; set; }
}

public enum CollectionTarget
{
    /// <summary>
    /// Makes sure the collection actually ends up on your character: uses your character's individual
    /// assignment if it has one, otherwise "Your Character", and falls back to an individual assignment
    /// if something else still wins.
    /// </summary>
    Automatic = 2,

    /// <summary>Penumbra's "Your Character" assignment – works for whatever character you are logged in with.</summary>
    YourCharacter = 0,

    /// <summary>Individual assignment for the currently logged-in character only.</summary>
    CurrentCharacterOnly = 1,
}

public enum PhotoFormat
{
    Portrait,
    Square,
    Landscape,
    FullScreen,
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 7;

    /// <summary>"Collections" tab: collection + design + Customize+ + extras.</summary>
    public List<Outfit> Outfits { get; set; } = new();

    /// <summary>"Outfits" tab: Glamourer designs only.</summary>
    public List<Outfit> GlamourOutfits { get; set; } = new();

    public CollectionTarget CollectionTarget { get; set; } = CollectionTarget.Automatic;

    /// <summary>Also select the collection in Penumbra's own window (its "Current" collection).</summary>
    public bool SelectInPenumbraWindow { get; set; } = true;
    public bool RedrawAfterCollectionChange { get; set; } = true;
    public bool CloseWindowAfterApply { get; set; } = false;

    public bool HideGameUiForPhoto { get; set; } = true;
    public PhotoFormat PhotoFormat { get; set; } = PhotoFormat.Portrait;
    /// <summary>Corners keep the aspect ratio (Shift does the same while dragging). Edges always move freely.</summary>
    public bool PhotoLockAspect { get; set; } = false;

    // Photo box position and size, relative to the screen (0..1).
    public float PhotoFrameX { get; set; } = 0.359375f;
    public float PhotoFrameY { get; set; } = 0.125f;
    public float PhotoFrameW { get; set; } = 0.28125f;
    public float PhotoFrameH { get; set; } = 0.75f;
    public int PhotoMaxSize { get; set; } = 1024;

    public float ThumbnailSize { get; set; } = 150f;
    public bool FavoritesFirst { get; set; } = true;

    /// <summary>Show the current look in the server info bar (top right of the game screen).</summary>
    public bool ShowInServerBar { get; set; } = false;

    /// <summary>Outfits tab (and outfits under a collection) only change clothes, never race, face or body.</summary>
    public bool OutfitsClothesOnly { get; set; } = true;

    /// <summary>What to do when mods in your collection change the same things as an outfit's mods.</summary>
    public ConflictMode ModConflicts { get; set; } = ConflictMode.Warn;

    /// <summary>"Rules" tab: put on an entry automatically on login, job/gearset change or when entering a zone.</summary>
    public List<AutoRule> Rules { get; set; } = new();
    public bool RulesEnabled { get; set; } = true;
    public bool RulesChatMessage { get; set; } = true;

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
