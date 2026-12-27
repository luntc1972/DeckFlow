using DeckFlow.Core.CutLab;
using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Web.Services.Goldfish;

/// <inheritdoc />
public sealed class SwapInteractionService(ICutLabFloorResolver floorResolver) : ISwapInteractionService
{
    private const InteractionJob Answers = InteractionJob.StopSpell | InteractionJob.RemoveOne | InteractionJob.ClearBoard;

    /// <inheritdoc />
    public InteractionSummary Summarize(IReadOnlyList<DeckCardEntry> entries, int bracket,
        IReadOnlyDictionary<string, (InteractionJob Jobs, InteractionTarget Hits)>? ownerCorrections = null)
    {
        var corrections = ownerCorrections is null ? null
            : new Dictionary<string, (InteractionJob Jobs, InteractionTarget Hits)>(ownerCorrections, StringComparer.OrdinalIgnoreCase);
        List<InteractionCard> cards = [];
        List<string> unclear = [];
        List<string> commanderNames = [];
        double commanderManaValue = 0;
        int librarySize = 0;
        int libraryAnswers = 0;
        var mode = CutLabRoleAssigner.ResolveMode(string.Empty);

        foreach (var entry in entries)
        {
            CardFact fact = ScryfallCardFactMapper.ToCardFact(entry.Card, entry.Quantity, entry.IsCommander);
            if (entry.IsCommander)
            {
                commanderNames.Add(fact.Name);
                commanderManaValue = Math.Max(commanderManaValue, fact.ManaValue);
            }
            else
            {
                librarySize += entry.Quantity;
            }

            var roles = new HashSet<string>(CutLabRoleAssigner.AssignRoles(fact, [], mode), StringComparer.Ordinal);
            if (entry.Card.CardFaces is { Count: > 1 } faces)
            {
                foreach (var face in faces.Skip(1))
                {
                    roles.UnionWith(CutLabRoleAssigner.AssignRoles(fact with
                    {
                        TypeLine = face.TypeLine ?? string.Empty,
                        FrontFaceOracleText = face.OracleText ?? string.Empty
                    }, [], mode));
                }
            }

            (InteractionJob Jobs, InteractionTarget Hits)? owner = null;
            if (corrections is not null && corrections.TryGetValue(fact.Name, out var correction))
            {
                owner = correction;
            }

            InteractionCard? card = InteractionReader.Read(entry, roles.ToArray(), owner);
            if (owner is null && ((card?.Jobs ?? InteractionJob.None) & Answers) == 0
                && (roles.Contains(CutLabRoleKeys.InteractionTargeted) || roles.Contains(CutLabRoleKeys.InteractionMass)))
            {
                unclear.Add(fact.Name);
            }

            if (card is null)
            {
                continue;
            }

            cards.AddRange(Enumerable.Repeat(card, entry.Quantity));
            if (!entry.IsCommander && (card.Jobs & Answers) != 0)
            {
                libraryAnswers += entry.Quantity;
            }
        }

        var state = new CutLabState
        {
            BracketScale = ManabaseBaselineScale.December2026,
            Commander = commanderNames.FirstOrDefault() ?? string.Empty,
            Intent = new CutLabIntent { Bracket = bracket }
        };
        var floors = floorResolver.Resolve(state, commanderManaValue, commanderNames)
            .Where(floor => floor.Role is CutLabRoleKeys.InteractionTargeted or CutLabRoleKeys.InteractionMass or CutLabRoleKeys.Protection)
            .ToDictionary(floor => floor.Role, floor => floor.Floor, StringComparer.Ordinal);

        return new InteractionSummary(cards,
            Enum.GetValues<InteractionJob>().Where(job => job != InteractionJob.None)
                .ToDictionary(job => job, job => cards.Count(card => (card.Jobs & job) != 0)),
            Enum.GetValues<InteractionTarget>().Where(target => target != InteractionTarget.None)
                .ToDictionary(target => target, target => cards.Count(card => (card.Hits & target) != 0)),
            Hypergeometric.AtLeast(librarySize, libraryAnswers, Math.Min(librarySize, 10), 1),
            Hypergeometric.AtLeast(librarySize, libraryAnswers, Math.Min(librarySize, 13), 1),
            floors, unclear);
    }
}
