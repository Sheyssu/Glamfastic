using System;
using System.IO;
using System.Linq;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Glamfastic.Camera;
using Glamfastic.Ipc;
using Glamfastic.Windows;

namespace Glamfastic;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/glamfastic";
    private const string ShortCommand = "/gf";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ITextureReadbackProvider TextureReadback { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;

    /// <summary>Ko-fi page.</summary>
    public const string KoFiUrl = "https://ko-fi.com/sheyssu";

    private Dalamud.Game.Gui.Dtr.IDtrBarEntry? serverBarEntry;
    private string? serverBarText;

    public static Configuration Config { get; private set; } = null!;

    public PenumbraIpc Penumbra { get; }
    public PenumbraModsIpc PenumbraMods { get; }
    public GlamourerIpc Glamourer { get; }
    public CustomizePlusIpc CustomizePlus { get; }
    public HonorificIpc Honorific { get; }
    public HeelsIpc Heels { get; }
    public MoodlesIpc Moodles { get; }
    public OutfitService Outfits { get; }
    public CameraService Camera { get; }
    public AutomationService Automation { get; }
    public BackupService Backup { get; }
    public ModDetector ModDetector { get; }

    public readonly WindowSystem WindowSystem = new("Glamfastic");
    public MainWindow MainWindow { get; }
    public CameraWindow CameraWindow { get; }
    public FrameWindow FrameWindow { get; }

    public static string PhotoDirectory
    {
        get
        {
            var dir = Path.Combine(PluginInterface.GetPluginConfigDirectory(), "Photos");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (Config.Version < 2)
        {
            // v2: switching collections now defaults to the automatic mode.
            Config.CollectionTarget = CollectionTarget.Automatic;
            Config.SelectInPenumbraWindow = true;
            Config.Version = 2;
            Config.Save();
        }

        if (Config.Version < 3)
        {
            // v3: edges of the photo box move freely now.
            Config.PhotoLockAspect = false;
            Config.Version = 3;
            Config.Save();
        }

        if (Config.Version < 4)
        {
            // v4: bigger cards.
            Config.ThumbnailSize = Math.Max(Config.ThumbnailSize, 150f);
            Config.Version = 4;
            Config.Save();
        }

        if (Config.Version < 5)
        {
            // v5: categories became tags.
            MigrateCategories(Config);
            Config.Version = 5;
            Config.Save();
        }

        if (Config.Version < 7)
        {
            // v7: Glamfastic no longer sets Simple Heels (that locked Simple Heels' own settings).
            // Forget saved heels and give control back to Simple Heels once you're logged in.
            foreach (var o in Config.Outfits.Concat(Config.GlamourOutfits))
            {
                o.HeelsData = null;
                o.HeelsLabel = string.Empty;
            }

            releaseHeels = true;
        }

        if (Config.Version < 6)
        {
            // v6: mod options saved by 1.0.18-1.0.22 could come from a collection where the mod was off.
            // Forget them, so the options you really use in Penumbra are picked up when applying.
            foreach (var mod in Config.Outfits.Concat(Config.GlamourOutfits).SelectMany(o => o.Mods))
                mod.Settings.Clear();
            Config.Version = 6;
            Config.Save();
        }

        if (Config.Version < 7)
        {
            Config.Version = 7;
            Config.Save();
        }

        Penumbra = new PenumbraIpc(PluginInterface);
        PenumbraMods = new PenumbraModsIpc(PluginInterface);
        Glamourer = new GlamourerIpc(PluginInterface);
        CustomizePlus = new CustomizePlusIpc(PluginInterface);
        Honorific = new HonorificIpc(PluginInterface);
        Heels = new HeelsIpc(PluginInterface);
        Moodles = new MoodlesIpc(PluginInterface);
        Outfits = new OutfitService(this);
        Camera = new CameraService(this);
        Automation = new AutomationService(this);
        Backup = new BackupService(this);
        ModDetector = new ModDetector(this);

        Windows.Theme.Init();
        MainWindow = new MainWindow(this);
        CameraWindow = new CameraWindow(this);
        FrameWindow = new FrameWindow(this);
        WindowSystem.AddWindow(MainWindow);
        WindowSystem.AddWindow(FrameWindow);
        WindowSystem.AddWindow(CameraWindow);

        var help = new CommandInfo(OnCommand)
        {
            HelpMessage = "Opens Glamfastic. Add an outfit name to apply it, e.g. /glamfastic Summer Dress. /glamfastic random [tag] picks a random outfit.",
        };
        CommandManager.AddHandler(Command, help);
        CommandManager.AddHandler(ShortCommand, new CommandInfo(OnCommand) { HelpMessage = "Short for /glamfastic" });

        // Keep the window usable in GPose.
        PluginInterface.UiBuilder.DisableGposeUiHide = true;
        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += OpenSettings;
        Framework.Update += UpdateServerBar;
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= OpenSettings;
        Framework.Update -= UpdateServerBar;
        serverBarEntry?.Remove();
        CommandManager.RemoveHandler(Command);
        CommandManager.RemoveHandler(ShortCommand);

        Automation.Dispose();
        Outfits.ReleaseHeels();
        PenumbraMods.ClearAll();
        Camera.Dispose();
        MainWindow.Dispose();
        WindowSystem.RemoveAllWindows();
        Windows.Theme.Dispose();
    }

    public void ToggleMainUi() => MainWindow.Toggle();

    internal static void MigrateCategories(Configuration config)
    {
        foreach (var outfit in config.Outfits.Concat(config.GlamourOutfits))
        {
            if (!string.IsNullOrWhiteSpace(outfit.Category) && !outfit.HasTag(outfit.Category.Trim()))
                outfit.Tags.Add(outfit.Category.Trim());
            outfit.Category = string.Empty;
        }
    }

    /// <summary>Swaps in a whole new configuration (used by Import).</summary>
    internal static void ReplaceConfig(Configuration config)
    {
        Config = config;
        Config.Save();
    }

    /// <summary>Optional entry in the server info bar showing what you're wearing. Click opens the window.</summary>
    private bool releaseHeels;

    private void UpdateServerBar(IFramework framework)
    {
        if (releaseHeels && ObjectTable.LocalPlayer != null && Heels.Available)
        {
            releaseHeels = false;
            Heels.Clear();
        }

        if (!Config.ShowInServerBar)
        {
            if (serverBarEntry != null)
            {
                serverBarEntry.Remove();
                serverBarEntry = null;
                serverBarText = null;
            }

            return;
        }

        if (serverBarEntry == null)
        {
            serverBarEntry = DtrBar.Get("Glamfastic");
            serverBarEntry.OnClick = _ => ToggleMainUi();
            serverBarEntry.Tooltip = "Glamfastic – click to open";
        }

        var text = $"\u2726 {Outfits.CurrentName ?? "Glamfastic"}";
        if (text != serverBarText)
        {
            serverBarText = text;
            serverBarEntry.Text = text;
        }
    }

    private void OpenSettings()
    {
        MainWindow.IsOpen = true;
        MainWindow.ShowSettings = true;
    }

    private void OnCommand(string command, string args)
    {
        args = args.Trim();
        if (args.Length == 0)
        {
            ToggleMainUi();
            return;
        }

        if (args.Equals("undo", StringComparison.OrdinalIgnoreCase) || args.Equals("back", StringComparison.OrdinalIgnoreCase))
        {
            PrintResult(Outfits.Undo());
            return;
        }

        if (args.Equals("random outfit", StringComparison.OrdinalIgnoreCase))
        {
            var randomOutfit = Outfits.PickRandomOutfit();
            if (randomOutfit == null)
                ChatGui.PrintError("[Glamfastic] You don't have any outfits in the Outfits tab yet.");
            else
                PrintResult(Outfits.ApplyDesignOnly(randomOutfit));
            return;
        }

        if (args.Equals("random", StringComparison.OrdinalIgnoreCase) || args.StartsWith("random ", StringComparison.OrdinalIgnoreCase))
        {
            var category = args.Length > 6 ? args[7..].Trim() : null; // a tag
            var random = Outfits.PickRandom(category);
            if (random == null)
            {
                ChatGui.PrintError(string.IsNullOrEmpty(category)
                    ? "[Glamfastic] You don't have any outfits yet."
                    : $"[Glamfastic] No outfits with the tag \"{category}\".");
                return;
            }

            args = random.Name;
            PrintResult(Outfits.Apply(random));
            return;
        }

        // Exact name first (both tabs), only then "name contains", so "/gf Outfit 1" never hits "Outfit 10".
        bool Exact(Outfit o) => string.Equals(o.Name.Trim(), args, StringComparison.OrdinalIgnoreCase);
        bool Partial(Outfit o) => o.Name.Contains(args, StringComparison.OrdinalIgnoreCase);
        foreach (var match in new Func<Outfit, bool>[] { Exact, Partial })
        {
            if (Config.Outfits.FirstOrDefault(match) is { } outfit)
            {
                PrintResult(Outfits.Apply(outfit));
                return;
            }

            if (Config.GlamourOutfits.FirstOrDefault(match) is { } designOutfit)
            {
                PrintResult(Outfits.ApplyDesignOnly(designOutfit));
                return;
            }
        }

        ChatGui.PrintError($"[Glamfastic] Nothing called \"{args}\" found.");
    }

    private static void PrintResult(ApplyResult result)
    {
        if (result.Success)
            ChatGui.Print($"[Glamfastic] {result.Message}");
        else
            ChatGui.PrintError($"[Glamfastic] {result.Message}");
    }
}
