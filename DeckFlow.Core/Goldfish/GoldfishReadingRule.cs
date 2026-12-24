namespace DeckFlow.Core.Goldfish;

/// <summary>A rule excerpt supplied to the brief by its caller.</summary>
/// <param name="Name">The keyword the caller looked up.</param>
/// <param name="RuleNumber">The number of the returned rule.</param>
/// <param name="Text">The returned rule text.</param>
/// <param name="IsDefiningRule">Whether the result defines the keyword.</param>
public sealed record GoldfishReadingRule(string Name, string RuleNumber, string Text, bool IsDefiningRule);
