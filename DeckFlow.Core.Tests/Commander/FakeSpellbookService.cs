using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services;

namespace DeckFlow.Core.Tests.Commander;

internal sealed class FakeSpellbookService(CommanderSpellbookResult? comboResult) : ICommanderSpellbookService
{
    public static FakeSpellbookService Found { get; } = new(new(
        [new(["Exquisite Blood", "Sanguine Bond"], ["Infinite life loss"], "Gain life or make an opponent lose life.")],
        []));

    public static FakeSpellbookService None { get; } = new(new([], []));

    public static FakeSpellbookService Unavailable { get; } = new(null);

    public Task<CommanderSpellbookResult?> FindCombosAsync(
        IReadOnlyList<DeckEntry> entries,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(comboResult);
}
