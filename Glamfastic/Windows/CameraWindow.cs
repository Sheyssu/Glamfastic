using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Glamfastic.Camera;

namespace Glamfastic.Windows;

/// <summary>Small control window for the camera plus the frame overlay on top of the game.</summary>
public sealed class CameraWindow : Window
{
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

    public override void OnClose()
    {
        if (plugin.Camera.State == CameraService.CameraState.Framing)
            plugin.Camera.Cancel();
    }

    public override void Draw()
    {
        var camera = plugin.Camera;
        var cfg = Plugin.Config;
        var viewport = ImGui.GetMainViewport();
        camera.MainViewportId = viewport.ID;
        CameraService.UpdateScreenSize(viewport.Size);

        DrawOverlay(viewport.Pos, viewport.Size);

        ImGui.TextUnformatted($"Photo for: {camera.Target?.Name ?? "-"}");
        ImGui.Separator();

        if (camera.State == CameraService.CameraState.Framing)
        {
            ImGui.TextWrapped("Move the camera with your mouse until your character is inside the frame.");
            ImGui.TextWrapped("Tip: GPose lets you move the camera more freely.");
            ImGui.Spacing();

            var format = (int)cfg.PhotoFormat;
            ImGui.SetNextItemWidth(200);
            if (ImGui.Combo("Format", ref format, "Portrait (3:4)\0Square (1:1)\0Landscape (16:9)\0Full screen\0"))
            {
                cfg.PhotoFormat = (PhotoFormat)format;
                cfg.Save();
            }

            if (cfg.PhotoFormat != PhotoFormat.FullScreen)
            {
                var sizePercent = cfg.PhotoFrameSize * 100f;
                ImGui.SetNextItemWidth(200);
                if (ImGui.SliderFloat("Frame size", ref sizePercent, 20f, 100f, "%.0f %%"))
                    cfg.PhotoFrameSize = sizePercent / 100f;
                if (ImGui.IsItemDeactivatedAfterEdit())
                    cfg.Save();
            }

            var countdown = cfg.PhotoCountdownSeconds;
            ImGui.SetNextItemWidth(200);
            if (ImGui.SliderInt("Countdown (sec)", ref countdown, 0, 10))
                cfg.PhotoCountdownSeconds = countdown;
            if (ImGui.IsItemDeactivatedAfterEdit())
                cfg.Save();

            var hideUi = cfg.HideGameUiForPhoto;
            if (ImGui.Checkbox("Hide game UI for the photo", ref hideUi))
            {
                cfg.HideGameUiForPhoto = hideUi;
                cfg.Save();
            }

            ImGui.Spacing();
            if (ImGui.Button("Take photo", new Vector2(120, 32)))
                camera.Trigger();
            ImGui.SameLine();
            if (ImGui.Button("Cancel", new Vector2(120, 32)))
                camera.Cancel();
        }
        else if (camera.State == CameraService.CameraState.Countdown)
        {
            ImGui.TextUnformatted($"Taking photo in {Math.Ceiling(camera.CountdownRemaining):0} …");
            if (ImGui.Button("Cancel", new Vector2(120, 32)))
                camera.Cancel();
        }
        else
        {
            ImGui.TextUnformatted("Saving picture …");
        }
    }

    private void DrawOverlay(Vector2 origin, Vector2 screen)
    {
        var camera = plugin.Camera;
        var draw = ImGui.GetBackgroundDrawList();
        var (min, size) = CameraService.GetFrame(screen);
        min += origin;
        var max = min + size;
        var end = origin + screen;

        var shade = ImGui.GetColorU32(new Vector4(0f, 0f, 0f, 0.55f));
        var white = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.9f));
        var thin = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.25f));

        // Darken everything outside the frame.
        draw.AddRectFilled(origin, new Vector2(end.X, min.Y), shade);
        draw.AddRectFilled(new Vector2(origin.X, max.Y), end, shade);
        draw.AddRectFilled(new Vector2(origin.X, min.Y), new Vector2(min.X, max.Y), shade);
        draw.AddRectFilled(new Vector2(max.X, min.Y), new Vector2(end.X, max.Y), shade);

        // Frame + rule-of-thirds guide lines.
        draw.AddRect(min, max, white, 0f, ImDrawFlags.None, 2f);
        for (var i = 1; i < 3; i++)
        {
            var x = min.X + size.X * i / 3f;
            var y = min.Y + size.Y * i / 3f;
            draw.AddLine(new Vector2(x, min.Y), new Vector2(x, max.Y), thin);
            draw.AddLine(new Vector2(min.X, y), new Vector2(max.X, y), thin);
        }

        if (camera.State == CameraService.CameraState.Countdown && camera.CountdownRemaining > 0)
        {
            var text = Math.Ceiling(camera.CountdownRemaining).ToString("0");
            var fontSize = ImGui.GetFontSize() * 6f;
            var textSize = ImGui.CalcTextSize(text) * 6f;
            var pos = min + (size - textSize) / 2f;
            draw.AddText(ImGui.GetFont(), fontSize, pos + new Vector2(3, 3), ImGui.GetColorU32(new Vector4(0, 0, 0, 0.7f)), text);
            draw.AddText(ImGui.GetFont(), fontSize, pos, white, text);
        }
    }
}
