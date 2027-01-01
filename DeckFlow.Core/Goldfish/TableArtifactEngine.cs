using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Connects validated artifact engines to finite table payoffs.</summary>
internal sealed partial class TableGame
{
    /// <summary>These replay projections require exactly one Clue, Food, and Treasure per matching input.</summary>
    private static bool ExpandsResources(GoldfishCard card)
    {
        int resources = GoldfishTokenReplacement.Bit(GoldfishTokenType.Clue)
            | GoldfishTokenReplacement.Bit(GoldfishTokenType.Food) | GoldfishTokenReplacement.Bit(GoldfishTokenType.Treasure);
        // The replay exempts this source from the unresolved-effects scan. Only its replacement is covered.
        return card.Types.HasFlag(CardType.Artifact) && card.OracleText.AsSpan().Trim().IndexOfAny('\r', '\n') < 0
            && card.Effects is [{ Trigger: Trigger.Continuous, MinimumCharge: 0, Replacement: { } rule }]
            && rule.Inputs == resources && rule.Outputs == resources;
    }

    private static readonly Regex UnresolvedMill = new(
        @"\b(?:graveyard from (?:anywhere|[^.\n]*library)|would be put into [^.\n]*graveyard|is milled|are milled)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Verify every role against an enabled ability before considering the registered payoff.</summary>
    internal static IEnumerable<string> LoopPayoffs(GoldfishComboPolicy.Loop loop, IReadOnlyList<GoldfishCard> cards)
    {
        bool Has(int role, Func<GoldfishCard, bool> capable) =>
            cards.Any(card => loop.Accepts(role, card) && capable(card));

        bool supported = loop.Activate switch
        {
            EffectKind.DoubleCreatureCounters => Has(0, DoublesCounters) && Has(1, InvestigatesForCounters)
                && Has(2, card => IsCounterFuel(card, loop.UseTreasures)),
            EffectKind.SacrificeArtifactForCounter => Has(0, SacrificesArtifactForCounter)
                && (loop.Pieces.Length == 2 ? Has(1, InvestigatesForCounters)
                    : Has(1, CreatesTreasureFromFood) && Has(2, ExpandsResources)),
            EffectKind.SacrificeFoodForDraw => Has(0, card => AddsFoodAndDrawsForFood(card, loop.FoodCost)) && Has(1, CreatesTreasureFromFood),
            _ => false,
        };
        if (!supported)
        {
            yield break;
        }

        if (loop.Activate != EffectKind.SacrificeFoodForDraw || cards.Any(IsTokenCounterSource))
        {
            foreach (string payoff in CounterDamagePayoffs(cards))
            {
                yield return payoff;
            }
        }
        foreach (string payoff in EntryMillPayoffs(cards))
        {
            yield return payoff;
        }
    }

    private static bool InvestigatesForCounters(GoldfishCard card) => card.IsCreature
        && card.Effects.Any(effect => effect is
        { Kind: EffectKind.InvestigateFromCounters, Trigger: Trigger.SelfCountersAdded, MinimumCharge: 0 })
        && card.Effects.Any(effect => effect is
        { Kind: EffectKind.OtherCreatureCounter, Trigger: Trigger.ClueSacrificed, Amount: 1, MinimumCharge: 0 });

    private static bool SacrificesArtifactForCounter(GoldfishCard card) => card.IsCreature
        && card.Types.HasFlag(CardType.Artifact) && card.Effects.Any(effect => effect is
        {
            Kind: EffectKind.SacrificeArtifactForCounter, Trigger: Trigger.Activation, Amount: 1, MinimumCharge: 0,
            ActivationCost: { Generic: 0, Symbols.Count: 0, Life: 0 }, ActivationTaps: false,
        });

    // The finite shortcut budgets one card per permanent. Other mill rates need a different bound.
    private static bool IsEntryMill(GoldfishCard card) => card.IsPermanent && card.Effects.Any(effect => effect is
    { Trigger: Trigger.OtherPermanentEnters, Kind: EffectKind.MillOpponents, Amount: 1, MinimumCharge: 0 });

    private static IEnumerable<string> EntryMillPayoffs(IReadOnlyList<GoldfishCard> cards) =>
        cards.Where(IsEntryMill).Select(card => card.Name).Distinct(StringComparer.OrdinalIgnoreCase);

    private static Permanent? FindEntryMill(GoldfishPlayer player, string name) =>
        player.Board.Find(piece => !piece.Removed && piece.Card.Name == name && IsEntryMill(piece.Card));

    /// <summary>Checks that a live sacrifice outlet has paid any outstanding echo cost.</summary>
    private bool IsUsableSacrificeSource(Permanent piece) => piece.Creature && !piece.Removed && SacrificesArtifactForCounter(piece.Card)
        && (piece.Entered == Turn || piece.EchoPaid || !piece.Card.Effects.Any(effect => effect.Kind == EffectKind.Echo));

    /// <summary>Replays artifact sacrifices that add counters and trigger investigations.</summary>
    private bool TryInvestigateCounters(Seat caster, GoldfishComboPolicy.Loop loop, string payoff)
    {
        GoldfishPlayer player = caster.Player;
        if (caster != _active || caster.Loss is not null || !caster.MainPhase || Finished
            || _queue.IsResolving)
        {
            return false;
        }

        Permanent? investigator = player.Board.Find(piece => piece.Creature && !piece.Removed && loop.Accepts(1, piece.Card) && InvestigatesForCounters(piece.Card));
        Permanent? sacrificeSource = player.Board.Find(piece => IsUsableSacrificeSource(piece) && loop.Accepts(0, piece.Card));
        var millSource = FindEntryMill(player, payoff);
        bool mill = millSource is not null;
        Permanent? converter = millSource ?? FindCounterPayoff(player, payoff);
        if (investigator is null || sacrificeSource is null || converter is null || ArtifactSeed(player) is not { } seed)
        {
            return false;
        }

        Span<LifeChange> shots = stackalloc LifeChange[TableSimulator.SeatCount - 1];
        int count = 0;
        int required = 0;
        if (mill ? !CanMillTable(caster)
            : !FindCounterShots(caster, converter, shots, out count, out required, checkCounters: false))
        {
            return false;
        }

        caster.RecordCatalogAttempt();
        if (!ResolveComboPieces(caster, [], [investigator, sacrificeSource, converter], []) || Finished
            || !player.Board.Contains(investigator) || !player.Board.Contains(sacrificeSource) || !player.Board.Contains(converter))
        {
            return true;
        }

        if (mill ? !CanMillTable(caster)
            : !FindCounterShots(caster, converter, shots, out count, out required, checkCounters: false))
        {
            return true;
        }

        // Any artifact can pay for the first counter. Only a Clue also triggers the counter on another creature.
        if (seed != GoldfishTokenType.Clue)
        {
            if (!player.TrySacrificeTokens(seed, 1))
            {
                return true;
            }

            StackPilot?.FinishModelAction();
            if (Finished || caster.Loss is not null || !player.Board.Contains(investigator))
            {
                return true;
            }
        }

        using var entryMill = player.ReplayEntryMill(mill);
        // A paid activation must still resolve if its sacrifice triggers emptied the last library.
        int iterations = mill ? Math.Max(1, RemainingOpponentCards(caster)) : required + (seed == GoldfishTokenType.Clue ? 0 : 1);
        for (int i = 0; i < iterations && !Finished && caster.Loss is null; i++)
        {
            if (i > 0 || seed == GoldfishTokenType.Clue)
            {
                if (player.Clues == 0 || !player.Board.Contains(investigator) || !player.Board.Contains(sacrificeSource) || !player.Board.Contains(converter)
                    || (mill ? RemainingOpponentCards(caster) == 0 : converter.PowerCounters >= required))
                {
                    break;
                }

                player.Clues--;
                player.QueueTrigger(Trigger.ClueSacrificed, tokenType: GoldfishTokenType.Clue, skipSource: investigator);
                GoldfishEffects.AddPowerCounters(player, mill ? sacrificeSource : converter, 1);
            }

            int made = player.CounterAmount(investigator.Card, 1);
            GoldfishEffects.AddPowerCounters(player, investigator, 1, notify: false);
            player.MakeTokens(GoldfishTokenType.Clue, made);
            // The first investigation still resolves if the mill source left during the sacrifice triggers.
            if (mill && player.Board.Contains(converter))
            {
                foreach (Seat opponent in Seats)
                {
                    if (opponent != caster && opponent.Loss is null)
                    {
                        opponent.Player.MillFromTop(made, caster.Position);
                    }
                }
            }

            _queue.Resolve();
            StackPilot?.FinishModelAction();
        }

        if (!mill && !Finished && caster.Loss is null && player.Board.Contains(converter)
            && FindCounterShots(caster, converter, shots, out count, out required))
        {
            ResolveCounterShots(caster, converter, shots[..count], required, byCombo: true);
        }

        return true;
    }

    private static GoldfishTokenType? ArtifactSeed(GoldfishPlayer player)
    {
        ReadOnlySpan<GoldfishTokenType> choices =
            [GoldfishTokenType.Clue, GoldfishTokenType.Blood, GoldfishTokenType.Food, GoldfishTokenType.Treasure];
        foreach (var type in choices)
        {
            if (player.ResourceTokenCount(type) > 0)
            {
                return type;
            }
        }

        return null;
    }

    /// <summary>Returns the largest remaining library among the player's living opponents.</summary>
    private int RemainingOpponentCards(Seat caster)
    {
        int remaining = 0;
        foreach (Seat opponent in Seats)
        {
            if (opponent != caster && opponent.Loss is null)
            {
                remaining = Math.Max(remaining, opponent.Player.Library.Length);
            }
        }

        return remaining;
    }

    // The fast path only needs to exclude effects that can change this mill sequence.
    // Evasion still triggers normally. A copy ability needs both a legal target and mana.
    private static bool IsSafeDuringMill(GoldfishPlayer controller, Permanent piece, ReadOnlySpan<char> line)
    {
        foreach (var effect in piece.Card.Effects)
        {
            if (effect.Evasion is { } grant && line.SequenceEqual(grant.Line))
            {
                return true;
            }
        }

        return piece.Card.IsLand && piece.Tapped
            && line is "{4}{U}: This land becomes a copy of target creature you control until end of turn, except it isn't legendary and it's a Robot artifact in addition to its other types."
            && !controller.Board.Exists(other => other.Creature && !other.Removed)
            && controller.Mana.Available == 0;
    }

    /// <summary>Checks whether the modeled loop can safely empty the opposing libraries.</summary>
    private bool CanMillTable(Seat caster, Permanent? modeledReplacement = null)
    {
        int triggers = 0;
        foreach (var source in caster.Player.Board)
        {
            if (source.Removed)
            {
                continue;
            }
            foreach (var effect in source.Card.Effects)
            {
                if (effect is { Kind: EffectKind.MillOpponents, Trigger: Trigger.OtherPermanentEnters }
                    && source.IsActive(effect) && ++triggers > 1)
                {
                    return false;
                }
            }
        }

        bool anyCards = false;
        foreach (Seat seat in Seats)
        {
            if (seat.Loss is not null)
            {
                continue;
            }

            if (seat.Player.Board.Any(piece => (piece != modeledReplacement && HasUnresolvedFinishEffect(piece, seat != caster, millController: seat.Player))
                || UnresolvedMill.IsMatch(piece.Card.OracleText)))
            {
                return false;
            }

            if (seat == caster)
            {
                continue;
            }

            if (seat.Player.Hand.Any(id => HasUnresolvedFinishResponse(seat.Player.Card(id))
                || UnresolvedMill.IsMatch(seat.Player.Card(id).OracleText)))
            {
                return false;
            }

            foreach (int id in seat.Player.Library)
            {
                if (UnresolvedMill.IsMatch(seat.Player.Card(id).OracleText))
                {
                    return false;
                }

                anyCards = true;
            }
        }

        return anyCards;
    }
}
