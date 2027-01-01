using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

/// <summary>Recognizes supported counter and token engines by card and rules text.</summary>
internal static class GoldfishCounterEngineCards
{
    private const string AltarName = "Altar of the Brood";
    private const string AltarEnter = "Whenever another permanent you control enters, each opponent mills a card.";
    private const string BillName = "Bristly Bill, Spine Sower";
    private const string BillLandfall = "Landfall — Whenever a land you control enters, put a +1/+1 counter on target creature.";
    private const string BillDoubling = "{3}{G}{G}: Double the number of +1/+1 counters on each creature you control.";
    private const string ExtruderName = "Extruder";
    private const string ExtruderEcho = "Echo {4}";
    private const string ExtruderSacrifice = "Sacrifice an artifact: Put a +1/+1 counter on target creature.";
    private const string JaheiraName = "Jaheira, Friend of the Forest";
    private const string JaheiraMana = "Tokens you control have \"{T}: Add {G}.\"";
    private const string TookName = "Peregrin Took";
    private const string TookReplacement = "If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead.";
    private const string TookDraw = "Sacrifice three Foods: Draw a card.";
    private const string LonisName = "Lonis, Genetics Expert";
    private const string LonisInvestigate = "Whenever one or more +1/+1 counters are put on Lonis, investigate that many times.";
    private const string LonisClue = "Whenever you sacrifice a Clue, put a +1/+1 counter on another target creature you control.";

    // Rosie is a white creature. Hexproof and protection from unrelated colors allow her ability.
    private static readonly Regex RosieTargetProtection = new(
        @"(?:^|\n|,\s*)(?:shroud\b|protection from (?:[^\n.]*\bfrom )?(?:white|creatures|everything|all colors|halflings|peasants|legendary creatures|monocolored|mana value [123] or greater)\b)|can't be the target of (?:spells or abilities(?! your opponents control)|nongreen spells or abilities from nongreen sources)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex UnresolvedTargetProtection = new(
        @"(?:^|\n|,\s*)(?:shroud|protection from)\b|can't be the target of spells or abilities",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Selects the reader for this engine and ability.</summary>
    internal static void Read(string cardName, CardType types, string[] lines, string rawOracle,
        ref IReadOnlyList<Effect> effects, ref IReadOnlyList<int> effectLines, Dictionary<int, List<(int Start, int End)>> reads)
    {
        if (cardName == AltarName && types.HasFlag(CardType.Artifact))
        {
            int altar = Array.IndexOf(lines, AltarEnter);
            if (altar >= 0)
            {
                effects = [.. effects, new Effect(EffectKind.MillOpponents, Trigger.OtherPermanentEnters, 1)];
                effectLines = [.. effectLines.Union([altar]).Order()];
                reads[altar] = [(0, lines[altar].Length)];
            }

            return;
        }

        if (!types.HasFlag(CardType.Creature))
        {
            return;
        }

        if (cardName == BillName)
        {
            ReadBill(lines, ref effects, ref effectLines, reads);
        }
        else if (cardName == LonisName)
        {
            ReadLonis(lines, ref effects, ref effectLines, reads);
        }
        else if (cardName == JaheiraName && rawOracle.Split('\n', StringSplitOptions.TrimEntries).Contains(JaheiraMana, StringComparer.Ordinal))
        {
            int mana = Array.IndexOf(lines, "Tokens you control have");
            if (mana >= 0)
            {
                effects = [.. effects, new Effect(EffectKind.TokenGreenMana, Trigger.Continuous, 1)];
                effectLines = [.. effectLines.Union([mana]).Order()];
                reads[mana] = [(0, lines[mana].Length)];
            }
        }
        else if (cardName == TookName)
        {
            ReadTook(lines, ref effects, ref effectLines, reads);
        }
        else if (cardName == ExtruderName && types.HasFlag(CardType.Artifact))
        {
            ReadExtruder(lines, ref effects, ref effectLines, reads);
        }
    }

    /// <summary>Recognizes Took’s Food production and draw abilities.</summary>
    private static void ReadTook(string[] lines, ref IReadOnlyList<Effect> effects,
        ref IReadOnlyList<int> effectLines, Dictionary<int, List<(int Start, int End)>> reads)
    {
        int replacement = Array.IndexOf(lines, TookReplacement);
        int draw = Array.IndexOf(lines, TookDraw);
        if (replacement < 0 || draw < 0)
        {
            return;
        }

        effects =
        [
            .. effects,
            new Effect(EffectKind.ReplaceTokenWithAdditionalFood, Trigger.Continuous, 1),
            new Effect(EffectKind.SacrificeFoodForDraw, Trigger.Activation, 1)
            {
                ActivationCost = new Cost(),
            },
        ];
        effectLines = [.. effectLines.Union([replacement, draw]).Order()];
        reads[replacement] = [(0, lines[replacement].Length)];
        reads[draw] = [(0, lines[draw].Length)];
    }

    /// <summary>Recognizes Extruder’s echo and artifact sacrifice abilities.</summary>
    private static void ReadExtruder(string[] lines, ref IReadOnlyList<Effect> effects,
        ref IReadOnlyList<int> effectLines, Dictionary<int, List<(int Start, int End)>> reads)
    {
        int echo = Array.IndexOf(lines, ExtruderEcho);
        int sacrifice = Array.IndexOf(lines, ExtruderSacrifice);
        if (echo < 0 || sacrifice < 0)
        {
            return;
        }

        effects =
        [
            .. effects,
            new Effect(EffectKind.Echo, Trigger.TurnStart, 4),
            new Effect(EffectKind.SacrificeArtifactForCounter, Trigger.Activation, 1)
            {
                ActivationCost = new Cost(),
            },
        ];
        effectLines = [.. effectLines.Union([echo, sacrifice]).Order()];
        reads[echo] = [(0, lines[echo].Length)];
        reads[sacrifice] = [(0, lines[sacrifice].Length)];
    }

    /// <summary>Recognizes Bristly Bill’s landfall and counter doubling abilities.</summary>
    private static void ReadBill(string[] lines, ref IReadOnlyList<Effect> effects,
        ref IReadOnlyList<int> effectLines, Dictionary<int, List<(int Start, int End)>> reads)
    {
        int landfall = Array.IndexOf(lines, BillLandfall);
        int doubling = Array.IndexOf(lines, BillDoubling);
        if (landfall < 0 || doubling < 0)
        {
            return;
        }

        effects =
        [
            .. effects,
            new Effect(EffectKind.TargetCreatureCounter, Trigger.Landfall, 1),
            new Effect(EffectKind.DoubleCreatureCounters, Trigger.Activation, 0)
            {
                ActivationCost = GoldfishCostParser.Parse("{3}{G}{G}"),
            },
        ];
        effectLines = [.. effectLines.Union([landfall, doubling]).Order()];
        reads[landfall] = [(0, lines[landfall].Length)];
        reads[doubling] = [(0, lines[doubling].Length)];
    }

    /// <summary>Recognizes Lonis’s evolve, investigate and Clue abilities.</summary>
    private static void ReadLonis(string[] lines, ref IReadOnlyList<Effect> effects,
        ref IReadOnlyList<int> effectLines, Dictionary<int, List<(int Start, int End)>> reads)
    {

        int evolve = Array.IndexOf(lines, "Evolve");
        int investigate = Array.IndexOf(lines, LonisInvestigate);
        int clue = Array.IndexOf(lines, LonisClue);
        if (evolve < 0 || investigate < 0 || clue < 0)
        {
            return;
        }

        effects =
        [
            .. effects.Where(effect => effect is not { Kind: EffectKind.OtherCreatureCounter, Trigger: Trigger.ClueSacrificed }),
            new Effect(EffectKind.Evolve, Trigger.OtherCreatureEnters, 1),
            new Effect(EffectKind.InvestigateFromCounters, Trigger.SelfCountersAdded, 0),
            new Effect(EffectKind.OtherCreatureCounter, Trigger.ClueSacrificed, 1),
        ];
        effectLines = [.. effectLines.Union([evolve, investigate, clue]).Order()];
        reads[evolve] = [(0, lines[evolve].Length)];
        reads[investigate] = [(0, lines[investigate].Length)];
        reads[clue] = [(0, lines[clue].Length)];
    }

    /// <summary>Checks the entering creature against the current evolve thresholds.</summary>
    internal static bool CanEvolve(GoldfishPlayer player, Permanent source, Permanent? entrant) =>
        entrant is { Creature: true } && entrant != source && source is { Creature: true, Removed: false }
        && (GoldfishEffects.Power(player, entrant) > GoldfishEffects.Power(player, source)
            || GoldfishEffects.Toughness(player, entrant) > GoldfishEffects.Toughness(player, source));

    /// <summary>Checks whether the permanent can receive the modeled power counter.</summary>
    internal static bool CanTargetForCounter(Permanent source, Permanent target) =>
        source.Card.Name == "Rosie Cotton of South Lane"
            ? !RosieTargetProtection.IsMatch(target.Card.OracleText)
            : source.Card.Name is not (LonisName or BillName or ExtruderName) || !UnresolvedTargetProtection.IsMatch(target.Card.OracleText);
}
