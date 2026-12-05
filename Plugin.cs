using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using RetainerPriceHelper.Windows;

namespace RetainerPriceHelper;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;

    private const string Command = "/rph";

    public static Plugin Instance { get; private set; } = null!;

    public Configuration Config { get; }
    public UniversalisClient Market { get; } = new();
    public string HomeWorld { get; private set; } = string.Empty;
    public ulong ContentId { get; private set; }

    private readonly WindowSystem windows = new("RetainerPriceHelper");
    private readonly MainWindow mainWindow;
    private readonly SellAssistWindow sellAssist;

    private DateTime nextTick = DateTime.MinValue;
    private DateTime nextBagScan = DateTime.MinValue;
    private DateTime nextAlertCheck = DateTime.MinValue;
    private DateTime nextSave = DateTime.MinValue;
    private bool dirty;
    private bool alertPending;

    private static readonly Regex SoldRegex = new(@"put up for sale.*has sold for ([\d,\.\s ]+) gil", RegexOptions.IgnoreCase);

    public Plugin()
    {
        Instance = this;
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        MarketRules.EnsureUniversalisList();

        mainWindow = new MainWindow(this);
        sellAssist = new SellAssistWindow(this);
        windows.AddWindow(mainWindow);
        windows.AddWindow(sellAssist);

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Retainer Price Helper. \"/rph check\" checks your listings for undercuts now.",
        });

        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += () => mainWindow.IsOpen = true;
        PluginInterface.UiBuilder.OpenConfigUi += () => { mainWindow.IsOpen = true; mainWindow.SelectSettings(); };
        Framework.Update += OnUpdate;
        ChatGui.ChatMessage += OnChat;
    }

    public void Dispose()
    {
        ChatGui.ChatMessage -= OnChat;
        Framework.Update -= OnUpdate;
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        CommandManager.RemoveHandler(Command);
        windows.RemoveAllWindows();
        Config.Save();
        Market.Dispose();
    }

    public void MarkDirty() => dirty = true;

    /// <summary>Names of this character's retainers, so their own listings aren't counted as competition.</summary>
    public HashSet<string> MyRetainerNames() =>
        Config.Retainers.Values.Select(r => r.Name).Where(n => n.Length > 0).ToHashSet();

    public IEnumerable<TrackedRetainer> MyRetainers() =>
        Config.Retainers.Values.Where(r => r.OwnerContentId == ContentId).OrderBy(r => r.Name);

    public CharacterData? CurrentCharacter() =>
        Config.Characters.TryGetValue(ContentId, out var c) ? c : null;

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("check", StringComparison.OrdinalIgnoreCase))
        {
            CheckUndercutsNow();
            return;
        }

        mainWindow.Toggle();
    }

    private void OnUpdate(IFramework framework)
    {
        var now = DateTime.Now;

        if (dirty && now >= nextSave)
        {
            Config.Save();
            dirty = false;
            nextSave = now.AddSeconds(30);
        }

        if (!ClientState.IsLoggedIn)
        {
            sellAssist.IsOpen = false;
            return;
        }

        // Cheap check every frame so the helper appears as soon as the price window opens.
        sellAssist.IsOpen = Config.ShowSellAssist && GameReader.IsAddonVisible("RetainerSell");

        if (now < nextTick) return;
        nextTick = now.AddSeconds(1);

        UpdateCharacter();
        if (ContentId == 0) return;

        if (now >= nextBagScan)
        {
            nextBagScan = now.AddSeconds(5);
            Capture("Bags", GameReader.Bags);
            Capture("Equipped", GameReader.Equipped);
            Capture("Armoury Chest", GameReader.Armoury);
        }

        if (GameReader.IsAddonVisible("InventoryBuddy") || GameReader.IsAddonVisible("InventoryBuddy2"))
            Capture("Saddlebag", GameReader.Saddlebag);

        if (GameReader.IsAddonVisible("FreeCompanyChest"))
            Capture("FC Chest", GameReader.FcChest);

        var retainer = GameReader.ActiveRetainer();
        if (retainer != null &&
            (GameReader.IsAddonVisible("InventoryRetainer") || GameReader.IsAddonVisible("InventoryRetainerLarge")))
        {
            Capture($"Retainer: {retainer.Value.Name}", GameReader.RetainerPages);
        }

        if (retainer != null && GameReader.IsAddonVisible("RetainerSellList"))
            CaptureListings();

        if (alertPending)
            TryPrintAlerts();

        if (Config.AlertsEnabled && now >= nextAlertCheck)
        {
            nextAlertCheck = now.AddMinutes(Math.Max(5, Config.AlertIntervalMinutes));
            StartUndercutCheck(force: true);
        }
    }

    private void UpdateCharacter()
    {
        var player = ObjectTable.LocalPlayer;
        if (player == null) return;

        ContentId = PlayerState.ContentId;
        HomeWorld = player.HomeWorld.Value.Name.ExtractText();

        if (!Config.Characters.TryGetValue(ContentId, out var c))
        {
            c = new CharacterData();
            Config.Characters[ContentId] = c;
            MarkDirty();
        }

        c.Name = player.Name.TextValue;
        c.World = HomeWorld;
    }

    private void Capture(string location, FFXIVClientStructs.FFXIV.Client.Game.InventoryType[] types)
    {
        var items = GameReader.ReadContainers(types);
        if (items == null) return;
        var c = CurrentCharacter();
        if (c == null) return;

        if (c.Locations.TryGetValue(location, out var existing) && SameItems(existing.Items, items))
        {
            existing.Updated = DateTime.Now;
            return;
        }

        c.Locations[location] = new InventoryLocation { Name = location, Updated = DateTime.Now, Items = items };
        MarkDirty();
    }

    private static bool SameItems(List<StoredItem> a, List<StoredItem> b) =>
        a.Count == b.Count &&
        a.OrderBy(i => i.ItemId).ThenBy(i => i.Hq).ThenBy(i => i.Collectable).ThenBy(i => i.ConditionPercent)
         .Zip(b.OrderBy(i => i.ItemId).ThenBy(i => i.Hq).ThenBy(i => i.Collectable).ThenBy(i => i.ConditionPercent))
         .All(p => p.First.ItemId == p.Second.ItemId && p.First.Hq == p.Second.Hq && p.First.Collectable == p.Second.Collectable &&
                   p.First.ConditionPercent == p.Second.ConditionPercent &&
                   p.First.Quantity == p.Second.Quantity && p.First.Slots == p.Second.Slots);

    private void CaptureListings()
    {
        var tr = GameReader.ReadActiveRetainerListings();
        if (tr == null) return;
        tr.OwnerContentId = ContentId;

        var changed = !Config.Retainers.TryGetValue(tr.RetainerId, out var old) ||
                      old.Listings.Count != tr.Listings.Count ||
                      old.Listings.Zip(tr.Listings).Any(p => p.First.ItemId != p.Second.ItemId || p.First.Price != p.Second.Price || p.First.Quantity != p.Second.Quantity);

        Config.Retainers[tr.RetainerId] = tr;
        if (changed)
        {
            MarkDirty();
            Market.Request(HomeWorld, tr.Listings.Select(l => l.ItemId));
        }
    }

    // ---------- Undercut alerts ----------

    public void CheckUndercutsNow()
    {
        StartUndercutCheck(force: true);
        ChatGui.Print("[Price Helper] Checking your listings against current market prices...");
    }

    private void StartUndercutCheck(bool force)
    {
        var ids = MyRetainers().SelectMany(r => r.Listings).Select(l => l.ItemId).Distinct().ToList();
        if (ids.Count == 0 || string.IsNullOrEmpty(HomeWorld)) return;
        Market.Request(HomeWorld, ids, force: force);
        alertPending = true;
    }

    private void TryPrintAlerts()
    {
        var listings = MyRetainers().SelectMany(r => r.Listings.Select(l => (Retainer: r, Listing: l))).ToList();
        if (listings.Any(x => Market.IsLoading(x.Listing.ItemId))) return; // wait for data
        alertPending = false;

        var mine = MyRetainerNames();
        var undercut = new List<string>();
        foreach (var (r, l) in listings)
        {
            if (Config.SkipItems.Contains(l.ItemId)) continue;
            var md = Market.Get(l.ItemId);
            if (md == null) continue;
            var lowest = Pricing.LowestCompetitor(md, l.Hq, mine);
            if (lowest is { } low && low < l.Price)
                undercut.Add($"{GameData.Name(l.ItemId)}{(l.Hq ? " (HQ)" : "")} on {r.Name}: yours {l.Price:N0}, lowest {low:N0}");
        }

        if (undercut.Count == 0) return;
        ChatGui.Print($"[Price Helper] {undercut.Count} of your listings have been undercut:");
        foreach (var line in undercut.Take(10))
            ChatGui.Print($"  {line}");
        if (undercut.Count > 10)
            ChatGui.Print($"  ...and {undercut.Count - 10} more. Type {Command} to see them all.");
    }

    // ---------- Sales tracking ----------

    private void OnChat(IHandleableChatMessage chat)
    {
        try
        {
            var message = chat.Message;
            var text = message.TextValue;
            if (!text.Contains("put up for sale", StringComparison.OrdinalIgnoreCase)) return;
            var m = SoldRegex.Match(text);
            if (!m.Success) return;

            var digits = new string(m.Groups[1].Value.Where(char.IsDigit).ToArray());
            if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var gil)) return;

            var item = message.Payloads.OfType<ItemPayload>().FirstOrDefault();
            var id = item?.ItemId ?? 0;
            Config.Sales.Add(new SaleRecord
            {
                Time = DateTime.Now,
                ItemId = id,
                Hq = item?.IsHQ ?? false,
                ItemName = id != 0 ? GameData.Name(id) : "Unknown item",
                Gil = gil,
            });

            if (Config.Sales.Count > 5000)
                Config.Sales.RemoveRange(0, Config.Sales.Count - 5000);
            MarkDirty();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to read sale message");
        }
    }
}
