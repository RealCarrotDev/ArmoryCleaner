using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace ArmoryCleaner;

public sealed class MainWindow : Window
{
    private static readonly Vector4 Grey = new(0.7f, 0.7f, 0.7f, 1f);
    private static readonly Vector4 Red = new(1f, 0.45f, 0.45f, 1f);

    private bool browseView;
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

        if (ImGui.Button("Clean-up view")) browseView = false;
        ImGui.SameLine();
        if (ImGui.Button("Browse view")) browseView = true;
        ImGui.SameLine(0, 30);
        if (ImGui.RadioButton("Armory chest", target == CleanTarget.Armory)) SwitchTarget(CleanTarget.Armory);
        ImGui.SameLine();
        if (ImGui.RadioButton("Inventory", target == CleanTarget.Inventory)) SwitchTarget(CleanTarget.Inventory);
        ImGui.Separator();

        DrawJobFilter();
        ImGui.Separator();

        if (browseView) DrawBrowseView();
        else DrawCleanupView();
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
        ImGui.Text("Only show gear for these jobs (none ticked = all jobs):");
        foreach (var (label, abbreviations) in GameData.JobGroups)
        {
            ImGui.Text(label);
            var x = 110f;
            foreach (var abbreviation in abbreviations)
            {
                if (GameData.JobByAbbreviation(abbreviation) is not { } job) continue;
                ImGui.SameLine(x);
                var on = selected.Contains(job.Id);
                if (ImGui.Checkbox($"{job.Abbreviation}##job{job.Id}", ref on))
                {
                    if (on) selected.Add(job.Id); else selected.Remove(job.Id);
                    Plugin.SaveConfig();
                }
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(job.Name);
                x += 64f;
            }
        }

        if (ImGui.Button("Clear job filter"))
        {
            selected.Clear();
            Plugin.SaveConfig();
        }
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
        ImGui.TextWrapped($"Lists {Where} items that are NOT in any of your gearsets and are below the item level you set.");
        ImGui.TextWrapped("Nothing is removed automatically. Always review the list before discarding.");

        var level = Settings.KeepItemLevelAtOrAbove;
        ImGui.SetNextItemWidth(120);
        if (ImGui.InputInt("Keep items at or above this item level", ref level, 0, 0))
        {
            Settings.KeepItemLevelAtOrAbove = Math.Max(0, level);
            Plugin.SaveConfig();
        }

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
        if (scan.Kept(GearScanner.KeptProtected) is var protectedCount and > 0)
            ImGui.Text($"Kept because they are protected: {protectedCount}");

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
            ImGui.Text(c.EquipLevel.ToString());
            ImGui.TableNextColumn();
            ImGui.Text(c.ItemLevel.ToString());
            ImGui.TableNextColumn();
            ImGui.Text(c.EquipSlot.ToString());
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
