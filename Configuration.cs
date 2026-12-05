using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace RetainerPriceHelper;

public enum UndercutMode
{
    FixedGil = 0,
    Percent = 1,
    Match = 2,
}

[Serializable]
public sealed class TrackedListing
{
    public uint ItemId { get; set; }
    public bool Hq { get; set; }
    public int Quantity { get; set; }
    public int Price { get; set; }
}

[Serializable]
public sealed class TrackedRetainer
{
    public ulong RetainerId { get; set; }
    public ulong OwnerContentId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime LastSeen { get; set; }
    public List<TrackedListing> Listings { get; set; } = new();
}

[Serializable]
public sealed class SaleRecord
{
    public DateTime Time { get; set; }
    public uint ItemId { get; set; }
    public bool Hq { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public long Gil { get; set; }
}

[Serializable]
public sealed class StoredItem
{
    public uint ItemId { get; set; }
    public bool Hq { get; set; }
    public bool Collectable { get; set; }
    /// <summary>Lowest condition (0-100%) among these copies, or 100 for items without durability.</summary>
    public int ConditionPercent { get; set; } = 100;
    /// <summary>A submersible/airship part below 100% has been used on a voyage.</summary>
    public bool UsedPart => ConditionPercent < 100 && GameData.Item(ItemId)?.IsVehiclePart == true;
    public int Quantity { get; set; }
    /// <summary>How many separate stacks/slots this item takes up in the location.</summary>
    public int Slots { get; set; } = 1;
}

[Serializable]
public sealed class InventoryLocation
{
    public string Name { get; set; } = string.Empty;
    public DateTime Updated { get; set; }
    public List<StoredItem> Items { get; set; } = new();
}

[Serializable]
public sealed class CharacterData
{
    public string Name { get; set; } = string.Empty;
    public string World { get; set; } = string.Empty;
    public Dictionary<string, InventoryLocation> Locations { get; set; } = new();
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // Pricing
    public UndercutMode UndercutMode { get; set; } = UndercutMode.FixedGil;
    public int UndercutGil { get; set; } = 1;
    public float UndercutPercent { get; set; } = 1f;
    public Dictionary<uint, int> MinPrices { get; set; } = new();
    public HashSet<uint> SkipItems { get; set; } = new();

    // Sell window helper
    public bool ShowSellAssist { get; set; } = true;
    public bool CopyPriceToClipboard { get; set; } = true;

    // Undercut alerts
    public bool AlertsEnabled { get; set; } = true;
    public int AlertIntervalMinutes { get; set; } = 20;

    // Inventory cleanup
    /// <summary>Gear below this item level is listed as "old gear" (0 = off).</summary>
    public int OldGearItemLevel { get; set; } = 0;
    /// <summary>An item counts as "valuable" in storage at or above this total market value.</summary>
    public int ValuableThreshold { get; set; } = 50000;

    // Data
    public Dictionary<ulong, CharacterData> Characters { get; set; } = new();
    public Dictionary<ulong, TrackedRetainer> Retainers { get; set; } = new();
    public List<SaleRecord> Sales { get; set; } = new();

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
