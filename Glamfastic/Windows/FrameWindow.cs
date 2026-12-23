using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Glamfastic.Camera;

namespace Glamfastic.Windows;

/// <summary>
/// The photo box on screen. It's an invisible window sitting exactly on the box, so the mouse moves
/// and resizes the box instead of turning the game camera. Outside the box the camera works as usual.
/// </summary>
public sealed class FrameWindow : Window
{
    [Flags]
    private enum Edge
    {
        None = 0,
        Left = 1,
        Top = 2,
        Right = 4,
        Bottom = 8,
        Move = 16,
    }

    private readonly Plugin plugin;
    private Vector2 dragStartMin;
    private Vector2 dragStartSize;
    private Vector2 screenOrigin;
    private Vector2 screen;

    public FrameWindow(Plugin plugin)
        : base("##GlamfasticPhotoBox",
            ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav
            | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBringToFrontOnFocus)
    {
        this.plugin = plugin;
        RespectCloseHotkey = false;
        ShowCloseButton = false;
        AllowPinning = false;
        AllowClickthrough = false;
    }

    private float Handle => Theme.Scale(12);

    public override void PreDraw()
    {
        var viewport = ImGui.GetMainViewport();
        screenOrigin = viewport.Pos;
        screen = viewport.Size;
        plugin.Camera.MainViewportId = viewport.ID;
        CameraService.UpdateScreenSize(screen);

        var (min, size) = CameraService.GetFrame(screen);
        ImGui.SetNextWindowPos(screenOrigin + min - new Vector2(Handle));
        ImGui.SetNextWindowSize(size + new Vector2(Handle * 2));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
    }

    public override void PostDraw() => ImGui.PopStyleVar(4);

    public override void Draw()
    {
        var (min, size) = CameraService.GetFrame(screen);
        var fMin = screenOrigin + min;
        var h = Handle;
        var interactive = plugin.Camera.State == CameraService.CameraState.Framing;

        if (interactive)
        {
            // Corners, edges, then the inside – they don't overlap.
            Region("tl", fMin - new Vector2(h), new Vector2(h * 2), Edge.Left | Edge.Top, ImGuiMouseCursor.ResizeNwse);
            Region("tr", fMin + new Vector2(size.X - h, -h), new Vector2(h * 2), Edge.Right | Edge.Top, ImGuiMouseCursor.ResizeNesw);
            Region("bl", fMin + new Vector2(-h, size.Y - h), new Vector2(h * 2), Edge.Left | Edge.Bottom, ImGuiMouseCursor.ResizeNesw);
            Region("br", fMin + size - new Vector2(h), new Vector2(h * 2), Edge.Right | Edge.Bottom, ImGuiMouseCursor.ResizeNwse);
            Region("t", fMin + new Vector2(h, -h), new Vector2(size.X - h * 2, h * 2), Edge.Top, ImGuiMouseCursor.ResizeNs);
            Region("b", fMin + new Vector2(h, size.Y - h), new Vector2(size.X - h * 2, h * 2), Edge.Bottom, ImGuiMouseCursor.ResizeNs);
            Region("l", fMin + new Vector2(-h, h), new Vector2(h * 2, size.Y - h * 2), Edge.Left, ImGuiMouseCursor.ResizeEw);
            Region("r", fMin + new Vector2(size.X - h, h), new Vector2(h * 2, size.Y - h * 2), Edge.Right, ImGuiMouseCursor.ResizeEw);
            Region("move", fMin + new Vector2(h), size - new Vector2(h * 2), Edge.Move, ImGuiMouseCursor.ResizeAll);

            // Mouse wheel inside the box makes it bigger or smaller.
            if (ImGui.IsItemHovered() && ImGui.GetIO().MouseWheel != 0)
                Zoom(ImGui.GetIO().MouseWheel);

            if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                plugin.Camera.Trigger();
        }

        (min, size) = CameraService.GetFrame(screen);
        DrawOverlay(screenOrigin + min, size, interactive);
    }

    private void Region(string id, Vector2 pos, Vector2 size, Edge edge, ImGuiMouseCursor cursor)
    {
        if (size.X < 1 || size.Y < 1)
            return;
        ImGui.SetCursorScreenPos(pos);
        ImGui.InvisibleButton($"##{id}", size);

        if (ImGui.IsItemHovered() || ImGui.IsItemActive())
            ImGui.SetMouseCursor(cursor);

        if (ImGui.IsItemActivated())
        {
            var (min, s) = CameraService.GetFrame(screen);
            dragStartMin = min;
            dragStartSize = s;
        }

        if (ImGui.IsItemActive())
            ApplyDrag(edge, ImGui.GetMouseDragDelta(ImGuiMouseButton.Left, 0f));

        if (ImGui.IsItemDeactivated())
            Plugin.Config.Save();
    }

    private void ApplyDrag(Edge edge, Vector2 delta)
    {
        var min = dragStartMin;
        var max = dragStartMin + dragStartSize;
        const float minSize = CameraService.MinFramePixels;

        if (edge.HasFlag(Edge.Move))
        {
            CameraService.SetFrame(min + delta, dragStartSize, screen);
            return;
        }

        if (edge.HasFlag(Edge.Left))
            min.X = Math.Min(min.X + delta.X, max.X - minSize);
        if (edge.HasFlag(Edge.Right))
            max.X = Math.Max(max.X + delta.X, min.X + minSize);
        if (edge.HasFlag(Edge.Top))
            min.Y = Math.Min(min.Y + delta.Y, max.Y - minSize);
        if (edge.HasFlag(Edge.Bottom))
            max.Y = Math.Max(max.Y + delta.Y, min.Y + minSize);

        var size = max - min;
        var cfg = Plugin.Config;
        var horizontalEdge = edge.HasFlag(Edge.Left) || edge.HasFlag(Edge.Right);
        var verticalEdge = edge.HasFlag(Edge.Top) || edge.HasFlag(Edge.Bottom);
        var isCorner = horizontalEdge && verticalEdge;

        // Single edges always move on their own. Corners keep the ratio if that's switched on or Shift is held.
        if (isCorner && (cfg.PhotoLockAspect || ImGui.GetIO().KeyShift))
        {
            var aspect = dragStartSize.X / dragStartSize.Y;
            var horizontal = edge.HasFlag(Edge.Left) || edge.HasFlag(Edge.Right);
            var vertical = edge.HasFlag(Edge.Top) || edge.HasFlag(Edge.Bottom);

            if (horizontal)
                size.Y = size.X / aspect;
            else
                size.X = size.Y * aspect;

            // Keep the opposite side (or the middle, for single edges) in place.
            if (horizontal && vertical)
            {
                if (edge.HasFlag(Edge.Left))
                    min.X = max.X - size.X;
                if (edge.HasFlag(Edge.Top))
                    min.Y = max.Y - size.Y;
            }
            else if (horizontal)
            {
                min.Y = dragStartMin.Y + (dragStartSize.Y - size.Y) / 2f;
            }
            else
            {
                min.X = dragStartMin.X + (dragStartSize.X - size.X) / 2f;
            }
        }

        CameraService.SetFrame(min, size, screen);
    }

    private void Zoom(float wheel)
    {
        var (min, size) = CameraService.GetFrame(screen);
        var factor = 1f + wheel * 0.06f;
        var newSize = size * factor;
        if (newSize.X > screen.X || newSize.Y > screen.Y || newSize.X < CameraService.MinFramePixels || newSize.Y < CameraService.MinFramePixels)
            return;
        CameraService.SetFrame(min - (newSize - size) / 2f, newSize, screen);
        Plugin.Config.Save();
    }

    private void DrawOverlay(Vector2 min, Vector2 size, bool interactive)
    {
        var draw = ImGui.GetBackgroundDrawList();
        var max = min + size;
        var origin = screenOrigin;
        var end = origin + screen;

        var shade = Theme.U32(new Vector4(0f, 0f, 0f, 0.55f));
        var line = Theme.U32(new Vector4(1f, 1f, 1f, 0.95f));
        var thin = Theme.U32(new Vector4(1f, 1f, 1f, 0.22f));
        var accent = Theme.U32(Theme.Accent);

        // Darken everything outside the box.
        draw.AddRectFilled(origin, new Vector2(end.X, min.Y), shade);
        draw.AddRectFilled(new Vector2(origin.X, max.Y), end, shade);
        draw.AddRectFilled(new Vector2(origin.X, min.Y), new Vector2(min.X, max.Y), shade);
        draw.AddRectFilled(new Vector2(max.X, min.Y), new Vector2(end.X, max.Y), shade);

        // Box + rule-of-thirds guide lines.
        draw.AddRect(min, max, line, 0f, ImDrawFlags.None, 2f);
        for (var i = 1; i < 3; i++)
        {
            var x = min.X + size.X * i / 3f;
            var y = min.Y + size.Y * i / 3f;
            draw.AddLine(new Vector2(x, min.Y), new Vector2(x, max.Y), thin);
            draw.AddLine(new Vector2(min.X, y), new Vector2(max.X, y), thin);
        }

        if (!interactive)
            return;

        // Grab handles on corners and edge middles.
        var hs = Theme.Scale(5);
        foreach (var p in new[]
                 {
                     min, new Vector2(max.X, min.Y), new Vector2(min.X, max.Y), max,
                     new Vector2((min.X + max.X) / 2f, min.Y), new Vector2((min.X + max.X) / 2f, max.Y),
                     new Vector2(min.X, (min.Y + max.Y) / 2f), new Vector2(max.X, (min.Y + max.Y) / 2f),
                 })
        {
            draw.AddRectFilled(p - new Vector2(hs), p + new Vector2(hs), line, 2f);
            draw.AddRect(p - new Vector2(hs), p + new Vector2(hs), accent, 2f, ImDrawFlags.None, 1.5f);
        }

        var label = $"{(int)size.X} × {(int)size.Y}";
        var ls = ImGui.CalcTextSize(label);
        var lp = new Vector2(min.X + 6, min.Y + 6);
        draw.AddRectFilled(lp - new Vector2(4, 2), lp + ls + new Vector2(4, 2), Theme.U32(new Vector4(0, 0, 0, 0.6f)), 4f);
        draw.AddText(lp, line, label);
    }
}
