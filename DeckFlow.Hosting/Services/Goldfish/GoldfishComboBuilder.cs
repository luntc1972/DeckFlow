using System.Text.RegularExpressions;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Manabase;

using static DeckFlow.Core.Goldfish.GoldfishComboResult;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Turns catalog combinations into deck-specific simulation candidates.</summary>
internal static class GoldfishComboBuilder
{
    private static readonly Dictionary<string, GoldfishComboResult> ResultKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["win the game"] = Win,
        ["wins the game"] = Win,
        ["lose the game"] = Win,
        ["loses the game"] = Win,
        ["infinite damage"] = Win,
        ["infinite lifeloss"] = Win,
        ["infinite life loss"] = Win,
        ["infinite mill"] = Win,
        ["infinite combat"] = Win,
        ["infinite turns"] = Win,
        ["infinite death triggers"] = CreatureDies,
        ["infinite creature sacrifice triggers"] = CreatureDies,
        ["infinite creature ETB"] = CreatureEnters,
        ["infinite creature tokens"] = CreatureEnters,
        ["infinite creature LTB"] = CreatureLeaves,
        ["infinite magecraft triggers"] = SpellCast,
        ["infinite storm count"] = SpellCast,
        ["infinite lifegain"] = LifeGained,
        ["infinite lifegain triggers"] = LifeGained,
        ["infinite card draw"] = CardDraw,
        ["infinite draw triggers"] = CardDrawn,
        ["infinite mana"] = Mana,
        ["infinite colorless mana"] = Mana,
        ["infinite colored mana"] = ColoredMana,
        ["infinite mana of any color"] = ColoredMana,
        ["infinite mana of any colour"] = ColoredMana,
    };

    private const string TooManyCardsReason = "more than four cards";

    private static readonly Regex SymbolMana = new(
        @"^infinite (?<symbols>(?:\{[WUBRGC]\}\s*)+) mana$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Builds the lines available to the supplied deck.</summary>
    internal static (IReadOnlyList<GoldfishCombo> Combos, IReadOnlyList<GoldfishSkippedCombo> Skipped) Build(
        CommanderSpellbookResult? result, IReadOnlyList<GoldfishCard> deckCards, ScryfallCardNameIndex index,
        GoldfishCardRules cardRules, bool table)
    {
        var deckNames = deckCards.Select(card => card.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groups = (result?.IncludedCombos ?? []).Select(combo =>
        {
            var names = combo.CardNames.Select(name =>
                !string.IsNullOrWhiteSpace(name) && index.TryResolve(name, out var card) ? card!.Name : name).ToArray();
            string? reason = combo.HasTemplatePieces || names.Length == 0 || names.Any(string.IsNullOrWhiteSpace)
                ? "needs a card that is not named"
                : names.Length > 4 ? TooManyCardsReason
                : names.Any(name => !deckNames.Contains(name) || !index.TryResolve(name, out _)) ? "a piece is not in the deck"
                : null;
            return (Names: names, Reason: reason, Results: combo.Results);
        }).GroupBy(combo => string.Join("\0", combo.Names.Order(StringComparer.OrdinalIgnoreCase)),
            StringComparer.OrdinalIgnoreCase);

        var combos = new List<GoldfishCombo>();
        var skipped = new List<GoldfishSkippedCombo>();
        foreach (var group in groups)
        {
            var names = group.First().Names;
            string? reason = group.First().Reason;
            var valid = group.Where(combo => combo.Reason is null).ToArray();
            if (valid.Length > 0)
            {
                GoldfishComboResult results = None;
                string? payoffResult = null;
                foreach (string comboResult in valid.SelectMany(combo => combo.Results))
                {
                    GoldfishComboResult kind = ClassifyResult(comboResult);
                    results |= kind;
                    if ((kind & ~(Win | CreatureLeaves)) != None)
                    {
                        payoffResult ??= comboResult.ToLowerInvariant();
                    }
                }

                var combo = new GoldfishCombo(names, results);
                var loop = cardRules.ComboPolicy.FindLoop(names);
                bool playable = loop is not null
                    ? table && TableGame.LoopPayoffs(loop, deckCards).Any()
                    : results.HasFlag(Win) || (payoffResult is not null && combo.HasPayoff(deckCards));
                if (playable)
                {
                    combos.Add(combo);
                    continue;
                }

                reason = loop is not null && !table ? "only supported in table games"
                    : loop is not null ? "the loop requires enabled abilities and a supported payoff"
                    : payoffResult is null ? "the result is not one the simulator can win with"
                    : $"no payoff in the deck for {payoffResult}";
            }

            skipped.Add(new GoldfishSkippedCombo(names, reason!)
            {
                NoSupportedPayoff = valid.Length > 0 || (reason == TooManyCardsReason && names.All(deckNames.Contains)),
            });
        }

        return (combos, skipped);
    }

    /// <summary>Maps a catalog result to its modeled payoff.</summary>
    private static GoldfishComboResult ClassifyResult(string result)
    {
        result = result.Trim();
        if (result.StartsWith("Near-infinite ", StringComparison.OrdinalIgnoreCase))
        {
            result = result["Near-".Length..];
        }

        if (result.Contains("self-mill", StringComparison.OrdinalIgnoreCase)
            || result.StartsWith("you lose", StringComparison.OrdinalIgnoreCase)
            || result.Contains("target opponent", StringComparison.OrdinalIgnoreCase)
            || result.Contains("one opponent", StringComparison.OrdinalIgnoreCase)
            || result.Contains("an opponent", StringComparison.OrdinalIgnoreCase))
        {
            return None;
        }

        if (ResultKinds.TryGetValue(result, out var kind))
        {
            return kind;
        }

        Match mana = SymbolMana.Match(result);
        if (mana.Success)
        {
            return mana.Groups["symbols"].Value.Any(symbol => "WUBRGwubrg".Contains(symbol)) ? ColoredMana : Mana;
        }

        return ResultKinds.Any(entry => entry.Value == Win
            && result.Contains(entry.Key, StringComparison.OrdinalIgnoreCase)) ? Win : None;
    }
}
