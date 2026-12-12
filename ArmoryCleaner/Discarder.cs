using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace ArmoryCleaner;

/// <summary>
/// Discards a queue of items one at a time: asks the game to discard the item,
/// confirms the game's own Yes/No prompt, waits for the slot to empty, then moves on.
/// </summary>
public sealed unsafe class Discarder : IDisposable
{
    private enum Step
    {
        Idle,
        Issue,
        WaitForPrompt,
        WaitForRemoval,
        Pause,
    }

    private const int StepTimeoutMs = 3000;

    private readonly Queue<Candidate> queue = new();
    private Step step = Step.Idle;
    private Candidate? current;
    private long deadline;

    public bool IsRunning => step != Step.Idle;
    public int Total { get; private set; }
    public int Discarded { get; private set; }
    public int Skipped { get; private set; }
    public string Status { get; private set; } = string.Empty;

    public Discarder()
    {
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
    }

    public void Start(IEnumerable<Candidate> items)
    {
        if (IsRunning)
            return;

        queue.Clear();
        foreach (var item in items)
            queue.Enqueue(item);

        Total = queue.Count;
        Discarded = 0;
        Skipped = 0;
        if (Total == 0)
            return;

        Status = "Starting...";
        step = Step.Issue;
    }

    public void Stop(string reason = "Stopped.")
    {
        queue.Clear();
        current = null;
        step = Step.Idle;
        Status = reason;
    }

    private static bool IsBlocked(out string reason)
    {
        reason = string.Empty;
        if (!Plugin.ClientState.IsLoggedIn) reason = "Not logged in.";
        else if (Plugin.Condition[ConditionFlag.InCombat]) reason = "Stopped: you are in combat.";
        else if (Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56] || Plugin.Condition[ConditionFlag.BoundByDuty95])
            reason = "Stopped: you are in a duty.";
        else if (Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51])
            reason = "Stopped: zoning.";
        else if (Plugin.Condition[ConditionFlag.OccupiedInQuestEvent] || Plugin.Condition[ConditionFlag.OccupiedInCutSceneEvent] || Plugin.Condition[ConditionFlag.WatchingCutscene])
            reason = "Stopped: you are in a cutscene or event.";
        return reason.Length > 0;
    }

    private void OnUpdate(IFramework framework)
    {
        if (step == Step.Idle)
            return;

        try
        {
            Tick();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Discard failed");
            Stop("Stopped after an error. Check /xllog for details.");
        }
    }

    private void Tick()
    {
        var now = Environment.TickCount64;

        switch (step)
        {
            case Step.Issue:
                if (IsBlocked(out var reason))
                {
                    Stop(reason);
                    return;
                }

                if (!queue.TryDequeue(out current))
                {
                    Finish();
                    return;
                }

                // Make sure the slot still holds what the preview showed.
                if (GearScanner.ItemIdAt(current.Container, current.Slot) != current.ItemId)
                {
                    Skipped++;
                    Plugin.Log.Info($"Skipped {current.Name}: item moved since the scan.");
                    return; // try the next one on the next frame
                }

                if (!IssueDiscard(current))
                {
                    Stop("Stopped: the game would not start the discard. Open your inventory and try again.");
                    return;
                }

                Status = $"Discarding {current.Name}...";
                deadline = now + StepTimeoutMs;
                step = Step.WaitForPrompt;
                return;

            case Step.WaitForPrompt:
                if (TryConfirmPrompt(current!, out var wrongPrompt))
                {
                    deadline = now + StepTimeoutMs;
                    step = Step.WaitForRemoval;
                }
                else if (wrongPrompt)
                {
                    Stop("Stopped: a confirmation appeared that didn't mention the item, so I didn't click it.");
                }
                else if (now > deadline)
                {
                    Stop($"Stopped: no discard prompt appeared for {current!.Name}.");
                }

                return;

            case Step.WaitForRemoval:
                if (GearScanner.ItemIdAt(current!.Container, current.Slot) != current.ItemId)
                {
                    Discarded++;
                    Plugin.Log.Info($"Discarded {current.Name} (i{current.ItemLevel}).");
                    deadline = now + Math.Max(100, Plugin.Config.DiscardDelayMs);
                    step = Step.Pause;
                }
                else if (now > deadline)
                {
                    Stop($"Stopped: {current.Name} was not removed.");
                }

                return;

            case Step.Pause:
                if (now >= deadline)
                    step = Step.Issue;
                return;
        }
    }

    private void Finish()
    {
        step = Step.Idle;
        current = null;
        Status = $"Done. Discarded {Discarded} item(s)" + (Skipped > 0 ? $", skipped {Skipped}." : ".");
        Plugin.ChatGui.Print($"[Armory Cleaner] {Status}");
    }

    private static bool IssueDiscard(Candidate candidate)
    {
        var manager = InventoryManager.Instance();
        var context = AgentInventoryContext.Instance();
        if (manager == null || context == null)
            return false;

        var container = manager->GetInventoryContainer(candidate.Container);
        if (container == null)
            return false;

        var item = container->GetInventorySlot(candidate.Slot);
        if (item == null || item->ItemId != candidate.ItemId)
            return false;

        var inventoryAgent = AgentModule.Instance()->GetAgentByInternalId(AgentId.Inventory);
        var addonId = inventoryAgent == null ? 0u : inventoryAgent->GetAddonId();

        context->DiscardItem(item, candidate.Container, candidate.Slot, addonId);
        return true;
    }

    /// <summary>Clicks "Yes" on the game's discard prompt, only if it names the item.</summary>
    private static bool TryConfirmPrompt(Candidate candidate, out bool wrongPrompt)
    {
        wrongPrompt = false;
        var addonPtr = Plugin.GameGui.GetAddonByName("SelectYesno", 1);
        var addon = (AddonSelectYesno*)addonPtr.Address;
        if (addon == null || !addon->AtkUnitBase.IsVisible || addon->PromptText == null)
            return false;

        var prompt = addon->PromptText->NodeText.ToString();
        if (!prompt.Contains(candidate.Name, StringComparison.OrdinalIgnoreCase))
        {
            wrongPrompt = true;
            return false;
        }

        addon->AtkUnitBase.FireCallbackInt(0); // 0 = Yes
        return true;
    }
}
