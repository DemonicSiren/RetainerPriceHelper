using System;
using System.Collections.Generic;
using System.Linq;

namespace RetainerPriceHelper;

public readonly record struct PriceSuggestion(int Price, int? LowestCompetitor, bool HitMinimum, string Basis);

public static class Pricing
{
    /// <summary>Cheapest listing that isn't one of your retainers. HQ items only compare against HQ listings.</summary>
    public static int? LowestCompetitor(MarketData md, bool hq, ICollection<string> myRetainers) =>
        md.Listings
            .Where(l => l.Price > 0 && !myRetainers.Contains(l.Retainer) && (!hq || l.Hq))
            .Select(l => (int?)l.Price)
            .Min();

    public static int? RecentAverage(MarketData md, bool hq)
    {
        var sales = md.History.Where(s => s.Price > 0 && (!hq || s.Hq)).ToList();
        if (sales.Count == 0) return null;
        return (int)Math.Round(sales.Average(s => s.Price));
    }

    public static PriceSuggestion? Suggest(Configuration cfg, uint itemId, bool hq, MarketData? md, ICollection<string> myRetainers)
    {
        if (md == null) return null;

        int? price;
        string basis;
        var lowest = LowestCompetitor(md, hq, myRetainers);
        if (lowest is { } low)
        {
            price = cfg.UndercutMode switch
            {
                UndercutMode.Match => low,
                UndercutMode.Percent => (int)Math.Floor(low * (1 - cfg.UndercutPercent / 100.0)),
                _ => low - cfg.UndercutGil,
            };
            basis = "under lowest listing";
        }
        else
        {
            price = RecentAverage(md, hq);
            basis = "recent sale average (no other listings)";
        }

        if (price == null) return null;

        var hitMin = false;
        if (cfg.MinPrices.TryGetValue(itemId, out var min) && min > 0 && price < min)
        {
            price = min;
            hitMin = true;
        }

        return new PriceSuggestion(Math.Max(1, price.Value), lowest, hitMin, basis);
    }
}
