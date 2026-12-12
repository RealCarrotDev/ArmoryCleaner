using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace ArmoryCleaner;

public enum CleanTarget
{
    Armory,
    Inventory,
}

/// <summary>One piece of gear found by a scan.</summary>
public sealed class Candidate
{
    public required InventoryType Container { get; init; }
    public required int Slot { get; init; }
    public required uint ItemId { get; init; }
    public required bool HighQuality { get; init; }
    public required string Name { get; init; }
    public required uint ItemLevel { get; init; }
    public required uint EquipLevel { get; init; }

    /// <summary>False for weapon boxes whose name gives no level.</summary>
    public required bool LevelKnown { get; init; }
    public required GearSlot EquipSlot { get; init; }
    public required string Jobs { get; init; }
    public required bool InGearset { get; init; }

    /// <summary>Why the item is kept, or null if it can be discarded.</summary>
    public string? KeptBecause { get; set; }

    public string Location => $"{Container} #{Slot + 1}";
}

public sealed class ScanResult
{
    public required CleanTarget Target { get; init; }
    public required int GearsetCount { get; init; }
    public required List<Candidate> Items { get; init; }

    public List<Candidate> Discardable => Items.Where(c => c.KeptBecause == null).ToList();
    public int Kept(string reason) => Items.Count(c => c.KeptBecause == reason);
}

internal static unsafe class GearScanner
{
    public const string KeptGearset = "In a gearset";
    public const string KeptItemLevel = "Item level";
    public const string KeptProtected = "Protected";
    public const string KeptExcludedJob = "Excluded job";

    public const string KeptEquipLevel = "Equip level";
    public const string KeptLevelUnknown = "Level unknown";

    // True when the level is on the kept side of the threshold.
    private static bool KeptByLevel(uint level, LevelMode mode, int threshold) => mode switch
    {
        LevelMode.Below => level >= threshold,
        LevelMode.Above => level <= threshold,
        _ => false,
    };

    public static readonly InventoryType[] ArmoryContainers =
    {
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead,
        InventoryType.ArmoryBody, InventoryType.ArmoryHands, InventoryType.ArmoryWaist,
        InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings,
    };

    public static readonly InventoryType[] InventoryContainers =
    {
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
    };

    public static ScanResult Scan(CleanTarget target, Configuration config)
    {
        var items = new List<Candidate>();
        var (gearsetIds, gearsetCount) = GetGearsetItemIds();
        var result = new ScanResult { Target = target, GearsetCount = gearsetCount, Items = items };
        var manager = InventoryManager.Instance();
        if (manager == null)
            return result;

        var settings = target == CleanTarget.Armory ? config.Armory : config.Inventory;
        var containers = target == CleanTarget.Armory ? ArmoryContainers : InventoryContainers;
        var protectedIds = config.ProtectedItemIds.Concat(settings.ProtectedItemIds).ToHashSet();
        var onlyJobs = settings.SelectedJobs.Select(GameData.GetJob).OfType<JobInfo>().ToList();
        var excludedJobs = settings.ExcludedJobs.Select(GameData.GetJob).OfType<JobInfo>().ToList();
        var onlySlots = settings.SelectedSlots.ToHashSet();
        var sheet = Plugin.DataManager.GetExcelSheet<Item>();

        foreach (var type in containers)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null)
                continue;

            for (var i = 0; i < container->Size; i++)
            {
                var item = container->GetInventorySlot(i);
                if (item == null || item->ItemId == 0)
                    continue;

                var itemId = item->ItemId;
                if (!sheet.TryGetRow(itemId, out var row))
                    continue;
                if (GameData.Describe(row) is not { } gear)
                    continue; // soul crystals and anything that is not gear
                var equipSlot = gear.Slot;

                var category = row.ClassJobCategory.ValueNullable;
                var candidate = new Candidate
                {
                    Container = type,
                    Slot = i,
                    ItemId = itemId,
                    HighQuality = item->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality),
                    Name = row.Name.ExtractText(),
                    ItemLevel = gear.ItemLevel,
                    EquipLevel = gear.EquipLevel,
                    LevelKnown = gear.LevelKnown,
                    EquipSlot = equipSlot,
                    Jobs = category is { } c ? GameData.JobsFor(c) : string.Empty,
                    InGearset = gearsetIds.Contains(itemId),
                };

                if (onlySlots.Count > 0 && !onlySlots.Contains(equipSlot))
                    continue; // filtered out of the view entirely
                if (onlyJobs.Count > 0 && (category is not { } cat || !onlyJobs.Any(j => GameData.CanUse(cat, j))))
                    continue;

                if (candidate.InGearset)
                    candidate.KeptBecause = KeptGearset;
                else if (protectedIds.Contains(itemId) || (config.ProtectRelics && row.Rarity == 4))
                    candidate.KeptBecause = KeptProtected;
                else if (category is { } usable && excludedJobs.Any(j => GameData.CanUse(usable, j)))
                    candidate.KeptBecause = KeptExcludedJob;
                else if (!candidate.LevelKnown && (settings.EquipLevelMode != LevelMode.Any || settings.LevelMode != LevelMode.Any))
                    candidate.KeptBecause = KeptLevelUnknown;
                else if (KeptByLevel(candidate.EquipLevel, settings.EquipLevelMode, settings.EquipLevel))
                    candidate.KeptBecause = KeptEquipLevel;
                else if (KeptByLevel(candidate.ItemLevel, settings.LevelMode, settings.KeepItemLevelAtOrAbove))
                    candidate.KeptBecause = KeptItemLevel;

                items.Add(candidate);
            }
        }

        items.Sort((a, b) => a.ItemLevel != b.ItemLevel ? a.ItemLevel.CompareTo(b.ItemLevel) : string.CompareOrdinal(a.Name, b.Name));
        return result;
    }

    /// <summary>Base item IDs of everything in a saved gearset, and how many gearsets there are.</summary>
    public static (HashSet<uint> Ids, int Count) GetGearsetItemIds()
    {
        var ids = new HashSet<uint>();
        var count = 0;
        var module = RaptureGearsetModule.Instance();
        if (module == null)
            return (ids, 0);

        for (var i = 0; i < 100; i++)
        {
            if (!module->IsValidGearset(i))
                continue;

            var gearset = module->GetGearset(i);
            if (gearset == null)
                continue;

            count++;
            foreach (var gearsetItem in gearset->Items)
            {
                if (gearsetItem.ItemId != 0)
                    ids.Add(gearsetItem.ItemId % 1_000_000);
            }
        }

        return (ids, count);
    }

    /// <summary>Returns the item currently in a slot (0 if empty).</summary>
    public static uint ItemIdAt(InventoryType type, int slot)
    {
        var manager = InventoryManager.Instance();
        var container = manager == null ? null : manager->GetInventoryContainer(type);
        if (container == null || slot < 0 || slot >= container->Size)
            return 0;
        var item = container->GetInventorySlot(slot);
        return item == null ? 0 : item->ItemId;
    }
}
