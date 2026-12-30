using System.Text.RegularExpressions;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration;
using Microsoft.Extensions.Logging;

namespace DeckFlow.CLI.AgentTools.Commands;

/// <summary>Builds the deck and modeling brief used by the Goldfisher command.</summary>
internal static class GoldfishBrief
{
    /// <summary>Prepares a simulation brief from the supplied deck inputs.</summary>
    internal static Task<string> BuildAsync(GoldfishDeck deck, IMechanicLookupService lookup, ILogger logger, CancellationToken cancellationToken) =>
        BuildAsync([deck], lookup, logger, cancellationToken);

    /// <summary>Combines deck facts and modeling choices into a simulation brief.</summary>
    internal static async Task<string> BuildAsync(IReadOnlyList<GoldfishDeck> decks, IMechanicLookupService lookup, ILogger logger,
        CancellationToken cancellationToken)
    {
        var cards = decks.SelectMany(deck => deck.Commanders.Concat(deck.Library))
            .DistinctBy(card => card.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        var lines = cards
            .SelectMany(card => card.Lines)
            .Where(line => line.Status is GoldfishLineStatus.PartlyRead or GoldfishLineStatus.Unread)
            .Select(line => line.Text)
            .ToArray();
        var rules = new List<GoldfishReadingRule>();
        foreach (var keyword in GoldfishKeywordTable.Rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string pattern = $@"(?<!\w){Regex.Escape(keyword.Name)}(?!\w)";
            if (!lines.Any(line => Regex.IsMatch(line, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
            {
                continue;
            }

            try
            {
                var match = await lookup.LookupAsync(keyword.Name, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                bool defining = match.Found && string.Equals(match.RuleReference, keyword.RuleNumber, StringComparison.OrdinalIgnoreCase)
                    && match.MatchType is "Exact rules section" or "Glossary entry with rules section"
                    && !string.IsNullOrWhiteSpace(match.RulesText);
                string ruleText = match.RulesText ?? match.SummaryText ?? "No rule text was returned.";
                rules.Add(new(keyword.Name, match.RuleReference ?? keyword.RuleNumber, ruleText, defining));
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
                logger.LogWarning(exception, "Goldfish rules lookup failed for {Keyword}", keyword.Name);
                rules.Add(new(keyword.Name, keyword.RuleNumber, "Rules lookup failed.", false));
            }
        }

        return GoldfishReadingBrief.Build(cards, rules);
    }
}
