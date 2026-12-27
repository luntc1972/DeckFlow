using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Web.Services.Goldfish;

namespace DeckFlow.CLI.AgentTools.Dto;

internal sealed class SwapTestVariantData(SwapTestVariantReport variant, InteractionSummary before, int turn)
{
    public string Id { get; } = variant.Id;
    public IReadOnlyList<CardSwap> Swaps { get; } = variant.Swaps;
    public SwapVerdict Verdict { get; } = variant.Answer.Verdict;
    public string VerdictLabel => Verdict switch
    {
        SwapVerdict.Change => "Change",
        SwapVerdict.FasterYourCall => "Faster, your call",
        SwapVerdict.YourCall => "Your call",
        SwapVerdict.NoRealDifference => "No real difference",
        SwapVerdict.Worse => "Worse",
        SwapVerdict.CannotTell => "Can't tell",
        SwapVerdict.NotConfirmed => "Not confirmed",
        _ => throw new ArgumentOutOfRangeException(nameof(Verdict)),
    };
    public IReadOnlyList<string> Reasons { get; } = variant.Answer.Reasons;
    public IReadOnlyList<string> GivesUp { get; } = variant.Answer.GivesUp;
    public IReadOnlyList<string> Notes { get; } = variant.Answer.Notes;
    public object ScreenedDifference { get; } = SwapTestData.Points(variant.Screened);
    public SwapTestMeasurementData? Measurement { get; } = variant.Measurement is null ? null : new(variant.Measurement, turn);
    /// <summary>Combo odds for the variant, when measured.</summary>
    public SwapTestComboOddsData? ComboOdds { get; } = variant.ComboOdds is { } odds ? new(odds) : null;
    public SwapTestInteractionData InteractionAfter { get; } = new(variant.Interaction);
    public IReadOnlyList<SwapTestInteractionCardData> CountedCardsAdded { get; } =
        SwapTestInteractionData.DescribeCards(SwapTestInteractionData.AddedCards(before, variant.Interaction));
    public IReadOnlyList<SwapTestInteractionCardData> CountedCardsRemoved { get; } =
        SwapTestInteractionData.DescribeCards(SwapTestInteractionData.AddedCards(variant.Interaction, before));

    /// <summary>Theme support descriptions for the swapped cards.</summary>
    public IReadOnlyList<string> FitsYourPlan { get; } = variant.Answer.FitsYourPlan;
}
