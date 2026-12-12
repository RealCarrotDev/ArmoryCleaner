using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Lumina.Excel.Sheets;

namespace ArmoryCleaner;

public sealed class MainWindow : Window
{
    private static readonly Vector4 Grey = new(0.7f, 0.7f, 0.7f, 1f);
    private static readonly Vector4 Red = new(1f, 0.45f, 0.45f, 1f);

    private View view = View.Cleanup;
    private CleanTarget target = CleanTarget.Armory;
    private ScanResult? scan;
    private string message = string.Empty;

    public MainWindow() : base("Armory Cleaner##ArmoryCleanerMain")
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(640, 480),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    private CleanerSettings Settings => target == CleanTarget.Armory ? Plugin.Config.Armory : Plugin.Config.Inventory;

    private string Where => target == CleanTarget.Armory ? "armory" : "inventory";

    public override void Draw()
    {
        DropItemsThatAreGone();

        if (ImGui.Button("Clean-up view")) view = View.Cleanup;
        ImGui.SameLine();
        if (ImGui.Button("Browse view")) view = View.Browse;
        ImGui.SameLine();
        if (ImGui.Button($"Protected gear ({ProtectedEntries().Count})")) view = View.Protected;

        if (view == View.Protected)
        {
            ImGui.Separator();
            DrawProtectedView();
            return;
        }

        ImGui.SameLine(0, 30);
        if (ImGui.RadioButton("Armory chest", target == CleanTarget.Armory)) SwitchTarget(CleanTarget.Armory);
        ImGui.SameLine();
        if (ImGui.RadioButton("Inventory", target == CleanTarget.Inventory)) SwitchTarget(CleanTarget.Inventory);
        ImGui.Separator();

        DrawJobFilter();
        ImGui.Separator();

        if (view == View.Browse) DrawBrowseView();
        else DrawCleanupView();
    }

    private enum View
    {
        Cleanup,
        Browse,
        Protected,
    }

    private sealed record ProtectedEntry(uint ItemId, string Scope, List<uint> List);

    // Everything protected, from the shared list and from the old per-location lists.
    private static List<ProtectedEntry> ProtectedEntries()
    {
        var config = Plugin.Config;
        return config.ProtectedItemIds.Select(id => new ProtectedEntry(id, "Everywhere", config.ProtectedItemIds))
            .Concat(config.Armory.ProtectedItemIds.Select(id => new ProtectedEntry(id, "Armory only", config.Armory.ProtectedItemIds)))
            .Concat(config.Inventory.ProtectedItemIds.Select(id => new ProtectedEntry(id, "Inventory only", config.Inventory.ProtectedItemIds)))
            .ToList();
    }

    private void DrawProtectedView()
    {
        var entries = ProtectedEntries()
            .Select(e => (Entry: e, Row: Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(e.ItemId)))
            .OrderBy(e => GameData.ItemName(e.Entry.ItemId), StringComparer.OrdinalIgnoreCase)
            .ToList();

        ImGui.TextWrapped("Protected items are never listed for discarding. Unprotect one to let scans list it again.");
        if (entries.Count == 0)
        {
            ImGui.TextColored(Grey, "Nothing is protected. Use the Protect button on a scanned item to add one.");
            return;
        }

        using var table = ImRaii.Table("##protected", 7,
            ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.Resizable);
        if (!table)
            return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("Lvl", ImGuiTableColumnFlags.WidthFixed, 32);
        ImGui.TableSetupColumn("iLvl", ImGuiTableColumnFlags.WidthFixed, 36);
        ImGui.TableSetupColumn("Slot", ImGuiTableColumnFlags.WidthFixed, 64);
        ImGui.TableSetupColumn("Jobs", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("Protected", ImGuiTableColumnFlags.WidthFixed, 90);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 80);
        ImGui.TableHeadersRow();

        ProtectedEntry? unprotect = null;
        for (var i = 0; i < entries.Count; i++)
        {
            var (entry, row) = entries[i];
            using var rowId = ImRaii.PushId(i);
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.Text(GameData.ItemName(entry.ItemId));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Item ID {entry.ItemId}");
            var gear = row is { } r ? GameData.Describe(r) : null;
            ImGui.TableNextColumn();
            ImGui.Text(gear is null ? "-" : gear.LevelKnown ? gear.EquipLevel.ToString() : "?");
            ImGui.TableNextColumn();
            ImGui.Text(gear is null ? "-" : gear.LevelKnown ? gear.ItemLevel.ToString() : "?");
            ImGui.TableNextColumn();
            ImGui.Text(gear is { } g ? SlotName(g.Slot) : "-");
            ImGui.TableNextColumn();
            var jobs = row?.ClassJobCategory.ValueNullable is { } category ? GameData.JobsFor(category) : string.Empty;
            ImGui.Text(jobs);
            if (ImGui.IsItemHovered() && jobs.Length > 0) ImGui.SetTooltip(jobs);
            ImGui.TableNextColumn();
            ImGui.Text(entry.Scope);
            ImGui.TableNextColumn();
            if (ImGui.SmallButton("Unprotect"))
                unprotect = entry;
        }

        if (unprotect != null)
        {
            unprotect.List.Remove(unprotect.ItemId);
            Plugin.Config.Normalize();
            Plugin.SaveConfig();
            scan = null;
        }
    }

    private void SwitchTarget(CleanTarget newTarget)
    {
        if (target == newTarget) return;
        target = newTarget;
        scan = null;
        message = string.Empty;
    }

    // Rows whose slot no longer holds the item (discarded, moved) leave the list.
    private void DropItemsThatAreGone()
        => scan?.Items.RemoveAll(c => GearScanner.ItemIdAt(c.Container, c.Slot) != c.ItemId);

    private void DrawJobFilter()
    {
        var selected = Settings.SelectedJobs;
        var excluded = Settings.ExcludedJobs;
        ImGui.Text("Click a job to cycle: tick = only show its gear, X = never discard its gear, empty = no filter.");
        foreach (var (label, abbreviations) in GameData.JobGroups)
        {
            ImGui.Text(label);
            var x = 110f;
            foreach (var abbreviation in abbreviations)
            {
                if (GameData.JobByAbbreviation(abbreviation) is not { } job) continue;
                ImGui.SameLine(x);
                var state = excluded.Contains(job.Id) ? BoxState.Excluded : selected.Contains(job.Id) ? BoxState.Included : BoxState.Off;
                if (TriStateBox($"{job.Abbreviation}##job{job.Id}", ref state))
                {
                    selected.Remove(job.Id);
                    excluded.Remove(job.Id);
                    if (state == BoxState.Included) selected.Add(job.Id);
                    if (state == BoxState.Excluded) excluded.Add(job.Id);
                    FiltersChanged();
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(state switch
                    {
                        BoxState.Included => $"{job.Name}: only gear it can wear is shown.",
                        BoxState.Excluded => $"{job.Name}: gear it can wear is never discarded.",
                        _ => job.Name,
                    });
                x += 64f;
            }
        }

        if (ImGui.Button("Clear job filter"))
        {
            selected.Clear();
            excluded.Clear();
            FiltersChanged();
        }

        DrawSlotFilter();
    }

    private void DrawSlotFilter()
    {
        var slots = Settings.SelectedSlots;
        ImGui.Text("Only scan these slots (none ticked = all slots):");
        var column = 0;
        foreach (var slot in Enum.GetValues<GearSlot>())
        {
            if (column % 6 != 0) ImGui.SameLine(110f * (column % 6) + 8f);
            var on = slots.Contains(slot);
            if (ImGui.Checkbox($"{SlotName(slot)}##slot{slot}", ref on))
            {
                if (on) slots.Add(slot); else slots.Remove(slot);
                FiltersChanged();
            }
            column++;
        }

        if (ImGui.Button("Clear slot filter"))
        {
            slots.Clear();
            FiltersChanged();
        }
    }

    private static string SlotName(GearSlot slot) => slot switch
    {
        GearSlot.MainHand => "Main hand",
        GearSlot.OffHand => "Off hand",
        GearSlot.WeaponBox => "Weapon box",
        _ => slot.ToString(),
    };

    private void FiltersChanged()
    {
        Settings.Normalize();
        Plugin.SaveConfig();
        if (scan != null && Plugin.ClientState.IsLoggedIn)
            scan = GearScanner.Scan(target, Plugin.Config);
    }

    private enum BoxState
    {
        Off,
        Included,
        Excluded,
    }

    // A checkbox that cycles off -> tick -> X -> off.
    private static bool TriStateBox(string label, ref BoxState state)
    {
        var ticked = state == BoxState.Included;
        var clicked = ImGui.Checkbox(label, ref ticked);
        if (state == BoxState.Excluded)
        {
            var min = ImGui.GetItemRectMin();
            var size = ImGui.GetFrameHeight();
            var pad = size * 0.25f;
            var drawList = ImGui.GetWindowDrawList();
            var colour = ImGui.GetColorU32(Red);
            drawList.AddLine(min + new Vector2(pad, pad), min + new Vector2(size - pad, size - pad), colour, 2.5f);
            drawList.AddLine(min + new Vector2(size - pad, pad), min + new Vector2(pad, size - pad), colour, 2.5f);
        }

        if (clicked)
            state = (BoxState)(((int)state + 1) % 3);
        return clicked;
    }

    private bool DrawScanButton(string label)
    {
        using (ImRaii.Disabled(!Plugin.ClientState.IsLoggedIn))
        {
            if (!ImGui.Button(label)) return false;
        }
        scan = GearScanner.Scan(target, Plugin.Config);
        message = string.Empty;
        return true;
    }

    private void DrawCleanupView()
    {
        ImGui.TextWrapped($"Lists {Where} items that are NOT in any of your gearsets and match the level rules below.");
        ImGui.TextWrapped("Nothing is removed automatically. Always review the list before discarding.");

        DrawLevelRule();

        DrawScanButton($"Scan {Where}");
        if (scan == null)
        {
            ImGui.SameLine();
            ImGui.TextColored(Grey, "Click to scan.");
            return;
        }

        ImGui.SameLine();
        ImGui.Text($"Scanned {scan.GearsetCount} gearsets, {scan.Items.Count} items.");
        ImGui.Text($"Kept because they are in a gearset: {scan.Kept(GearScanner.KeptGearset)}");
        ImGui.Text($"Kept because of item level: {scan.Kept(GearScanner.KeptItemLevel)}");
        if (Settings.EquipLevelMode != LevelMode.Any)
            ImGui.Text($"Kept because of equip level: {scan.Kept(GearScanner.KeptEquipLevel)}");
        if (scan.Kept(GearScanner.KeptProtected) is var protectedCount and > 0)
            ImGui.Text($"Kept because they are protected: {protectedCount}");
        if (scan.Kept(GearScanner.KeptExcludedJob) is var excludedCount and > 0)
            ImGui.Text($"Kept because an X'd job can wear them: {excludedCount}");

        var list = scan.Discardable;
        using (ImRaii.Disabled(list.Count == 0))
        {
            if (ImGui.Button("Discard next item (game will ask to confirm)"))
                message = Discarder.OpenConfirmation(list[0]) ?? string.Empty;
        }
        ImGui.SameLine();
        ImGui.TextColored(Grey, "Opens the game's confirmation for the first item below.");
        if (message.Length > 0)
            ImGui.TextColored(Red, message);

        ImGui.Separator();
        ImGui.Text($"Not in any gearset ({list.Count}):");
        DrawTable(list, showReason: false);
    }

    private static readonly string[] LevelModeNames = { "below", "above", "at any" };

    private void DrawLevelRule()
    {
        var mode = Settings.EquipLevelMode;
        var level = Settings.EquipLevel;
        if (DrawLevelLine("equip level", "equip", ref mode, ref level))
        {
            Settings.EquipLevelMode = mode;
            Settings.EquipLevel = level;
            FiltersChanged();
        }

        mode = Settings.LevelMode;
        level = Settings.KeepItemLevelAtOrAbove;
        if (DrawLevelLine("item level", "item", ref mode, ref level))
        {
            Settings.LevelMode = mode;
            Settings.KeepItemLevelAtOrAbove = level;
            FiltersChanged();
        }

        if (Settings.EquipLevelMode != LevelMode.Any && Settings.LevelMode != LevelMode.Any)
            ImGui.TextColored(Grey, "Items must match both lines to be listed.");
    }

    // "List items [below/above/at any] <what> [number]". Returns true if anything changed.
    private static bool DrawLevelLine(string what, string id, ref LevelMode mode, ref int level)
    {
        var changed = false;
        ImGui.AlignTextToFramePadding();
        ImGui.Text("List items");
        ImGui.SameLine();
        var modeIndex = (int)mode;
        ImGui.SetNextItemWidth(90);
        if (ImGui.Combo($"##{id}Mode", ref modeIndex, LevelModeNames, LevelModeNames.Length))
        {
            mode = (LevelMode)modeIndex;
            changed = true;
        }

        ImGui.SameLine();
        ImGui.Text(what);
        if (mode == LevelMode.Any)
            return changed;

        ImGui.SameLine();
        var value = level;
        ImGui.SetNextItemWidth(90);
        if (ImGui.InputInt($"##{id}Level", ref value, 0, 0))
        {
            level = Math.Max(0, value);
            changed = true;
        }

        ImGui.SameLine();
        ImGui.TextColored(Grey, mode == LevelMode.Below
            ? $"(lists under {level}, keeps {level} and higher)"
            : $"(lists over {level}, keeps {level} and lower)");
        return changed;
    }

    private void DrawBrowseView()
    {
        ImGui.TextWrapped($"Every piece of gear in your {Where}, and why it is kept.");
        DrawScanButton($"Scan {Where}");
        if (scan == null)
            return;

        ImGui.SameLine();
        ImGui.Text($"Scanned {scan.GearsetCount} gearsets, {scan.Items.Count} items.");
        if (message.Length > 0)
            ImGui.TextColored(Red, message);
        ImGui.Separator();
        DrawTable(scan.Items, showReason: true);
    }

    private void DrawTable(List<Candidate> list, bool showReason)
    {
        var columns = showReason ? 9 : 8;
        using var table = ImRaii.Table("##items", columns,
            ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.BordersOuter | ImGuiTableFlags.Resizable);
        if (!table)
            return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("Lvl", ImGuiTableColumnFlags.WidthFixed, 32);
        ImGui.TableSetupColumn("iLvl", ImGuiTableColumnFlags.WidthFixed, 36);
        ImGui.TableSetupColumn("Slot", ImGuiTableColumnFlags.WidthFixed, 64);
        ImGui.TableSetupColumn("Jobs", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("Location", ImGuiTableColumnFlags.WidthStretch, 2f);
        if (showReason)
            ImGui.TableSetupColumn("Kept", ImGuiTableColumnFlags.WidthFixed, 80);
        ImGui.TableSetupColumn("Protect", ImGuiTableColumnFlags.WidthFixed, 70);
        ImGui.TableSetupColumn("Discard", ImGuiTableColumnFlags.WidthFixed, 56);
        ImGui.TableHeadersRow();

        var config = Plugin.Config;
        Candidate? toggleProtect = null;
        for (var i = 0; i < list.Count; i++)
        {
            var c = list[i];
            using var rowId = ImRaii.PushId(i);
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.Text(c.HighQuality ? $"{c.Name} (HQ)" : c.Name);
            ImGui.TableNextColumn();
            ImGui.Text(c.LevelKnown ? c.EquipLevel.ToString() : "?");
            ImGui.TableNextColumn();
            ImGui.Text(c.LevelKnown ? c.ItemLevel.ToString() : "?");
            ImGui.TableNextColumn();
            ImGui.Text(SlotName(c.EquipSlot));
            ImGui.TableNextColumn();
            ImGui.Text(c.Jobs);
            if (ImGui.IsItemHovered() && c.Jobs.Length > 0) ImGui.SetTooltip(c.Jobs);
            ImGui.TableNextColumn();
            ImGui.Text(c.Location);

            if (showReason)
            {
                ImGui.TableNextColumn();
                ImGui.TextColored(c.KeptBecause == null ? Red : Grey, c.KeptBecause ?? "-");
            }

            ImGui.TableNextColumn();
            var isProtected = config.ProtectedItemIds.Contains(c.ItemId);
            if (ImGui.SmallButton(isProtected ? "Unprotect" : "Protect"))
                toggleProtect = c;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(isProtected ? "Allow this item to be listed for discarding again." : "Never list this item for discarding.");

            ImGui.TableNextColumn();
            using (ImRaii.Disabled(c.KeptBecause != null))
            {
                if (ImGui.SmallButton("Discard"))
                    message = Discarder.OpenConfirmation(c) ?? string.Empty;
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(c.KeptBecause == null ? "Opens the game's confirmation for this item." : $"Kept: {c.KeptBecause}.");
        }

        if (toggleProtect != null)
            ToggleProtected(toggleProtect);
    }

    private void ToggleProtected(Candidate c)
    {
        var config = Plugin.Config;
        if (!config.ProtectedItemIds.Remove(c.ItemId))
            config.ProtectedItemIds.Add(c.ItemId);
        config.Normalize();
        Plugin.SaveConfig();
        scan = GearScanner.Scan(target, config);
    }
}
