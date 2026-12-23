namespace DeckFlow.Core.Orchestration;

/// <summary>Describes an explicit re-distill that kept its existing output.</summary>
/// <param name="VideoId">The requested video identifier.</param>
/// <param name="Reason">Why the re-distill kept the existing output.</param>
public sealed record KeptDistillVideoResult(string VideoId, string Reason);
