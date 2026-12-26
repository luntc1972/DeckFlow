namespace DeckFlow.Core.Goldfish;

internal enum GoldfishDecisionKind { Cast, Tutor, OpeningHand }
internal enum GoldfishCastingPass { None, Main, AfterCombat }

internal sealed record GoldfishOption(int Id, string Name, int? ManaLeft = null);

internal sealed record GoldfishDecision(int Number, GoldfishDecisionKind Kind, int Turn, GoldfishCastingPass Pass,
    int DefaultId, IReadOnlyList<GoldfishOption> Options, GoldfishThreat Threat);

internal abstract class GoldfishChooser
{
    internal GoldfishSituation Situation { get; } = new();

    internal abstract int Choose(GoldfishDecision decision);

    internal virtual void Complete()
    {
    }
}

internal sealed class GoldfishRecorder(Random random) : GoldfishChooser
{
    internal int Decisions { get; private set; }
    internal GoldfishDecision? Sample { get; private set; }
    internal Dictionary<GoldfishChoice, int> LegalDecisions { get; } = [];

    internal override int Choose(GoldfishDecision decision)
    {
        if (random.Next(++Decisions) == 0)
        {
            Sample = decision;
        }

        foreach (var choice in decision.Options.Select(option => GoldfishChoice.From(decision, option)).Distinct())
        {
            LegalDecisions[choice] = LegalDecisions.GetValueOrDefault(choice) + 1;
        }

        return decision.DefaultId;
    }

    internal GoldfishOption PickAlternative(GoldfishDecision decision)
    {
        var alternatives = decision.Options.Where(option => option.Id != decision.DefaultId).ToArray();
        return alternatives[random.Next(alternatives.Length)];
    }
}

internal sealed class GoldfishReplay(GoldfishDecision expected, int forcedId) : GoldfishChooser
{
    private bool _forced;

    internal override int Choose(GoldfishDecision decision)
    {
        if (decision.Number < expected.Number && !_forced)
        {
            return decision.DefaultId;
        }

        if (decision.Number == expected.Number)
        {
            if (_forced || decision.Kind != expected.Kind || decision.Turn != expected.Turn
                || decision.Pass != expected.Pass || decision.DefaultId != expected.DefaultId
                || !decision.Options.Select(option => option.Id).SequenceEqual(expected.Options.Select(option => option.Id))
                || forcedId == decision.DefaultId || !decision.Options.Any(option => option.Id == forcedId))
            {
                throw new InvalidOperationException("Replay did not match the recorded goldfish decision.");
            }

            _forced = true;
            return forcedId;
        }

        Complete();
        return decision.DefaultId;
    }

    internal override void Complete()
    {
        if (!_forced)
        {
            throw new InvalidOperationException("Replay did not reach the recorded goldfish decision.");
        }
    }
}
