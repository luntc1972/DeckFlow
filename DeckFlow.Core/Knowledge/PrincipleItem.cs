namespace DeckFlow.Core.Knowledge;

/// <summary>
/// A teachable principle or instruction with an optional transcript timestamp.
/// </summary>
public sealed record PrincipleItem(int? TimestampSeconds, string Heading, string Body);
