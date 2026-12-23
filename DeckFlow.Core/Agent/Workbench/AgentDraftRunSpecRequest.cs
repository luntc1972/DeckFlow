namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Carries a URL or inline decklist text for drafting.</summary>
public sealed record AgentDraftRunSpecRequest
{
    private const string PasswordError = "Deck URL must not contain a password. Remove it and try again.";

    /// <summary>Gets how to interpret the source.</summary>
    public required AgentDraftDeckSourceKind SourceKind { get; init; }

    /// <summary>Gets the URL or inline decklist text.</summary>
    public required string Source { get; init; }

    /// <summary>Validates the selected source and rejects password constructs in deck URLs and pasted decklist text. Pass decklist text through standard input.</summary>
    public string? Validate() => SourceKind switch
    {
        AgentDraftDeckSourceKind.Url when Source?.Any(char.IsControl) == true =>
            "Deck URL must not contain control characters.",
        _ when string.IsNullOrWhiteSpace(Source) => "Deck source is required.",
        AgentDraftDeckSourceKind.Url when TryParseAbsoluteUrl(Source) is { } uri
            && uri.Scheme is "https" or "http" => uri.UserInfo.Contains(':')
                ? PasswordError
                : null,
        AgentDraftDeckSourceKind.Url => "Deck source must be an HTTP or HTTPS URL.",
        AgentDraftDeckSourceKind.DecklistText when DecklistContainsPassword(Source) => PasswordError,
        AgentDraftDeckSourceKind.DecklistText => null,
        _ => "Deck source kind is unsupported."
    };

    private static bool DecklistContainsPassword(string source)
    {
        // Why: The CLI parses the whole pasted text as one URL and echoes pasted lines, so any colon before an '@' counts as a password.
        var colonSeen = false;
        foreach (var line in source.Split('\r', '\n'))
        {
            var text = line.AsSpan().TrimStart();
            if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                text = text["https://".Length..];
            }
            else if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                text = text["http://".Length..];
            }

            var colon = text.IndexOf(':');
            var lastAt = text.LastIndexOf('@');
            if (lastAt >= 0 && (colonSeen || (colon >= 0 && colon < lastAt)))
            {
                return true;
            }

            colonSeen |= colon >= 0;
        }

        return false;
    }

    private static Uri? TryParseAbsoluteUrl(string source)
    {
        // Why: Uri.TryCreate can throw IndexOutOfRangeException for some inputs with bidi marks.
        try
        {
            return Uri.TryCreate(source, UriKind.Absolute, out var uri) ? uri : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
