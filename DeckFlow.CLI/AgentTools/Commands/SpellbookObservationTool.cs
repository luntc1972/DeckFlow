using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.CLI.AgentTools.Commands;

internal static class SpellbookObservationTool
{
    internal const string Name = "spellbook";
    internal const string Endpoint = "https://backend.commanderspellbook.com/find-my-combos";

    internal static async Task<AgentToolOutcome> RunAsync(
        IServiceProvider services, IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken,
        bool hasAmbiguousIdentity = false)
    {
        // Spellbook receives names; the observation already knows which names share a card ID.
        var combos = hasAmbiguousIdentity
            && services.GetRequiredService<ICommanderSpellbookService>() is CommanderSpellbookService spellbook
            ? await spellbook.FindCombosAsync(entries, cancellationToken, hasAmbiguousIdentity)
            : await services.GetRequiredService<ICommanderSpellbookService>().FindCombosAsync(entries, cancellationToken);
        return combos is null
            ? new AgentToolOutcome(null, null, [], "Spellbook combo data is unavailable.")
            : new AgentToolOutcome(new SpellbookObservationData(entries, combos), null, [], null);
    }
}
