using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishStackPilot
{
    /// <summary>Choose a new legal target frame during resolution, or keep the original target.</summary>
    internal Func<int, int, int?>? ChooseCopyTarget { get; init; }

    private static bool SupportsCopySpell(GoldfishCard card) =>
        card is
        {
            Types: CardType.Instant,
            OracleText: "Copy target instant or sorcery spell. You may choose new targets for the copy.",
            CastingCost: { Generic: 0, Life: 0, IsPayable: true, HasX: false, Symbols.Count: 2 },
        }
        && card.CastingCost.Symbols.All(symbol => symbol is { Colors: ManaColor.Blue, GenericAlternative: 0 });

    private bool CanAnswerSpell(GoldfishCard answer, StackFrame<Item> target)
    {
        if (target.Payload.Source is not null || target.Payload.Station is not null)
        {
            return false;
        }

        // Copying arbitrary instructions needs their own target and resolution contracts.
        return CanCounter(answer)
            ? TableCounterspell.Matches(answer, Spell(target))
            : SupportsCopySpell(answer) && target.Payload.TargetId != 0 && IsCounter(Spell(target));
    }

    private StackOutcome ResolveCopySpell(StackFrame<Item> frame)
    {
        if (!_stack.TryGet(frame.Payload.TargetId, out var original) || !CanAnswerSpell(Spell(frame), original))
        {
            return StackOutcome.AllTargetsIllegal;
        }

        var spell = Spell(original);
        int targetId = original.Payload.TargetId;
        if (ChooseCopyTarget?.Invoke(frame.Controller, targetId) is int proposed
            && _stack.TryGet(proposed, out var candidate) && CanAnswerSpell(spell, candidate))
        {
            targetId = proposed;
        }

        // Put the copy above the remaining frames. It has no physical card, cast event or payment.
        int id = _stack.Commit(frame.Controller, new Item(-1, targetId, CopyOf: spell));
        if (id == 0)
        {
            return StackOutcome.Stopped;
        }
        if (RecordTrace)
        {
            _trace.Add($"Copy {id} cause={frame.Id} original={original.Id} seat={frame.Controller} target={targetId}");
        }
        return StackOutcome.Resolved;
    }
}
