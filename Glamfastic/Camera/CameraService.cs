using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace Glamfastic.Camera;

/// <summary>
/// Takes a preview picture of the game.
/// Flow: hide the game UI and show a box you can move and resize → a live copy of the game picture
/// (taken before any plugin window is drawn, official Dalamud API) runs in the background →
/// on "Take photo" that copy gets cropped to the box, scaled down and saved as PNG.
/// </summary>
public sealed class CameraService : IDisposable
{
    // WIC container GUID for PNG (GUID_ContainerFormatPng).
    private static readonly Guid PngContainerGuid = new("1b7cfaf4-713f-473c-bbcd-6137425faeaf");

    public const float MinFramePixels = 60f;

    public enum CameraState
    {
        Idle,
        Framing,
        Capturing,
    }

    private readonly Plugin plugin;
    private CancellationTokenSource? cts;
    private bool weHidGameUi;
    private Task<Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap>? liveTask;
    private static Vector2 lastScreenSize = new(1920, 1080);

    public CameraState State { get; private set; } = CameraState.Idle;
    public Outfit? Target { get; private set; }
    public DateTime FramingStarted { get; private set; }

    /// <summary>Set by the frame window every frame (ImGui ID of the main viewport).</summary>
    public uint MainViewportId { get; set; }

    public CameraService(Plugin plugin) => this.plugin = plugin;

    public bool IsActive => State != CameraState.Idle;

    /// <summary>Updated by the frame window with the current screen size.</summary>
    public static void UpdateScreenSize(Vector2 size)
    {
        if (size.X > 0 && size.Y > 0)
            lastScreenSize = size;
    }

    /// <summary>The photo box in pixels (top left, size) for the given screen size.</summary>
    public static (Vector2 Min, Vector2 Size) GetFrame(Vector2 screen)
    {
        var cfg = Plugin.Config;
        var min = new Vector2(cfg.PhotoFrameX, cfg.PhotoFrameY) * screen;
        var size = new Vector2(cfg.PhotoFrameW, cfg.PhotoFrameH) * screen;
        return Clamp(min, size, screen);
    }

    /// <summary>Stores a new photo box (in pixels), kept inside the screen.</summary>
    public static void SetFrame(Vector2 min, Vector2 size, Vector2 screen)
    {
        (min, size) = Clamp(min, size, screen);
        var cfg = Plugin.Config;
        cfg.PhotoFrameX = min.X / screen.X;
        cfg.PhotoFrameY = min.Y / screen.Y;
        cfg.PhotoFrameW = size.X / screen.X;
        cfg.PhotoFrameH = size.Y / screen.Y;
    }

    private static (Vector2 Min, Vector2 Size) Clamp(Vector2 min, Vector2 size, Vector2 screen)
    {
        size = Vector2.Clamp(size, new Vector2(MinFramePixels), screen);
        min = Vector2.Clamp(min, Vector2.Zero, screen - size);
        return (min, size);
    }

    /// <summary>Puts a centered box with the format's aspect ratio on screen.</summary>
    public static void ApplyFormat(PhotoFormat format, Vector2 screen)
    {
        Plugin.Config.PhotoFormat = format;
        if (format == PhotoFormat.FullScreen)
        {
            SetFrame(Vector2.Zero, screen, screen);
            return;
        }

        var aspect = AspectOf(format);
        var height = screen.Y * 0.75f;
        var width = height * aspect;
        if (width > screen.X * 0.9f)
        {
            width = screen.X * 0.9f;
            height = width / aspect;
        }

        var size = new Vector2(width, height);
        SetFrame((screen - size) / 2f, size, screen);
    }

    public static float AspectOf(PhotoFormat format) => format switch
    {
        PhotoFormat.Portrait => 3f / 4f,
        PhotoFormat.Square => 1f,
        PhotoFormat.Landscape => 16f / 9f,
        _ => lastScreenSize.X / lastScreenSize.Y,
    };

    public void Begin(Outfit outfit)
    {
        Cancel();
        Target = outfit;
        State = CameraState.Framing;
        FramingStarted = DateTime.UtcNow;
        // Keep the box visible when you hide the game UI yourself.
        Plugin.PluginInterface.UiBuilder.DisableUserUiHide = true;

        // Hide the game UI right away, so what you see is what ends up in the photo.
        if (Plugin.Config.HideGameUiForPhoto)
            Plugin.Framework.RunOnFrameworkThread(HideGameUi);

        // Live copy of the game picture without any plugin windows on it.
        MainViewportId = Dalamud.Bindings.ImGui.ImGui.GetMainViewport().ID;
        liveTask = Plugin.TextureProvider.CreateFromImGuiViewportAsync(new ImGuiViewportTextureArgs
        {
            ViewportId = MainViewportId,
            TakeBeforeImGuiRender = true,
            KeepTransparency = false,
            AutoUpdate = true,
        }, "Glamfastic live view");

        plugin.MainWindow.IsOpen = false;
        plugin.FrameWindow.IsOpen = true;
        plugin.CameraWindow.IsOpen = true;
    }

    public void Trigger()
    {
        if (State != CameraState.Framing || Target == null)
            return;
        State = CameraState.Capturing;
        Plugin.Config.Save();
        cts = new CancellationTokenSource();
        var token = cts.Token;
        var outfit = Target;
        _ = Task.Run(() => RunAsync(outfit, token), token);
    }

    public void Cancel()
    {
        cts?.Cancel();
        cts = null;
        if (State == CameraState.Framing)
        {
            Plugin.Config.Save();
            Finish(reopenMain: true);
        }
    }

    /// <summary>Called when the "hide game UI" checkbox changes while the box is shown.</summary>
    public void UpdateGameUiHidden()
    {
        if (!IsActive)
            return;
        if (Plugin.Config.HideGameUiForPhoto)
            Plugin.Framework.RunOnFrameworkThread(HideGameUi);
        else
            Plugin.Framework.RunOnFrameworkThread(RestoreGameUi);
    }

    /// <summary>Whether the game says its UI is hidden right now.</summary>
    public static bool GameUiHiddenNow => IsGameUiHidden();

    private void DisposeLive()
    {
        var task = liveTask;
        liveTask = null;
        task?.ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully)
                t.Result.Dispose();
        });
    }

    private void Finish(bool reopenMain)
    {
        DisposeLive();
        Plugin.Framework.RunOnFrameworkThread(RestoreGameUi);
        State = CameraState.Idle;
        Target = null;
        Plugin.PluginInterface.UiBuilder.DisableUserUiHide = false;
        plugin.CameraWindow.IsOpen = false;
        plugin.FrameWindow.IsOpen = false;
        if (reopenMain)
            plugin.MainWindow.IsOpen = true;
    }

    private async Task RunAsync(Outfit outfit, CancellationToken token)
    {
        try
        {
            if (Plugin.Config.HideGameUiForPhoto)
            {
                // The UI was hidden when the box opened – make sure it still is.
                await Plugin.Framework.RunOnFrameworkThread(HideGameUi);
                var deadline = DateTime.UtcNow.AddSeconds(1);
                while (DateTime.UtcNow < deadline && !await Plugin.Framework.RunOnFrameworkThread(IsGameUiHidden))
                    await Plugin.Framework.DelayTicks(1, token);
            }

            // Let the live copy catch up with a couple of fresh frames.
            await Plugin.Framework.DelayTicks(3, token);

            var path = await CaptureAsync(outfit, token);
            await Plugin.Framework.RunOnFrameworkThread(() => SetImage(outfit, path));
        }
        catch (OperationCanceledException)
        {
            // Cancelled – nothing to do.
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Glamfastic: could not take photo.");
            Plugin.ChatGui.PrintError("[Glamfastic] Couldn't take the photo. Details are in the Dalamud log (/xllog).");
        }
        finally
        {
            await Plugin.Framework.RunOnFrameworkThread(() =>
            {
                RestoreGameUi();
                if (State != CameraState.Idle)
                    Finish(reopenMain: true);
            });
        }
    }

    private async Task<string> CaptureAsync(Outfit outfit, CancellationToken token)
    {
        var screen = lastScreenSize;
        var (min, size) = GetFrame(screen);
        var live = await (liveTask ?? throw new InvalidOperationException("The live view isn't running."));
        var uv0 = min / screen;
        var uv1 = (min + size) / screen;
        var shot = new Vector2(live.Width, live.Height) * (uv1 - uv0);

        var w = (int)shot.X;
        var h = (int)shot.Y;
        var max = Math.Max(256, Plugin.Config.PhotoMaxSize);
        var factor = Math.Min(1f, max / (float)Math.Max(w, h));
        var newW = Math.Max(1, (int)MathF.Round(w * factor));
        var newH = Math.Max(1, (int)MathF.Round(h * factor));

        using var scaled = await Plugin.TextureProvider.CreateFromExistingTextureAsync(
            live,
            new TextureModificationArgs { Uv0 = uv0, Uv1 = uv1, NewWidth = newW, NewHeight = newH, MakeOpaque = true },
            true,
            "Glamfastic photo (scaled)",
            token);

        var fileName = $"{outfit.Id:N}_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        var path = Path.Combine(Plugin.PhotoDirectory, fileName);
        var container = Plugin.TextureReadback.GetSupportedImageEncoderInfos()
            .FirstOrDefault(e => e.Extensions.Any(x => x.Equals(".png", StringComparison.OrdinalIgnoreCase)))?.ContainerGuid
            ?? PngContainerGuid;
        await Plugin.TextureReadback.SaveToFileAsync(scaled, container, path, null, true, token);
        return path;
    }

    private static void SetImage(Outfit outfit, string path)
    {
        AddImage(outfit, Path.GetFileName(path));
        Plugin.ChatGui.Print($"[Glamfastic] Saved photo for \"{outfit.Name}\".");
    }

    /// <summary>Fired when a new picture was added to an entry, so the window can show it.</summary>
    public static event Action<Outfit, string>? PhotoAdded;

    /// <summary>Adds a picture. The first one becomes the main picture, the rest go to the gallery.</summary>
    public static void AddImage(Outfit outfit, string fileName)
    {
        if (PhotoPath(outfit.ImageFile) is { } main && File.Exists(main))
        {
            outfit.ExtraImages.Add(fileName);
        }
        else
        {
            outfit.ImageFile = fileName;
        }

        Plugin.Config.Save();
        PhotoAdded?.Invoke(outfit, fileName);
    }

    /// <summary>All pictures of an entry that still exist, main picture first.</summary>
    public static List<string> AllImages(Outfit outfit)
    {
        var list = new List<string>();
        foreach (var file in outfit.ExtraImages.Prepend(outfit.ImageFile ?? string.Empty))
        {
            if (PhotoPath(file) is { } path && File.Exists(path) && !list.Contains(file))
                list.Add(file);
        }

        return list;
    }

    /// <summary>Makes a gallery picture the main picture (shown first on the card).</summary>
    public static void MakeMainImage(Outfit outfit, string fileName)
    {
        if (outfit.ImageFile == fileName || !outfit.ExtraImages.Remove(fileName))
            return;
        if (!string.IsNullOrEmpty(outfit.ImageFile))
            outfit.ExtraImages.Insert(0, outfit.ImageFile);
        outfit.ImageFile = fileName;
        Plugin.Config.Save();
    }

    /// <summary>Deletes one picture. If it was the main one, the next picture takes its place.</summary>
    public static void RemoveImage(Outfit outfit, string fileName)
    {
        DeleteImageFile(fileName);
        outfit.PhotoViews.Remove(fileName);
        if (outfit.ImageFile == fileName)
        {
            outfit.ImageFile = outfit.ExtraImages.Count > 0 ? outfit.ExtraImages[0] : null;
            if (outfit.ExtraImages.Count > 0)
                outfit.ExtraImages.RemoveAt(0);
        }
        else
        {
            outfit.ExtraImages.Remove(fileName);
        }

        Plugin.Config.Save();
    }

    public static void RemoveAllImages(Outfit outfit)
    {
        DeleteImageFile(outfit.ImageFile);
        foreach (var file in outfit.ExtraImages)
            DeleteImageFile(file);
        outfit.ImageFile = null;
        outfit.ExtraImages.Clear();
        outfit.PhotoViews.Clear();
    }

    /// <summary>
    /// Full path of a photo inside the photo folder. Only the bare file name is used, so a saved
    /// value can never point outside the photo folder. Returns null if there is no usable name.
    /// </summary>
    public static string? PhotoPath(string? fileName)
    {
        var name = string.IsNullOrEmpty(fileName) ? null : Path.GetFileName(fileName);
        return string.IsNullOrEmpty(name) ? null : Path.Combine(Plugin.PhotoDirectory, name);
    }

    private static readonly string[] ImportExtensions = { ".png", ".jpg", ".jpeg" };
    private const long MaxImportBytes = 25 * 1024 * 1024;

    /// <summary>Copies a picture from your PC into the photo folder and uses it for the entry.</summary>
    public static string? ImportImage(Outfit outfit, string sourcePath)
    {
        try
        {
            var ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (!ImportExtensions.Contains(ext))
                return "Only PNG and JPG pictures can be used.";
            var info = new FileInfo(sourcePath);
            if (!info.Exists)
                return "That file doesn't exist.";
            if (info.Length > MaxImportBytes)
                return "That picture is too big (max 25 MB).";

            var fileName = $"{outfit.Id:N}_{DateTime.Now:yyyyMMdd_HHmmss}{ext}";
            File.Copy(info.FullName, Path.Combine(Plugin.PhotoDirectory, fileName), true);

            AddImage(outfit, fileName);
            return null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Could not import picture.");
            return "Couldn't use that picture.";
        }
    }

    public static void DeleteImageFile(string? fileName)
    {
        try
        {
            var path = PhotoPath(fileName);
            if (path != null && File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Could not delete old photo.");
        }
    }

    private static unsafe bool IsGameUiHidden()
    {
        var module = RaptureAtkModule.Instance();
        return module == null || !module->IsUiVisible;
    }

    private unsafe void HideGameUi()
    {
        var module = RaptureAtkModule.Instance();
        if (module == null || !module->IsUiVisible)
            return;
        module->IsUiVisible = false;
        weHidGameUi = true;
    }

    private unsafe void RestoreGameUi()
    {
        if (!weHidGameUi)
            return;
        weHidGameUi = false;
        var module = RaptureAtkModule.Instance();
        if (module != null)
            module->IsUiVisible = true;
    }

    public void Dispose()
    {
        cts?.Cancel();
        DisposeLive();
        if (weHidGameUi)
            Plugin.Framework.RunOnFrameworkThread(RestoreGameUi);
        Plugin.PluginInterface.UiBuilder.DisableUserUiHide = false;
    }
}
