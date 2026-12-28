using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Identifies a position in a run's event feed.</summary>
public sealed record AgentRunFeedCursor
{
    /// <summary>Gets the epoch of the feed that issued this position.</summary>
    public Guid Epoch { get; init; }

    /// <summary>Gets the last sequence read, or zero before the first event.</summary>
    public long Sequence { get; init; }

    /// <summary>Formats the position as an epoch in N format followed by a colon and the invariant sequence.</summary>
    public override string ToString() => $"{Epoch:N}:{Sequence.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Parses the exact invariant text produced by <see cref="ToString"/> for a nonnegative sequence.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out AgentRunFeedCursor? cursor)
    {
        cursor = null;
        if (text is not { Length: >= 34 and <= 52 } || text[32] != ':' ||
            !Guid.TryParseExact(text.AsSpan(0, 32), "N", out var epoch) ||
            !long.TryParse(text.AsSpan(33), NumberStyles.None, CultureInfo.InvariantCulture, out var sequence))
        {
            return false;
        }

        var parsed = new AgentRunFeedCursor { Epoch = epoch, Sequence = sequence };
        if (!string.Equals(text, parsed.ToString(), StringComparison.Ordinal))
        {
            return false;
        }

        cursor = parsed;
        return true;
    }
}
