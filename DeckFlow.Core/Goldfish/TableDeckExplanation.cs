using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Modeled win-plan contributions and interaction coverage for a deck in a table report.</summary>
/// <param name="FinishCards">Cards with effects that can build or deliver a modeled finish.</param>
/// <param name="ComboLines">Available combo lines and the pieces the simulator checks.</param>
/// <param name="InteractionCards">Recognized answers and whether the table simulator supports them.</param>
public sealed record TableDeckExplanation(
    IReadOnlyList<TableDeckExplanation.FinishCard> FinishCards,
    IReadOnlyList<IReadOnlyList<string>> ComboLines,
    IReadOnlyList<TableDeckExplanation.InteractionCard> InteractionCards)
{
    /// <summary>A card's modeled contributions and its overall reading status.</summary>
    /// <param name="Name">The card name.</param>
    /// <param name="Contributions">The card's modeled ways to support a finish.</param>
    /// <param name="ReadingStatus">Coverage of this card's rules text.</param>
    public sealed record FinishCard(string Name, IReadOnlyList<string> Contributions, GoldfishCardStatus ReadingStatus);

    /// <summary>An answer the table simulator recognizes.</summary>
    /// <param name="Name">The card name.</param>
    /// <param name="Role">The type of interaction.</param>
    /// <param name="Supported">Whether the table simulator can play this answer.</param>
    public sealed record InteractionCard(string Name, string Role, bool Supported);

    /// <summary>Summarizes the deck's modeled finishers and its interaction profiles.</summary>
    internal static TableDeckExplanation FromDeck(GoldfishDeck deck)
    {
        var finish = new List<FinishCard>();
        var interaction = new List<InteractionCard>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (GoldfishCard card in deck.Facts.Cards)
        {
            if (!seen.Add(card.Name))
            {
                continue;
            }

            var contributions = card.Effects.Select(FinishContribution).OfType<string>().ToList();
            if (TableGame.IsCounterDamageSource(card))
            {
                contributions.Add("turns +1/+1 counters into direct damage");
            }

            if (card.Station?.CreatureTier is not null)
            {
                contributions.Add("spacecraft combat after stationing");
            }

            if (contributions.Count > 0)
            {
                var distinct = contributions.Distinct().ToArray();
                finish.Add(new(card.Name, Array.AsReadOnly(distinct), card.ReadingStatus));
            }

            if (DescribeInteraction(card) is { } answer)
            {
                interaction.Add(answer);
            }
        }

        var combos = deck.Facts.ComboAttempts.Select(attempt => attempt.CardNames)
            .Where(pieces => pieces.All(seen.Contains))
            .DistinctBy(pieces => string.Join('\n', pieces.Order(StringComparer.OrdinalIgnoreCase)), StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new(finish.AsReadOnly(), Array.AsReadOnly(combos), interaction.AsReadOnly());
    }

    /// <summary>Describes an effect that contributes to a modeled finish.</summary>
    private static string? FinishContribution(Effect effect) => effect.Kind switch
    {
        EffectKind.Tokens when effect.ActivationForeshadowCost > 0 =>
            $"{effect.TokenPower}/{effect.Toughness ?? effect.TokenPower} {effect.TokenSubtypes} tokens for {effect.ActivationForeshadowCost} foreshadow counters",
        EffectKind.Tokens or EffectKind.Afterlife => "creature tokens",
        EffectKind.Mobilize or EffectKind.Myriad => "attacking tokens",
        EffectKind.AnimateArtifacts => $"turns noncreature artifacts into {effect.Amount}/{effect.Amount} attackers for the turn",
        EffectKind.HistoricFromTop => $"plays one historic card from the library and makes {effect.TokenType}",
        EffectKind.TeamPump or EffectKind.SourceCounter or EffectKind.Prowess or EffectKind.Exalted
            or EffectKind.BattleCry or EffectKind.DoubleStrike => "stronger attacks",
        EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss or EffectKind.DamageAnyTarget => "direct life loss",
        EffectKind.Infect or EffectKind.Toxic => "poison",
        _ => null,
    };

    /// <summary>Identifies a card's interaction role and whether the table simulator supports it.</summary>
    private static InteractionCard? DescribeInteraction(GoldfishCard card)
    {
        if (TableProtection.ProtectsPermanents(card))
        {
            return new(card.Name, "protect permanents from removal", true);
        }

        if (TableCounterspell.IsCounter(card))
        {
            return new(card.Name, "counterspell", TableCounterspell.IsSupported(card));
        }

        if (card.VariableSweep is not null)
        {
            return new(card.Name, "board clear", true);
        }

        string? role = card.TableInteraction.Kind switch
        {
            TableRemoval.Kind.Targeted => "targeted removal",
            TableRemoval.Kind.Sweep => "board clear",
            TableRemoval.Kind.PlayerBounce => "one opponent's board bounce",
            _ when card.IsSweeper => "board clear",
            _ when card.IsTargetedRemoval => "targeted removal",
            TableRemoval.Kind.Unsupported => "removal",
            _ when card.Answers != Answer.None => "protection",
            _ when card.OracleText.Split(['.', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Any(GoldfishAnswerWording.IsRemoval) => "targeted removal",
            _ => null,
        };
        return role is null ? null : new(card.Name, role, card.TableInteraction.IsSupported);
    }
}
