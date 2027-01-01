namespace DeckFlow.Core.Goldfish;

/// <summary>Implements investigation, token creation batches, and supported Food sacrifice payments.</summary>
internal sealed partial class GoldfishPlayer
{
    /// <summary>Captures the resource and board state used to validate an investigation result.</summary>
    private sealed record InvestigationSnapshot(int[] Replacements, IReadOnlyList<Permanent> Listeners,
        IReadOnlyList<Permanent> CounterTargets);

    private InvestigationSnapshot? _investigationSnapshot;
    private bool _reserveMandatoryDraws;
    private int _reservedDraws;

    // Bounded replay reserves every mandatory draw.
    /// <summary>Checks whether optional draws can be made without exhausting the remaining library.</summary>
    internal bool CanDrawOptionally(int count) => !_reserveMandatoryDraws
        && Library.Length >= count + _reservedDraws;

    /// <summary>Completes entry for one creature token and applies the configured batch additions.</summary>
    internal void CreatureTokenEntered(Permanent creature, ResourceBatch additions)
    {
        QueueCreatureEntered(creature, isToken: true);
        FinishCreatureTokenBatch(additions, creature.Tapped);
    }

    /// <summary>Completes entry for a creature token batch and applies its supported replacements.</summary>
    internal void CreatureTokensEntered(IReadOnlyList<Permanent> creatures, ResourceBatch additions)
    {
        foreach (Permanent creature in creatures)
        {
            QueueCreatureEntered(creature, isToken: true);
        }

        FinishCreatureTokenBatch(additions);
    }

    /// <summary>Publishes the completed batch after its tokens and extra resources are placed.</summary>
    internal void FinishCreatureTokenBatch(ResourceBatch additions, bool tapped = false)
    {
        if (!additions.Empty)
        {
            MakeArtifactTokens(additions, tapped, reportBatch: false);
        }
        if (HasTokenBatchEvents)
        {
            QueueTrigger(GoldfishCard.Trigger.TokenBatchEntered);
        }

        ResolveTriggers();
    }

    /// <summary>Creates Clues for the requested investigations and applies their creation events.</summary>
    internal void Investigate(int count)
    {
        if (count <= 1 || (!_hasAnyTokenEvents && !_hasTokenEvents && !_hasOtherPermanentEntryEvents && !HasTokenBatchEvents
            && CreatureBatchAdditions().Empty))
        {
            MakeTokens(GoldfishTokenType.Clue, count);
            return;
        }

        if (_triggers?.IsResolving != true)
        {
            InvestigateSeparately(count);
            return;
        }

        // Queued reactions cannot resolve here. The new artifact tokens cannot be
        // listeners, counter targets, or replacement sources during these investigations.
        _investigationSnapshot = new InvestigationSnapshot(_models.TokenReplacements.Select(CountReplacements).ToArray(),
            Board.Where(source => !source.Land && source.Card.Effects.Count > 0).ToArray(),
            Board.Where(source => source.Creature && !source.Removed).ToArray());
        try
        {
            InvestigateSeparately(count);
        }
        finally
        {
            _investigationSnapshot = null;
        }
    }

    /// <summary>Processes each investigation as its own token creation event.</summary>
    private void InvestigateSeparately(int count)
    {
        for (int i = 0; i < count && !Driver.Finished; i++)
        {
            MakeTokens(GoldfishTokenType.Clue, 1);
        }
    }

    /// <summary>Reserves the full draw while the Food sacrifice triggers resolve.</summary>
    internal bool TryPayFoodForDraw(int count, int draws, bool reserveMandatoryDraws = false)
    {
        if (count <= 0 || draws <= 0 || !CanDrawOptionally(draws))
        {
            return false;
        }
        bool previous = _reserveMandatoryDraws;
        _reserveMandatoryDraws = reserveMandatoryDraws;
        _reservedDraws += draws;
        try
        {
            bool paid = TrySacrificeTokens(GoldfishTokenType.Food, count);
            if (paid && Driver is TableGame.Seat { Game.StackPilot: { } stack })
            {
                // Preserve draw capacity until all sacrifice triggers settle.
                stack.FinishModelAction();
            }
            return paid;
        }
        finally
        {
            _reserveMandatoryDraws = previous;
            _reservedDraws -= draws;
        }
    }
}
