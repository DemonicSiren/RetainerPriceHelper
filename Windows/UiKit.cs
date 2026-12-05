using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;

namespace RetainerPriceHelper.Windows;

/// <summary>Shared colors and small drawing helpers so every window has the same look.</summary>
public static class UiKit
{
    public static readonly Vector4 Accent = new(0.62f, 0.52f, 0.98f, 1f);
    public static readonly Vector4 AccentDim = new(0.62f, 0.52f, 0.98f, 0.35f);
    public static readonly Vector4 Good = new(0.45f, 0.86f, 0.56f, 1f);
    public static readonly Vector4 Bad = new(1f, 0.45f, 0.48f, 1f);
    public static readonly Vector4 Warn = new(1f, 0.78f, 0.35f, 1f);
    public static readonly Vector4 Dim = new(0.62f, 0.63f, 0.70f, 1f);
    public static readonly Vector4 Gold = new(1f, 0.84f, 0.42f, 1f);
    public static readonly Vector4 WindowBg = new(0.075f, 0.075f, 0.10f, 0.97f);
    public static readonly Vector4 PanelBg = new(0.11f, 0.11f, 0.15f, 1f);
    public static readonly Vector4 CardBg = new(0.14f, 0.14f, 0.19f, 1f);
    public static readonly Vector4 HeaderBg = new(0.18f, 0.17f, 0.26f, 1f);
    public static readonly Vector4 HeaderHover = new(0.26f, 0.23f, 0.40f, 1f);
    public static readonly Vector4 Button = new(0.22f, 0.20f, 0.34f, 1f);
    public static readonly Vector4 ButtonHover = new(0.33f, 0.29f, 0.52f, 1f);

    private static int pushedColors;
    private static int pushedVars;

    public static float S(float v) => v * ImGuiHelpers.GlobalScale;

    /// <summary>Applies the plugin's theme. Call from Window.PreDraw and pair with PopTheme in PostDraw.</summary>
    public static void PushTheme()
    {
        void C(ImGuiCol col, Vector4 v) { ImGui.PushStyleColor(col, v); pushedColors++; }
        void V(ImGuiStyleVar var, float v) { ImGui.PushStyleVar(var, v); pushedVars++; }
        void V2(ImGuiStyleVar var, Vector2 v) { ImGui.PushStyleVar(var, v); pushedVars++; }

        C(ImGuiCol.WindowBg, WindowBg);
        C(ImGuiCol.ChildBg, new Vector4(0, 0, 0, 0));
        C(ImGuiCol.TitleBg, PanelBg);
        C(ImGuiCol.TitleBgActive, HeaderBg);
        C(ImGuiCol.Border, new Vector4(1, 1, 1, 0.07f));
        C(ImGuiCol.FrameBg, CardBg);
        C(ImGuiCol.FrameBgHovered, HeaderBg);
        C(ImGuiCol.FrameBgActive, HeaderHover);
        C(ImGuiCol.Button, Button);
        C(ImGuiCol.ButtonHovered, ButtonHover);
        C(ImGuiCol.ButtonActive, Accent);
        C(ImGuiCol.Header, HeaderBg);
        C(ImGuiCol.HeaderHovered, HeaderHover);
        C(ImGuiCol.HeaderActive, AccentDim);
        C(ImGuiCol.CheckMark, Accent);
        C(ImGuiCol.SliderGrab, Accent);
        C(ImGuiCol.SliderGrabActive, Accent);
        C(ImGuiCol.TableHeaderBg, HeaderBg);
        C(ImGuiCol.TableRowBg, new Vector4(0, 0, 0, 0));
        C(ImGuiCol.TableRowBgAlt, new Vector4(1, 1, 1, 0.025f));
        C(ImGuiCol.TableBorderLight, new Vector4(1, 1, 1, 0.05f));
        C(ImGuiCol.Separator, new Vector4(1, 1, 1, 0.08f));

        V(ImGuiStyleVar.WindowRounding, 10f);
        V(ImGuiStyleVar.ChildRounding, 8f);
        V(ImGuiStyleVar.FrameRounding, 6f);
        V(ImGuiStyleVar.GrabRounding, 6f);
        V(ImGuiStyleVar.PopupRounding, 6f);
        V2(ImGuiStyleVar.FramePadding, new Vector2(S(8), S(5)));
        V2(ImGuiStyleVar.ItemSpacing, new Vector2(S(8), S(6)));
        V2(ImGuiStyleVar.CellPadding, new Vector2(S(6), S(4)));
    }

    public static void PopTheme()
    {
        if (pushedVars > 0) ImGui.PopStyleVar(pushedVars);
        if (pushedColors > 0) ImGui.PopStyleColor(pushedColors);
        pushedVars = 0;
        pushedColors = 0;
    }

    public static void Icon(FontAwesomeIcon icon, Vector4? color = null)
    {
        ImGui.PushFont(UiBuilder.IconFont);
        if (color is { } c) ImGui.TextColored(c, icon.ToIconString());
        else ImGui.Text(icon.ToIconString());
        ImGui.PopFont();
    }

    /// <summary>Big page title with an icon and a dim subtitle underneath.</summary>
    public static void PageHeader(FontAwesomeIcon icon, string title, string subtitle)
    {
        Icon(icon, Accent);
        ImGui.SameLine();
        ImGui.SetWindowFontScale(1.35f);
        ImGui.Text(title);
        ImGui.SetWindowFontScale(1f);
        ImGui.TextColored(Dim, subtitle);
        ImGui.Spacing();
    }

    public static void Section(string title)
    {
        ImGui.Spacing();
        ImGui.TextColored(Accent, title.ToUpperInvariant());
        ImGui.Separator();
    }

    /// <summary>A row of equal-width summary cards.</summary>
    public static void Cards(params (string Label, string Value, Vector4 Color)[] cards)
    {
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var width = (ImGui.GetContentRegionAvail().X - spacing * (cards.Length - 1)) / cards.Length;
        var height = S(62);
        for (var i = 0; i < cards.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            var (label, value, color) = cards[i];
            ImGui.PushStyleColor(ImGuiCol.ChildBg, CardBg);
            if (ImGui.BeginChild($"##card{i}{label}", new Vector2(width, height), true, ImGuiWindowFlags.NoScrollbar))
            {
                ImGui.TextColored(Dim, label);
                ImGui.SetWindowFontScale(1.45f);
                ImGui.TextColored(color, value);
                ImGui.SetWindowFontScale(1f);
            }

            ImGui.EndChild();
            ImGui.PopStyleColor();
        }

        ImGui.Spacing();
    }

    /// <summary>Small rounded colored tag, e.g. "Undercut".</summary>
    public static void Pill(string text, Vector4 color)
    {
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var size = ImGui.CalcTextSize(text);
        var pad = new Vector2(S(7), S(1));
        dl.AddRectFilled(pos, pos + size + pad * 2, ImGui.GetColorU32(color with { W = 0.20f }), S(9));
        dl.AddText(pos + pad, ImGui.GetColorU32(color), text);
        ImGui.Dummy(size + pad * 2);
    }

    public static void ItemIcon(uint itemId, bool hq, float size = 0)
    {
        var px = size > 0 ? size : ImGui.GetTextLineHeight() + S(4);
        var info = GameData.Item(itemId);
        if (info == null || info.Icon == 0)
        {
            ImGui.Dummy(new Vector2(px, px));
            return;
        }

        var wrap = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(info.Icon, hq)).GetWrapOrEmpty();
        ImGui.Image(wrap.Handle, new Vector2(px, px));
    }

    /// <summary>Item icon + name on one line, vertically centred.</summary>
    public static void ItemName(uint itemId, bool hq)
    {
        ItemIcon(itemId, hq);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.Text(GameData.Name(itemId));
        if (hq)
        {
            ImGui.SameLine(0, S(4));
            Pill("HQ", Gold);
        }
    }

    public static bool AccentButton(string label, Vector2 size = default)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Accent with { W = 0.85f });
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, Accent);
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.05f, 0.05f, 0.08f, 1f));
        var clicked = ImGui.Button(label, size);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    public static bool IconButton(FontAwesomeIcon icon, string id, string tooltip)
    {
        ImGui.PushFont(UiBuilder.IconFont);
        var clicked = ImGui.Button($"{icon.ToIconString()}##{id}");
        ImGui.PopFont();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
        return clicked;
    }

    public static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes}m ago";
        if (d.TotalDays < 1) return $"{(int)d.TotalHours}h ago";
        return $"{(int)d.TotalDays}d ago";
    }

    public static string Gil(long v) => v >= 10_000_000 ? $"{v / 1_000_000.0:0.#}M" : v >= 100_000 ? $"{v / 1000.0:0.#}k" : v.ToString("N0");
}
