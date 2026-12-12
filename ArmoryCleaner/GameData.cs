using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Lumina.Excel.Sheets;

namespace ArmoryCleaner;

public sealed record JobInfo(uint Id, string Abbreviation, string Name);

public sealed record GearInfo(GearSlot Slot, uint ItemLevel, uint EquipLevel, bool LevelKnown);

/// <summary>Lookups against the game's data sheets.</summary>
internal static class GameData
{
    private static readonly Dictionary<string, PropertyInfo?> CategoryProperties = new();
    private static List<JobInfo>? jobs;

    /// <summary>All jobs and classes that do not have a job version (base classes like GLA are folded into PLD).</summary>
    public static IReadOnlyList<JobInfo> Jobs => jobs ??= LoadJobs();

    public static JobInfo? GetJob(uint id) => AllClassJobs.FirstOrDefault(j => j.Id == id);

    private static List<JobInfo>? allClassJobs;

    /// <summary>Every class and job that can wear gear, base classes included, in the game's row order.</summary>
    public static IReadOnlyList<JobInfo> AllClassJobs => allClassJobs ??= Plugin.DataManager.GetExcelSheet<ClassJob>()
        .Where(r => r.RowId != 0 && !r.Abbreviation.IsEmpty)
        .Select(r => new JobInfo(r.RowId, r.Abbreviation.ExtractText(), Capitalize(r.Name.ExtractText())))
        .Where(j => GetCategoryProperty(j.Abbreviation) != null)
        .OrderBy(j => j.Id)
        .ToList();

    /// <summary>The job filter's rows, by abbreviation.</summary>
    public static readonly (string Label, string[] Abbreviations)[] JobGroups =
    {
        ("Tanks:", new[] { "PLD", "WAR", "DRK", "GNB" }),
        ("Healers:", new[] { "WHM", "SCH", "AST", "SGE" }),
        ("Melee:", new[] { "MNK", "DRG", "NIN", "SAM", "RPR", "VPR" }),
        ("Ranged:", new[] { "BRD", "MCH", "DNC" }),
        ("Casters:", new[] { "BLM", "SMN", "RDM", "PCT", "BLU" }),
        ("Crafters:", new[] { "CRP", "BSM", "ARM", "GSM", "LTW", "WVR", "ALC", "CUL" }),
        ("Gatherers:", new[] { "MIN", "BTN", "FSH" }),
        ("Base classes:", new[] { "GLA", "PGL", "MRD", "LNC", "ARC", "ROG", "CNJ", "THM", "ACN" }),
    };

    public static JobInfo? JobByAbbreviation(string abbreviation) => AllClassJobs.FirstOrDefault(j => j.Abbreviation == abbreviation);

    /// <summary>The classes and jobs that can wear gear of this category, e.g. "GLA MRD PLD WAR DRK GNB".</summary>
    public static string JobsFor(ClassJobCategory category)
        => string.Join(" ", AllClassJobs.Where(j => ReadFlag(category, j.Abbreviation)).Select(j => j.Abbreviation));

    /// <summary>True if this exact class or job is flagged in the category.</summary>
    public static bool Flagged(ClassJobCategory category, JobInfo job) => ReadFlag(category, job.Abbreviation);

    private static List<JobInfo> LoadJobs()
    {
        var sheet = Plugin.DataManager.GetExcelSheet<ClassJob>();
        var rows = sheet.Where(r => r.RowId != 0 && r.ExpArrayIndex >= 0 && !r.Abbreviation.IsEmpty).ToList();
        var parentsWithJobs = rows
            .Where(r => r.ClassJobParent.RowId != r.RowId)
            .Select(r => r.ClassJobParent.RowId)
            .ToHashSet();

        return rows
            .Where(r => !parentsWithJobs.Contains(r.RowId))
            .Select(r => new JobInfo(r.RowId, r.Abbreviation.ExtractText(), Capitalize(r.Name.ExtractText())))
            .Where(j => GetCategoryProperty(j.Abbreviation) != null)
            .OrderBy(j => j.Id)
            .ToList();
    }

    /// <summary>True if a job (or its base class) can equip gear from this category.</summary>
    public static bool CanUse(ClassJobCategory category, JobInfo job)
    {
        if (ReadFlag(category, job.Abbreviation))
            return true;

        var classJob = Plugin.DataManager.GetExcelSheet<ClassJob>().GetRowOrDefault(job.Id);
        if (classJob is { } cj && cj.ClassJobParent.RowId != cj.RowId && cj.ClassJobParent.ValueNullable is { } parent)
            return ReadFlag(category, parent.Abbreviation.ExtractText());

        return false;
    }

    private static bool ReadFlag(ClassJobCategory category, string abbreviation)
    {
        var property = GetCategoryProperty(abbreviation);
        return property?.GetValue(category) is true;
    }

    private static PropertyInfo? GetCategoryProperty(string abbreviation)
    {
        if (!CategoryProperties.TryGetValue(abbreviation, out var property))
        {
            property = typeof(ClassJobCategory).GetProperty(abbreviation, BindingFlags.Public | BindingFlags.Instance);
            if (property?.PropertyType != typeof(bool))
                property = null;
            CategoryProperties[abbreviation] = property;
        }

        return property;
    }

    public static GearSlot? GetSlot(EquipSlotCategory c)
    {
        if (c.SoulCrystal != 0) return null;
        if (c.MainHand != 0) return GearSlot.MainHand;
        if (c.OffHand != 0) return GearSlot.OffHand;
        if (c.Head != 0) return GearSlot.Head;
        if (c.Body != 0) return GearSlot.Body;
        if (c.Gloves != 0) return GearSlot.Hands;
        if (c.Waist != 0) return GearSlot.Waist;
        if (c.Legs != 0) return GearSlot.Legs;
        if (c.Feet != 0) return GearSlot.Feet;
        if (c.Ears != 0) return GearSlot.Ears;
        if (c.Neck != 0) return GearSlot.Neck;
        if (c.Wrists != 0) return GearSlot.Wrists;
        if (c.FingerL != 0 || c.FingerR != 0) return GearSlot.Rings;
        return null;
    }

    private const uint MiscellanyUiCategory = 61;
    private const uint OutfitUiCategory = 112;
    private static readonly Regex NameItemLevel = new(@"\(IL (\d+)\)", RegexOptions.Compiled);
    private static readonly Regex NameEquipLevel = new(@"\(Lv\. (\d+)\)", RegexOptions.Compiled);
    private static Dictionary<uint, uint>? equipLevelByItemLevel;
    private static Dictionary<uint, uint>? itemLevelByEquipLevel;

    /// <summary>
    /// What kind of gear an item is, and its levels. Covers equippable gear, weapon boxes and gear outfits;
    /// null for anything else. Weapon boxes are item level 1 in the game data, so their level comes from
    /// the "(IL 418)" or "(Lv. 28)" in their name, and is unknown when the name has neither.
    /// </summary>
    public static GearInfo? Describe(Item row)
    {
        if (row.EquipSlotCategory.RowId != 0)
            return row.EquipSlotCategory.ValueNullable is { } esc && GetSlot(esc) is { } slot
                ? new GearInfo(slot, row.LevelItem.RowId, row.LevelEquip, true)
                : null;

        if (row.ClassJobCategory.RowId == 0)
            return null;

        if (row.ItemUICategory.RowId == MiscellanyUiCategory)
        {
            var name = row.Name.ExtractText();
            if (NameItemLevel.Match(name) is { Success: true } il && uint.TryParse(il.Groups[1].Value, out var itemLevel))
                return new GearInfo(GearSlot.WeaponBox, itemLevel, Lookup(EquipLevelByItemLevel, itemLevel), true);
            if (NameEquipLevel.Match(name) is { Success: true } lv && uint.TryParse(lv.Groups[1].Value, out var equipLevel))
                return new GearInfo(GearSlot.WeaponBox, Lookup(ItemLevelByEquipLevel, equipLevel), equipLevel, true);
            return new GearInfo(GearSlot.WeaponBox, 0, 0, false);
        }

        if (row.ItemUICategory.RowId == OutfitUiCategory
            && Plugin.DataManager.GetExcelSheet<MirageStoreSetItem>().GetRowOrDefault(row.RowId) is { } set)
        {
            var pieces = new[] { set.MainHand, set.OffHand, set.Head, set.Body, set.Hands, set.Legs, set.Feet, set.Earrings, set.Necklace, set.Bracelets, set.Ring }
                .Where(r => r.RowId != 0 && r.IsValid)
                .Select(r => r.Value)
                .ToList();
            var equipLevel = pieces.Count == 0 ? 0u : pieces.Max(p => (uint)p.LevelEquip);
            if (equipLevel <= 1)
                return null; // glamour-only outfits are not gear
            return new GearInfo(GearSlot.Outfit, pieces.Max(p => p.LevelItem.RowId), equipLevel, true);
        }

        return null;
    }

    private static uint Lookup(Dictionary<uint, uint> map, uint key)
        => map.TryGetValue(key, out var value) ? value : map.Where(kv => kv.Key <= key).OrderByDescending(kv => kv.Key).Select(kv => kv.Value).FirstOrDefault();

    // The equip level most gear at each item level has, and the other way round.
    private static Dictionary<uint, uint> EquipLevelByItemLevel => equipLevelByItemLevel ??= MostCommon(r => r.LevelItem.RowId, r => r.LevelEquip);
    private static Dictionary<uint, uint> ItemLevelByEquipLevel => itemLevelByEquipLevel ??= MostCommon(r => r.LevelEquip, r => r.LevelItem.RowId);

    private static Dictionary<uint, uint> MostCommon(Func<Item, uint> key, Func<Item, uint> value)
        => Plugin.DataManager.GetExcelSheet<Item>()
            .Where(r => r.EquipSlotCategory.RowId != 0 && r.ClassJobCategory.RowId != 0 && r.LevelItem.RowId > 1)
            .GroupBy(key)
            .ToDictionary(g => g.Key, g => g.GroupBy(value).OrderByDescending(v => v.Count()).First().Key);

    public static string ItemName(uint itemId)
    {
        var row = Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId % 1_000_000);
        var name = row?.Name.ExtractText();
        return string.IsNullOrEmpty(name) ? $"Unknown item #{itemId}" : name;
    }

    private static string Capitalize(string s) =>
        string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
