using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using static RetainerPriceHelper.Windows.UiKit;

namespace RetainerPriceHelper.Windows;

/// <summary>Small window shown next to the game's "set price" window with a suggested price.</summary>
public sealed class SellAssistWindow : Window
{
    private readonly Plugin plugin;
    private (uint ItemId, bool Hq)? current;
    private string status = string.Empty;
    private bool statusOk;

    public SellAssistWindow(Plugin plugin)
        : base("Price Helper##sellassist", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse)
    {
        this.plugin = plugin;
        RespectCloseHotkey = false;
        ShowCloseButton = false;
    }

    public override void OnOpen()
    {
        current = null;
        status = string.Empty;
    }

    public override void PreDraw() => PushTheme();

    public override void PostDraw() => PopTheme();

    public override void Draw()
    {
        var cfg = plugin.Config;
        var detected = GameReader.DetectSellItem();
        if (detected != current)
        {
            current = detected;
            status = string.Empty;
            if (detected != null)
                plugin.Market.Request(plugin.HomeWorld, new[] { detected.Value.ItemId }, force: true);
        }

        if (current == null)
        {
            ImGui.TextColored(Dim, "Couldn't tell which item this window is for.");
            return;
        }

        var (itemId, hq) = current.Value;

        // Header: big icon, name, world
        ItemIcon(itemId, hq, S(40));
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.SetWindowFontScale(1.2f);
        ImGui.Text(GameData.Name(itemId));
        ImGui.SetWindowFontScale(1f);
        if (hq) { Pill("HQ", Gold); ImGui.SameLine(); }
        ImGui.TextColored(Dim, $"Prices on {plugin.HomeWorld}");
        ImGui.EndGroup();
        ImGui.Separator();

        var md = plugin.Market.Get(itemId);
        if (md == null)
        {
            ImGui.TextColored(Dim, plugin.Market.IsLoading(itemId) ? "Loading prices..." : "No price data yet.");
            return;
        }

        var mine = plugin.MyRetainerNames();
        var avg = Pricing.RecentAverage(md, hq);
        var suggestion = Pricing.Suggest(cfg, itemId, hq, md, mine);

        // Suggested price, big
        if (suggestion is { } s)
        {
            ImGui.TextColored(Dim, "SUGGESTED PRICE");
            ImGui.SetWindowFontScale(1.9f);
            ImGui.TextColored(s.HitMinimum ? Warn : Good, $"{s.Price:N0}");
            ImGui.SetWindowFontScale(1f);
            ImGui.SameLine();
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + S(10));
            ImGui.TextColored(Dim, "gil");
            ImGui.TextColored(Dim, s.Basis);
            if (s.HitMinimum)
            {
                Icon(FontAwesomeIcon.ExclamationTriangle, Warn);
                ImGui.SameLine();
                ImGui.TextColored(Warn, "Held at your minimum. Someone is selling cheaper.");
            }

            if (AccentButton("Fill price box", new Vector2(S(150), S(30))))
            {
                var ok = GameReader.FillPrice(s.Price);
                if (cfg.CopyPriceToClipboard) ImGui.SetClipboardText(s.Price.ToString());
                statusOk = ok;
                status = ok
                    ? "Filled in. Check it in the game window, then press Confirm."
                    : "Couldn't find the price box. The price is copied, so paste it with Ctrl+V.";
            }

            ImGui.SameLine();
            if (ImGui.Button("Copy", new Vector2(S(70), S(30))))
            {
                ImGui.SetClipboardText(s.Price.ToString());
                statusOk = true;
                status = "Copied. Click the price box in the game and press Ctrl+V.";
            }

            if (status.Length > 0)
            {
                ImGui.PushTextWrapPos(S(330));
                ImGui.TextColored(statusOk ? Good : Warn, status);
                ImGui.PopTextWrapPos();
            }
        }
        else
        {
            ImGui.TextColored(Warn, "Not enough market data to suggest a price.");
        }

        // Market snapshot
        Section("Current listings");
        if (ImGui.BeginTable("##listings", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH, new Vector2(S(330), 0)))
        {
            ImGui.TableSetupColumn("Price", ImGuiTableColumnFlags.WidthFixed, S(90));
            ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, S(40));
            ImGui.TableSetupColumn("Retainer", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();
            foreach (var l in md.Listings.Where(l => !hq || l.Hq).Take(6))
            {
                var isMine = mine.Contains(l.Retainer);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextColored(isMine ? Good : Gold, $"{l.Price:N0}");
                ImGui.TableNextColumn();
                ImGui.Text(l.Quantity.ToString());
                ImGui.TableNextColumn();
                ImGui.TextColored(isMine ? Good : Dim, isMine ? $"{l.Retainer} (you)" : l.Retainer);
                if (l.Hq && !hq) { ImGui.SameLine(); Pill("HQ", Gold); }
            }

            ImGui.EndTable();
        }

        ImGui.TextColored(Dim, $"Recent average {(avg is { } a ? $"{a:N0}" : "-")} · sells ~{md.SaleVelocity:0.#}/day");

        // Per-item settings
        Section("This item");
        var min = cfg.MinPrices.TryGetValue(itemId, out var m) ? m : 0;
        ImGui.SetNextItemWidth(S(140));
        if (ImGui.InputInt("Minimum price", ref min, 100, 1000))
        {
            if (min <= 0) cfg.MinPrices.Remove(itemId);
            else cfg.MinPrices[itemId] = min;
            plugin.MarkDirty();
        }

        var skip = cfg.SkipItems.Contains(itemId);
        if (ImGui.Checkbox("Skip in alerts", ref skip))
        {
            if (skip) cfg.SkipItems.Add(itemId);
            else cfg.SkipItems.Remove(itemId);
            plugin.MarkDirty();
        }
    }
}
