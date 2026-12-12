using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace ArmoryCleaner;

/// <summary>
/// Opens the game's own discard confirmation for one item. Nothing is clicked for you:
/// the item is only discarded if you press Yes in the game's prompt.
/// </summary>
internal static unsafe class Discarder
{
    /// <summary>
    /// Asks the game to discard the item; it shows its own Yes/No prompt. Returns an error message, or null.
    /// No combat or duty checks here: the game decides whether a discard is allowed, as it does from the inventory.
    /// </summary>
    public static string? OpenConfirmation(Candidate candidate)
    {
        if (!Plugin.ClientState.IsLoggedIn)
            return "Not logged in.";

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
