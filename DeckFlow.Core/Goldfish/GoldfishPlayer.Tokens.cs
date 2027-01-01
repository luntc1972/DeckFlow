using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Maintains typed resource tokens and pays their supported activation or sacrifice costs.</summary>
internal sealed partial class GoldfishPlayer
{
    /// <summary>Describes a resource token's modeled activation cost, result amount, and usage limit.</summary>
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

    /// <summary>Counts the tokens of a type currently eligible for their own modeled ability.</summary>
    internal int TokenCount(GoldfishTokenType type) => _trackArtifactTokens
        ? Board.Count(permanent => CanSpendToken(permanent, type))
        : _tokens[(int)type];

    /// <summary>Counts controlled tokens that are not currently creatures.</summary>
    internal int NoncreatureTokenCount() => _trackArtifactTokens
        ? Board.Count(permanent => permanent.ResourceToken is not null && !permanent.Creature && !permanent.Removed)
        : _tokens.Sum();

    /// <summary>Chooses a resource token using the pilot's life, hand, and available mana.</summary>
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

    /// <summary>Counts all controlled resource tokens of a type, including tapped copies.</summary>
    internal int ResourceTokenCount(GoldfishTokenType type) => _trackArtifactTokens
        ? Board.Count(permanent => permanent.ResourceToken == type)
        : _tokens[(int)type];

    /// <summary>Adjusts the token count through its pooled or physical representation.</summary>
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

    /// <summary>Pays a typed sacrifice cost if enough tokens exist, then resolves sacrifice listeners.</summary>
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

    // Annihilator sacrifices a simultaneous batch. Pooled resources are zero-value
    // permanents and need no battlefield objects, even for a very large pool.
    private void SacrificeCheapestPermanents(int count)
    {
        Span<int> pooled = stackalloc int[_tokens.Length];
        pooled.Clear();
        if (!_trackArtifactTokens)
        {
            for (int i = 0; i < _tokens.Length && count > 0; i++)
            {
                pooled[i] = Math.Min(_tokens[i], count);
                count -= pooled[i];
                if (pooled[i] > 0)
                {
                    QueueResourceSacrifices((GoldfishTokenType)i, pooled[i]);
                }
            }
        }

        var chosen = Board.Where(piece => !piece.Removed)
            .OrderBy(piece => piece.Card.ManaValue)
            .ThenBy(piece => piece.Id >= 0)
            .Take(count).ToArray();
        foreach (var piece in chosen)
        {
            if (piece.ResourceToken is { } resource)
            {
                QueueResourceSacrifices(resource, 1);
            }
            else if (piece.Id < 0)
            {
                QueueTrigger(Trigger.TokenSacrificed, piece);
            }
            else if (piece.Artifact)
            {
                for (int i = 0; i < _tokens.Length; i++)
                {
                    var type = (GoldfishTokenType)i;
                    if (piece.Card.Subtypes.Contains(type.ToString(), StringComparer.OrdinalIgnoreCase))
                    {
                        var trigger = type == GoldfishTokenType.Clue ? Trigger.ClueSacrificed : Trigger.TokenSacrificed;
                        QueueTrigger(trigger, piece, tokenType: type);
                    }
                }
            }
        }
        if (chosen.Any(piece => piece.Creature))
        {
            QueueCreatureDeaths(chosen.Where(piece => piece.Creature).ToArray());
        }

        for (int i = 0; i < pooled.Length; i++)
        {
            _tokens[i] -= pooled[i];
        }
        PutInGraveyard(chosen);
        ResolveTriggers();
    }

    /// <summary>Use available Food tokens before sacrificing other Food artifacts, including tapped Foods.</summary>
    internal bool TrySacrificeFoods(int count, bool spend)
    {
        int tokens = ResourceTokenCount(GoldfishTokenType.Food);
        if (count <= 0)
        {
            return false;
        }
        if (tokens >= count)
        {
            return !spend || TrySacrificeTokens(GoldfishTokenType.Food, count);
        }

        static bool OtherFood(Permanent piece) => !piece.Removed && piece.Artifact && piece.ResourceToken is null
            && piece.Card.Subtypes.Contains("Food", StringComparer.OrdinalIgnoreCase);

        int needed = count - tokens;
        if (Board.Count(OtherFood) < needed)
        {
            return false;
        }
        if (!spend)
        {
            return true;
        }

        var foods = Board.Where(OtherFood)
            .OrderBy(piece => piece.Id >= 0 && Policy.IsPiece(piece.Id))
            .ThenBy(piece => piece.Card.ManaValue)
            .Take(needed).ToArray();
        // Sacrifice and death listeners see the entire batch before objects leave.
        QueueResourceSacrifices(GoldfishTokenType.Food, tokens);
        if (_hasTokenEvents)
        {
            foreach (var food in foods)
            {
                QueueTrigger(Trigger.TokenSacrificed, food, tokenType: GoldfishTokenType.Food);
            }
        }
        if (BatchDeaths)
        {
            QueueCreatureDeaths(foods.Where(piece => piece.Creature).ToArray());
        }
        RemoveResourceTokens(GoldfishTokenType.Food, tokens, requiresAbilityPayment: false);
        PutInGraveyard(foods);
        ResolveTriggers();
        return true;
    }

    /// <summary>Removes resource tokens eligible for the stated cost.</summary>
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

    /// <summary>Checks whether a tracked resource token can pay for its own modeled ability.</summary>
    private bool CanSpendToken(Permanent permanent, GoldfishTokenType type) =>
        permanent.ResourceToken == type && (type == GoldfishTokenType.Clue || (!permanent.Tapped && Ready(permanent)));

    /// <summary>Creates physical battlefield resources with the requested tap state.</summary>
    private void AddTrackedTokens(GoldfishTokenType type, int count, bool tapped)
    {
        GoldfishCard card = ArtifactTokens[(int)type];
        for (int index = 0; index < count; index++)
        {
            Board.Add(new Permanent(card, -1, Driver.Turn, false, tapped, 0, Driver.OwnTurns) { ResourceToken = type });
        }
    }

    /// <summary>Materializes pooled resources before play begins tracking individual tokens.</summary>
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

    /// <summary>Counts active Academy Manufactor replacement effects.</summary>
    private int CountManufactorReplacements() => _hasArtifactTokenReplacement
        ? Board.Count(source => !source.Removed && source.Card.Effects.Any(effect =>
            effect.Kind == EffectKind.ReplaceClueFoodTreasure && source.IsActive(effect))) : 0;

    /// <summary>Creates a resource token batch after applying the supported replacement effects.</summary>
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

    /// <summary>Places each typed token in the batch and queues the resulting creation events.</summary>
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

    /// <summary>Publishes the correct sacrifice events for the resource type and quantity.</summary>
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

    /// <summary>Publishes Treasure sacrifice events after the mana payment is committed.</summary>
    internal void TreasurePaymentCommitted(int count) =>
        QueueTokenEvents(Trigger.TokenSacrificed, GoldfishTokenType.Treasure, count);

    /// <summary>Attempts the pilot's standard Clue activations.</summary>
    internal void UseClues() => UseTokens(GoldfishTokenType.Clue);

    /// <summary>Spend one resource before combat when evasion can improve an attack.</summary>
    private void UseTokenForEvasion()
    {
        if (!_models.HasPrecombatEvasion)
        {
            return;
        }
        foreach (var source in Board)
        {
            foreach (var effect in source.Card.Effects)
            {
                if (effect.Evasion is not { BeforeCombat: true } grant || !source.IsActive(effect) || source.Removed)
                {
                    continue;
                }
                var type = effect.Trigger == Trigger.ClueSacrificed ? GoldfishTokenType.Clue : effect.TokenType!.Value;
                if (TokenCount(type) > 0 && ((source.Creature && Ready(source) && !source.Tapped && !source.TemporaryUnblockable)
                    || (grant.OptionalAlly && PickEvasionTarget(source) is not null)))
                {
                    UseTokens(type, limit: 1, reserve: Policy.TableReserve());
                    return;
                }
            }
        }
    }

    /// <summary>Preserves Food for mana and later plays once the table pilot has recovered its starting life, unless consuming it triggers a payoff.</summary>
    private void UseFoodAfterCombat()
    {
        if (Driver is not TableGame.Seat)
        {
            UseTokens(GoldfishTokenType.Food);
            return;
        }

        if (TokenCount(GoldfishTokenType.Food) == 0)
        {
            return;
        }

        bool payoff = Board.Exists(source => !source.Removed && source.Card.Effects.Any(effect =>
            source.IsActive(effect) && (effect.Trigger == Trigger.LifeGained
                || effect.Trigger == Trigger.TokenSacrificed && effect.Evasion is null
                && effect.TokenType is null or GoldfishTokenType.Food)));
        int needed = (int)Math.Ceiling(Math.Max(0, PodRules.StartingLife - Driver.Life)
            / TokenUses[(int)GoldfishTokenType.Food].ResultAmount);
        // Keep enough activations to recover life. A replenishing reward alone should not
        // spend the entire turn converting Food into more Food and Treasure.
        int limit = payoff ? int.MaxValue : needed;
        if (payoff && Driver is TableGame.Seat { Game.StackPilot.UseCardModels: true })
        {
            limit = Math.Max(needed, GoldfishPolicy.ActivationLimit);
        }
        UseTokens(GoldfishTokenType.Food, limit: limit);
    }

    /// <summary>Pays for and resolves the selected resource token abilities up to the usage limit.</summary>
    internal void UseTokens(GoldfishTokenType type, int limit = int.MaxValue, Cost? reserve = null)
    {
        TokenUse use = TokenUses[(int)type];
        for (int used = 0; used < Math.Min(limit, use.Limit) && TokenCount(type) > 0 && !Driver.Finished
            && !Policy.PassOnOptionalActions && _triggers?.HasRoom != false; used++)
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
                if (Driver is TableGame.Seat { Game.StackPilot: { UseCardModels: true } stack })
                {
                    stack.FinishModelAction();
                }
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

    /// <summary>Queues typed token events while relevant listeners and queue capacity remain.</summary>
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
