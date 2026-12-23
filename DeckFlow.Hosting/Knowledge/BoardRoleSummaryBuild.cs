using System.Data.Common;

namespace DeckFlow.Core.Knowledge;

/// <summary>Controls work and time limits for a Postgres board-role summary rebuild.</summary>
public sealed record BoardRoleSummaryBuildOptions
{
    // Why: Smaller ranges and longer timeouts fit the 0.1 CPU, 256 MB production database.
    /// <summary>Gets the server and client timeout, in seconds, for a deck-range command.</summary>
    public int RangeTimeoutSeconds { get; init; } = 300;

    /// <summary>Gets the server and client timeout, in seconds, for label normalization, archive, and publish commands.</summary>
    public int PublishTimeoutSeconds { get; init; } = 1800;

    /// <summary>Gets the elapsed-time limit for the rebuild worker.</summary>
    public TimeSpan BuildTimeout { get; init; } = TimeSpan.FromMinutes(60);

    /// <summary>Gets the target number of distinct linked decks per range.</summary>
    public int DecksPerRange { get; init; } = 10_000;

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(RangeTimeoutSeconds, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(RangeTimeoutSeconds, int.MaxValue / 1000);
        ArgumentOutOfRangeException.ThrowIfLessThan(PublishTimeoutSeconds, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(PublishTimeoutSeconds, int.MaxValue / 1000);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(BuildTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(BuildTimeout, TimeSpan.FromMilliseconds(uint.MaxValue - 1));
        ArgumentOutOfRangeException.ThrowIfLessThan(DecksPerRange, 1);
    }
}

/// <summary>Identifies the next rebuild command and the progress completed so far.</summary>
/// <param name="Phase">The command's phase name.</param>
/// <param name="RangesDone">The number of completed deck ranges.</param>
/// <param name="RangesTotal">The number of discovered deck ranges.</param>
/// <param name="CommandTimeoutSeconds">The timeout budget for the upcoming command.</param>
public sealed record BoardRoleSummaryBuildProgress(string Phase, int RangesDone, int RangesTotal, int CommandTimeoutSeconds);

/// <summary>A terminal board-role summary build status.</summary>
public enum BoardRoleSummaryBuildStatus
{
    /// <summary>The generation and build record were committed together.</summary>
    Succeeded,

    /// <summary>The build failed and did not publish a generation.</summary>
    Failed,

    /// <summary>The build was cancelled and did not publish a generation.</summary>
    Cancelled,

    /// <summary>The rebuild request was refused before it acquired a lock.</summary>
    Rejected
}

/// <summary>A durable board-role summary rebuild outcome.</summary>
public sealed record BoardRoleSummaryBuildRecord
{
    /// <summary>Gets the unique id of the build attempt.</summary>
    public Guid BuildId { get; init; }

    /// <summary>Gets the optional maintenance run id associated with the attempt.</summary>
    public Guid? MaintenanceRunId { get; init; }

    /// <summary>Gets the UTC time at which the attempt started.</summary>
    public DateTime StartedUtc { get; init; }

    /// <summary>Gets the UTC time at which the terminal status was recorded.</summary>
    public DateTime EndedUtc { get; init; }

    /// <summary>Gets the terminal status of the attempt.</summary>
    public BoardRoleSummaryBuildStatus Status { get; init; }

    /// <summary>Gets the number of role rows published by the attempt.</summary>
    public long RoleRows { get; init; }

    /// <summary>Gets the number of presence rows published by the attempt.</summary>
    public long PresenceRows { get; init; }

    /// <summary>Gets the number of completed deck ranges.</summary>
    public int RangesDone { get; init; }

    /// <summary>Gets the number of discovered deck ranges.</summary>
    public int RangesTotal { get; init; }

    /// <summary>Gets the recorded error or rejection reason, if present.</summary>
    public string? ErrorText { get; init; }
}

/// <summary>The result of a rebuild attempt, including an unknown outcome when Postgres cannot resolve it.</summary>
/// <param name="BuildId">The build id to use for later reconciliation.</param>
/// <param name="Record">The durable build record, or null when its outcome is unknown.</param>
public sealed record BoardRoleSummaryBuildOutcome(Guid BuildId, BoardRoleSummaryBuildRecord? Record);

/// <summary>Owns the reserved Postgres connection and transaction until run, cancelled or disposed.</summary>
public sealed class BoardRoleSummaryBuildHandle : IAsyncDisposable
{
    private int _claimed;

    internal BoardRoleSummaryBuildHandle(CardCategoryRepository owner, DbConnection connection, DbTransaction transaction)
    {
        Owner = owner;
        Connection = connection;
        Transaction = transaction;
        BuildId = Guid.NewGuid();
        StartedUtc = DateTime.UtcNow;
    }

    /// <summary>Gets the build id allocated when the advisory lock was acquired.</summary>
    public Guid BuildId { get; }

    internal DateTime StartedUtc { get; }
    internal CardCategoryRepository Owner { get; }
    internal DbConnection Connection { get; }
    internal DbTransaction Transaction { get; }

    internal void Claim(CardCategoryRepository owner)
    {
        if (!ReferenceEquals(Owner, owner) || !TryClaim())
        {
            throw new InvalidOperationException("The build handle belongs to another repository or has already been used.");
        }
    }

    private bool TryClaim() => Interlocked.Exchange(ref _claimed, 1) == 0;

    /// <summary>Rolls back an unused reservation and releases its connection.</summary>
    public ValueTask DisposeAsync() => TryClaim() ? DisposeResourcesAsync() : ValueTask.CompletedTask;

    internal async ValueTask DisposeResourcesAsync()
    {
        try
        {
            await Transaction.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            await Connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}
