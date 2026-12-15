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
/// Flow: show frame → countdown → briefly hide the game UI → grab the frame before plugin windows
/// are drawn (official Dalamud API) → crop, scale down, save as PNG.
/// </summary>
public sealed class CameraService : IDisposable
{
    // WIC container GUID for PNG (GUID_ContainerFormatPng).
    private static readonly Guid PngContainerGuid = new("1b7cfaf4-713f-473c-bbcd-6137425faeaf");

    public enum CameraState
    {
        Idle,
        Framing,
        Countdown,
        Capturing,
    }

    private readonly Plugin plugin;
    private CancellationTokenSource? cts;
    private bool weHidGameUi;

    public CameraState State { get; private set; } = CameraState.Idle;
    public Outfit? Target { get; private set; }
    public double CountdownRemaining { get; private set; }
    public string? LastError { get; private set; }

    /// <summary>Set by the camera window every frame (ImGui ID of the main viewport).</summary>
    public uint MainViewportId { get; set; }

    public CameraService(Plugin plugin) => this.plugin = plugin;

    public bool IsActive => State != CameraState.Idle;

    /// <summary>Calculates the capture frame in pixels (top left, size) for the given screen size.</summary>
    public static (Vector2 Min, Vector2 Size) GetFrame(Vector2 screen)
    {
        var cfg = Plugin.Config;
        if (cfg.PhotoFormat == PhotoFormat.FullScreen)
            return (Vector2.Zero, screen);

        var aspect = cfg.PhotoFormat switch
        {
            PhotoFormat.Portrait => 3f / 4f,
            PhotoFormat.Square => 1f,
            PhotoFormat.Landscape => 16f / 9f,
            _ => 1f,
        };
        var scale = Math.Clamp(cfg.PhotoFrameSize, 0.2f, 1f);
        var height = screen.Y * scale;
        var width = height * aspect;
        if (width > screen.X * scale)
        {
            width = screen.X * scale;
            height = width / aspect;
        }

        var size = new Vector2(width, height);
        return ((screen - size) / 2f, size);
    }

    public void Begin(Outfit outfit)
    {
        Cancel();
        Target = outfit;
        LastError = null;
        State = CameraState.Framing;
        // Keep the frame visible when you hide the game UI yourself.
        Plugin.PluginInterface.UiBuilder.DisableUserUiHide = true;
        plugin.MainWindow.IsOpen = false;
        plugin.CameraWindow.IsOpen = true;
    }

    public void Trigger()
    {
        if (State != CameraState.Framing || Target == null)
            return;
        cts = new CancellationTokenSource();
        var token = cts.Token;
        var outfit = Target;
        _ = Task.Run(() => RunAsync(outfit, token), token);
    }

    public void Cancel()
    {
        cts?.Cancel();
        cts = null;
        if (State is CameraState.Framing or CameraState.Countdown)
            Finish(reopenMain: Target != null);
    }

    private void Finish(bool reopenMain)
    {
        State = CameraState.Idle;
        Target = null;
        Plugin.PluginInterface.UiBuilder.DisableUserUiHide = false;
        plugin.CameraWindow.IsOpen = false;
        if (reopenMain)
            plugin.MainWindow.IsOpen = true;
    }

    private async Task RunAsync(Outfit outfit, CancellationToken token)
    {
        try
        {
            State = CameraState.Countdown;
            var end = DateTime.UtcNow.AddSeconds(Math.Clamp(Plugin.Config.PhotoCountdownSeconds, 0, 30));
            while (DateTime.UtcNow < end)
            {
                CountdownRemaining = (end - DateTime.UtcNow).TotalSeconds;
                await Task.Delay(50, token);
            }

            CountdownRemaining = 0;
            State = CameraState.Capturing;

            if (Plugin.Config.HideGameUiForPhoto)
            {
                await Plugin.Framework.RunOnFrameworkThread(HideGameUi);
                // Wait a few frames until the game has drawn without UI.
                await Plugin.Framework.DelayTicks(4, token);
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
            LastError = "Couldn't take the photo: " + ex.Message;
            Plugin.ChatGui.PrintError("[Glamfastic] " + LastError);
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
        var screen = ImGuiScreenSize;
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

    private static Vector2 ImGuiScreenSize => lastScreenSize;

    private static Vector2 lastScreenSize = new(1920, 1080);

    /// <summary>Updated by the camera window with the current screen size.</summary>
    public static void UpdateScreenSize(Vector2 size)
    {
        if (size.X > 0 && size.Y > 0)
            lastScreenSize = size;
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

    private unsafe void HideGameUi()
    {
        if (Plugin.GameGui.GameUiHidden)
            return;
        var module = RaptureAtkModule.Instance();
        if (module == null)
            return;
        module->SetUiVisibility(false);
        weHidGameUi = true;
    }

    private unsafe void RestoreGameUi()
    {
        if (!weHidGameUi)
            return;
        weHidGameUi = false;
        var module = RaptureAtkModule.Instance();
        if (module != null)
            module->SetUiVisibility(true);
    }

    public void Dispose()
    {
        cts?.Cancel();
        if (weHidGameUi)
            Plugin.Framework.RunOnFrameworkThread(RestoreGameUi);
        Plugin.PluginInterface.UiBuilder.DisableUserUiHide = false;
    }
}
