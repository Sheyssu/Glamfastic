using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Glamfastic.Camera;

namespace Glamfastic.Windows;

/// <summary>Small control window for the camera.</summary>
public sealed class CameraWindow : Window
{
    private static readonly (PhotoFormat Format, string Label)[] Formats =
    {
        (PhotoFormat.Portrait, "Portrait"),
        (PhotoFormat.Square, "Square"),
        (PhotoFormat.Landscape, "Landscape"),
        (PhotoFormat.FullScreen, "Full screen"),
    };

    private readonly Plugin plugin;

    public CameraWindow(Plugin plugin)
        : base("Glamfastic Camera###GlamfasticCamera", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize)
    {
        this.plugin = plugin;
        RespectCloseHotkey = false;
        ShowCloseButton = false;
        Position = new Vector2(40, 40);
        PositionCondition = ImGuiCond.FirstUseEver;
    }

    public override void PreDraw() => Theme.Push();

    public override void PostDraw() => Theme.Pop();

    public override void OnClose()
    {
        if (plugin.Camera.State == CameraService.CameraState.Framing)
            plugin.Camera.Cancel();
    }

    public override void Draw()
    {
        var camera = plugin.Camera;
        var cfg = Plugin.Config;
        var screen = ImGui.GetMainViewport().Size;

        Theme.Icon(FontAwesomeIcon.Camera, Theme.Accent);
        ImGui.SameLine();
        ImGui.TextUnformatted($"Photo for {camera.Target?.Name ?? "-"}");
        ImGui.Separator();

        if (camera.State != CameraService.CameraState.Framing)
        {
            ImGui.TextColored(Theme.Muted, "Saving picture …");
            return;
        }

        ImGui.TextColored(Theme.Muted, "Drag the box to move it, drag an edge or corner to resize it.\n"
                                       + "Hold Shift on a corner to keep the shape.\n"
                                       + "Mouse wheel on the box makes it bigger or smaller.\n"
                                       + "Outside the box you can still move the game camera.");
        ImGui.Spacing();

        foreach (var (format, label) in Formats)
        {
            var active = cfg.PhotoFormat == format;
            if (active)
                ImGui.PushStyleColor(ImGuiCol.Button, Theme.AccentDark);
            if (ImGui.Button(label))
            {
                CameraService.ApplyFormat(format, screen);
                cfg.Save();
            }

            if (active)
                ImGui.PopStyleColor();
            ImGui.SameLine();
        }

        ImGui.NewLine();

        var lockAspect = cfg.PhotoLockAspect;
        if (ImGui.Checkbox("Corners always keep the shape", ref lockAspect))
        {
            cfg.PhotoLockAspect = lockAspect;
            cfg.Save();
        }

        var hideUi = cfg.HideGameUiForPhoto;
        if (ImGui.Checkbox("Hide game UI for the photo", ref hideUi))
        {
            cfg.HideGameUiForPhoto = hideUi;
            cfg.Save();
            camera.UpdateGameUiHidden();
        }

        if (cfg.HideGameUiForPhoto && !CameraService.GameUiHiddenNow && System.DateTime.UtcNow - camera.FramingStarted > System.TimeSpan.FromSeconds(1))
            ImGui.TextColored(Theme.Bad, "The game UI couldn't be hidden automatically.\nPress Scroll Lock to hide it yourself.");

        ImGui.Spacing();
        if (Theme.AccentButton("Take photo", new Vector2(Theme.Scale(140), Theme.Scale(34))))
            camera.Trigger();
        ImGui.SameLine();
        if (ImGui.Button("Cancel", new Vector2(Theme.Scale(100), Theme.Scale(34))))
            camera.Cancel();
        ImGui.TextColored(Theme.Muted, "Tip: double-click inside the box also takes the photo.");
    }
}
