using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private sealed record TokenUse(Cost Cost, int ResultAmount, int Limit = int.MaxValue);

    private static readonly TokenUse[] TokenUses =
    [
        new(new Cost { Generic = 2 }, ResultAmount: 1, Limit: 5),
        new(new Cost { Generic = 2 }, ResultAmount: 3),
        new(new Cost { Generic = 1 }, ResultAmount: 1),
    ];

    private static readonly GoldfishCard[] ArtifactTokens = Enum.GetValues<GoldfishTokenType>()
        .Select(type => new GoldfishCard { Name = $"{type} token", IsPermanent = true, Types = CardType.Artifact })
        .ToArray();

    private readonly int[] _tokens = new int[ArtifactTokens.Length];
    private readonly bool _hasArtifactTokenReplacement;
    private bool _trackArtifactTokens;

    internal int TokenCount(GoldfishTokenType type) => _trackArtifactTokens
        ? Board.Count(permanent => CanSpendToken(permanent, type))
        : _tokens[(int)type];

    internal int NoncreatureTokenCount() => _trackArtifactTokens
        ? Board.Count(permanent => permanent.ResourceToken is not null && !permanent.Creature && !permanent.Removed)
        : _tokens.Sum();

    internal GoldfishTokenType ChooseClueFoodTreasure()
    {
        if (Mana.Available >= 2)
        {
            if (Driver.Life <= 3)
            {
                return GoldfishTokenType.Food;
            }

            if (Hand.Count == 0 && TopCard >= 0)
            {
                return GoldfishTokenType.Clue;
            }
        }

        return GoldfishTokenType.Treasure;
    }

    internal int ArtifactCount => Board.Count(permanent => permanent.Artifact && !permanent.Removed) + (_trackArtifactTokens ? 0 : _tokens.Sum());

    internal int ResourceTokenCount(GoldfishTokenType type) => _trackArtifactTokens
        ? Board.Count(permanent => permanent.ResourceToken == type)
        : _tokens[(int)type];

    internal void SetTokenCount(GoldfishTokenType type, int amount)
    {
        if (!_trackArtifactTokens)
        {
            _tokens[(int)type] = amount;
            return;
        }

        int change = amount - TokenCount(type);
        if (change > 0)
        {
            AddTrackedTokens(type, change, tapped: false);
        }
        else if (change < 0)
        {
            RemoveResourceTokens(type, -change, requiresAbilityPayment: true);
        }
    }

    internal bool TrySacrificeTokens(GoldfishTokenType type, int count)
    {
        if (count < 0 || ResourceTokenCount(type) < count)
        {
            return false;
        }

        if (count > 0)
        {
            RemoveResourceTokens(type, count, requiresAbilityPayment: false);
            QueueResourceSacrifices(type, count);
            ResolveTriggers();
        }

        return true;
    }

    private void RemoveResourceTokens(GoldfishTokenType type, int count, bool requiresAbilityPayment)
    {
        if (!_trackArtifactTokens)
        {
            _tokens[(int)type] -= count;
            return;
        }

        // Spend newly made resources first so older artifacts remain available for combat.
        for (int index = Board.Count - 1; index >= 0 && count > 0; index--)
        {
            Permanent token = Board[index];
            if (token.ResourceToken != type || (requiresAbilityPayment && !CanSpendToken(token, type)))
            {
                continue;
            }

            if (BatchDeaths && token.Creature)
            {
                QueueCreatureDeaths([token]);
            }

            RemoveFromBoard(token);
            count--;
        }
    }

    private bool CanSpendToken(Permanent permanent, GoldfishTokenType type) =>
        permanent.ResourceToken == type && (type == GoldfishTokenType.Clue || (!permanent.Tapped && Ready(permanent)));

    private void AddTrackedTokens(GoldfishTokenType type, int count, bool tapped)
    {
        GoldfishCard card = ArtifactTokens[(int)type];
        for (int index = 0; index < count; index++)
        {
            Board.Add(new Permanent(card, -1, Driver.Turn, false, tapped, 0, Driver.OwnTurns) { ResourceToken = type });
        }
    }

    private void TrackExistingResourceTokens()
    {
        // Decks with battlefield consumers track from the start. A direct tapped-token
        // producer can enable physical state for a deck that previously used aggregate counts.
        _trackArtifactTokens = true;
        for (int index = 0; index < ArtifactTokens.Length; index++)
        {
            AddTrackedTokens((GoldfishTokenType)index, _tokens[index], tapped: false);
        }

        Array.Clear(_tokens);
    }

    internal int Clues
    {
        get => TokenCount(GoldfishTokenType.Clue);
        set => SetTokenCount(GoldfishTokenType.Clue, value);
    }

    /// <summary>Counts active Bilbo replacements once per stable series of queued investigations.</summary>
    private int CountBilboReplacements() => _hasArtifactTokenReplacement
        ? Board.Count(source => !source.Removed && source.Card.Effects.Any(effect =>
            effect.Kind == EffectKind.ReplaceFoodWithFoodAndTreasure && source.IsActive(effect))) : 0;

    private int CountManufactorReplacements() => _hasArtifactTokenReplacement
        ? Board.Count(source => !source.Removed && source.Card.Effects.Any(effect =>
            effect.Kind == EffectKind.ReplaceClueFoodTreasure && source.IsActive(effect))) : 0;

    internal void MakeTokens(GoldfishTokenType type, int count, bool tapped = false, bool applyTook = true, bool reportBatch = true)
    {
        if (count <= 0)
        {
            return;
        }

        if (tapped && !_trackArtifactTokens)
        {
            TrackExistingResourceTokens();
        }

        Span<int> counts = stackalloc int[ArtifactTokens.Length];
        counts.Clear();
        counts[(int)type] = count;

        int extraFood = applyTook ? TookFoodReplacementCount : 0;
        if (extraFood == 0 && applyTook && _applyTookVendingFoodReplacement && tapped && type == GoldfishTokenType.Treasure)
        {
            extraFood = 1;
        }

        // Apply Took first, then let Manufactor replace all eligible artifacts in that event.
        counts[(int)GoldfishTokenType.Food] = checked(counts[(int)GoldfishTokenType.Food] + extraFood);
        if (_hasArtifactTokenReplacement)
        {
            int eligible = checked(counts[(int)GoldfishTokenType.Clue] + counts[(int)GoldfishTokenType.Food]
                + counts[(int)GoldfishTokenType.Treasure]);
            int replacements = _investigationSnapshot?.Manufactors ?? CountManufactorReplacements();
            if (replacements > 0 && eligible > 0)
            {
                // Each additional Manufactor replaces all three of the previous one's output tokens.
                for (int index = 1; index < replacements; index++)
                {
                    eligible = checked(eligible * 3);
                }

                counts[(int)GoldfishTokenType.Clue] = eligible;
                counts[(int)GoldfishTokenType.Food] = eligible;
                counts[(int)GoldfishTokenType.Treasure] = eligible;
            }
        }

        if (_hasArtifactTokenReplacement && counts[(int)GoldfishTokenType.Food] > 0)
        {
            // Apply Bilbo after Academy and Took so each resulting Food adds a Treasure to this batch.
            int replacements = _investigationSnapshot?.Bilbos ?? CountBilboReplacements();
            counts[(int)GoldfishTokenType.Treasure] = checked(counts[(int)GoldfishTokenType.Treasure]
                + counts[(int)GoldfishTokenType.Food] * replacements);
        }

        MakeArtifactTokens(counts, tapped, reportBatch);
    }

    private void MakeArtifactTokens(ReadOnlySpan<int> counts, bool tapped, bool reportBatch)
    {
        for (int index = 0; index < counts.Length; index++)
        {
            if (_trackArtifactTokens)
            {
                AddTrackedTokens((GoldfishTokenType)index, counts[index], tapped);
            }
            else
            {
                _tokens[index] += counts[index];
            }
        }

        bool queued = QueueAltarTokenEntries(counts);
        bool created = false;
        for (int index = 0; index < counts.Length; index++)
        {
            created |= counts[index] > 0;
            queued |= QueueTokenEvents(Trigger.TokenMade, (GoldfishTokenType)index, counts[index]);
            if (_hasAnyTokenEvents)
            {
                for (int token = 0; token < counts[index] && _triggers?.HasRoom == true; token++)
                {
                    QueueTrigger(Trigger.AnyTokenMade);
                    queued = true;
                }
            }
        }

        if (created && reportBatch && HasTokenBatchEvents)
        {
            QueueTrigger(Trigger.TokenBatchEntered);
            queued = true;
        }

        if (queued)
        {
            ResolveTriggers();
        }
    }

    private void QueueResourceSacrifices(GoldfishTokenType type, int count)
    {
        if (type == GoldfishTokenType.Clue)
        {
            for (int index = 0; index < count && _triggers?.HasRoom != false; index++)
            {
                QueueTrigger(Trigger.ClueSacrificed, tokenType: type);
            }
        }
        else
        {
            QueueTokenEvents(Trigger.TokenSacrificed, type, count);
        }
    }

    internal void TreasurePaymentCommitted(int count) =>
        QueueTokenEvents(Trigger.TokenSacrificed, GoldfishTokenType.Treasure, count);

    internal void UseClues() => UseTokens(GoldfishTokenType.Clue);

    private readonly bool _hasMarthaClueEvasion;

    private void UseClueForMartha()
    {
        if (_hasMarthaClueEvasion && TokenCount(GoldfishTokenType.Clue) > 0
            && Board.Any(creature => creature.Creature && !creature.Tapped && Ready(creature))
            && Board.Any(source => source.Card.Effects.Any(effect => effect.Kind == EffectKind.MarthaClueEvasion)))
        {
            UseTokens(GoldfishTokenType.Clue, limit: 1, reserve: Policy.TableReserve());
        }
    }

    internal void UseTokens(GoldfishTokenType type, int limit = int.MaxValue, Cost? reserve = null)
    {
        TokenUse use = TokenUses[(int)type];
        for (int used = 0; used < Math.Min(limit, use.Limit) && TokenCount(type) > 0 && !Driver.Finished && _triggers?.HasRoom != false; used++)
        {
            if (((type is GoldfishTokenType.Clue or GoldfishTokenType.Blood) && TopCard < 0)
                || (type == GoldfishTokenType.Blood && Hand.Count == 0)
                || !Mana.Pay(use.Cost, reserve: reserve ?? (type == GoldfishTokenType.Food ? Policy.TableReserve() : null)))
            {
                break;
            }

            RemoveResourceTokens(type, 1, requiresAbilityPayment: true);
            QueueResourceSacrifices(type, 1);
            if (type is GoldfishTokenType.Clue or GoldfishTokenType.Food)
            {
                // Sacrifice triggers from the cost resolve before the token ability.
                ResolveTriggers();
            }

            if (Driver.Finished)
            {
                break;
            }

            switch (type)
            {
                case GoldfishTokenType.Clue:
                    Draw(use.ResultAmount);
                    break;
                case GoldfishTokenType.Food:
                    GainLife(use.ResultAmount);
                    break;
                case GoldfishTokenType.Blood:
                    DiscardCards(1);
                    if (!Driver.Finished)
                    {
                        Draw(use.ResultAmount);
                    }
                    break;
            }

            if (type != GoldfishTokenType.Clue)
            {
                ResolveTriggers();
            }
        }
    }

    private bool QueueTokenEvents(Trigger trigger, GoldfishTokenType type, int count)
    {
        if (!_hasTokenEvents || count == 0)
        {
            return false;
        }

        for (int i = 0; i < count && _triggers?.HasRoom == true; i++)
        {
            QueueTrigger(trigger, tokenType: type);
        }

        return true;
    }
}
