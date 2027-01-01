using System.Text.Json.Serialization;

namespace DeckFlow.CLI.Agent;

/// <summary>Stores paired outcomes and the interval for the win-rate difference.</summary>
internal sealed record ObservedSwapPairedEvidence(
    int Games, int BothWin, int BeforeOnly, int AfterOnly, int NeitherWin,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? AccessedEither,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ObservedSwapAccessedOutcomes? AccessedOutcomes,
    double LowerPercentagePoints, double UpperPercentagePoints);
