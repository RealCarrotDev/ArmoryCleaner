using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dalamud.Configuration;
using Newtonsoft.Json;

namespace ArmoryCleaner;

/// <summary>
/// Plugin settings. Type and property names match the original plugin's saved
/// config (Version 3) so existing settings files keep loading.
/// </summary>
/// <remarks>
/// Fix for the old duplicate-ID bug: Dalamud deserializes with Newtonsoft's default
/// ObjectCreationHandling.Auto, which appends saved list items onto lists that were
/// already initialized by the constructor, so the protected list grew on every load.
/// Every collection here uses ObjectCreationHandling.Replace, and Normalize() removes
/// any duplicates left over in old config files.
/// </remarks>
[Serializable]
public class Configuration : IPluginConfiguration
{
    public const int CurrentVersion = 4;

    public int Version { get; set; } = CurrentVersion;

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public CleanerSettings Armory { get; set; } = new() { KeepItemLevelAtOrAbove = 700 };

    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public CleanerSettings Inventory { get; set; } = new() { KeepItemLevelAtOrAbove = 800 };

    /// <summary>Item IDs that are never discarded, from either location.</summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<uint> ProtectedItemIds { get; set; } = new();

    /// <summary>Never discard an item that is part of any saved gearset.</summary>
    public bool SkipGearsetItems { get; set; } = true;

    /// <summary>Never discard relic (purple) gear.</summary>
    public bool ProtectRelics { get; set; } = true;

    /// <summary>Pause between discards, in milliseconds.</summary>
    public int DiscardDelayMs { get; set; } = 400;

    // ---- Legacy fields (v1-v3). Read once for migration, then cleared so they are not saved again.

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public int? KeepItemLevelAtOrAbove { get; set; }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore, ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<object>? SelectedJobs { get; set; }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore, ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<object>? SelectedSlots { get; set; }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore, ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<uint>? KeepList { get; set; }

    /// <summary>Migrates legacy fields and removes duplicates. Returns true if anything changed.</summary>
    public bool Normalize()
    {
        var before = JsonConvert.SerializeObject(this);

        Armory ??= new CleanerSettings { KeepItemLevelAtOrAbove = 700 };
        Inventory ??= new CleanerSettings { KeepItemLevelAtOrAbove = 800 };
        ProtectedItemIds ??= new List<uint>();

        if (KeepList != null)
        {
            ProtectedItemIds.AddRange(KeepList);
            KeepList = null;
        }

        if (KeepItemLevelAtOrAbove is { } legacyLevel)
        {
            Armory.KeepItemLevelAtOrAbove = legacyLevel;
            Inventory.KeepItemLevelAtOrAbove = legacyLevel;
            KeepItemLevelAtOrAbove = null;
        }

        if (SelectedJobs != null)
        {
            var jobs = SelectedJobs.Select(ToUInt).Where(id => id.HasValue).Select(id => id!.Value).ToList();
            Armory.SelectedJobs.AddRange(jobs);
            Inventory.SelectedJobs.AddRange(jobs);
            SelectedJobs = null;
        }

        if (SelectedSlots != null)
        {
            var slots = SelectedSlots.Select(ToSlot).Where(s => s.HasValue).Select(s => s!.Value).ToList();
            Armory.SelectedSlots.AddRange(slots);
            Inventory.SelectedSlots.AddRange(slots);
            SelectedSlots = null;
        }

        ProtectedItemIds = ProtectedItemIds.Where(id => id != 0).Distinct().ToList();
        Armory.Normalize();
        Inventory.Normalize();
        Version = CurrentVersion;

        return before != JsonConvert.SerializeObject(this);
    }

    private static uint? ToUInt(object? value) => value switch
    {
        null => null,
        string s when uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
        IConvertible c => TryConvert(c),
        _ => null,
    };

    private static uint? TryConvert(IConvertible c)
    {
        try { return c.ToUInt32(CultureInfo.InvariantCulture); }
        catch { return null; }
    }

    private static GearSlot? ToSlot(object? value)
    {
        if (value is string s && Enum.TryParse<GearSlot>(s, true, out var named))
            return named;
        var number = ToUInt(value);
        return number.HasValue && Enum.IsDefined(typeof(GearSlot), (int)number.Value) ? (GearSlot)number.Value : null;
    }
}

[Serializable]
public class CleanerSettings
{
    /// <summary>The item level threshold; LevelMode says which side of it is listed.</summary>
    public int KeepItemLevelAtOrAbove { get; set; }

    /// <summary>Which items the item level threshold lists for discarding.</summary>
    public LevelMode LevelMode { get; set; } = LevelMode.Below;

    /// <summary>The equip (character) level threshold; EquipLevelMode says which side of it is listed.</summary>
    public int EquipLevel { get; set; } = 70;

    /// <summary>Which items the equip level threshold lists for discarding. Any = ignore equip level.</summary>
    public LevelMode EquipLevelMode { get; set; } = LevelMode.Any;

    /// <summary>If not empty, only gear usable by at least one of these jobs (ClassJob IDs) is considered.</summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<uint> SelectedJobs { get; set; } = new();

    /// <summary>Gear usable by any of these jobs (ClassJob IDs) is never discarded (the ✗ in the job filter).</summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<uint> ExcludedJobs { get; set; } = new();

    /// <summary>If not empty, only these slots are considered.</summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<GearSlot> SelectedSlots { get; set; } = new();

    /// <summary>Item IDs protected only for this location.</summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
    public List<uint> ProtectedItemIds { get; set; } = new();

    public void Normalize()
    {
        SelectedJobs = (SelectedJobs ?? new()).Distinct().ToList();
        ExcludedJobs = (ExcludedJobs ?? new()).Distinct().ToList();
        SelectedJobs.RemoveAll(ExcludedJobs.Contains);
        SelectedSlots = (SelectedSlots ?? new()).Distinct().ToList();
        ProtectedItemIds = (ProtectedItemIds ?? new()).Where(id => id != 0).Distinct().ToList();
    }
}

public enum LevelMode
{
    /// <summary>List items below the threshold; keep the rest.</summary>
    Below,

    /// <summary>List items above the threshold; keep the rest.</summary>
    Above,

    /// <summary>Ignore item level.</summary>
    Any,
}

public enum GearSlot
{
    MainHand,
    OffHand,
    Head,
    Body,
    Hands,
    Waist,
    Legs,
    Feet,
    Ears,
    Neck,
    Wrists,
    Rings,

    /// <summary>A box that opens into a weapon set, e.g. "Paladin's Forgiven Arms (IL 418)".</summary>
    WeaponBox,

    /// <summary>A gear outfit (a whole set as one item), e.g. "The Forgiven's Attire of Fending".</summary>
    Outfit,
}
