using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;

namespace Glamfastic.Windows;

/// <summary>Shared look for all Glamfastic windows.</summary>
public static class Theme
{
    public static readonly Vector4 Accent = new(0.80f, 0.52f, 0.98f, 1f);
    public static readonly Vector4 AccentSoft = new(0.80f, 0.52f, 0.98f, 0.35f);
    public static readonly Vector4 AccentDark = new(0.52f, 0.30f, 0.72f, 1f);
    public static readonly Vector4 Good = new(0.45f, 0.85f, 0.55f, 1f);
    public static readonly Vector4 Bad = new(0.95f, 0.45f, 0.50f, 1f);
    public static readonly Vector4 Muted = new(0.62f, 0.60f, 0.68f, 1f);
    public static readonly Vector4 Card = new(1f, 1f, 1f, 0.04f);

    private const int ColorCount = 18;
    private const int VarCount = 9;

    public static void Push()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 10f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.TabRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 5));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 7));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildBorderSize, 0f);

        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.09f, 0.08f, 0.11f, 0.97f));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(1f, 1f, 1f, 0.03f));
        ImGui.PushStyleColor(ImGuiCol.PopupBg, new Vector4(0.12f, 0.11f, 0.15f, 0.98f));
        ImGui.PushStyleColor(ImGuiCol.TitleBg, new Vector4(0.12f, 0.10f, 0.15f, 1f));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, new Vector4(0.22f, 0.15f, 0.30f, 1f));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(1f, 1f, 1f, 0.06f));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(1f, 1f, 1f, 0.10f));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(1f, 1f, 1f, 0.14f));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(1f, 1f, 1f, 0.07f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, AccentSoft);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, AccentDark);
        ImGui.PushStyleColor(ImGuiCol.Header, AccentSoft with { W = 0.25f });
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, AccentSoft);
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, AccentDark);
        ImGui.PushStyleColor(ImGuiCol.CheckMark, Accent);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, Accent);
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, AccentDark);
        ImGui.PushStyleColor(ImGuiCol.Separator, new Vector4(1f, 1f, 1f, 0.08f));
    }

    public static void Pop()
    {
        ImGui.PopStyleColor(ColorCount);
        ImGui.PopStyleVar(VarCount);
    }

    public static uint U32(Vector4 color) => ImGui.GetColorU32(color);

    private static Dalamud.Interface.ManagedFontAtlas.IFontHandle? bigIcons;

    /// <summary>Builds a large icon font, so big icons are drawn sharp instead of scaled up.</summary>
    public static void Init()
    {
        bigIcons = Plugin.PluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e =>
            e.OnPreBuild(tk => tk.AddFontAwesomeIconFont(new Dalamud.Interface.ManagedFontAtlas.SafeFontConfig { SizePx = 40 })));
    }

    public static void Dispose()
    {
        bigIcons?.Dispose();
        bigIcons = null;
    }

    /// <summary>Draws a FontAwesome icon centered on a point, always at the font's own size (sharp).</summary>
    public static void DrawIcon(ImDrawListPtr draw, FontAwesomeIcon icon, Vector2 center, uint color, bool big = false)
    {
        var handle = big && bigIcons is { Available: true } ? bigIcons : Plugin.PluginInterface.UiBuilder.IconFontHandle;
        using (handle.Push())
        {
            var text = icon.ToIconString();
            var size = ImGui.CalcTextSize(text);
            var pos = center - size / 2f;
            draw.AddText(new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y)), color, text);
        }
    }

    /// <summary>Inline icon as text (e.g. in front of a label).</summary>
    public static void Icon(FontAwesomeIcon icon, Vector4 color)
    {
        using (Plugin.PluginInterface.UiBuilder.IconFontHandle.Push())
            ImGui.TextColored(color, icon.ToIconString());
    }

    /// <summary>Big accent-colored button.</summary>
    public static bool AccentButton(string label, Vector2 size)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, AccentDark);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Accent with { W = 0.85f });
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, AccentDark with { W = 0.8f });
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 1f, 1f, 1f));
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    /// <summary>Small rounded "pill" showing whether another plugin is available.</summary>
    public static void StatusPill(string name, bool ok)
    {
        var draw = ImGui.GetWindowDrawList();
        var text = name;
        var textSize = ImGui.CalcTextSize(text);
        var dot = ImGui.GetFontSize() * 0.32f;
        var pad = new Vector2(10, 4);
        var size = new Vector2(pad.X * 2 + dot * 2 + 6 + textSize.X, textSize.Y + pad.Y * 2);
        var pos = ImGui.GetCursorScreenPos();
        var color = ok ? Good : Bad;

        draw.AddRectFilled(pos, pos + size, U32(color with { W = 0.13f }), size.Y / 2f);
        draw.AddCircleFilled(pos + new Vector2(pad.X + dot, size.Y / 2f), dot, U32(color));
        draw.AddText(Snap(pos + new Vector2(pad.X + dot * 2 + 6, pad.Y)), U32(ok ? new Vector4(0.9f, 0.9f, 0.92f, 1f) : color), text);
        ImGui.Dummy(size);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(ok ? $"{name} is connected." : $"{name} is not installed or not loaded.");
    }

    /// <summary>Whole pixels, so text drawn by hand stays sharp.</summary>
    public static Vector2 Snap(Vector2 v) => new(MathF.Round(v.X), MathF.Round(v.Y));

    /// <summary>Draws an image so it fills the whole area (cropping the edges if needed).</summary>
    public static void ImageCover(ImDrawListPtr draw, ImTextureID texture, Vector2 imageSize, Vector2 min, Vector2 max, float rounding, ImDrawFlags flags = ImDrawFlags.RoundCornersAll, PhotoView? view = null)
    {
        var (uv0, uv1) = CoverUv(imageSize, max - min, view);
        draw.AddImageRounded(texture, min, max, uv0, uv1, 0xFFFFFFFF, rounding, flags);
    }

    /// <summary>The part of the picture that fills the area, with zoom and position applied.</summary>
    public static (Vector2 Uv0, Vector2 Uv1) CoverUv(Vector2 imageSize, Vector2 area, PhotoView? view)
    {
        var visible = Vector2.One;
        if (imageSize.X > 0 && imageSize.Y > 0 && area.X > 0 && area.Y > 0)
        {
            var imageAspect = imageSize.X / imageSize.Y;
            var areaAspect = area.X / area.Y;
            if (imageAspect > areaAspect)
                visible.X = areaAspect / imageAspect;
            else
                visible.Y = imageAspect / areaAspect;
        }

        visible /= Math.Max(1f, view?.Zoom ?? 1f);
        var center = new Vector2(
            Math.Clamp(view?.X ?? 0.5f, visible.X / 2f, 1 - visible.X / 2f),
            Math.Clamp(view?.Y ?? 0.5f, visible.Y / 2f, 1 - visible.Y / 2f));
        return (center - visible / 2f, center + visible / 2f);
    }

    /// <summary>Section title with an icon.</summary>
    public static void SectionTitle(FontAwesomeIcon icon, string text)
    {
        Icon(icon, Accent);
        ImGui.SameLine();
        ImGui.TextUnformatted(text);
        ImGui.Separator();
    }

    public static float Scale(float value) => value * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale;

    public static string Ellipsize(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width)
            return text;
        for (var len = text.Length - 1; len > 0; len--)
        {
            var candidate = text[..len].TrimEnd() + "…";
            if (ImGui.CalcTextSize(candidate).X <= width)
                return candidate;
        }

        return "…";
    }

    public static float Clamp01(float v) => Math.Clamp(v, 0f, 1f);
}
