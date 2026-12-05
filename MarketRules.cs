using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace RetainerPriceHelper;

/// <summary>
/// Decides whether an item can actually be listed on the market board.
/// Uses the game's own item data, plus Universalis's list of marketable items as a second check.
/// </summary>
public static class MarketRules
{
    private static HashSet<uint>? universalisMarketable;
    private static bool loading;
    private static DateTime nextAttempt = DateTime.MinValue;

    public static bool UniversalisListLoaded => universalisMarketable != null;

    /// <summary>Downloads Universalis's list of marketable item ids once per session (retries at most every 5 minutes).</summary>
    public static void EnsureUniversalisList()
    {
        if (universalisMarketable != null || loading || DateTime.Now < nextAttempt) return;
        loading = true;
        nextAttempt = DateTime.Now.AddMinutes(5);
        _ = Task.Run(async () =>
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("RetainerPriceHelper/1.2");
                var json = await http.GetStringAsync("https://universalis.app/api/v2/marketable").ConfigureAwait(false);
                var ids = JsonSerializer.Deserialize<uint[]>(json);
                if (ids is { Length: > 0 }) universalisMarketable = new HashSet<uint>(ids);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Couldn't load Universalis marketable list; using game data only");
            }
            finally
            {
                loading = false;
            }
        });
    }

    /// <summary>Returns whether the item can be listed and, if not, a plain-language reason.</summary>
    public static (bool CanSell, string Reason) Check(uint itemId, bool collectable, int conditionPercent = 100)
    {
        var info = GameData.Item(itemId);
        if (info == null) return (false, "Unknown item");
        if (info.Untradable) return (false, "Untradable (can't be sold or traded to players)");
        if (!info.Marketable) return (false, "Not allowed on the market board");
        if (collectable) return (false, "Collectable version can't be listed");
        if (info.IsVehiclePart && conditionPercent < 100)
            return (false, $"Used part ({conditionPercent}% condition). Sub/airship parts can't be listed once they've been equipped.");
        if (universalisMarketable != null && !universalisMarketable.Contains(itemId))
            return (false, "Not on the market board's list of sellable items");
        return (true, string.Empty);
    }

    public static bool CanSell(uint itemId, bool collectable = false, int conditionPercent = 100) =>
        Check(itemId, collectable, conditionPercent).CanSell;

    /// <summary>
    /// A sub/airship part at 100% condition looks new, but if it was ever equipped and then repaired
    /// the game still won't list it. There's no marker for that in the item data, so we warn instead.
    /// </summary>
    public static bool OnlyIfNeverEquipped(uint itemId) => GameData.Item(itemId)?.IsVehiclePart == true;

    public static bool CanSell(StoredItem item) => CanSell(item.ItemId, item.Collectable, item.ConditionPercent);
}
