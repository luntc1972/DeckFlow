using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Goldfish;

internal static class GoldfishCounterEngineCards
{
    private const string LonisName = "Lonis, Genetics Expert";
    private const string LonisInvestigate = "Whenever one or more +1/+1 counters are put on Lonis, investigate that many times.";
    private const string LonisClue = "Whenever you sacrifice a Clue, put a +1/+1 counter on another target creature you control.";

    private static readonly Regex UnresolvedTargetProtection = new(
        @"(?:^|\n|,\s*)(?:shroud|protection from)\b|can't be the target of spells or abilities",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static void ReadLonis(string cardName, bool creature, string[] lines, ref IReadOnlyList<Effect> effects,
        ref IReadOnlyList<int> effectLines, Dictionary<int, List<(int Start, int End)>> reads)
    {
        if (cardName != LonisName || !creature)
        {
            return;
        }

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

    internal static bool CanEvolve(GoldfishPlayer player, Permanent source, Permanent? entrant) =>
        entrant is { Creature: true } && entrant != source && source is { Creature: true, Removed: false }
        && (GoldfishEffects.Power(player, entrant) > GoldfishEffects.Power(player, source)
            || GoldfishEffects.Toughness(player, entrant) > GoldfishEffects.Toughness(player, source));

    internal static bool CanTargetForCounter(Permanent source, Permanent target) =>
        source.Card.Name != LonisName || !UnresolvedTargetProtection.IsMatch(target.Card.OracleText);
}
