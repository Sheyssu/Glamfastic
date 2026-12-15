using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace Glamfastic;

/// <summary>A saved outfit: Penumbra collection + Glamourer design + preview picture.</summary>
[Serializable]
public sealed class Outfit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "New outfit";
    public string Category { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;

    public Guid? CollectionId { get; set; }
    public string CollectionName { get; set; } = string.Empty;

    public Guid? DesignId { get; set; }
    public string DesignName { get; set; } = string.Empty;

    /// <summary>File name of the preview picture inside the plugin's photo folder.</summary>
    public string? ImageFile { get; set; }
}

public enum CollectionTarget
{
    /// <summary>Penumbra's "Your Character" assignment – works for whatever character you are logged in with.</summary>
    YourCharacter,

    /// <summary>Individual assignment for the currently logged-in character only.</summary>
    CurrentCharacterOnly,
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
    public int Version { get; set; } = 1;

    public List<Outfit> Outfits { get; set; } = new();

    public CollectionTarget CollectionTarget { get; set; } = CollectionTarget.YourCharacter;
    public bool RedrawAfterCollectionChange { get; set; } = true;
    public bool CloseWindowAfterApply { get; set; } = false;

    public bool HideGameUiForPhoto { get; set; } = true;
    public int PhotoCountdownSeconds { get; set; } = 3;
    public PhotoFormat PhotoFormat { get; set; } = PhotoFormat.Portrait;
    public float PhotoFrameSize { get; set; } = 0.75f;
    public int PhotoMaxSize { get; set; } = 1024;

    public float ThumbnailSize { get; set; } = 110f;

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
