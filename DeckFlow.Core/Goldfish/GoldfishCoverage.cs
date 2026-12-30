using System.Text.Json.Serialization;

namespace DeckFlow.Core.Goldfish;

/// <summary>Oracle reading coverage for a deck and its commanders.</summary>
public sealed class GoldfishCoverage
{
    // Assumption: win rates need at least 85% of nonland copies fully read.
    internal const double ReliableShare = 0.85;

    /// <summary>Summarizes which cards and ability lines the simulator understands.</summary>
    internal GoldfishCoverage(IReadOnlyList<GoldfishCard> commanders, IReadOnlyList<GoldfishCard> library,
        bool showApproximation = false)
    {
        GoldfishCard[] cards = commanders.Concat(library).ToArray();
        NonlandCopies = cards.Count(card => !card.IsLand);
        FullCopies = cards.Count(card => !card.IsLand && card.ReadingStatus == GoldfishCardStatus.Full);
        var approximate = cards.Where(card => card.HasApproximateReading)
            .Select(card => (Card: card, Effects: card.Effects.Where(effect => effect.Approximation is not null).ToArray()))
            .ToArray();
        var approximateUnread = approximate.Select(entry => entry.Card)
            .Where(card => card.Lines.Any(line => line.NeedsReading))
            .DistinctBy(card => card.Name, StringComparer.OrdinalIgnoreCase)
            .Select(card => new ApproximateUnreadCard(card.Name,
                Array.AsReadOnly(card.Lines.Where(line => line.NeedsReading).ToArray())))
            .ToArray();
        ApproximateUnreadLines = approximateUnread.Length == 0 ? null : Array.AsReadOnly(approximateUnread);
        HasApproximateCards = approximate.Length > 0;
        int approximateCopies = approximate.Count(entry => !entry.Card.IsLand);
        ApproximateCopies = approximateCopies == 0 ? null : approximateCopies;
        PartlyReadCopies = cards.Count(card => !card.IsLand && !card.HasApproximateReading && card.ReadingStatus == GoldfishCardStatus.Partial);
        if (HasApproximateCards || showApproximation)
        {
            int checkedCopies = 0;
            var details = new Dictionary<string, ApproximateCard>(StringComparer.OrdinalIgnoreCase);
            foreach (var (card, effects) in approximate)
            {
                bool isChecked = effects.All(IsChecked);
                if (isChecked && !card.IsLand)
                {
                    checkedCopies++;
                }

                var readings = card.Lines.Select((line, index) => (Reason: line.ApproximationReason, Index: index))
                    .Where(line => line.Reason is not null)
                    .Select(line => new ApproximateReading(line.Reason!, card.Effects.Where((effect, index) =>
                        effect.Approximation is not null && index < card.EffectLineIndexes.Count
                        && card.EffectLineIndexes[index] == line.Index).All(IsChecked)))
                    .ToArray();
                details.TryAdd(card.Name, new(card.Name, isChecked, Array.AsReadOnly(readings)));
            }

            Approximation = new(
                CountAndShare(FullCopies), CountAndShare(approximateCopies),
                CountAndShare(PartlyReadCopies), CountAndShare(NonlandCopies - FullCopies - approximateCopies - PartlyReadCopies),
                checkedCopies, approximateCopies - checkedCopies, Array.AsReadOnly(details.Values.ToArray()),
                approximate.Any(entry => entry.Effects.Any(effect => effect.Trigger == GoldfishCard.Trigger.OpponentCastsSpell)));
        }

        // Pairs a coverage count with its share of the relevant population.
        ReadingCount CountAndShare(int count) => new(count, NonlandCopies == 0 ? 0 : (double)count / NonlandCopies);

        AiReadLineCopies = cards.Where(card => !card.IsLand).Sum(card => card.Lines.Count(line => line.Status == GoldfishLineStatus.AiRead));
        var incomplete = cards.Where(card => !card.IsLand && card.ReadingStatus != GoldfishCardStatus.Full && !card.HasApproximateReading)
            .DistinctBy(card => card.Name, StringComparer.OrdinalIgnoreCase)
            .Select(card => new Card(card.Name, card.ReadingStatus,
                Array.AsReadOnly(card.Lines.Where(line => line.NeedsReading).ToArray())))
            .ToArray();
        PartialCards = Array.AsReadOnly(incomplete.Where(card => card.Status == GoldfishCardStatus.Partial).ToArray());
        NoneCards = Array.AsReadOnly(incomplete.Where(card => card.Status == GoldfishCardStatus.None).ToArray());
        IncompleteCommanders = Array.AsReadOnly(commanders.Where(card => !card.IsLand && card.ReadingStatus != GoldfishCardStatus.Full)
            .Select(card => card.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    /// <summary>Number of nonland copies, including nonland commanders.</summary>
    public int NonlandCopies { get; }

    /// <summary>Number of nonland copies with fully read text.</summary>
    public int FullCopies { get; }

    /// <summary>Nonland copies with at least one approximate reading.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ApproximateCopies { get; }

    [JsonIgnore]
    internal int PartlyReadCopies { get; }

    internal bool HasApproximateCards { get; }

    /// <summary>Approximate cards with gameplay lines that still need reading.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ApproximateUnreadCard>? ApproximateUnreadLines { get; }

    /// <summary>An approximate card and its unread lines.</summary>
    /// <param name="Name">The card's name.</param>
    /// <param name="Lines">The unread oracle lines.</param>
    public sealed record ApproximateUnreadCard(string Name, IReadOnlyList<GoldfishOracleLine> Lines);

    /// <summary>Coverage breakdown and card reasons when approximate readings are in use.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ApproximationDetails? Approximation { get; }

    private string ApproximateSummary
    {
        get
        {
            var details = Approximation!;
            return $"Nonland cards: {Describe(details.Exact)} exact, {Describe(details.Approximate)} approximate " +
                $"({details.CheckedCopies} checked, {details.UncheckedCopies} unchecked), {Describe(details.PartlyRead)} partly read, " +
                $"{Describe(details.NotRead)} not read.";
        }
    }

    /// <summary>Formats coverage for the supplied deck facts.</summary>
    private static string Describe(ReadingCount count) => FormattableString.Invariant($"{count.Copies} ({count.Share:0.0%})");

    /// <summary>Determines whether the reading has been checked.</summary>
    private static bool IsChecked(GoldfishCard.Effect effect) =>
        GoldfishApproximationAccuracy.Classify(effect.Kind, effect.Trigger) == GoldfishApproximationAccuracy.Status.Checked;

    /// <summary>Identifies the review status of the supplied reading.</summary>
    private static string CheckStatus(bool isChecked) => isChecked ? "checked" : "unchecked";

    /// <summary>Enumerates ability lines evaluated with an approximation.</summary>
    internal IEnumerable<string> ApproximateLines()
    {
        yield return ApproximateSummary;
        foreach (string card in ApproximateCardSummaries())
        {
            yield return card;
        }
    }

    /// <summary>Groups estimated ability lines by card for the report.</summary>
    private IEnumerable<string> ApproximateCardSummaries() => Approximation!.Cards.Select(card =>
        $"{card.Name} ({CheckStatus(card.Checked)}) — " + string.Join(" ", card.Readings.Select(reading =>
            card.Readings.Count == 1 ? reading.Reason : $"{reading.Reason} ({CheckStatus(reading.Checked)})")));

    /// <summary>Counts and shares of nonland copies, plus the approximate readings in the deck.</summary>
    /// <param name="Exact">Fully read copies.</param>
    /// <param name="Approximate">Copies with any approximate effects.</param>
    /// <param name="PartlyRead">Partly read copies without approximate effects.</param>
    /// <param name="NotRead">Copies with no modeled lines.</param>
    /// <param name="CheckedCopies">Approximate copies with all effects checked.</param>
    /// <param name="UncheckedCopies">Approximate copies with at least one unchecked effect.</param>
    /// <param name="Cards">Distinct approximate cards and their reasons.</param>
    /// <param name="RespondsToOpponentCasts">Whether an approximate effect watches opponents cast spells.</param>
    public sealed record ApproximationDetails(
        ReadingCount Exact, ReadingCount Approximate, ReadingCount PartlyRead, ReadingCount NotRead,
        int CheckedCopies, int UncheckedCopies, IReadOnlyList<ApproximateCard> Cards, bool RespondsToOpponentCasts);

    /// <summary>One reading category's count and share of nonland copies.</summary>
    /// <param name="Copies">Number of nonland copies in the category.</param>
    /// <param name="Share">Fraction of nonland copies in the category.</param>
    public sealed record ReadingCount(int Copies, double Share);

    /// <summary>An approximate card and the reasons for its readings.</summary>
    /// <param name="Name">Card name.</param>
    /// <param name="Checked">Whether all its approximate effects were checked.</param>
    /// <param name="Readings">Reasons and check status for each approximate line.</param>
    public sealed record ApproximateCard(string Name, bool Checked, IReadOnlyList<ApproximateReading> Readings);

    /// <summary>The reason and accuracy check status for one approximate reading.</summary>
    /// <param name="Reason">Why the line was approximated this way.</param>
    /// <param name="Checked">Whether all effects on this line were checked.</param>
    public sealed record ApproximateReading(string Reason, bool Checked);

    /// <summary>AI-read Oracle lines across all nonland copies, including commanders.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int AiReadLineCopies { get; }

    /// <summary>Share of nonland copies with fully read text.</summary>
    public double Share => NonlandCopies == 0 ? 1 : (double)FullCopies / NonlandCopies;

    /// <summary>Distinct cards with partially read text.</summary>
    public IReadOnlyList<Card> PartialCards { get; }

    /// <summary>Distinct cards with entirely unread text.</summary>
    public IReadOnlyList<Card> NoneCards { get; }

    /// <summary>Names of commanders whose text is not fully read.</summary>
    public IReadOnlyList<string> IncompleteCommanders { get; }

    /// <summary>A card with incompletely read text.</summary>
    /// <param name="Name">The card name.</param>
    /// <param name="Status">The card reading status.</param>
    /// <param name="Lines">Its partly read and unread lines.</param>
    public sealed record Card(string Name, GoldfishCardStatus Status, IReadOnlyList<GoldfishOracleLine> Lines);
}
