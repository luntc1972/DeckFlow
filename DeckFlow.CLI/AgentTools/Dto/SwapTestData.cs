using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Web.Services.Goldfish;

namespace DeckFlow.CLI.AgentTools.Dto;

internal sealed class SwapTestData(PreparedSwapTest prepared, SwapTestReport report, int bracket, int seed)
{
    public string CardRulesHash { get; } = report.CardRulesHash;
    public IReadOnlyList<string> CardRulesDetails { get; init; } = [];
    public string? ReadingsHash { get; init; }

    public SwapTestTrustData TrustCheck { get; } = new(prepared);
    public int Bracket { get; } = bracket;
    public int Seed { get; } = seed;
    public int HeadlineTurn { get; } = report.HeadlineTurn;
    public int? OpponentDelay { get; } = report.OpponentDelay;
    public SwapTestInteractionData Interaction { get; } = new(report.Interaction);
    public IReadOnlyList<SwapTestVariantData> Variants { get; } = report.Variants
        .Select(variant => new SwapTestVariantData(variant, report.Interaction, report.HeadlineTurn)).ToArray();

    internal static object Points(SwapDifference difference) => new
    {
        DifferencePercentagePoints = difference.Mean * 100,
        MarginPercentagePoints = difference.Margin * 100,
    };
}
