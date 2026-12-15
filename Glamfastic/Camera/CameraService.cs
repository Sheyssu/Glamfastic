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
/// Nimmt ein Vorschaubild vom Spielbild auf.
/// Ablauf: Rahmen anzeigen → Countdown → Spiel-UI kurz ausblenden → Bild vor den Plugin-Fenstern
/// abgreifen (offizielle Dalamud-Funktion) → zuschneiden, verkleinern, als PNG speichern.
/// </summary>
public sealed class CameraService : IDisposable
{
    // WIC-Container-GUID für PNG (GUID_ContainerFormatPng).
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

    /// <summary>Wird vom Kamera-Fenster jedes Frame gesetzt (ImGui-ID des Hauptbildschirms).</summary>
    public uint MainViewportId { get; set; }

    public CameraService(Plugin plugin) => this.plugin = plugin;

    public bool IsActive => State != CameraState.Idle;

    /// <summary>Berechnet den Aufnahme-Rahmen in Pixeln (oben links, Größe) für die gegebene Bildschirmgröße.</summary>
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
        // Damit der Rahmen sichtbar bleibt, wenn man das Spiel-UI selbst ausblendet.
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
                // Ein paar Frames warten, bis das Spiel ohne UI gezeichnet hat.
                await Plugin.Framework.DelayTicks(4, token);
            }

            var path = await CaptureAsync(outfit, token);
            await Plugin.Framework.RunOnFrameworkThread(() => SetImage(outfit, path));
        }
        catch (OperationCanceledException)
        {
            // Abgebrochen – nichts zu tun.
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Glamfastic: Foto konnte nicht aufgenommen werden.");
            LastError = "Foto konnte nicht aufgenommen werden: " + ex.Message;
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
            TakeBeforeImGuiRender = true, // Bild ohne Plugin-Fenster
            KeepTransparency = false,
            AutoUpdate = false,
            Uv0 = min / screen,
            Uv1 = (min + size) / screen,
        };

        using var shot = await Plugin.TextureProvider.CreateFromImGuiViewportAsync(args, "Glamfastic Foto", token);

        // Spiel-UI so früh wie möglich wieder einblenden.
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
            "Glamfastic Foto (skaliert)",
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

    /// <summary>Wird vom Kamera-Fenster mit der aktuellen Bildschirmgröße aktualisiert.</summary>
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
        Plugin.ChatGui.Print($"[Glamfastic] Foto für \"{outfit.Name}\" gespeichert.");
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
            Plugin.Log.Debug(ex, "Altes Foto konnte nicht gelöscht werden.");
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
