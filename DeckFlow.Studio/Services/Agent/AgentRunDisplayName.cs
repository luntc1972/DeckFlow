using System.Globalization;
using DeckFlow.Core.Agent;
using DeckFlow.Studio.Models.Agent;

namespace DeckFlow.Studio.Services.Agent;

internal static class AgentRunDisplayName
{
    public static string Format(Guid runId, IReadOnlyList<string>? commanders, AgentMode mode,
        DateTimeOffset? startedAt, TimeZoneInfo timeZone, string? displayName = null)
    {
        if (!string.IsNullOrWhiteSpace(displayName))
            return displayName;

        var names = commanders is null ? "" : string.Join(" + ", commanders.Where(name => !string.IsNullOrWhiteSpace(name)));
        if (names.Length == 0 && startedAt is null)
            return $"Run {ShortId(runId)}";

        var modeLabel = AgentDisplayText.Format(mode);
        var label = names.Length == 0 ? modeLabel : $"{names} · {modeLabel}";
        return startedAt is { } start
            ? $"{label} · {TimeZoneInfo.ConvertTime(start, timeZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}"
            : label;
    }

    public static string ShortId(Guid runId) => runId.ToString("N")[..8];
}
