using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace RetainerPriceHelper;

public sealed record Listing(int Price, int Quantity, bool Hq, string Retainer);

public sealed record Sale(int Price, int Quantity, bool Hq, long Timestamp);

public sealed class MarketData
{
    public uint ItemId { get; init; }
    public DateTime Fetched { get; init; }
    public List<Listing> Listings { get; init; } = new();
    public List<Sale> History { get; init; } = new();
    public double SaleVelocity { get; init; }
}

/// <summary>Read-only price lookups from the public Universalis API (https://universalis.app).</summary>
public sealed class UniversalisClient : IDisposable
{
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly ConcurrentDictionary<uint, MarketData> cache = new();
    private readonly ConcurrentDictionary<uint, byte> inFlight = new();

    public static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(5);

    public UniversalisClient()
    {
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RetainerPriceHelper/1.0");
    }

    public MarketData? Get(uint itemId) => cache.TryGetValue(itemId, out var md) ? md : null;

    public bool IsLoading(uint itemId) => inFlight.ContainsKey(itemId);

    /// <summary>Starts a background fetch for any ids that are not cached and fresh.</summary>
    public void Request(string world, IEnumerable<uint> itemIds, int listings = 20, int entries = 10, bool force = false)
    {
        if (string.IsNullOrEmpty(world)) return;
        var ids = itemIds.Distinct()
            .Where(id => force || !cache.TryGetValue(id, out var md) || DateTime.UtcNow - md.Fetched > FreshFor)
            .Where(id => inFlight.TryAdd(id, 0))
            .ToList();
        if (ids.Count == 0) return;
        _ = FetchAsync(world, ids, listings, entries);
    }

    public async Task FetchAsync(string world, IReadOnlyList<uint> ids, int listings, int entries)
    {
        try
        {
            foreach (var chunk in ids.Chunk(100))
            {
                var url = $"https://universalis.app/api/v2/{Uri.EscapeDataString(world)}/{string.Join(',', chunk)}?listings={listings}&entries={entries}";
                using var resp = await http.GetAsync(url).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    Plugin.Log.Warning($"Universalis returned {(int)resp.StatusCode} for {chunk.Length} item(s)");
                    continue;
                }

                await using var stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
                var root = doc.RootElement;

                if (chunk.Length == 1)
                {
                    cache[chunk[0]] = Parse(chunk[0], root);
                }
                else if (root.TryGetProperty("items", out var items))
                {
                    foreach (var prop in items.EnumerateObject())
                        if (uint.TryParse(prop.Name, out var id))
                            cache[id] = Parse(id, prop.Value);
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Universalis request failed");
        }
        finally
        {
            foreach (var id in ids) inFlight.TryRemove(id, out _);
        }
    }

    private static MarketData Parse(uint id, JsonElement e)
    {
        var listings = new List<Listing>();
        if (e.TryGetProperty("listings", out var ls) && ls.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in ls.EnumerateArray())
            {
                listings.Add(new Listing(
                    GetInt(l, "pricePerUnit"),
                    GetInt(l, "quantity"),
                    l.TryGetProperty("hq", out var hq) && hq.ValueKind == JsonValueKind.True,
                    l.TryGetProperty("retainerName", out var rn) && rn.ValueKind == JsonValueKind.String ? rn.GetString() ?? "" : ""));
            }
        }

        var history = new List<Sale>();
        if (e.TryGetProperty("recentHistory", out var hs) && hs.ValueKind == JsonValueKind.Array)
        {
            foreach (var h in hs.EnumerateArray())
            {
                history.Add(new Sale(
                    GetInt(h, "pricePerUnit"),
                    GetInt(h, "quantity"),
                    h.TryGetProperty("hq", out var hq) && hq.ValueKind == JsonValueKind.True,
                    h.TryGetProperty("timestamp", out var ts) && ts.TryGetInt64(out var t) ? t : 0));
            }
        }

        double velocity = 0;
        if (e.TryGetProperty("regularSaleVelocity", out var v) && v.ValueKind == JsonValueKind.Number)
            velocity = v.GetDouble();

        return new MarketData
        {
            ItemId = id,
            Fetched = DateTime.UtcNow,
            Listings = listings.OrderBy(l => l.Price).ToList(),
            History = history,
            SaleVelocity = velocity,
        };
    }

    private static int GetInt(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.Number) return 0;
        return p.TryGetInt32(out var i) ? i : (int)Math.Min(int.MaxValue, p.GetDouble());
    }

    public void Dispose() => http.Dispose();
}
