namespace DeckFlow.Core.Commander;

/// <summary>Selectable Commander bracket option used to describe expected deck power and pace.</summary>
/// <param name="Value">Current tier name posted by forms and APIs.</param>
/// <param name="Label">Human-readable bracket label shown in the UI.</param>
/// <param name="Summary">Short description of the bracket's expected deck shape.</param>
/// <param name="TurnsExpectation">Expected turn range for wins or losses in the bracket.</param>
public sealed record CommanderBracketOption(
    string Value,
    string Label,
    string Summary,
    string TurnsExpectation)
{
    /// <summary>Gets the stable Commander tier number.</summary>
    public int Number { get; init; }
}
