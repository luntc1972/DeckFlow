using System.Collections.Frozen;
using DeckFlow.Core.CutLab;
using DeckFlow.Web.Services.CutLab;

namespace DeckFlow.CLI.Agent;

internal static class AgentRoleCountSubjects
{
    // Why: The wincons role depends on live Spellbook combo data with no snapshot identity.
    internal static IReadOnlySet<string> Supported { get; } = CutLabRoleKeys.Scorable
        .Where(role => role != CutLabRoleKeys.Wincons)
        .ToFrozenSet(StringComparer.Ordinal);
}
