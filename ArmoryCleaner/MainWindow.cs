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
    private static readonly Vector4 Red = new(1f, 0.45f, 0.45f, 1f);
    private static readonly Vector4 Grey = new(0.7f, 0.7f, 0.7f, 1f);
    private static readonly Vector4 Green = new(0.5f, 0.9f, 0.5f, 1f);

    private readonly Dictionary<CleanTarget, List<Candidate>?> results = new()
    {
        [CleanTarget.Armory] = null,
        [CleanTarget.Inventory] = null,
    };

    private int newProtectedId;

    public MainWindow() : base("Armory Cleaner##ArmoryCleanerMain")
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(560, 420),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void Draw()
    {
        DrawDiscardStatus();

        using var tabs = ImRaii.TabBar("##tabs");
        if (!tabs)
            return;

        DrawCleanerTab("Armory Chest", CleanTarget.Armory);
        DrawCleanerTab("Inventory", CleanTarget.Inventory);
        DrawProtectedTab();
        DrawSettingsTab();
    }

    private void DrawDiscardStatus()
    {
        var discarder = Plugin.Discarder;
        if (discarder.IsRunning)
        {
            ImGui.TextColored(Green, $"Discarding {discarder.Discarded + discarder.Skipped + 1}/{discarder.Total}: {discarder.Status}");
            ImGui.SameLine();
            if (ImGui.Button("Stop"))
                discarder.Stop();
            ImGui.Separator();
        }
        else if (!string.IsNullOrEmpty(discarder.Status))
        {
            ImGui.TextColored(Grey, discarder.Status);
            ImGui.Separator();
        }
    }

    private void DrawCleanerTab(string label, CleanTarget target)
    {
        using var tab = ImRaii.TabItem(label);
        if (!tab)
            return;

        var config = Plugin.Config;
        var settings = target == CleanTarget.Armory ? config.Armory : config.Inventory;
        using var id = ImRaii.PushId(target.ToString());

        // ---- Filters
        var level = settings.KeepItemLevelAtOrAbove;
        ImGui.SetNextItemWidth(120);
        if (ImGui.InputInt("Keep gear at or above item level", ref level, 10, 50))
        {
            settings.KeepItemLevelAtOrAbove = Math.Max(0, level);
            Plugin.SaveConfig();
        }

        DrawJobPicker("Only these jobs", "Leave empty to include gear for every job.", settings.SelectedJobs);
        ImGui.SameLine();
        DrawJobPicker("Never touch these jobs", "Gear any of these jobs can wear is always kept.", settings.ExcludedJobs);
        ImGui.SameLine();
        DrawSlotPicker(settings.SelectedSlots);

        ImGui.Spacing();
        using (ImRaii.Disabled(Plugin.Discarder.IsRunning || !Plugin.ClientState.IsLoggedIn))
        {
            if (ImGui.Button("Scan"))
                results[target] = GearScanner.Scan(target, config);
        }

        var list = results[target];
        if (list == null)
        {
            ImGui.SameLine();
            ImGui.TextColored(Grey, "Click Scan to see what would be discarded. Nothing is removed until you confirm.");
            return;
        }

        ImGui.SameLine();
        ImGui.Text($"{list.Count} item(s) below i{settings.KeepItemLevelAtOrAbove}.");
        if (list.Count == 0)
            return;

        // ---- Results table
        ImGui.SameLine();
        if (ImGui.SmallButton("All")) list.ForEach(c => c.Selected = true);
        ImGui.SameLine();
        if (ImGui.SmallButton("None")) list.ForEach(c => c.Selected = false);

        var tableHeight = ImGui.GetContentRegionAvail().Y - ImGui.GetFrameHeightWithSpacing() * 2;
        using (var table = ImRaii.Table("##results", 8,
                   ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.Resizable,
                   new Vector2(0, Math.Max(120, tableHeight))))
        {
            if (table)
            {
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 24);
                ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Lvl", ImGuiTableColumnFlags.WidthFixed, 32);
                ImGui.TableSetupColumn("iLvl", ImGuiTableColumnFlags.WidthFixed, 40);
                ImGui.TableSetupColumn("Slot", ImGuiTableColumnFlags.WidthFixed, 70);
                ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, 110);
                ImGui.TableSetupColumn("Protect", ImGuiTableColumnFlags.WidthFixed, 60);
                ImGui.TableSetupColumn("Discard", ImGuiTableColumnFlags.WidthFixed, 60);
                ImGui.TableHeadersRow();

                Candidate? toProtect = null;
                Candidate? toDiscard = null;
                for (var i = 0; i < list.Count; i++)
                {
                    var c = list[i];
                    using var rowId = ImRaii.PushId(i);
                    ImGui.TableNextRow();

                    ImGui.TableNextColumn();
                    var selected = c.Selected;
                    if (ImGui.Checkbox("##sel", ref selected))
                        c.Selected = selected;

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
                    if (ImGui.IsItemHovered() && c.Jobs.Length > 0)
                        ImGui.SetTooltip(c.Jobs);

                    ImGui.TableNextColumn();
                    if (ImGui.SmallButton("Protect"))
                        toProtect = c;
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("Never discard this item and remove it from the list.");

                    ImGui.TableNextColumn();
                    using (ImRaii.Disabled(Plugin.Discarder.IsRunning))
                    {
                        if (ImGui.SmallButton("Discard"))
                            toDiscard = c;
                    }
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip("Discard just this item. Can't be undone.");
                }

                if (toDiscard != null)
                {
                    Plugin.Discarder.Start([toDiscard]);
                    list.Remove(toDiscard);
                }

                if (toProtect != null)
                {
                    config.ProtectedItemIds.Add(toProtect.ItemId);
                    config.Normalize();
                    Plugin.SaveConfig();
                    list.RemoveAll(c => c.ItemId == toProtect.ItemId);
                }
            }
        }

        // ---- Discard
        var chosen = list.Where(c => c.Selected).ToList();
        var io = ImGui.GetIO();
        var armed = io.KeyCtrl && io.KeyShift;
        using (ImRaii.Disabled(chosen.Count == 0 || !armed || Plugin.Discarder.IsRunning))
        {
            if (ImGui.Button($"Discard {chosen.Count} item(s)"))
            {
                Plugin.Discarder.Start(chosen);
                results[target] = null;
            }
        }

        ImGui.SameLine();
        ImGui.TextColored(armed ? Red : Grey, armed ? "Discarding can't be undone." : "Hold Ctrl+Shift to enable.");
    }

    private static void DrawJobPicker(string label, string help, List<uint> jobIds)
    {
        var summary = jobIds.Count == 0
            ? "Any"
            : string.Join(" ", jobIds.Select(GameData.GetJob).OfType<JobInfo>().Select(j => j.Abbreviation));
        if (ImGui.Button($"{label}: {summary}##{label}"))
            ImGui.OpenPopup($"##popup{label}");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(help);

        using var popup = ImRaii.Popup($"##popup{label}");
        if (!popup)
            return;

        if (ImGui.SmallButton("Clear"))
        {
            jobIds.Clear();
            Plugin.SaveConfig();
        }

        var column = 0;
        foreach (var job in GameData.Jobs)
        {
            var on = jobIds.Contains(job.Id);
            if (ImGui.Checkbox($"{job.Abbreviation}##{job.Id}", ref on))
            {
                if (on) jobIds.Add(job.Id); else jobIds.Remove(job.Id);
                Plugin.SaveConfig();
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(job.Name);
            if (++column % 6 != 0)
                ImGui.SameLine(column % 6 * 70);
        }
    }

    private static void DrawSlotPicker(List<GearSlot> slots)
    {
        var summary = slots.Count == 0 ? "All" : string.Join(", ", slots);
        if (ImGui.Button($"Slots: {summary}##slots"))
            ImGui.OpenPopup("##popupSlots");

        using var popup = ImRaii.Popup("##popupSlots");
        if (!popup)
            return;

        if (ImGui.SmallButton("All slots"))
        {
            slots.Clear();
            Plugin.SaveConfig();
        }

        foreach (var slot in Enum.GetValues<GearSlot>())
        {
            var on = slots.Contains(slot);
            if (ImGui.Checkbox(slot.ToString(), ref on))
            {
                if (on) slots.Add(slot); else slots.Remove(slot);
                Plugin.SaveConfig();
            }
        }
    }

    private void DrawProtectedTab()
    {
        using var tab = ImRaii.TabItem("Protected items");
        if (!tab)
            return;

        var config = Plugin.Config;
        ImGui.TextWrapped("These items are never discarded, from the Armory Chest or the inventory.");

        ImGui.SetNextItemWidth(120);
        ImGui.InputInt("##newId", ref newProtectedId, 0, 0);
        ImGui.SameLine();
        if (ImGui.Button("Add item ID") && newProtectedId > 0)
        {
            config.ProtectedItemIds.Add((uint)newProtectedId);
            config.Normalize();
            Plugin.SaveConfig();
            newProtectedId = 0;
        }

        if (newProtectedId > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Grey, GameData.ItemName((uint)newProtectedId));
        }

        ImGui.Spacing();
        uint? remove = null;
        using (var table = ImRaii.Table("##protected", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV))
        {
            if (table)
            {
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("ID", ImGuiTableColumnFlags.WidthFixed, 60);
                ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 60);
                ImGui.TableHeadersRow();

                foreach (var itemId in config.ProtectedItemIds)
                {
                    using var rowId = ImRaii.PushId((int)itemId);
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.Text(GameData.ItemName(itemId));
                    ImGui.TableNextColumn();
                    ImGui.Text(itemId.ToString());
                    ImGui.TableNextColumn();
                    if (ImGui.SmallButton("Remove"))
                        remove = itemId;
                }
            }
        }

        if (remove is { } toRemove)
        {
            config.ProtectedItemIds.Remove(toRemove);
            Plugin.SaveConfig();
        }
    }

    private static void DrawSettingsTab()
    {
        using var tab = ImRaii.TabItem("Settings");
        if (!tab)
            return;

        var config = Plugin.Config;

        var skipGearsets = config.SkipGearsetItems;
        if (ImGui.Checkbox("Never discard items used in a gearset", ref skipGearsets))
        {
            config.SkipGearsetItems = skipGearsets;
            Plugin.SaveConfig();
        }

        var protectRelics = config.ProtectRelics;
        if (ImGui.Checkbox("Never discard relic (purple) gear", ref protectRelics))
        {
            config.ProtectRelics = protectRelics;
            Plugin.SaveConfig();
        }

        var delay = config.DiscardDelayMs;
        ImGui.SetNextItemWidth(120);
        if (ImGui.InputInt("Pause between discards (ms)", ref delay, 50, 200))
        {
            config.DiscardDelayMs = Math.Clamp(delay, 100, 5000);
            Plugin.SaveConfig();
        }

        ImGui.Spacing();
        ImGui.TextColored(Grey, "Soul crystals are always skipped. Discarding stops automatically in combat, duties and cutscenes.");
    }
}
