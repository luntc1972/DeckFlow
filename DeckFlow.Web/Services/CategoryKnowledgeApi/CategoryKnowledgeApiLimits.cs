namespace DeckFlow.Web.Services.CategoryKnowledgeApi;

/// <summary>
/// Input, output, rate and concurrency bounds for the keyed category knowledge API (512 MB hosting tier).
/// </summary>
public static class CategoryKnowledgeApiLimits
{
    /// <summary>Most card names accepted by one batch lookup.</summary>
    public const int MaxNames = 250;

    /// <summary>Longest accepted card, commander or board name.</summary>
    public const int MaxNameLength = 200;

    /// <summary>Most commander rows returned; larger results are flagged as truncated.</summary>
    public const int MaxCommanderRows = 5000;

    /// <summary>Requests allowed per partition per <see cref="Window"/>.</summary>
    public const int PermitLimit = 600;

    /// <summary>Requests queued once the permit limit is reached.</summary>
    public const int QueueLimit = 0;

    /// <summary>Commander queries allowed to run at once.</summary>
    public const int MaxConcurrentCommanderQueries = 2;

    /// <summary>Fixed rate-limit window.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    /// <summary>How long a commander query waits for a free slot before returning 503.</summary>
    public static readonly TimeSpan CommanderQueryWait = TimeSpan.FromSeconds(5);
}
