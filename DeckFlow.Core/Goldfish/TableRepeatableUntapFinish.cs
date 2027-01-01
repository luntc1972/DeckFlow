using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Loop = DeckFlow.Core.Goldfish.GoldfishUntapLoop.Operation;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Validates and executes the proven repeatable untap finish supported by the table simulator.</summary>
internal sealed partial class TableGame
{
    private static readonly Regex UnrestrictedLandMana = new(
        @"^\{T\}: Add (?<mana>\{[WUBRGC]\})+\.$", RegexOptions.CultureInvariant);

    private static readonly Regex ManaOnlyActivation = new(
        @"^Add (?:(?:\{[WUBRGC]\})+(?: or (?:\{[WUBRGC]\})+)*(?: for each creature you control)?"
        + @"|(?:\{[WUBRGC]\}, ){2,}or \{[WUBRGC]\}"
        + @"|one mana of any color(?: in your commander's color identity)?)\.\)?$",
        RegexOptions.CultureInvariant);

    private static readonly Regex UnresolvedFinishEffect = new(
        @"\b(?:attach(?:ed)?|equip|enchant|reconfigure|fortify|shroud|hexproof|ward|protection|phased out|"
        + @"can't|can’t|cannot|instead|gain control|lose all abilities|for mana)\b"
        + @"|\b(?:prevent[^\n]*damage|damage[^\n]*prevent(?:ed)?|abilit(?:y|ies)[^\n]*cost|"
        + @"cost[^\n]*abilit(?:y|ies)|becomes? tapped|dealt damage|loses? life|as though[^\n]*flash)\b"
        + @"|\b(?:lands?|plains|islands|swamps|mountains|forests|deserts|gates)\b[^\n.]*"
        + @"\b(?:is|are|becomes?|gains?|loses?|has|have)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex UnresolvedFinishResponse = new(
        @"\bcounter\b[^\n]*\babilit(?:y|ies)\b|\b(?:end the turn|tap target|phase out|phases out)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex UnresolvedHandAbility = new(
        @"^\s*(?:channel\b|cycling\b|[^\n:]*\b(?:discard this card|exile this card from your hand)\b[^\n:]*:)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Multiline);

    private int _lastRepeatableUntapAttemptTurn;

    /// <summary>Attempts the finite win after checking pieces, payment, and legal responses.</summary>
    private bool TryRepeatableUntapFinish(Seat caster)
    {
        if (!ReferenceEquals(caster, _active) || caster.Loss is not null || !caster.MainPhase
            || Finished || _queue.IsResolving || _lastRepeatableUntapAttemptTurn == Turn)
        {
            return false;
        }

        List<Permanent>? pieces = FindRepeatableUntapPieces(caster);
        if (pieces is null)
        {
            return false;
        }

        _lastRepeatableUntapAttemptTurn = Turn;
        Span<int> tapPieces = stackalloc int[pieces.Count];
        for (int index = 0; index < pieces.Count; index++)
        {
            tapPieces[index] = pieces[index].Id;
        }

        if (ResolveComboPieces(caster, [], pieces, tapPieces)
            && pieces.All(caster.Player.Board.Contains) && FindRepeatableUntapPieces(caster) is not null)
        {
            WinByCombo(caster);
            WonByRepeatableUntapFinish = Winner == caster;
        }

        return true;
    }

    /// <summary>Locates the live pieces required by a supported untap loop.</summary>
    private List<Permanent>? FindRepeatableUntapPieces(Seat caster)
    {
        GoldfishPlayer player = caster.Player;
        Permanent? untapper = null;
        Permanent? resetter = null;
        Permanent? shooter = null;
        foreach (var piece in player.Board)
        {
            if (piece.Removed || piece.Tapped || piece.Land || piece.Id < 0 || !player.Ready(piece)
                || player.UntapLoop(piece.Card) is not { } abilities)
            {
                continue;
            }
            if (piece.Creature && abilities.Find(Loop.UntapLands) is not null)
            {
                untapper ??= piece;
            }
            if (piece.Creature && abilities.Find(Loop.Damage) is not null && piece != untapper)
            {
                shooter ??= piece;
            }
            if (!piece.Creature && piece.Artifact && abilities.Find(Loop.UntapSelf) is not null
                && abilities.Find(Loop.UntapCreature) is not null)
            {
                resetter ??= piece;
            }
        }

        if (untapper is null || shooter is null || resetter is null || untapper.Id == shooter.Id
            || untapper.Id == resetter.Id || shooter.Id == resetter.Id
            || !GoldfishCounterEngineCards.CanTargetControlledCreature(player, resetter, untapper)
            || !GoldfishCounterEngineCards.CanTargetControlledCreature(player, resetter, shooter)
            || Seats.Any(seat => seat.Loss is null && (seat.Player.Board.Any(piece =>
                HasUnresolvedFinishEffect(piece, seat != caster) || !piece.Removed
                && piece.Card.Effects.Any(effect => effect.Trigger == Trigger.OpponentLifeLost && piece.IsActive(effect)))
                || seat != caster && (!CanShootPlayer(seat) || seat.Player.Hand.Any(id => HasUnresolvedFinishResponse(seat.Player.Card(id)))))))
        {
            return null;
        }

        var untap = player.UntapLoop(untapper.Card)!.Find(Loop.UntapLands)!;
        var resets = player.UntapLoop(resetter.Card)!;
        int cost = untap.Generic + resets.Find(Loop.UntapSelf)!.Generic + resets.Find(Loop.UntapCreature)!.Generic;
        var lands = new List<(Permanent Source, int Mana)>(untap.Count);
        int creatures = player.Board.Count(permanent => !permanent.Removed && permanent.Creature);
        foreach (Permanent land in player.Board)
        {
            if (land.Removed || land.Tapped || !land.Land || land.Id < 0 || !player.Ready(land)
                || land.Id == untapper.Id || land.Id == resetter.Id || land.Id == shooter.Id
                || !GoldfishCounterEngineCards.CanTargetForCounter(untapper, land)
                || lands.Any(entry => entry.Source.Id == land.Id))
            {
                continue;
            }

            int mana = player.UntapLoop(land.Card)?.Find(Loop.ManaPerCreature) is { } scaling
                ? scaling.Count * creatures : RepeatableLandMana(land.Card);
            int index = 0;
            while (index < lands.Count && lands[index].Mana >= mana)
            {
                index++;
            }
            if (mana > 0 && index < untap.Count)
            {
                if (lands.Count == untap.Count)
                {
                    lands.RemoveAt(lands.Count - 1);
                }
                lands.Insert(index, (land, mana));
            }
        }

        // Each iteration must restore every source and bank mana. Any finite generic cost per shot
        // and reset is then payable, and each shot deals a positive amount to a legal opponent.
        if (lands.Count != untap.Count || lands.Sum(entry => entry.Mana) <= cost)
        {
            return null;
        }
        return [untapper, resetter, shooter, .. lands.Select(entry => entry.Source)];
    }

    /// <summary>Determines the land's available mana for funding repeat activations.</summary>
    private static int RepeatableLandMana(GoldfishCard card)
    {
        string text = card.OracleText.Trim();
        if (card.IsBasicLand && card.LandMana is { Amount: 1, Colors: not ManaColor.None })
        {
            return text.Length == 0 || UnrestrictedLandMana.IsMatch(text.Trim('(', ')')) ? 1 : 0;
        }

        // A printed unrestricted tap ability keeps restricted and estimated land mana out of the proof.
        Match mana = UnrestrictedLandMana.Match(text);
        return mana.Success ? mana.Groups["mana"].Captures.Count : 0;
    }

    /// <summary>Checks the printed Oracle lines for the exact supported ability wording.</summary>
    private static bool HasOracleLine(GoldfishCard card, string line) =>
        card.OracleText.Split('\n', StringSplitOptions.TrimEntries).Contains(line, StringComparer.Ordinal);

    /// <summary>Detects an opposing reaction that the finish proof cannot safely account for.</summary>
    private static bool HasUnresolvedFinishResponse(GoldfishCard card) =>
        UnresolvedHandAbility.IsMatch(card.OracleText)
        || card.Types.HasFlag(CardType.Instant) && card.TableInteraction.Kind != TableRemoval.Kind.Targeted
        && (card.IsTargetedRemoval || card.IsSweeper || UnresolvedFinishEffect.IsMatch(card.OracleText)
            || UnresolvedFinishResponse.IsMatch(card.OracleText));

    /// <summary>Detects a battlefield effect that can invalidate the modeled finish.</summary>
    private static bool HasUnresolvedFinishEffect(Permanent permanent, bool opposing, GoldfishPlayer? millController = null)
    {
        if (permanent.Removed)
        {
            return false;
        }

        GoldfishCard card = permanent.Card;
        if (card.CastingRestrictions.Any(rule => rule.ActivationTypes != CardType.None)
            || (card.Types & (CardType.Aura | CardType.Equipment)) != CardType.None)
        {
            return true;
        }

        foreach (ReadOnlySpan<char> line in card.OracleText.AsSpan().EnumerateLines())
        {
            // Only skip a complete ability. Another line on the same land can still stop the finish.
            if ((card.IsLand && IsSafeLandAbilityOnBattlefield(line))
                || (millController is not null && IsSafeDuringMill(millController, permanent, line)))
            {
                continue;
            }

            if (UnresolvedFinishEffect.IsMatch(line))
            {
                return true;
            }

            int separator = line.IndexOf(':');
            if (opposing && separator >= 0 && !ManaOnlyActivation.IsMatch(line[(separator + 1)..].Trim()))
            {
                return true;
            }
        }

        return false;
    }

    // Entry effects have already happened. Cycling is available from hand only.
    private static bool IsSafeLandAbilityOnBattlefield(ReadOnlySpan<char> line) =>
        GoldfishCardRules.Default.ComboPolicy.IsSettledLandAbility(line);
}
