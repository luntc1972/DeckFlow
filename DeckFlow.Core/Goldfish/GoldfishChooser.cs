namespace DeckFlow.Core.Goldfish;

internal enum GoldfishDecisionKind { Cast, Tutor, OpeningHand }
internal enum GoldfishCastingPass { None, Main, AfterCombat }

/// <summary>Identifies one available action at a pilot decision.</summary>
internal sealed record GoldfishOption(int Id, string Name, int? ManaLeft = null)
{
    internal const int HoldId = -1;
    internal const int KeepId = 0;
}

/// <summary>Captures the choice point and its available actions.</summary>
internal sealed record GoldfishDecision(int Number, GoldfishDecisionKind Kind, int Turn, GoldfishCastingPass Pass,
    int DefaultId, IReadOnlyList<GoldfishOption> Options, GoldfishThreat Threat,
    GoldfishOpeningHand OpeningHand = default);

/// <summary>Represents a candidate hand for a keep or mulligan decision.</summary>
internal readonly record struct GoldfishOpeningHand(int Lands, int CheapMana, int CardsKept);

/// <summary>Provides the pilot’s selection and game completion hooks.</summary>
internal abstract class GoldfishChooser
{
    internal GoldfishSituation Situation { get; } = new();

    /// <summary>Selects one available action at this decision point.</summary>
    internal abstract int Choose(GoldfishDecision decision);

    /// <summary>Receives the outcome when the game is complete.</summary>
    internal virtual void Complete()
    {
    }
}

/// <summary>Records pilot choices for subsequent comparison and replay.</summary>
internal sealed class GoldfishRecorder(Random random, Func<GoldfishDecision, int>? policy = null) : GoldfishChooser
{
    internal int Decisions { get; private set; }
    internal GoldfishDecision? Sample { get; private set; }

    /// <summary>Records the selected action and available alternatives.</summary>
    internal override int Choose(GoldfishDecision decision)
    {
        int choice = policy?.Invoke(decision) ?? decision.DefaultId;
        if (random.Next(++Decisions) == 0)
        {
            Sample = decision with { DefaultId = choice };
        }

        return choice;
    }

    /// <summary>Chooses a different legal option for a comparison run.</summary>
    internal GoldfishOption PickAlternative(GoldfishDecision decision)
    {
        var alternatives = decision.Options.Where(option => option.Id != decision.DefaultId).ToArray();
        return alternatives[random.Next(alternatives.Length)];
    }
}

/// <summary>Replays recorded decisions in a later game.</summary>
internal sealed class GoldfishReplay(GoldfishDecision expected, int forcedId,
    Func<GoldfishDecision, int>? policy = null) : GoldfishChooser
{
    private bool _forced;

    /// <summary>Matches the current decision to the action selected for replay.</summary>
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

    /// <summary>Finalizes replay bookkeeping at the end of the game.</summary>
    internal override void Complete()
    {
        if (!_forced)
        {
            throw new InvalidOperationException("Replay did not reach the recorded goldfish decision.");
        }
    }
}
