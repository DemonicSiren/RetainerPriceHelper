using System;
using System.Collections.Generic;
using System.Linq;

namespace RetainerPriceHelper;

public sealed record CleanupSuggestion(string Category, uint ItemId, bool Hq, string Detail, long SortValue);

/// <summary>Builds a to-do list of inventory cleanup ideas. It only suggests; the player moves/sells/discards things themselves.</summary>
public static class Cleanup
{
    public const string CombineStacks = "Combine stacks";
    public const string Scattered = "Same item in several places";
    public const string DuplicateGear = "Duplicate gear";
    public const string OldGear = "Old gear";
    public const string VendorBetter = "Worth more at a vendor";
    public const string Valuable = "Valuable items sitting in storage";

    public static readonly string[] Categories = { Valuable, VendorBetter, CombineStacks, Scattered, DuplicateGear, OldGear };

    private static bool IsGearSlot(string location) => location is "Equipped" or "Armoury Chest";

    /// <summary>Item ids that need market prices for the cleanup list.</summary>
    public static IEnumerable<uint> MarketIds(CharacterData c) =>
        c.Locations.Values.SelectMany(l => l.Items)
            .Where(MarketRules.CanSell)
            .Select(i => i.ItemId).Distinct();

    public static int? Estimate(MarketData? md, bool hq, ICollection<string> mine) =>
        md == null ? null : Pricing.LowestCompetitor(md, hq, mine) ?? Pricing.RecentAverage(md, hq);

    public static List<CleanupSuggestion> Build(Plugin plugin, CharacterData c)
    {
        var cfg = plugin.Config;
        var mine = plugin.MyRetainerNames();
        var result = new List<CleanupSuggestion>();

        var all = c.Locations.Values
            .SelectMany(loc => loc.Items.Select(i => (Location: loc.Name, Item: i)))
            .ToList();

        foreach (var group in all.GroupBy(x => (x.Item.ItemId, x.Item.Hq)))
        {
            var info = GameData.Item(group.Key.ItemId);
            if (info == null) continue;
            var (id, hq) = group.Key;
            var total = group.Sum(x => x.Item.Quantity);
            var places = group.Select(x => x.Location).Distinct().ToList();

            // Stacks within one place that could be merged.
            if (info.StackSize > 1)
            {
                foreach (var x in group)
                {
                    var needed = (int)Math.Ceiling(x.Item.Quantity / (double)info.StackSize);
                    if (x.Item.Slots > needed)
                        result.Add(new(CombineStacks, id, hq,
                            $"{x.Location}: {x.Item.Slots} stacks could be {needed} (saves {x.Item.Slots - needed} slot(s))",
                            x.Item.Slots - needed));
                }

                if (places.Count > 1)
                    result.Add(new(Scattered, id, hq,
                        $"{total:N0} total across {string.Join(", ", places)}. Gather them in one place.",
                        places.Count));
            }

            if (info.IsGear)
            {
                var count = group.Sum(x => x.Item.Slots);
                if (count > 1)
                    result.Add(new(DuplicateGear, id, hq,
                        $"{count} copies: {string.Join(", ", group.Select(x => x.Item.Slots > 1 ? $"{x.Location} x{x.Item.Slots}" : x.Location))}",
                        count));

                if (cfg.OldGearItemLevel > 0 && info.ItemLevel > 0 && info.ItemLevel < cfg.OldGearItemLevel)
                    foreach (var loc in places.Where(p => p != "Equipped"))
                        result.Add(new(OldGear, id, hq, $"Item level {info.ItemLevel} in {loc}", cfg.OldGearItemLevel - info.ItemLevel));
            }

            var sellable = group.Where(x => MarketRules.CanSell(x.Item)).ToList();
            if (sellable.Count > 0)
            {
                var sellTotal = sellable.Sum(x => x.Item.Quantity);
                var sellPlaces = sellable.Select(x => x.Location).Distinct();
                var each = Estimate(plugin.Market.Get(id), hq, mine);
                if (each is { } price)
                {
                    if (info.VendorPrice > 0 && info.VendorPrice >= price)
                        result.Add(new(VendorBetter, id, hq,
                            $"Vendor pays {info.VendorPrice:N0} each, market about {price:N0}. You have {sellTotal:N0} in {string.Join(", ", sellPlaces)}.",
                            (long)info.VendorPrice * sellTotal));

                    foreach (var x in sellable.Where(x => !IsGearSlot(x.Location)))
                    {
                        var value = (long)price * x.Item.Quantity;
                        if (value >= cfg.ValuableThreshold)
                            result.Add(new(Valuable, id, hq,
                                $"{x.Item.Quantity:N0} in {x.Location}, worth about {value:N0} gil on the market",
                                value));
                    }
                }
            }
        }

        return result;
    }
}
