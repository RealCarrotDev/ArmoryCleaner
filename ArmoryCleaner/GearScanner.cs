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

/// <summary>An item the scanner would discard.</summary>
public sealed class Candidate
{
    public required InventoryType Container { get; init; }
    public required int Slot { get; init; }
    public required uint ItemId { get; init; }
    public required bool HighQuality { get; init; }
    public required string Name { get; init; }
    public required uint ItemLevel { get; init; }
    public required GearSlot EquipSlot { get; init; }
    public required uint EquipLevel { get; init; }
    public required string Jobs { get; init; }

    /// <summary>Whether the user left this row ticked in the preview.</summary>
    public bool Selected { get; set; } = true;
}

internal static unsafe class GearScanner
{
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

    public static List<Candidate> Scan(CleanTarget target, Configuration config)
    {
        var result = new List<Candidate>();
        var manager = InventoryManager.Instance();
        if (manager == null)
            return result;

        var settings = target == CleanTarget.Armory ? config.Armory : config.Inventory;
        var containers = target == CleanTarget.Armory ? ArmoryContainers : InventoryContainers;
        var protectedIds = config.ProtectedItemIds.Concat(settings.ProtectedItemIds).ToHashSet();
        var gearsetIds = config.SkipGearsetItems ? GetGearsetItemIds() : new HashSet<uint>();
        var onlyJobs = settings.SelectedJobs.Select(GameData.GetJob).OfType<JobInfo>().ToList();
        var neverJobs = settings.ExcludedJobs.Select(GameData.GetJob).OfType<JobInfo>().ToList();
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

                if (row.EquipSlotCategory.RowId == 0 || row.EquipSlotCategory.ValueNullable is not { } slotCategory)
                    continue;

                if (GameData.GetSlot(slotCategory) is not { } equipSlot)
                    continue; // soul crystals and anything that is not gear

                var itemLevel = row.LevelItem.RowId;
                if (itemLevel >= settings.KeepItemLevelAtOrAbove)
                    continue;

                if (protectedIds.Contains(itemId) || gearsetIds.Contains(itemId))
                    continue;

                if (config.ProtectRelics && row.Rarity == 4)
                    continue;

                if (settings.SelectedSlots.Count > 0 && !settings.SelectedSlots.Contains(equipSlot))
                    continue;

                if (row.ClassJobCategory.ValueNullable is { } category)
                {
                    if (onlyJobs.Count > 0 && !onlyJobs.Any(j => GameData.CanUse(category, j)))
                        continue;
                    if (neverJobs.Any(j => GameData.CanUse(category, j)))
                        continue;
                }
                else if (onlyJobs.Count > 0)
                {
                    continue;
                }

                result.Add(new Candidate
                {
                    Container = type,
                    Slot = i,
                    ItemId = itemId,
                    HighQuality = item->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality),
                    Name = row.Name.ExtractText(),
                    ItemLevel = itemLevel,
                    EquipSlot = equipSlot,
                    EquipLevel = row.LevelEquip,
                    Jobs = row.ClassJobCategory.ValueNullable?.Name.ExtractText() ?? string.Empty,
                });
            }
        }

        return result.OrderBy(c => c.EquipSlot).ThenBy(c => c.ItemLevel).ThenBy(c => c.Name).ToList();
    }

    /// <summary>Base item IDs of everything in a saved gearset.</summary>
    public static HashSet<uint> GetGearsetItemIds()
    {
        var ids = new HashSet<uint>();
        var module = RaptureGearsetModule.Instance();
        if (module == null)
            return ids;

        for (var i = 0; i < 100; i++)
        {
            if (!module->IsValidGearset(i))
                continue;

            var gearset = module->GetGearset(i);
            if (gearset == null)
                continue;

            foreach (var gearsetItem in gearset->Items)
            {
                if (gearsetItem.ItemId != 0)
                    ids.Add(gearsetItem.ItemId % 1_000_000);
            }
        }

        return ids;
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
