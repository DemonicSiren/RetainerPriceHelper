using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace RetainerPriceHelper;

/// <summary>
/// Read-only access to game memory (inventories, retainer listings, open windows),
/// plus one UI helper that types a price into the sell window's price box.
/// Nothing here sends anything to the game server.
/// </summary>
public static unsafe class GameReader
{
    private const char HqGlyph = '';
    private const int MaxCondition = 30000;

    private static InventoryType[] Types(params string[] names) =>
        names.Select(n => Enum.TryParse<InventoryType>(n, out var t) ? (InventoryType?)t : null)
             .Where(t => t.HasValue)
             .Select(t => t!.Value)
             .ToArray();

    public static readonly InventoryType[] Bags = Types("Inventory1", "Inventory2", "Inventory3", "Inventory4");
    public static readonly InventoryType[] Equipped = Types("EquippedItems");
    public static readonly InventoryType[] Armoury = Types(
        "ArmoryMainHand", "ArmoryOffHand", "ArmoryHead", "ArmoryBody", "ArmoryHands", "ArmoryWaist",
        "ArmoryLegs", "ArmoryFeets", "ArmoryEar", "ArmoryNeck", "ArmoryWrist", "ArmoryRings", "ArmorySoulCrystal");
    public static readonly InventoryType[] Saddlebag = Types("SaddleBag1", "SaddleBag2", "PremiumSaddleBag1", "PremiumSaddleBag2");
    public static readonly InventoryType[] FcChest = Types(
        "FreeCompanyPage1", "FreeCompanyPage2", "FreeCompanyPage3", "FreeCompanyPage4", "FreeCompanyPage5");
    public static readonly InventoryType[] RetainerPages = Types(
        "RetainerPage1", "RetainerPage2", "RetainerPage3", "RetainerPage4", "RetainerPage5", "RetainerPage6", "RetainerPage7");

    public static bool IsAddonVisible(string name)
    {
        var a = Plugin.GameGui.GetAddonByName(name);
        return !a.IsNull && a.IsVisible;
    }

    /// <summary>Reads and merges the given containers. Returns null if none of them are loaded yet.</summary>
    public static List<StoredItem>? ReadContainers(InventoryType[] types)
    {
        var im = InventoryManager.Instance();
        if (im == null) return null;

        var map = new Dictionary<(uint, bool, bool, bool), StoredItem>();
        var anyLoaded = false;
        foreach (var type in types)
        {
            var c = im->GetInventoryContainer(type);
            if (c == null || !c->IsLoaded) continue;
            anyLoaded = true;
            for (var i = 0; i < c->Size; i++)
            {
                var slot = c->GetInventorySlot(i);
                if (slot == null || slot->ItemId == 0) continue;
                var hq = slot->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality);
                var collectable = slot->Flags.HasFlag(InventoryItem.ItemFlags.Collectable);
                // Condition is 0-30000 for items with durability (gear, submarine/airship parts); 0 for everything else.
                int condition = slot->Condition;
                var pct = condition > 0 && condition < MaxCondition ? Math.Max(1, condition * 100 / MaxCondition) : 100;
                var damaged = pct < 100;
                var key = (slot->ItemId, hq, collectable, damaged);
                if (map.TryGetValue(key, out var existing))
                {
                    existing.Quantity += slot->Quantity;
                    existing.Slots++;
                    existing.ConditionPercent = Math.Min(existing.ConditionPercent, pct);
                }
                else
                {
                    map[key] = new StoredItem
                    {
                        ItemId = slot->ItemId, Hq = hq, Collectable = collectable, ConditionPercent = pct,
                        Quantity = slot->Quantity, Slots = 1,
                    };
                }
            }
        }

        return anyLoaded ? map.Values.ToList() : null;
    }

    public static (ulong Id, string Name)? ActiveRetainer()
    {
        var rm = RetainerManager.Instance();
        if (rm == null) return null;
        var r = rm->GetActiveRetainer();
        if (r == null || r->RetainerId == 0) return null;
        return (r->RetainerId, r->NameString);
    }

    /// <summary>Reads the active retainer's market listings (only valid while its sell list is open).</summary>
    public static TrackedRetainer? ReadActiveRetainerListings()
    {
        var active = ActiveRetainer();
        if (active == null) return null;

        var im = InventoryManager.Instance();
        if (im == null) return null;
        var c = im->GetInventoryContainer(InventoryType.RetainerMarket);
        if (c == null || !c->IsLoaded) return null;

        var tr = new TrackedRetainer { RetainerId = active.Value.Id, Name = active.Value.Name, LastSeen = DateTime.Now };
        for (var i = 0; i < c->Size; i++)
        {
            var slot = c->GetInventorySlot(i);
            if (slot == null || slot->ItemId == 0) continue;
            tr.Listings.Add(new TrackedListing
            {
                ItemId = slot->ItemId,
                Hq = slot->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality),
                Quantity = slot->Quantity,
                Price = (int)im->GetRetainerMarketPrice((short)i),
            });
        }

        return tr;
    }

    /// <summary>Works out which item the open "set price" window (RetainerSell) is for, from its text.</summary>
    public static (uint ItemId, bool Hq)? DetectSellItem()
    {
        var ptr = Plugin.GameGui.GetAddonByName("RetainerSell");
        if (ptr.IsNull || !ptr.IsVisible) return null;
        var addon = (AtkUnitBase*)ptr.Address;

        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || node->Type != NodeType.Text) continue;
            var text = SeString.Parse(((AtkTextNode*)node)->NodeText.AsSpan()).TextValue;
            if (string.IsNullOrWhiteSpace(text)) continue;

            var hq = text.Contains(HqGlyph);
            var name = text.Replace(HqGlyph.ToString(), string.Empty).Trim();
            var id = GameData.FindByName(name);
            if (id != null) return (id.Value, hq);
        }

        return null;
    }

    /// <summary>
    /// Types a price into the sell window's price box. It does not press Confirm:
    /// the player checks it and confirms themselves.
    /// </summary>
    public static bool FillPrice(int price)
    {
        var ptr = Plugin.GameGui.GetAddonByName("RetainerSell");
        if (ptr.IsNull || !ptr.IsVisible) return false;
        var addon = (AtkUnitBase*)ptr.Address;

        // The window has two number boxes (quantity and price); the price box is the one with the larger maximum.
        AtkComponentNumericInput* best = null;
        var bestMax = -1;
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || (int)node->Type < 1000) continue;
            var comp = ((AtkComponentNode*)node)->Component;
            if (comp == null) continue;
            var info = (AtkUldComponentInfo*)comp->UldManager.Objects;
            if (info == null || info->ComponentType != ComponentType.NumericInput) continue;
            var num = (AtkComponentNumericInput*)comp;
            if (num->Data.Max > bestMax)
            {
                best = num;
                bestMax = num->Data.Max;
            }
        }

        if (best == null) return false;
        best->SetValue(price);
        return true;
    }
}
