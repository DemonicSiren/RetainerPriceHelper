using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace RetainerPriceHelper;

public sealed record ArRetainer(ulong Id, string Name, int Level, uint Job, bool HasVenture, long VentureEndsAt, long Gil, int MarketItems);

public sealed record ArCharacter(ulong Cid, string Name, string World, long Gil, int Ventures, int InventorySpace, List<ArRetainer> Retainers);

/// <summary>
/// Read-only view of AutoRetainer's saved data (its DefaultConfig.json).
/// This never writes to AutoRetainer or tells it to do anything.
/// </summary>
public static class AutoRetainerData
{
    private static DateTime lastRead = DateTime.MinValue;
    private static List<ArCharacter> cache = new();

    public static string? Error { get; private set; }
    public static bool FileFound { get; private set; }

    public static bool IsLoaded =>
        Plugin.PluginInterface.InstalledPlugins.Any(p => p.InternalName == "AutoRetainer" && p.IsLoaded);

    private static string ConfigPath =>
        Path.Combine(Plugin.PluginInterface.ConfigDirectory.Parent!.FullName, "AutoRetainer", "DefaultConfig.json");

    public static IReadOnlyList<ArCharacter> Get(bool force = false)
    {
        if (!force && DateTime.Now - lastRead < TimeSpan.FromSeconds(30)) return cache;
        lastRead = DateTime.Now;

        try
        {
            FileFound = File.Exists(ConfigPath);
            if (!FileFound)
            {
                cache = new();
                return cache;
            }

            using var fs = new FileStream(ConfigPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fs);
            var list = new List<ArCharacter>();
            if (doc.RootElement.TryGetProperty("OfflineData", out var chars) && chars.ValueKind == JsonValueKind.Array)
            {
                foreach (var c in chars.EnumerateArray())
                {
                    var retainers = new List<ArRetainer>();
                    if (c.TryGetProperty("RetainerData", out var rs) && rs.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var r in rs.EnumerateArray())
                        {
                            retainers.Add(new ArRetainer(
                                (ulong)Long(r, "RetainerID"),
                                Str(r, "Name"),
                                (int)Long(r, "Level"),
                                (uint)Long(r, "Job"),
                                Bool(r, "HasVenture"),
                                Long(r, "VentureEndsAt"),
                                Long(r, "Gil"),
                                (int)Long(r, "MBItems")));
                        }
                    }

                    list.Add(new ArCharacter(
                        (ulong)Long(c, "CID"),
                        Str(c, "Name"),
                        Str(c, "World"),
                        Long(c, "Gil"),
                        (int)Long(c, "Ventures"),
                        (int)Long(c, "InventorySpace"),
                        retainers));
                }
            }

            cache = list;
            Error = null;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            Plugin.Log.Warning(ex, "Couldn't read AutoRetainer data");
        }

        return cache;
    }

    private static long Long(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.Number) return 0;
        if (p.TryGetInt64(out var l)) return l;
        return p.TryGetUInt64(out var u) ? (long)u : (long)p.GetDouble();
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;
}
