using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace RetainerPriceHelper.Windows;

/// <summary>Small window shown next to the game's "set price" window with a suggested price.</summary>
public sealed class SellAssistWindow : Window
{
    private static readonly Vector4 Good = new(0.5f, 0.9f, 0.5f, 1f);
    private static readonly Vector4 Warn = new(1f, 0.8f, 0.3f, 1f);
    private static readonly Vector4 Dim = new(0.7f, 0.7f, 0.7f, 1f);

    private readonly Plugin plugin;
    private (uint ItemId, bool Hq)? current;
    private string status = string.Empty;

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
        ImGui.Text($"{GameData.Name(itemId)}{(hq ? " (HQ)" : "")}");
        ImGui.TextColored(Dim, $"Prices on {plugin.HomeWorld}");
        ImGui.Separator();

        var md = plugin.Market.Get(itemId);
        if (md == null)
        {
            ImGui.Text(plugin.Market.IsLoading(itemId) ? "Loading prices..." : "No price data yet.");
            return;
        }

        var mine = plugin.MyRetainerNames();
        var avg = Pricing.RecentAverage(md, hq);
        var suggestion = Pricing.Suggest(cfg, itemId, hq, md, mine);

        if (ImGui.BeginTable("##listings", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV))
        {
            ImGui.TableSetupColumn("Price");
            ImGui.TableSetupColumn("Qty");
            ImGui.TableSetupColumn("HQ");
            ImGui.TableSetupColumn("Retainer");
            ImGui.TableHeadersRow();
            foreach (var l in md.Listings.Where(l => !hq || l.Hq).Take(6))
            {
                var isMine = mine.Contains(l.Retainer);
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (isMine) ImGui.TextColored(Good, $"{l.Price:N0}");
                else ImGui.Text($"{l.Price:N0}");
                ImGui.TableNextColumn();
                ImGui.Text(l.Quantity.ToString());
                ImGui.TableNextColumn();
                ImGui.Text(l.Hq ? "HQ" : "");
                ImGui.TableNextColumn();
                ImGui.Text(isMine ? $"{l.Retainer} (you)" : l.Retainer);
            }

            ImGui.EndTable();
        }

        if (avg != null) ImGui.Text($"Recent sales average: {avg:N0} gil");
        ImGui.Text($"Sells about {md.SaleVelocity:0.#} per day");
        ImGui.Separator();

        var min = cfg.MinPrices.TryGetValue(itemId, out var m) ? m : 0;
        ImGui.SetNextItemWidth(140);
        if (ImGui.InputInt("Your minimum price", ref min, 100, 1000))
        {
            if (min <= 0) cfg.MinPrices.Remove(itemId);
            else cfg.MinPrices[itemId] = min;
            plugin.MarkDirty();
        }

        var skip = cfg.SkipItems.Contains(itemId);
        if (ImGui.Checkbox("Skip this item in alerts", ref skip))
        {
            if (skip) cfg.SkipItems.Add(itemId);
            else cfg.SkipItems.Remove(itemId);
            plugin.MarkDirty();
        }

        if (suggestion is not { } s)
        {
            ImGui.TextColored(Warn, "Not enough market data to suggest a price.");
            return;
        }

        ImGui.Text("Suggested price:");
        ImGui.SameLine();
        ImGui.TextColored(Good, $"{s.Price:N0} gil");
        ImGui.TextColored(Dim, $"({s.Basis})");
        if (s.HitMinimum)
            ImGui.TextColored(Warn, "Held at your minimum price. Someone is selling cheaper.");

        if (ImGui.Button("Fill price box"))
        {
            var ok = GameReader.FillPrice(s.Price);
            if (cfg.CopyPriceToClipboard) ImGui.SetClipboardText(s.Price.ToString());
            status = ok
                ? "Filled in. Check the price in the game window, then press Confirm."
                : "Couldn't find the price box. The price is copied, so paste it with Ctrl+V.";
        }

        ImGui.SameLine();
        if (ImGui.Button("Copy price"))
        {
            ImGui.SetClipboardText(s.Price.ToString());
            status = "Copied. Click the price box in the game and press Ctrl+V.";
        }

        if (status.Length > 0)
            ImGui.TextWrapped(status);
    }
}
