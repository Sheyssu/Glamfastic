using System;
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
/// Flow: show a box you can move and resize → briefly hide the game UI → grab the frame before plugin
/// windows are drawn (official Dalamud API) → crop to the box, scale down, save as PNG.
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
    private static Vector2 lastScreenSize = new(1920, 1080);

    public CameraState State { get; private set; } = CameraState.Idle;
    public Outfit? Target { get; private set; }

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
        // Keep the box visible when you hide the game UI yourself.
        Plugin.PluginInterface.UiBuilder.DisableUserUiHide = true;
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

    private void Finish(bool reopenMain)
    {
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
                await Plugin.Framework.RunOnFrameworkThread(HideGameUi);

                // Wait until the game reports the UI as hidden …
                var deadline = DateTime.UtcNow.AddSeconds(2);
                while (DateTime.UtcNow < deadline && !await Plugin.Framework.RunOnFrameworkThread(IsGameUiHidden))
                    await Plugin.Framework.DelayTicks(1, token);

                // … then give its fade-out animation time to finish before grabbing the picture.
                await Task.Delay(400, token);
                await Plugin.Framework.DelayTicks(3, token);

                if (!await Plugin.Framework.RunOnFrameworkThread(IsGameUiHidden))
                    Plugin.Log.Warning("Glamfastic: game UI still reports as visible before the photo.");
            }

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
            Plugin.ChatGui.PrintError("[Glamfastic] Couldn't take the photo: " + ex.Message);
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
        var args = new ImGuiViewportTextureArgs
        {
            ViewportId = MainViewportId,
            TakeBeforeImGuiRender = true, // picture without plugin windows
            KeepTransparency = false,
            AutoUpdate = false,
            Uv0 = min / screen,
            Uv1 = (min + size) / screen,
        };

        using var shot = await Plugin.TextureProvider.CreateFromImGuiViewportAsync(args, "Glamfastic photo", token);

        // Bring the game UI back as early as possible.
        await Plugin.Framework.RunOnFrameworkThread(RestoreGameUi);

        var w = shot.Width;
        var h = shot.Height;
        var max = Math.Max(256, Plugin.Config.PhotoMaxSize);
        var factor = Math.Min(1f, max / (float)Math.Max(w, h));
        var newW = Math.Max(1, (int)MathF.Round(w * factor));
        var newH = Math.Max(1, (int)MathF.Round(h * factor));

        using var scaled = await Plugin.TextureProvider.CreateFromExistingTextureAsync(
            shot,
            new TextureModificationArgs { NewWidth = newW, NewHeight = newH, MakeOpaque = true },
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
        var old = outfit.ImageFile;
        outfit.ImageFile = Path.GetFileName(path);
        Plugin.Config.Save();
        DeleteImageFile(old);
        Plugin.ChatGui.Print($"[Glamfastic] Saved photo for \"{outfit.Name}\".");
    }

    public static void DeleteImageFile(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName))
            return;
        try
        {
            var path = Path.Combine(Plugin.PhotoDirectory, fileName);
            if (File.Exists(path))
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
        if (weHidGameUi)
            Plugin.Framework.RunOnFrameworkThread(RestoreGameUi);
        Plugin.PluginInterface.UiBuilder.DisableUserUiHide = false;
    }
}
