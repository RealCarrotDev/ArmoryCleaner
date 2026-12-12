using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Lumina.Excel.Sheets;

namespace ArmoryCleaner;

public sealed record JobInfo(uint Id, string Abbreviation, string Name);

/// <summary>Lookups against the game's data sheets.</summary>
internal static class GameData
{
    private static readonly Dictionary<string, PropertyInfo?> CategoryProperties = new();
    private static List<JobInfo>? jobs;

    /// <summary>All jobs and classes that do not have a job version (base classes like GLA are folded into PLD).</summary>
    public static IReadOnlyList<JobInfo> Jobs => jobs ??= LoadJobs();

    public static JobInfo? GetJob(uint id) => Jobs.FirstOrDefault(j => j.Id == id);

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

    public static string ItemName(uint itemId)
    {
        var row = Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId % 1_000_000);
        var name = row?.Name.ExtractText();
        return string.IsNullOrEmpty(name) ? $"Unknown item #{itemId}" : name;
    }

    private static string Capitalize(string s) =>
        string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
