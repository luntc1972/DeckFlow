using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Validates and executes the proven repeatable untap finish supported by the table simulator.</summary>
internal sealed partial class TableGame
{
    private const int RepeatableUntapMana = 5;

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

        if (ResolveComboPieces(caster, [], pieces, tapPieces) && FindRepeatableUntapPieces(caster) is not null)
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
        Permanent? elder = FindReadyPiece(player, "Argothian Elder");
        Permanent? staff = FindReadyPiece(player, "Staff of Domination");
        Permanent? shooter = FindReadyPiece(player, "Goblin Sharpshooter");
        if (elder is not { Creature: true } || staff is not { Land: false, Creature: false }
            || !staff.Card.Types.HasFlag(CardType.Artifact) || shooter is not { Creature: true }
            || !HasOracleLine(elder.Card, "{T}: Untap two target lands.")
            || !HasOracleLine(staff.Card, "{1}: Untap this artifact.")
            || !HasOracleLine(staff.Card, "{3}, {T}: Untap target creature.")
            || !HasOracleLine(shooter.Card, "{T}: This creature deals 1 damage to any target.")
            || Seats.Any(seat => seat.Loss is null && (seat.Player.Board.Any(piece => HasUnresolvedFinishEffect(piece, seat != caster))
                || seat != caster && seat.Player.Hand.Any(id => HasUnresolvedFinishResponse(seat.Player.Card(id))))))
        {
            return null;
        }

        Permanent? most = null;
        Permanent? second = null;
        int mostMana = 0;
        int secondMana = 0;
        int creatures = player.Board.Count(permanent => !permanent.Removed && permanent.Creature);
        foreach (Permanent land in player.Board)
        {
            if (!land.Land || land.Removed || land.Tapped || land.Id < 0 || !player.Ready(land))
            {
                continue;
            }

            int mana = RepeatableLandMana(land.Card, creatures);
            if (mana > mostMana)
            {
                second = most;
                secondMana = mostMana;
                most = land;
                mostMana = mana;
            }
            else if (mana > secondMana)
            {
                second = land;
                secondMana = mana;
            }
        }

        // The Elder and Staff reset costs four generic mana. A fifth makes progress toward each ping.
        return most is not null && second is not null && most.Id != second.Id
            && mostMana + secondMana >= RepeatableUntapMana
            ? [elder, staff, shooter, most, second]
            : null;
    }

    /// <summary>Finds an eligible untapped piece that can pay its required activation cost.</summary>
    private static Permanent? FindReadyPiece(GoldfishPlayer player, string name) =>
        player.Board.Find(permanent => !permanent.Removed && !permanent.Tapped && permanent.Id >= 0
            && permanent.Card.Name == name && player.Ready(permanent));

    /// <summary>Determines the land's available mana for funding repeat activations.</summary>
    private static int RepeatableLandMana(GoldfishCard card, int creatures)
    {
        if (card.Name == "Gaea's Cradle" && card.OracleText.Trim() == "{T}: Add {G} for each creature you control.")
        {
            return creatures;
        }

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
        if ((card.Types & (CardType.Aura | CardType.Equipment)) != CardType.None)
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
        line is "{T}: Add one mana of any color that a land an opponent controls could produce."
            or "This land enters tapped unless you have two or more opponents."
            or "When this land enters, you gain 1 life."
            or "Cycling {2} ({2}, Discard this card: Draw a card.)";
}
