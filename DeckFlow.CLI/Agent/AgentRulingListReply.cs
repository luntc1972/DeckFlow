using System.Text.Json.Serialization;
using DeckFlow.CLI.AgentTools.Rulings;

namespace DeckFlow.CLI.Agent;

internal sealed record AgentRulingListReply(
    string? DeckName,
    IReadOnlyList<AgentRulingListReply.Entry> Rulings,
    string? Note)
{
    internal sealed record Entry(
        string CardName,
        IReadOnlyList<string> Add,
        IReadOnlyList<string> Remove,
        DateTimeOffset SavedAtUtc,
        [property: JsonConverter(typeof(RulingSavedByJsonConverter))]
        RulingSavedBy SavedBy,
        bool FromEveryDeckRuling,
        AgentRulingUntrusted Untrusted);
}
