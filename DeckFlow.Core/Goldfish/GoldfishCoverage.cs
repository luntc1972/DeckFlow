using System.Text.Json.Serialization;

namespace DeckFlow.Core.Goldfish;

/// <summary>Oracle reading coverage for a deck and its commanders.</summary>
public sealed class GoldfishCoverage
{
    // Assumption: win rates need at least 85% of nonland copies fully read.
    internal const double ReliableShare = 0.85;

    internal GoldfishCoverage(IReadOnlyList<GoldfishCard> commanders, IReadOnlyList<GoldfishCard> library)
    {
        GoldfishCard[] cards = commanders.Concat(library).ToArray();
        NonlandCopies = cards.Count(card => !card.IsLand);
        FullCopies = cards.Count(card => !card.IsLand && card.ReadingStatus == GoldfishCardStatus.Full);
        AiReadLineCopies = cards.Where(card => !card.IsLand).Sum(card => card.Lines.Count(line => line.Status == GoldfishLineStatus.AiRead));
        var incomplete = cards.Where(card => !card.IsLand && card.ReadingStatus != GoldfishCardStatus.Full)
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
