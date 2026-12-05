using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace RetainerPriceHelper.Windows;

public sealed class MainWindow : Window
{
    private static readonly Vector4 Good = new(0.5f, 0.9f, 0.5f, 1f);
    private static readonly Vector4 Bad = new(1f, 0.45f, 0.45f, 1f);
    private static readonly Vector4 Warn = new(1f, 0.8f, 0.3f, 1f);
    private static readonly Vector4 Dim = new(0.7f, 0.7f, 0.7f, 1f);

    private const string SortMacro =
        "/isort condition inventory id\n/isort execute inventory\n/isort condition armoury ilv des\n/isort execute armoury\n/isort condition retainer id\n/isort execute retainer";

    private readonly Plugin plugin;
    private bool selectSettings;

    // What-to-sell scan
    private List<(uint Id, bool Hq, int Qty, string Where)> sellScan = new();
    private bool includeRetainersInScan = true;

    // Inventory tab
    private string search = string.Empty;
    private string locationFilter = "All";

    // Cleanup tab
    private List<CleanupSuggestion> cleanup = new();
    private bool cleanupBuilt;

    public MainWindow(Plugin plugin) : base("Retainer Price Helper##main")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(620, 380), MaximumSize = new Vector2(4000, 4000) };
    }

    public void SelectSettings() => selectSettings = true;

    public override void Draw()
    {
        if (!ImGui.BeginTabBar("##tabs")) return;

        if (ImGui.BeginTabItem("Listings")) { DrawListings(); ImGui.EndTabItem(); }
        if (ImGui.BeginTabItem("What to sell")) { DrawSellScan(); ImGui.EndTabItem(); }
        if (ImGui.BeginTabItem("Inventory")) { DrawInventory(); ImGui.EndTabItem(); }
        if (ImGui.BeginTabItem("Cleanup")) { DrawCleanup(); ImGui.EndTabItem(); }
        if (ImGui.BeginTabItem("Sales")) { DrawSales(); ImGui.EndTabItem(); }

        var flags = selectSettings ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        selectSettings = false;
        if (ImGui.BeginTabItem("Settings", flags)) { DrawSettings(); ImGui.EndTabItem(); }

        ImGui.EndTabBar();
    }

    private static string ItemLabel(uint id, bool hq) => $"{GameData.Name(id)}{(hq ? " (HQ)" : "")}";

    private static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} min ago";
        if (d.TotalDays < 1) return $"{(int)d.TotalHours} h ago";
        return $"{(int)d.TotalDays} day(s) ago";
    }

    // ---------------- Listings ----------------

    private void DrawListings()
    {
        var retainers = plugin.MyRetainers().ToList();
        if (ImGui.Button("Check prices now"))
            plugin.CheckUndercutsNow();
        ImGui.SameLine();
        ImGui.TextColored(Dim, $"Market: {plugin.HomeWorld}");

        if (retainers.Count == 0)
        {
            ImGui.TextWrapped("No listings recorded yet. Go to a summoning bell and open each retainer's \"Sell items in your inventory on the market\" list once. The plugin records what each one is selling.");
            return;
        }

        var mine = plugin.MyRetainerNames();
        foreach (var r in retainers)
        {
            if (!ImGui.CollapsingHeader($"{r.Name}  ({r.Listings.Count} listings, seen {Ago(r.LastSeen)})###ret{r.RetainerId}", ImGuiTreeNodeFlags.DefaultOpen))
                continue;

            if (r.Listings.Count == 0) { ImGui.TextColored(Dim, "Nothing listed."); continue; }

            if (!ImGui.BeginTable($"##l{r.RetainerId}", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchProp))
                continue;
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3f);
            ImGui.TableSetupColumn("Qty");
            ImGui.TableSetupColumn("Your price");
            ImGui.TableSetupColumn("Lowest other");
            ImGui.TableSetupColumn("Suggested");
            ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthStretch, 1.5f);
            ImGui.TableHeadersRow();

            foreach (var l in r.Listings)
            {
                var md = plugin.Market.Get(l.ItemId);
                var lowest = md == null ? null : Pricing.LowestCompetitor(md, l.Hq, mine);
                var s = Pricing.Suggest(plugin.Config, l.ItemId, l.Hq, md, mine);

                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.Text(ItemLabel(l.ItemId, l.Hq));
                ImGui.TableNextColumn(); ImGui.Text(l.Quantity.ToString());
                ImGui.TableNextColumn(); ImGui.Text($"{l.Price:N0}");
                ImGui.TableNextColumn(); ImGui.Text(lowest is { } lo ? $"{lo:N0}" : "-");
                ImGui.TableNextColumn(); ImGui.Text(s is { } sg ? $"{sg.Price:N0}" : "-");
                ImGui.TableNextColumn();
                if (plugin.Config.SkipItems.Contains(l.ItemId)) ImGui.TextColored(Dim, "Skipped");
                else if (md == null) ImGui.TextColored(Dim, plugin.Market.IsLoading(l.ItemId) ? "Loading..." : "No data");
                else if (lowest is { } low && low < l.Price)
                    ImGui.TextColored(Bad, s is { HitMinimum: true } ? "Undercut (below your min)" : "Undercut");
                else ImGui.TextColored(Good, "Lowest");
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        ImGui.TextColored(Dim, "To reprice: open the item in your retainer's sell list, choose \"Adjust Price\", then use the Price Helper window's \"Fill price box\" button.");
    }

    // ---------------- What to sell ----------------

    private void DrawSellScan()
    {
        var c = plugin.CurrentCharacter();
        if (c == null) { ImGui.Text("Log in to a character first."); return; }

        ImGui.Checkbox("Include retainer storage", ref includeRetainersInScan);
        ImGui.SameLine();
        if (ImGui.Button("Scan my inventory"))
        {
            sellScan = c.Locations.Values
                .Where(l => l.Name is "Bags" or "Saddlebag" || (includeRetainersInScan && l.Name.StartsWith("Retainer:")))
                .SelectMany(l => l.Items.Select(i => (i.ItemId, i.Hq, i.Quantity, l.Name)))
                .Where(x => GameData.Item(x.ItemId) is { Marketable: true, Untradable: false } && !plugin.Config.SkipItems.Contains(x.ItemId))
                .ToList();
            plugin.Market.Request(plugin.HomeWorld, sellScan.Select(x => x.Item1), listings: 10, entries: 10);
        }

        if (sellScan.Count == 0)
        {
            ImGui.TextWrapped("Press \"Scan my inventory\" to see what your items are worth. Retainer storage is included once you've opened each retainer's inventory.");
            return;
        }

        var mine = plugin.MyRetainerNames();
        var rows = sellScan.Select(x =>
        {
            var md = plugin.Market.Get(x.Item1);
            var each = Cleanup.Estimate(md, x.Item2, mine);
            return (x.Item1, x.Item2, x.Item3, x.Item4, Each: each, Total: (long)(each ?? 0) * x.Item3, Velocity: md?.SaleVelocity ?? 0, Loading: md == null);
        }).OrderByDescending(r => r.Total).ToList();

        var loading = rows.Count(r => r.Loading);
        if (loading > 0) ImGui.TextColored(Dim, $"Loading prices for {loading} item(s)...");
        ImGui.Text($"Estimated total: {rows.Sum(r => r.Total):N0} gil");

        if (!ImGui.BeginTable("##scan", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV, new Vector2(0, -1)))
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn("Qty");
        ImGui.TableSetupColumn("Each");
        ImGui.TableSetupColumn("Total");
        ImGui.TableSetupColumn("Sold/day");
        ImGui.TableHeadersRow();
        foreach (var r in rows)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.Text(ItemLabel(r.Item1, r.Item2));
            ImGui.TableNextColumn(); ImGui.Text(r.Item4);
            ImGui.TableNextColumn(); ImGui.Text(r.Item3.ToString());
            ImGui.TableNextColumn(); ImGui.Text(r.Each is { } e ? $"{e:N0}" : "-");
            ImGui.TableNextColumn(); ImGui.Text(r.Total > 0 ? $"{r.Total:N0}" : "-");
            ImGui.TableNextColumn(); ImGui.Text($"{r.Velocity:0.#}");
        }

        ImGui.EndTable();
    }

    // ---------------- Inventory ----------------

    private void DrawInventory()
    {
        var c = plugin.CurrentCharacter();
        if (c == null) { ImGui.Text("Log in to a character first."); return; }

        var locations = c.Locations.Values.OrderBy(l => l.Name.StartsWith("Retainer:")).ThenBy(l => l.Name).ToList();

        ImGui.TextColored(Dim, "Recorded:");
        foreach (var l in locations)
        {
            ImGui.SameLine();
            ImGui.TextColored(Dim, $"{l.Name} ({Ago(l.Updated)}) ·");
        }

        var missing = new List<string>();
        if (!c.Locations.ContainsKey("Saddlebag")) missing.Add("open your saddlebag");
        if (!c.Locations.ContainsKey("FC Chest")) missing.Add("open the FC chest");
        if (!c.Locations.Keys.Any(k => k.StartsWith("Retainer:"))) missing.Add("open each retainer's inventory");
        if (missing.Count > 0)
            ImGui.TextColored(Warn, $"To record everything: {string.Join(", ", missing)}.");

        ImGui.SetNextItemWidth(220);
        ImGui.InputTextWithHint("##search", "Search items...", ref search, 100);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(220);
        if (ImGui.BeginCombo("##loc", locationFilter))
        {
            foreach (var name in new[] { "All" }.Concat(locations.Select(l => l.Name)))
                if (ImGui.Selectable(name, name == locationFilter))
                    locationFilter = name;
            ImGui.EndCombo();
        }

        var rows = locations
            .Where(l => locationFilter == "All" || l.Name == locationFilter)
            .SelectMany(l => l.Items.Select(i => (Loc: l.Name, Item: i, Name: GameData.Name(i.ItemId))))
            .Where(x => search.Length == 0 || x.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Name)
            .ToList();

        ImGui.Text($"{rows.Count} item(s), {rows.Sum(r => r.Item.Slots)} slot(s) used");

        if (!ImGui.BeginTable("##inv", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV, new Vector2(0, -1)))
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("Qty");
        ImGui.TableSetupColumn("Stacks");
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableHeadersRow();
        foreach (var r in rows)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.Text(r.Item.Hq ? r.Name + " (HQ)" : r.Name);
            ImGui.TableNextColumn(); ImGui.Text(r.Item.Quantity.ToString("N0"));
            ImGui.TableNextColumn(); ImGui.Text(r.Item.Slots.ToString());
            ImGui.TableNextColumn(); ImGui.Text(r.Loc);
        }

        ImGui.EndTable();
    }

    // ---------------- Cleanup ----------------

    private void DrawCleanup()
    {
        var c = plugin.CurrentCharacter();
        if (c == null) { ImGui.Text("Log in to a character first."); return; }

        if (ImGui.Button(cleanupBuilt ? "Refresh suggestions" : "Find things to clean up"))
        {
            plugin.Market.Request(plugin.HomeWorld, Cleanup.MarketIds(c), listings: 10, entries: 10);
            cleanupBuilt = true;
        }

        ImGui.SameLine();
        ImGui.TextColored(Dim, "Suggestions only: you move, sell or discard things yourself.");

        if (ImGui.CollapsingHeader("Built-in game tools that do the moving for you"))
        {
            ImGui.BulletText("Entrust Duplicates: in a retainer's inventory window, this button moves everything that retainer");
            ImGui.Text("    already holds out of your bags in one click.");
            ImGui.BulletText("/isort sorts and tidies your bags, armoury chest and retainers. Paste this into a macro:");
            foreach (var line in SortMacro.Split('\n'))
                ImGui.TextColored(Good, "    " + line);
            if (ImGui.Button("Copy macro")) ImGui.SetClipboardText(SortMacro);
        }

        if (!cleanupBuilt)
        {
            ImGui.TextWrapped("Press the button to look through everything recorded in the Inventory tab.");
            return;
        }

        // Rebuilt each frame so it fills in as prices arrive (cheap: a few hundred items).
        cleanup = Cleanup.Build(plugin, c);
        var pending = Cleanup.MarketIds(c).Count(id => plugin.Market.IsLoading(id));
        if (pending > 0) ImGui.TextColored(Dim, $"Loading prices for {pending} item(s)...");

        foreach (var cat in Cleanup.Categories)
        {
            var items = cleanup.Where(x => x.Category == cat).OrderByDescending(x => x.SortValue).ToList();
            if (cat == Cleanup.OldGear && plugin.Config.OldGearItemLevel == 0)
            {
                ImGui.TextColored(Dim, "Old gear: set an item level in Settings to list gear below it.");
                continue;
            }

            if (!ImGui.CollapsingHeader($"{cat} ({items.Count})###cat{cat}")) continue;
            if (items.Count == 0) { ImGui.TextColored(Dim, "Nothing here."); continue; }

            foreach (var x in items)
            {
                ImGui.BulletText(ItemLabel(x.ItemId, x.Hq));
                ImGui.SameLine();
                ImGui.TextColored(Dim, x.Detail);
            }
        }
    }

    // ---------------- Sales ----------------

    private bool confirmClearSales;

    private void DrawSales()
    {
        var sales = plugin.Config.Sales;
        var now = DateTime.Now;
        long Sum(TimeSpan span) => sales.Where(s => now - s.Time <= span).Sum(s => s.Gil);

        ImGui.Text($"Today: {sales.Where(s => s.Time.Date == now.Date).Sum(s => s.Gil):N0} gil");
        ImGui.SameLine(220); ImGui.Text($"Last 7 days: {Sum(TimeSpan.FromDays(7)):N0} gil");
        ImGui.SameLine(440); ImGui.Text($"Last 30 days: {Sum(TimeSpan.FromDays(30)):N0} gil");
        ImGui.Text($"All recorded: {sales.Sum(s => s.Gil):N0} gil from {sales.Count} sale(s)");
        ImGui.TextColored(Dim, "Sales are recorded from the game's \"has sold for\" chat messages (English client) while the plugin is running.");

        if (sales.Count == 0) return;

        if (ImGui.CollapsingHeader("Best sellers (30 days)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            foreach (var g in sales.Where(s => now - s.Time <= TimeSpan.FromDays(30))
                         .GroupBy(s => s.ItemName)
                         .Select(g => (Name: g.Key, Count: g.Count(), Gil: g.Sum(s => s.Gil)))
                         .OrderByDescending(g => g.Gil).Take(10))
                ImGui.BulletText($"{g.Name}: {g.Gil:N0} gil ({g.Count} sale(s))");
        }

        if (ImGui.CollapsingHeader("All sales", ImGuiTreeNodeFlags.DefaultOpen) &&
            ImGui.BeginTable("##sales", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV, new Vector2(0, 260)))
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("When");
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Gil (after fees)");
            ImGui.TableHeadersRow();
            foreach (var s in Enumerable.Reverse(sales))
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.Text(s.Time.ToString("g"));
                ImGui.TableNextColumn(); ImGui.Text(s.Hq ? s.ItemName + " (HQ)" : s.ItemName);
                ImGui.TableNextColumn(); ImGui.Text($"{s.Gil:N0}");
            }

            ImGui.EndTable();
        }

        if (!confirmClearSales)
        {
            if (ImGui.Button("Clear sales history")) confirmClearSales = true;
        }
        else
        {
            ImGui.TextColored(Warn, "Delete all recorded sales? This can't be undone.");
            if (ImGui.Button("Yes, delete")) { sales.Clear(); plugin.MarkDirty(); confirmClearSales = false; }
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) confirmClearSales = false;
        }
    }

    // ---------------- Settings ----------------

    private string newMinItem = string.Empty;
    private int newMinPrice;

    private void DrawSettings()
    {
        var cfg = plugin.Config;
        var changed = false;

        ImGui.Text("Pricing");
        var mode = (int)cfg.UndercutMode;
        changed |= ImGui.RadioButton("Undercut by a fixed amount", ref mode, 0);
        ImGui.SameLine(); changed |= ImGui.RadioButton("Undercut by a percent", ref mode, 1);
        ImGui.SameLine(); changed |= ImGui.RadioButton("Match the lowest", ref mode, 2);
        cfg.UndercutMode = (UndercutMode)mode;

        ImGui.SetNextItemWidth(140);
        if (cfg.UndercutMode == UndercutMode.FixedGil)
        {
            var g = cfg.UndercutGil;
            if (ImGui.InputInt("Gil under the lowest listing", ref g)) { cfg.UndercutGil = Math.Max(0, g); changed = true; }
        }
        else if (cfg.UndercutMode == UndercutMode.Percent)
        {
            var p = cfg.UndercutPercent;
            if (ImGui.SliderFloat("Percent under the lowest listing", ref p, 0f, 20f, "%.1f%%")) { cfg.UndercutPercent = p; changed = true; }
        }

        ImGui.Separator();
        ImGui.Text("Sell window helper");
        var b = cfg.ShowSellAssist;
        if (ImGui.Checkbox("Show the Price Helper window when setting a price", ref b)) { cfg.ShowSellAssist = b; changed = true; }
        b = cfg.CopyPriceToClipboard;
        if (ImGui.Checkbox("Also copy the price when filling it in", ref b)) { cfg.CopyPriceToClipboard = b; changed = true; }

        ImGui.Separator();
        ImGui.Text("Undercut alerts");
        b = cfg.AlertsEnabled;
        if (ImGui.Checkbox("Tell me in chat when my listings are undercut", ref b)) { cfg.AlertsEnabled = b; changed = true; }
        ImGui.SetNextItemWidth(140);
        var interval = cfg.AlertIntervalMinutes;
        if (ImGui.InputInt("Check every (minutes, min 5)", ref interval)) { cfg.AlertIntervalMinutes = Math.Max(5, interval); changed = true; }

        ImGui.Separator();
        ImGui.Text("Cleanup");
        ImGui.SetNextItemWidth(140);
        var ilvl = cfg.OldGearItemLevel;
        if (ImGui.InputInt("List gear below this item level (0 = off)", ref ilvl)) { cfg.OldGearItemLevel = Math.Max(0, ilvl); changed = true; }
        ImGui.SetNextItemWidth(140);
        var valuable = cfg.ValuableThreshold;
        if (ImGui.InputInt("\"Valuable\" means worth at least (gil)", ref valuable, 1000, 10000)) { cfg.ValuableThreshold = Math.Max(0, valuable); changed = true; }

        ImGui.Separator();
        ImGui.Text("Minimum prices");
        ImGui.TextColored(Dim, "Suggestions never go below these. You can also set them from the Price Helper window.");
        ImGui.SetNextItemWidth(220);
        ImGui.InputTextWithHint("##minitem", "Exact item name", ref newMinItem, 100);
        ImGui.SameLine(); ImGui.SetNextItemWidth(120);
        ImGui.InputInt("##minprice", ref newMinPrice, 0);
        ImGui.SameLine();
        if (ImGui.Button("Add"))
        {
            if (GameData.FindByName(newMinItem) is { } id && newMinPrice > 0)
            {
                cfg.MinPrices[id] = newMinPrice;
                newMinItem = string.Empty;
                newMinPrice = 0;
                changed = true;
            }
        }

        uint? removeMin = null;
        foreach (var (id, price) in cfg.MinPrices.OrderBy(kv => GameData.Name(kv.Key)))
        {
            ImGui.BulletText($"{GameData.Name(id)}: {price:N0} gil");
            ImGui.SameLine();
            if (ImGui.SmallButton($"Remove##min{id}")) removeMin = id;
        }

        if (removeMin is { } rm) { cfg.MinPrices.Remove(rm); changed = true; }

        ImGui.Separator();
        ImGui.Text("Skipped items (no alerts or suggestions)");
        uint? removeSkip = null;
        foreach (var id in cfg.SkipItems)
        {
            ImGui.BulletText(GameData.Name(id));
            ImGui.SameLine();
            if (ImGui.SmallButton($"Remove##skip{id}")) removeSkip = id;
        }

        if (removeSkip is { } rs) { cfg.SkipItems.Remove(rs); changed = true; }
        ImGui.TextColored(Dim, "Add items to this list from the Price Helper window.");

        if (changed) plugin.MarkDirty();
    }
}
