using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using static RetainerPriceHelper.Windows.UiKit;

namespace RetainerPriceHelper.Windows;

public sealed class MainWindow : Window
{
    private enum Page { Listings, Retainers, WhatToSell, Inventory, Cleanup, Sales, Settings }

    private static readonly (Page Page, FontAwesomeIcon Icon, string Label)[] Nav =
    {
        (Page.Listings, FontAwesomeIcon.Tags, "Listings"),
        (Page.Retainers, FontAwesomeIcon.Users, "Retainers"),
        (Page.WhatToSell, FontAwesomeIcon.Coins, "What to sell"),
        (Page.Inventory, FontAwesomeIcon.BoxOpen, "Inventory"),
        (Page.Cleanup, FontAwesomeIcon.Broom, "Cleanup"),
        (Page.Sales, FontAwesomeIcon.ChartLine, "Sales"),
        (Page.Settings, FontAwesomeIcon.Cog, "Settings"),
    };

    private const string SortMacro =
        "/isort condition inventory id\n/isort execute inventory\n/isort condition armoury ilv des\n/isort execute armoury\n/isort condition retainer id\n/isort execute retainer";

    private readonly Plugin plugin;
    private Page page = Page.Listings;

    // What to sell
    private sealed record ScanRow(uint Id, bool Hq, int Qty, string Where);
    private sealed record ExcludedRow(uint Id, bool Hq, bool Collectable, bool UsedPart, int Qty, string Where, string Reason);
    private List<ScanRow> sellScan = new();
    private List<ExcludedRow> sellExcluded = new();
    private bool scanned;
    private bool includeRetainersInScan = true;
    private string categoryFilter = "All";

    // Inventory
    private string search = string.Empty;
    private string locationFilter = "All";

    // Cleanup
    private bool cleanupBuilt;

    // Sales
    private bool confirmClearSales;

    // Settings
    private string newMinItem = string.Empty;
    private int newMinPrice;

    public MainWindow(Plugin plugin) : base("Retainer Price Helper##main")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(760, 460), MaximumSize = new Vector2(4000, 4000) };
        Size = new Vector2(900, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void SelectSettings() => page = Page.Settings;

    public override void PreDraw() => PushTheme();

    public override void PostDraw() => PopTheme();

    public override void Draw()
    {
        DrawSidebar();
        ImGui.SameLine();
        if (ImGui.BeginChild("##page", Vector2.Zero, false))
        {
            switch (page)
            {
                case Page.Listings: DrawListings(); break;
                case Page.Retainers: DrawRetainers(); break;
                case Page.WhatToSell: DrawSellScan(); break;
                case Page.Inventory: DrawInventory(); break;
                case Page.Cleanup: DrawCleanup(); break;
                case Page.Sales: DrawSales(); break;
                case Page.Settings: DrawSettings(); break;
            }
        }

        ImGui.EndChild();
    }

    private void DrawSidebar()
    {
        ImGui.PushStyleColor(ImGuiCol.ChildBg, PanelBg);
        if (ImGui.BeginChild("##nav", new Vector2(S(170), 0), true))
        {
            ImGui.TextColored(Accent, "PRICE HELPER");
            ImGui.Spacing();

            foreach (var (p, icon, label) in Nav)
            {
                var selected = page == p;
                var start = ImGui.GetCursorPos();
                if (ImGui.Selectable($"##nav{p}", selected, ImGuiSelectableFlags.None, new Vector2(0, S(28))))
                    page = p;
                var after = ImGui.GetCursorPos();

                ImGui.SetCursorPos(start + new Vector2(S(8), S(6)));
                Icon(icon, selected ? Accent : Dim);
                ImGui.SetCursorPos(start + new Vector2(S(34), S(6)));
                if (selected) ImGui.Text(label);
                else ImGui.TextColored(Dim, label);
                ImGui.SetCursorPos(after);
            }

            var footerY = ImGui.GetWindowHeight() - ImGui.GetTextLineHeightWithSpacing() * 2 - S(8);
            if (ImGui.GetCursorPosY() < footerY) ImGui.SetCursorPosY(footerY);
            ImGui.TextColored(Dim, "Market");
            ImGui.Text(plugin.HomeWorld.Length > 0 ? plugin.HomeWorld : "-");
        }

        ImGui.EndChild();
        ImGui.PopStyleColor();
    }

    // ---------------- Helpers ----------------

    private (int Undercut, int Total) ListingStatus(TrackedRetainer r, HashSet<string> mine)
    {
        var undercut = 0;
        foreach (var l in r.Listings)
        {
            if (plugin.Config.SkipItems.Contains(l.ItemId)) continue;
            var md = plugin.Market.Get(l.ItemId);
            if (md != null && Pricing.LowestCompetitor(md, l.Hq, mine) is { } low && low < l.Price) undercut++;
        }

        return (undercut, r.Listings.Count);
    }

    private static bool BeginTable(string id, int columns, float height = 0) =>
        ImGui.BeginTable(id, columns,
            ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.PadOuterX |
            (height != 0 ? ImGuiTableFlags.ScrollY : ImGuiTableFlags.None),
            new Vector2(0, height));

    // ---------------- Listings ----------------

    private void DrawListings()
    {
        PageHeader(FontAwesomeIcon.Tags, "Listings", "What each retainer is selling and whether it's still the cheapest.");

        var retainers = plugin.MyRetainers().ToList();
        var mine = plugin.MyRetainerNames();
        var all = retainers.SelectMany(r => r.Listings).ToList();
        var undercut = retainers.Sum(r => ListingStatus(r, mine).Undercut);
        var today = plugin.Config.Sales.Where(s => s.Time.Date == DateTime.Today).Sum(s => s.Gil);

        Cards(
            ("Listings", all.Count.ToString(), Accent),
            ("Undercut", undercut.ToString(), undercut > 0 ? Bad : Good),
            ("Listed value", Gil(all.Sum(l => (long)l.Price * l.Quantity)), Gold),
            ("Sold today", Gil(today), Good));

        if (AccentButton("Check prices now")) plugin.CheckUndercutsNow();
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Dim, "To reprice: Adjust Price on the item, then use Fill price box in the helper.");

        if (retainers.Count == 0)
        {
            ImGui.Spacing();
            ImGui.TextWrapped("No listings recorded yet. At a summoning bell, open each retainer's \"Sell items in your inventory on the market\" list once.");
            return;
        }

        foreach (var r in retainers)
        {
            var (uc, total) = ListingStatus(r, mine);
            ImGui.Spacing();
            var open = ImGui.CollapsingHeader($"{r.Name}###ret{r.RetainerId}", ImGuiTreeNodeFlags.DefaultOpen);
            ImGui.SameLine(ImGui.GetContentRegionAvail().X - S(220));
            if (uc > 0) Pill($"{uc} undercut", Bad); else Pill("all lowest", Good);
            ImGui.SameLine();
            ImGui.TextColored(Dim, $"{total}/20 · {Ago(r.LastSeen)}");
            if (!open) continue;

            if (total == 0) { ImGui.TextColored(Dim, "Nothing listed."); continue; }
            if (!BeginTable($"##l{r.RetainerId}", 6)) continue;
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3f);
            ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, S(40));
            ImGui.TableSetupColumn("Your price", ImGuiTableColumnFlags.WidthFixed, S(85));
            ImGui.TableSetupColumn("Lowest", ImGuiTableColumnFlags.WidthFixed, S(85));
            ImGui.TableSetupColumn("Suggested", ImGuiTableColumnFlags.WidthFixed, S(85));
            ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, S(110));
            ImGui.TableHeadersRow();

            foreach (var l in r.Listings)
            {
                var md = plugin.Market.Get(l.ItemId);
                var lowest = md == null ? null : Pricing.LowestCompetitor(md, l.Hq, mine);
                var s = Pricing.Suggest(plugin.Config, l.ItemId, l.Hq, md, mine);

                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ItemName(l.ItemId, l.Hq);
                ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.Text(l.Quantity.ToString());
                ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.Text($"{l.Price:N0}");
                ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Dim, lowest is { } lo ? $"{lo:N0}" : "-");
                ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Accent, s is { } sg ? $"{sg.Price:N0}" : "-");
                ImGui.TableNextColumn();
                if (plugin.Config.SkipItems.Contains(l.ItemId)) Pill("skipped", Dim);
                else if (md == null) Pill(plugin.Market.IsLoading(l.ItemId) ? "loading" : "no data", Dim);
                else if (lowest is { } low && low < l.Price) Pill(s is { HitMinimum: true } ? "at your min" : "undercut", s is { HitMinimum: true } ? Warn : Bad);
                else Pill("lowest", Good);
            }

            ImGui.EndTable();
        }
    }

    // ---------------- Retainers (AutoRetainer, read-only) ----------------

    private void DrawRetainers()
    {
        PageHeader(FontAwesomeIcon.Users, "Retainers", "All your characters' retainers, read from AutoRetainer's saved data.");

        var chars = AutoRetainerData.Get();
        if (!AutoRetainerData.FileFound)
        {
            ImGui.TextWrapped("AutoRetainer's data wasn't found. Install AutoRetainer and log in once with each character to fill this page.");
            return;
        }

        if (AutoRetainerData.Error is { } err) ImGui.TextColored(Warn, $"Couldn't read AutoRetainer's data: {err}");

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var retainers = chars.SelectMany(c => c.Retainers).ToList();
        var ready = retainers.Count(r => r.HasVenture && r.VentureEndsAt <= now);
        var mine = plugin.MyRetainerNames();
        var tracked = plugin.Config.Retainers;
        var undercut = retainers.Sum(r => tracked.TryGetValue(r.Id, out var t) ? ListingStatus(t, mine).Undercut : 0);

        Cards(
            ("Retainers", retainers.Count.ToString(), Accent),
            ("Ventures ready", ready.ToString(), ready > 0 ? Good : Dim),
            ("Market listings", retainers.Sum(r => r.MarketItems).ToString(), Accent),
            ("Undercut", undercut.ToString(), undercut > 0 ? Bad : Good),
            ("Gil (chars + retainers)", Gil(chars.Sum(c => c.Gil) + retainers.Sum(r => r.Gil)), Gold));

        ImGui.TextColored(Dim, AutoRetainerData.IsLoaded
            ? "AutoRetainer is running. This page only reads its data and never controls it."
            : "AutoRetainer isn't loaded right now, so this is its last saved data.");
        ImGui.SameLine();
        if (IconButton(FontAwesomeIcon.SyncAlt, "arrefresh", "Reload AutoRetainer's data")) AutoRetainerData.Get(force: true);

        foreach (var c in chars.Where(c => c.Retainers.Count > 0).OrderBy(c => c.Name))
        {
            ImGui.Spacing();
            var open = ImGui.CollapsingHeader($"{c.Name}  @ {c.World}###arc{c.Cid}", ImGuiTreeNodeFlags.DefaultOpen);
            ImGui.SameLine(ImGui.GetContentRegionAvail().X - S(260));
            ImGui.TextColored(Gold, $"{Gil(c.Gil)} gil");
            ImGui.SameLine();
            ImGui.TextColored(Dim, $"· {c.Ventures} ventures · {c.InventorySpace} bag slots free");
            if (!open) continue;

            if (!BeginTable($"##ar{c.Cid}", 6)) continue;
            ImGui.TableSetupColumn("Retainer", ImGuiTableColumnFlags.WidthStretch, 2f);
            ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, S(70));
            ImGui.TableSetupColumn("Venture", ImGuiTableColumnFlags.WidthFixed, S(110));
            ImGui.TableSetupColumn("Gil", ImGuiTableColumnFlags.WidthFixed, S(80));
            ImGui.TableSetupColumn("Listings", ImGuiTableColumnFlags.WidthFixed, S(70));
            ImGui.TableSetupColumn("Prices", ImGuiTableColumnFlags.WidthFixed, S(120));
            ImGui.TableHeadersRow();

            foreach (var r in c.Retainers)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.Text(r.Name);
                ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Dim, $"{GameData.JobAbbr(r.Job)} {r.Level}");
                ImGui.TableNextColumn();
                if (!r.HasVenture) Pill("no venture", Warn);
                else if (r.VentureEndsAt <= now) Pill("ready", Good);
                else
                {
                    var left = TimeSpan.FromSeconds(r.VentureEndsAt - now);
                    Pill(left.TotalHours >= 1 ? $"{(int)left.TotalHours}h {left.Minutes}m" : $"{left.Minutes}m", Accent);
                }

                ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Gold, Gil(r.Gil));
                ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.Text($"{r.MarketItems}/20");
                ImGui.TableNextColumn();
                if (tracked.TryGetValue(r.Id, out var t))
                {
                    var (uc, _) = ListingStatus(t, mine);
                    if (uc > 0) Pill($"{uc} undercut", Bad); else Pill("all lowest", Good);
                }
                else if (r.MarketItems > 0) Pill("not checked", Dim);
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        ImGui.TextColored(Dim, "\"Not checked\" means you haven't opened that retainer's sell list with this plugin running yet.");
    }

    // ---------------- What to sell ----------------

    private void DrawSellScan()
    {
        PageHeader(FontAwesomeIcon.Coins, "What to sell", "Your items ranked by what they'd sell for right now.");
        var c = plugin.CurrentCharacter();
        if (c == null) { ImGui.Text("Log in to a character first."); return; }

        if (AccentButton(scanned ? "Scan again" : "Scan my inventory"))
        {
            var all = c.Locations.Values
                .Where(l => l.Name is "Bags" or "Saddlebag" || (includeRetainersInScan && l.Name.StartsWith("Retainer:")))
                .SelectMany(l => l.Items.Select(i => (Item: i, Where: l.Name)))
                .Where(x => !plugin.Config.SkipItems.Contains(x.Item.ItemId))
                .ToList();

            sellScan = new();
            sellExcluded = new();
            foreach (var (item, where) in all)
            {
                var (ok, reason) = MarketRules.Check(item.ItemId, item.Collectable, item.ConditionPercent);
                if (ok) sellScan.Add(new ScanRow(item.ItemId, item.Hq, item.Quantity, where));
                else sellExcluded.Add(new ExcludedRow(item.ItemId, item.Hq, item.Collectable, item.UsedPart, item.Quantity, where, reason));
            }

            categoryFilter = "All";
            scanned = true;
            plugin.Market.Request(plugin.HomeWorld, sellScan.Select(x => x.Id), listings: 10, entries: 10);
        }

        ImGui.SameLine();
        ImGui.Checkbox("Include retainer storage", ref includeRetainersInScan);

        if (!MarketRules.UniversalisListLoaded)
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Dim, "(checking with game data only, Universalis list not loaded yet)");
            MarketRules.EnsureUniversalisList();
        }

        if (!scanned)
        {
            ImGui.Spacing();
            ImGui.TextColored(Dim, "Scans your bags and saddlebag (and retainers you've opened), checks each item is allowed on the market board, and looks up prices.");
            return;
        }

        var mine = plugin.MyRetainerNames();
        var rows = sellScan.Select(x =>
        {
            var md = plugin.Market.Get(x.Id);
            var each = Cleanup.Estimate(md, x.Hq, mine);
            var category = GameData.Item(x.Id)?.SearchCategory ?? string.Empty;
            return (Row: x, Category: category, Each: each, Total: (long)(each ?? 0) * x.Qty, Velocity: md?.SaleVelocity ?? 0, Loading: md == null);
        }).OrderByDescending(r => r.Total).ToList();

        var loading = rows.Count(r => r.Loading);
        Cards(
            ("Sellable items", rows.Count.ToString(), Accent),
            ("Estimated total", Gil(rows.Sum(r => r.Total)), Gold),
            ("Fast sellers (5+/day)", rows.Count(r => r.Velocity >= 5).ToString(), Good),
            ("Can't be listed", sellExcluded.Count.ToString(), sellExcluded.Count > 0 ? Warn : Dim));
        if (loading > 0) ImGui.TextColored(Dim, $"Loading prices for {loading} item(s)...");

        // Category filter (e.g. Submersible Components, Furnishings)
        var categories = rows.Select(r => r.Category).Where(x => x.Length > 0).Distinct().OrderBy(x => x).ToList();
        ImGui.SetNextItemWidth(S(240));
        if (ImGui.BeginCombo("Market board category", categoryFilter))
        {
            foreach (var cat in new[] { "All" }.Concat(categories))
                if (ImGui.Selectable($"{cat}  ({(cat == "All" ? rows.Count : rows.Count(r => r.Category == cat))})", cat == categoryFilter))
                    categoryFilter = cat;
            ImGui.EndCombo();
        }

        var shown = rows.Where(r => categoryFilter == "All" || r.Category == categoryFilter).ToList();

        if (sellExcluded.Count > 0 &&
            ImGui.CollapsingHeader($"Can't be sold on the market board ({sellExcluded.Count})###excluded"))
        {
            ImGui.TextColored(Dim, "These were left out of the list above. Sell them to a vendor, use them, or keep them.");
            if (BeginTable("##excluded", 4, Math.Min(S(220), S(30) * (sellExcluded.Count + 1))))
            {
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 2.5f);
                ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, S(45));
                ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 1.4f);
                ImGui.TableSetupColumn("Why", ImGuiTableColumnFlags.WidthStretch, 2.5f);
                ImGui.TableHeadersRow();
                foreach (var x in sellExcluded.OrderBy(x => x.Reason).ThenBy(x => GameData.Name(x.Id)))
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ItemName(x.Id, x.Hq);
                    if (x.Collectable) { ImGui.SameLine(); Pill("collectable", Accent); }
                    if (x.UsedPart) { ImGui.SameLine(); Pill("used part", Bad); }
                    ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.Text(x.Qty.ToString());
                    ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Dim, x.Where);
                    ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Warn, x.Reason);
                }

                ImGui.EndTable();
            }

            ImGui.Spacing();
        }

        if (!BeginTable("##scan", 7, -1)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("Category", ImGuiTableColumnFlags.WidthStretch, 1.6f);
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, S(45));
        ImGui.TableSetupColumn("Each", ImGuiTableColumnFlags.WidthFixed, S(75));
        ImGui.TableSetupColumn("Total", ImGuiTableColumnFlags.WidthFixed, S(85));
        ImGui.TableSetupColumn("Sold/day", ImGuiTableColumnFlags.WidthFixed, S(65));
        ImGui.TableHeadersRow();
        foreach (var r in shown)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ItemName(r.Row.Id, r.Row.Hq);
            if (MarketRules.OnlyIfNeverEquipped(r.Row.Id))
            {
                ImGui.SameLine();
                Pill("only if never equipped", Warn);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Sub/airship parts can't be listed once they've been equipped, even after repairs.\nThis one is at 100% condition, so it's probably unused, but check if you're not sure.");
            }

            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Dim, r.Category);
            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Dim, r.Row.Where);
            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.Text(r.Row.Qty.ToString());
            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.Text(r.Each is { } e ? $"{e:N0}" : "-");
            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Gold, r.Total > 0 ? $"{r.Total:N0}" : "-");
            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding();
            ImGui.TextColored(r.Velocity >= 5 ? Good : r.Velocity >= 1 ? Dim : Warn, $"{r.Velocity:0.#}");
        }

        ImGui.EndTable();
    }

    // ---------------- Inventory ----------------

    private void DrawInventory()
    {
        PageHeader(FontAwesomeIcon.BoxOpen, "Inventory", "Everything on this character, its retainers and the FC chest.");
        var c = plugin.CurrentCharacter();
        if (c == null) { ImGui.Text("Log in to a character first."); return; }

        var locations = c.Locations.Values.OrderBy(l => l.Name.StartsWith("Retainer:")).ThenBy(l => l.Name).ToList();

        var missing = new List<string>();
        if (!c.Locations.ContainsKey("Saddlebag")) missing.Add("your saddlebag");
        if (!c.Locations.ContainsKey("FC Chest")) missing.Add("the FC chest");
        if (!c.Locations.Keys.Any(k => k.StartsWith("Retainer:"))) missing.Add("each retainer's inventory");
        if (missing.Count > 0)
        {
            Icon(FontAwesomeIcon.InfoCircle, Warn);
            ImGui.SameLine();
            ImGui.TextColored(Warn, $"Open {string.Join(", ", missing)} once to record them.");
        }

        ImGui.SetNextItemWidth(S(240));
        ImGui.InputTextWithHint("##search", "Search items...", ref search, 100);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(S(220));
        if (ImGui.BeginCombo("##loc", locationFilter))
        {
            foreach (var name in new[] { "All" }.Concat(locations.Select(l => l.Name)))
            {
                var updated = locations.FirstOrDefault(l => l.Name == name);
                if (ImGui.Selectable(updated == null ? name : $"{name}  ({Ago(updated.Updated)})", name == locationFilter))
                    locationFilter = name;
            }

            ImGui.EndCombo();
        }

        var rows = locations
            .Where(l => locationFilter == "All" || l.Name == locationFilter)
            .SelectMany(l => l.Items.Select(i => (Loc: l.Name, Item: i, Name: GameData.Name(i.ItemId))))
            .Where(x => search.Length == 0 || x.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x.Name)
            .ToList();

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Dim, $"{rows.Count} items · {rows.Sum(r => r.Item.Slots)} slots");

        if (!BeginTable("##inv", 4, -1)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, S(60));
        ImGui.TableSetupColumn("Stacks", ImGuiTableColumnFlags.WidthFixed, S(55));
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 1.8f);
        ImGui.TableHeadersRow();
        foreach (var r in rows)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ItemName(r.Item.ItemId, r.Item.Hq);
            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.Text(r.Item.Quantity.ToString("N0"));
            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Dim, r.Item.Slots.ToString());
            ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Dim, r.Loc);
        }

        ImGui.EndTable();
    }

    // ---------------- Cleanup ----------------

    private static readonly Dictionary<string, (FontAwesomeIcon Icon, Vector4 Color)> CategoryStyle = new()
    {
        [Cleanup.Valuable] = (FontAwesomeIcon.Gem, Gold),
        [Cleanup.VendorBetter] = (FontAwesomeIcon.Store, Good),
        [Cleanup.CombineStacks] = (FontAwesomeIcon.LayerGroup, Accent),
        [Cleanup.Scattered] = (FontAwesomeIcon.MapMarkerAlt, Accent),
        [Cleanup.DuplicateGear] = (FontAwesomeIcon.Clone, Warn),
        [Cleanup.OldGear] = (FontAwesomeIcon.History, Dim),
    };

    private void DrawCleanup()
    {
        PageHeader(FontAwesomeIcon.Broom, "Cleanup", "A to-do list for tidying up. You move, sell or discard things yourself.");
        var c = plugin.CurrentCharacter();
        if (c == null) { ImGui.Text("Log in to a character first."); return; }

        if (AccentButton(cleanupBuilt ? "Refresh suggestions" : "Find things to clean up"))
        {
            plugin.Market.Request(plugin.HomeWorld, Cleanup.MarketIds(c), listings: 10, entries: 10);
            cleanupBuilt = true;
        }

        if (ImGui.CollapsingHeader("Built-in game tools that move things for you"))
        {
            ImGui.Indent();
            ImGui.BulletText("Entrust Duplicates: a button in a retainer's inventory that moves everything that retainer already holds out of your bags.");
            ImGui.BulletText("/isort sorts your bags, armoury chest and retainers. Put this in a macro:");
            foreach (var line in SortMacro.Split('\n'))
                ImGui.TextColored(Accent, "    " + line);
            if (ImGui.Button("Copy macro")) ImGui.SetClipboardText(SortMacro);
            ImGui.Unindent();
        }

        if (!cleanupBuilt)
        {
            ImGui.Spacing();
            ImGui.TextColored(Dim, "Looks through everything recorded on the Inventory page.");
            return;
        }

        var cleanup = Cleanup.Build(plugin, c);
        var pending = Cleanup.MarketIds(c).Count(id => plugin.Market.IsLoading(id));
        if (pending > 0) ImGui.TextColored(Dim, $"Loading prices for {pending} item(s)...");

        Cards(Cleanup.Categories.Take(4)
            .Select(cat => (cat, cleanup.Count(x => x.Category == cat).ToString(), CategoryStyle[cat].Color))
            .ToArray());

        foreach (var cat in Cleanup.Categories)
        {
            var items = cleanup.Where(x => x.Category == cat).OrderByDescending(x => x.SortValue).ToList();
            var color = CategoryStyle[cat].Color;

            ImGui.Spacing();
            var open = ImGui.CollapsingHeader($"{cat}###cat{cat}");
            ImGui.SameLine(ImGui.GetContentRegionAvail().X - S(60));
            Pill(items.Count.ToString(), items.Count > 0 ? color : Dim);
            if (!open) continue;

            if (cat == Cleanup.OldGear && plugin.Config.OldGearItemLevel == 0)
            {
                ImGui.TextColored(Dim, "Set an item level in Settings to list gear below it.");
                continue;
            }

            if (items.Count == 0) { ImGui.TextColored(Dim, "Nothing here."); continue; }

            if (!BeginTable($"##c{cat}", 2)) continue;
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 1.2f);
            ImGui.TableSetupColumn("Details", ImGuiTableColumnFlags.WidthStretch, 2.5f);
            foreach (var x in items)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ItemName(x.ItemId, x.Hq);
                ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Dim, x.Detail);
            }

            ImGui.EndTable();
        }
    }

    // ---------------- Sales ----------------

    private void DrawSales()
    {
        PageHeader(FontAwesomeIcon.ChartLine, "Sales", "Retainer sales recorded from chat while the plugin is running (English client).");
        var sales = plugin.Config.Sales;
        var now = DateTime.Now;
        long Sum(TimeSpan span) => sales.Where(s => now - s.Time <= span).Sum(s => s.Gil);

        Cards(
            ("Today", Gil(sales.Where(s => s.Time.Date == now.Date).Sum(s => s.Gil)), Good),
            ("Last 7 days", Gil(Sum(TimeSpan.FromDays(7))), Gold),
            ("Last 30 days", Gil(Sum(TimeSpan.FromDays(30))), Gold),
            ("All time", $"{Gil(sales.Sum(s => s.Gil))} · {sales.Count}", Accent));

        if (sales.Count == 0)
        {
            ImGui.TextColored(Dim, "No sales recorded yet.");
            return;
        }

        // 14-day bar chart
        Section("Last 14 days");
        var days = Enumerable.Range(0, 14).Select(i => now.Date.AddDays(i - 13)).ToList();
        var totals = days.Select(d => (float)sales.Where(s => s.Time.Date == d).Sum(s => s.Gil)).ToArray();
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, Accent);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, CardBg);
        ImGui.PlotHistogram("##days", totals, 0, $"best day {Gil((long)totals.Max())}", 0, totals.Max() * 1.1f + 1, new Vector2(-1, S(90)));
        ImGui.PopStyleColor(2);

        Section("Best sellers (30 days)");
        foreach (var g in sales.Where(s => now - s.Time <= TimeSpan.FromDays(30))
                     .GroupBy(s => (s.ItemId, s.Hq, s.ItemName))
                     .Select(g => (g.Key.ItemId, g.Key.Hq, g.Key.ItemName, Count: g.Count(), Gil: g.Sum(s => s.Gil)))
                     .OrderByDescending(g => g.Gil).Take(8))
        {
            if (g.ItemId != 0) ItemName(g.ItemId, g.Hq); else ImGui.Text(g.ItemName);
            ImGui.SameLine(ImGui.GetContentRegionAvail().X - S(170));
            ImGui.TextColored(Gold, $"{g.Gil:N0} gil");
            ImGui.SameLine();
            ImGui.TextColored(Dim, $"· {g.Count} sold");
        }

        Section("All sales");
        if (BeginTable("##sales", 3, S(240)))
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("When", ImGuiTableColumnFlags.WidthFixed, S(130));
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Gil (after fees)", ImGuiTableColumnFlags.WidthFixed, S(110));
            ImGui.TableHeadersRow();
            foreach (var s in Enumerable.Reverse(sales))
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Dim, s.Time.ToString("g"));
                ImGui.TableNextColumn(); if (s.ItemId != 0) ItemName(s.ItemId, s.Hq); else ImGui.Text(s.ItemName);
                ImGui.TableNextColumn(); ImGui.AlignTextToFramePadding(); ImGui.TextColored(Gold, $"{s.Gil:N0}");
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        if (!confirmClearSales)
        {
            if (ImGui.Button("Clear sales history")) confirmClearSales = true;
        }
        else
        {
            ImGui.TextColored(Warn, "Delete all recorded sales? This can't be undone.");
            ImGui.SameLine();
            if (ImGui.Button("Yes, delete")) { sales.Clear(); plugin.MarkDirty(); confirmClearSales = false; }
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) confirmClearSales = false;
        }
    }

    // ---------------- Settings ----------------

    private void DrawSettings()
    {
        PageHeader(FontAwesomeIcon.Cog, "Settings", "How prices are suggested and what the plugin tells you about.");
        var cfg = plugin.Config;
        var changed = false;

        Section("Pricing");
        var mode = (int)cfg.UndercutMode;
        changed |= ImGui.RadioButton("Undercut by gil", ref mode, 0);
        ImGui.SameLine(); changed |= ImGui.RadioButton("Undercut by percent", ref mode, 1);
        ImGui.SameLine(); changed |= ImGui.RadioButton("Match the lowest", ref mode, 2);
        cfg.UndercutMode = (UndercutMode)mode;

        ImGui.SetNextItemWidth(S(150));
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

        Section("Price helper popup");
        var b = cfg.ShowSellAssist;
        if (ImGui.Checkbox("Show the popup when setting a price", ref b)) { cfg.ShowSellAssist = b; changed = true; }
        b = cfg.CopyPriceToClipboard;
        if (ImGui.Checkbox("Also copy the price when filling it in", ref b)) { cfg.CopyPriceToClipboard = b; changed = true; }

        Section("Undercut alerts");
        b = cfg.AlertsEnabled;
        if (ImGui.Checkbox("Tell me in chat when my listings are undercut", ref b)) { cfg.AlertsEnabled = b; changed = true; }
        ImGui.SetNextItemWidth(S(150));
        var interval = cfg.AlertIntervalMinutes;
        if (ImGui.InputInt("Check every (minutes, min 5)", ref interval)) { cfg.AlertIntervalMinutes = Math.Max(5, interval); changed = true; }

        Section("Cleanup");
        ImGui.SetNextItemWidth(S(150));
        var ilvl = cfg.OldGearItemLevel;
        if (ImGui.InputInt("List gear below this item level (0 = off)", ref ilvl)) { cfg.OldGearItemLevel = Math.Max(0, ilvl); changed = true; }
        ImGui.SetNextItemWidth(S(150));
        var valuable = cfg.ValuableThreshold;
        if (ImGui.InputInt("\"Valuable\" means worth at least (gil)", ref valuable, 1000, 10000)) { cfg.ValuableThreshold = Math.Max(0, valuable); changed = true; }

        Section("Minimum prices");
        ImGui.TextColored(Dim, "Suggestions never go below these. You can also set them from the price popup.");
        ImGui.SetNextItemWidth(S(240));
        ImGui.InputTextWithHint("##minitem", "Exact item name", ref newMinItem, 100);
        ImGui.SameLine(); ImGui.SetNextItemWidth(S(120));
        ImGui.InputInt("##minprice", ref newMinPrice, 0);
        ImGui.SameLine();
        if (AccentButton("Add"))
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
            if (IconButton(FontAwesomeIcon.Times, $"rmmin{id}", "Remove")) removeMin = id;
            ImGui.SameLine();
            ItemName(id, false);
            ImGui.SameLine();
            ImGui.TextColored(Gold, $"{price:N0} gil");
        }

        if (removeMin is { } rm) { cfg.MinPrices.Remove(rm); changed = true; }

        Section("Skipped items");
        ImGui.TextColored(Dim, "No alerts or suggestions for these. Add items from the price popup.");
        uint? removeSkip = null;
        foreach (var id in cfg.SkipItems)
        {
            if (IconButton(FontAwesomeIcon.Times, $"rmskip{id}", "Remove")) removeSkip = id;
            ImGui.SameLine();
            ItemName(id, false);
        }

        if (removeSkip is { } rs) { cfg.SkipItems.Remove(rs); changed = true; }

        if (changed) plugin.MarkDirty();
    }
}
