using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel.Sheets;

namespace RetainerPriceHelper;

public sealed record ItemInfo(
    uint Id,
    string Name,
    bool Marketable,
    bool Untradable,
    int StackSize,
    int VendorPrice,
    bool IsGear,
    int ItemLevel,
    int EquipLevel,
    uint Icon,
    string SearchCategory,
    bool IsVehiclePart);

/// <summary>Item names and properties from the game's own data sheets.</summary>
public static class GameData
{
    private static Dictionary<uint, ItemInfo>? items;
    private static Dictionary<string, uint>? byName;
    private static readonly object Gate = new();

    private static void EnsureLoaded()
    {
        if (items != null) return;
        lock (Gate)
        {
            if (items != null) return;
            var dict = new Dictionary<uint, ItemInfo>();
            var names = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            var sheet = Plugin.DataManager.GetExcelSheet<Item>();
            foreach (var row in sheet)
            {
                var name = row.Name.ExtractText();
                if (string.IsNullOrWhiteSpace(name)) continue;
                var info = new ItemInfo(
                    row.RowId,
                    name,
                    row.ItemSearchCategory.RowId != 0,
                    row.IsUntradable,
                    (int)row.StackSize,
                    (int)row.PriceLow,
                    row.EquipSlotCategory.RowId != 0,
                    (int)row.LevelItem.RowId,
                    (int)row.LevelEquip,
                    (uint)row.Icon,
                    row.ItemSearchCategory.RowId != 0
                        ? row.ItemSearchCategory.ValueNullable?.Name.ExtractText() ?? string.Empty
                        : string.Empty,
                    IsVehiclePartCategory(row.ItemUICategory.ValueNullable?.Name.ExtractText()));
                dict[row.RowId] = info;
                names.TryAdd(name, row.RowId);
            }

            byName = names;
            items = dict;
        }
    }

    /// <summary>Submersible and airship parts ("Submersible Hull", "Airship Bridge", ...). English client names.</summary>
    private static bool IsVehiclePartCategory(string? uiCategory) =>
        uiCategory != null &&
        (uiCategory.StartsWith("Submersible", StringComparison.OrdinalIgnoreCase) ||
         uiCategory.StartsWith("Airship", StringComparison.OrdinalIgnoreCase));

    public static ItemInfo? Item(uint id)
    {
        EnsureLoaded();
        return items!.TryGetValue(id, out var i) ? i : null;
    }

    public static string Name(uint id) => Item(id)?.Name ?? $"Item #{id}";

    private static Dictionary<uint, string>? jobs;

    public static string JobAbbr(uint jobId)
    {
        jobs ??= Plugin.DataManager.GetExcelSheet<ClassJob>()
            .ToDictionary(r => r.RowId, r => r.Abbreviation.ExtractText());
        return jobs.TryGetValue(jobId, out var a) && a.Length > 0 ? a : "-";
    }

    public static uint? FindByName(string name)
    {
        EnsureLoaded();
        return byName!.TryGetValue(name.Trim(), out var id) ? id : null;
    }
}
