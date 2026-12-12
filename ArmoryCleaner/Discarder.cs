using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace ArmoryCleaner;

/// <summary>
/// Opens the game's own discard confirmation for one item. Nothing is clicked for you:
/// the item is only discarded if you press Yes in the game's prompt.
/// </summary>
internal static unsafe class Discarder
{
    public static bool IsBlocked(out string reason)
    {
        reason = string.Empty;
        if (!Plugin.ClientState.IsLoggedIn) reason = "Not logged in.";
        else if (Plugin.Condition[ConditionFlag.InCombat]) reason = "You are in combat.";
        else if (Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56] || Plugin.Condition[ConditionFlag.BoundByDuty95])
            reason = "You are in a duty.";
        else if (Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51])
            reason = "Zoning.";
        else if (Plugin.Condition[ConditionFlag.OccupiedInQuestEvent] || Plugin.Condition[ConditionFlag.OccupiedInCutSceneEvent] || Plugin.Condition[ConditionFlag.WatchingCutscene])
            reason = "You are in a cutscene or event.";
        return reason.Length > 0;
    }

    /// <summary>Asks the game to discard the item; it shows its own Yes/No prompt. Returns an error message, or null.</summary>
    public static string? OpenConfirmation(Candidate candidate)
    {
        if (IsBlocked(out var reason))
            return reason;

        var manager = InventoryManager.Instance();
        var context = AgentInventoryContext.Instance();
        if (manager == null || context == null)
            return "The game isn't ready.";

        var container = manager->GetInventoryContainer(candidate.Container);
        var item = container == null ? null : container->GetInventorySlot(candidate.Slot);
        if (item == null || item->ItemId != candidate.ItemId)
            return $"{candidate.Name} has moved since the scan. Scan again.";

        var inventoryAgent = AgentModule.Instance()->GetAgentByInternalId(AgentId.Inventory);
        var addonId = inventoryAgent == null ? 0u : inventoryAgent->GetAddonId();
        context->DiscardItem(item, candidate.Container, candidate.Slot, addonId);
        return null;
    }
}
