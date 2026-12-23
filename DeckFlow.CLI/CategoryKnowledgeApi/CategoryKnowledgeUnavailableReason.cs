namespace DeckFlow.CLI.CategoryKnowledgeApi;

/// <summary>
/// Why the remote category knowledge API could not answer.
/// </summary>
public enum CategoryKnowledgeUnavailableReason
{
    /// <summary>No HTTP response: DNS, connection or transport failure.</summary>
    Unreachable,

    /// <summary>404: wrong or missing key, the API is dark, or the caller was rate limited.</summary>
    KeyRejectedOrDark,

    /// <summary>5xx, 408 or 429 after retries.</summary>
    ServerError,

    /// <summary>The pipeline's own timeout expired.</summary>
    Timeout,

    /// <summary>The consumer cancelled an in-flight request; still a run failure under fail-loud.</summary>
    CallerTimeout,

    /// <summary>Any other non-success status, or a body that could not be read.</summary>
    BadResponse,

    /// <summary>The configured base URL returned a redirect.</summary>
    Redirected,
}
