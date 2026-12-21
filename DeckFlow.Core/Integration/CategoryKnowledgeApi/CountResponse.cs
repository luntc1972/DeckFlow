namespace DeckFlow.Core.Integration.CategoryKnowledgeApi;

/// <summary>
/// A single count returned by the category knowledge API.
/// </summary>
/// <param name="Count">The counted value; zero when nothing matched.</param>
public sealed record CountResponse(int Count);
