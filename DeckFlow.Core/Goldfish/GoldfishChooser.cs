namespace DeckFlow.Core.Goldfish;

internal enum GoldfishDecisionKind { Cast, Tutor, OpeningHand }
internal enum GoldfishCastingPass { None, Main, AfterCombat }

internal sealed record GoldfishOption(int Id, string Name, int? ManaLeft = null)
{
    internal const int HoldId = -1;
    internal const int KeepId = 0;
}

internal sealed record GoldfishDecision(int Number, GoldfishDecisionKind Kind, int Turn, GoldfishCastingPass Pass,
    int DefaultId, IReadOnlyList<GoldfishOption> Options, GoldfishThreat Threat,
    GoldfishOpeningHand OpeningHand = default);

internal readonly record struct GoldfishOpeningHand(int Lands, int CheapMana, int CardsKept);

internal abstract class GoldfishChooser
{
    internal GoldfishSituation Situation { get; } = new();

    internal abstract int Choose(GoldfishDecision decision);

    internal virtual void Complete()
    {
    }
}

internal sealed class GoldfishRecorder(Random random, Func<GoldfishDecision, int>? policy = null) : GoldfishChooser
{
    internal int Decisions { get; private set; }
    internal GoldfishDecision? Sample { get; private set; }

    internal override int Choose(GoldfishDecision decision)
    {
        int choice = policy?.Invoke(decision) ?? decision.DefaultId;
        if (random.Next(++Decisions) == 0)
        {
            Sample = decision with { DefaultId = choice };
        }

        return choice;
    }

    internal GoldfishOption PickAlternative(GoldfishDecision decision)
    {
        var alternatives = decision.Options.Where(option => option.Id != decision.DefaultId).ToArray();
        return alternatives[random.Next(alternatives.Length)];
    }
}

internal sealed class GoldfishReplay(GoldfishDecision expected, int forcedId,
    Func<GoldfishDecision, int>? policy = null) : GoldfishChooser
{
    private bool _forced;

    internal override int Choose(GoldfishDecision decision)
    {
        int choice = policy?.Invoke(decision) ?? decision.DefaultId;
        if (decision.Number < expected.Number && !_forced)
        {
            return choice;
        }

        if (decision.Number == expected.Number)
        {
            if (_forced || decision.Kind != expected.Kind || decision.Turn != expected.Turn
                || decision.Pass != expected.Pass || choice != expected.DefaultId
                || !decision.Options.Select(option => option.Id).SequenceEqual(expected.Options.Select(option => option.Id))
                || forcedId == choice || !decision.Options.Any(option => option.Id == forcedId))
            {
                throw new InvalidOperationException("Replay did not match the recorded goldfish decision.");
            }

            _forced = true;
            return forcedId;
        }

        Complete();
        return choice;
    }

    internal override void Complete()
    {
        if (!_forced)
        {
            throw new InvalidOperationException("Replay did not reach the recorded goldfish decision.");
        }
    }
}
