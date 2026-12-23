using DeckFlow.Core.Content;

namespace DeckFlow.Studio.Tests;

/// <summary>
/// In-memory stand-in for <see cref="ICreatorProfileSourceStore"/> that records reads and upserts
/// and supports configured read failures for tests.
/// </summary>
internal sealed class FakeCreatorProfileSourceStore(CreatorProfileSource? existing = null) : ICreatorProfileSourceStore
{
    private CreatorProfileSource? _existing = existing;
    private readonly Dictionary<string, List<CreatorProfileAccount>> _accounts = new(StringComparer.Ordinal);
    private readonly List<CreatorProfileAccount> _addedAccounts = [];
    private readonly List<(string Slug, string Platform, string Username, string? ProfileUrl)> _replacedPrimaries = [];
    private readonly List<(string Slug, string Platform, string Username)> _removedAccounts = [];
    private readonly List<string> _clearedAccountStamps = [];

    /// <summary>Accounts added by explicit calls.</summary>
    public IReadOnlyList<CreatorProfileAccount> AddedAccounts => _addedAccounts;

    /// <summary>New identities supplied to primary replacements.</summary>
    public IReadOnlyList<(string Slug, string Platform, string Username, string? ProfileUrl)> ReplacedPrimaries => _replacedPrimaries;

    /// <summary>Identities removed by explicit calls.</summary>
    public IReadOnlyList<(string Slug, string Platform, string Username)> RemovedAccounts => _removedAccounts;

    /// <summary>Builder slugs whose account stamps were cleared.</summary>
    public IReadOnlyList<string> ClearedAccountStamps => _clearedAccountStamps;

    public List<CreatorProfileSource> Upserts { get; } = [];
    public Dictionary<string, CreatorProfileSource> Sources { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Reads { get; } = [];
    public Exception? ReadException { get; set; }
    public Exception? AccountReadException { get; set; }

    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<CreatorProfileSource?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        Reads.Add(slug);
        return ReadException is null
            ? Task.FromResult(Sources.GetValueOrDefault(slug) ?? _existing)
            : Task.FromException<CreatorProfileSource?>(ReadException);
    }

    public Task SetLastCrawledAsync(string slug, DateTimeOffset whenUtc, CancellationToken cancellationToken = default)
    {
        var source = FindSource(slug);
        if (source is not null)
        {
            Sources[slug] = source with { LastCrawledUtc = whenUtc };
        }

        return Task.CompletedTask;
    }

    public Task UpsertAsync(CreatorProfileSource source, CancellationToken cancellationToken = default)
    {
        var existed = FindSource(source.Slug) is not null;
        Upserts.Add(source);
        Sources[source.Slug] = source;
        var accounts = MaterializeAccounts(source);
        if (existed)
        {
            var index = accounts.FindIndex(account => IsPrimary(account, source));
            accounts[index] = accounts[index] with { Username = source.ProfileUsername };
        }

        _accounts[source.Slug] = accounts;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CreatorProfileAccount>> ListAccountsAsync(string slug, CancellationToken cancellationToken = default)
    {
        if (AccountReadException is not null)
        {
            return Task.FromException<IReadOnlyList<CreatorProfileAccount>>(AccountReadException);
        }

        var source = FindSource(slug);
        return Task.FromResult<IReadOnlyList<CreatorProfileAccount>>(source is null ? [] : ReadAccounts(source));
    }

    /// <inheritdoc />
    public Task AddAccountAsync(CreatorProfileAccount account, CancellationToken cancellationToken = default)
    {
        var source = FindSource(account.Slug);
        if (source is null)
        {
            return Task.FromException(new DeckBuilderNotFoundException());
        }

        var accounts = MaterializeAccounts(source);
        var added = account with { Platform = NormalizePlatform(account.Platform), IsPrimary = false };
        if (accounts.Exists(existingAccount => MatchesAccount(existingAccount, added.Platform, added.Username)))
        {
            return Task.FromException(new AccountAlreadyExistsException());
        }

        accounts.Add(added);
        _accounts[source.Slug] = accounts;
        _addedAccounts.Add(added);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ReplacePrimaryAccountAsync(string slug, string platform, string username, string? profileUrl, CancellationToken cancellationToken = default)
    {
        var source = FindSource(slug);
        if (source is null)
        {
            return Task.FromException(new DeckBuilderNotFoundException());
        }

        platform = NormalizePlatform(platform);
        var accounts = MaterializeAccounts(source);
        var oldPrimary = accounts.Find(account => IsPrimary(account, source))!;
        var index = accounts.FindIndex(account => MatchesAccount(account, platform, username));
        if (index >= 0)
        {
            accounts[index] = accounts[index] with { Username = username, ProfileUrl = profileUrl, LastCrawledUtc = null };
        }
        else
        {
            accounts.Add(new CreatorProfileAccount
            {
                Slug = slug,
                Platform = platform,
                Username = username,
                ProfileUrl = profileUrl,
                AddedUtc = DateTimeOffset.UtcNow
            });
        }

        if (!MatchesAccount(oldPrimary, platform, username))
        {
            accounts.Remove(oldPrimary);
        }

        Sources[slug] = source with
        {
            Platform = platform,
            ProfileUsername = username,
            ProfileUrl = profileUrl,
            LastCrawledUtc = null
        };
        _accounts[slug] = accounts;
        _replacedPrimaries.Add((slug, platform, username, profileUrl));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> RemoveAccountAsync(string slug, string platform, string username, CancellationToken cancellationToken = default)
    {
        var source = FindSource(slug);
        if (source is null)
        {
            return Task.FromResult(false);
        }

        platform = NormalizeStoredPlatform(platform);
        var accounts = MaterializeAccounts(source);
        var removed = accounts.Find(account => MatchesAccount(account, platform, username));
        if (removed is null)
        {
            _accounts[slug] = accounts;
            return Task.FromResult(false);
        }

        if (accounts.Count == 1)
        {
            return Task.FromException<bool>(new LastAccountException());
        }

        accounts.Remove(removed);
        if (IsPrimary(removed, source))
        {
            var promoted = OrderAccounts(accounts).First();
            Sources[slug] = source with
            {
                Platform = promoted.Platform,
                ProfileUsername = promoted.Username,
                ProfileUrl = promoted.ProfileUrl
            };
        }

        _accounts[slug] = accounts;
        _removedAccounts.Add((slug, platform, username));
        return Task.FromResult(true);
    }

    /// <inheritdoc />
    public Task SetAccountLastCrawledAsync(string slug, string platform, string username, DateTimeOffset? whenUtc, CancellationToken cancellationToken = default)
    {
        var source = FindSource(slug);
        if (source is not null)
        {
            platform = NormalizeStoredPlatform(platform);
            var accounts = MaterializeAccounts(source);
            var index = accounts.FindIndex(account => MatchesAccount(account, platform, username));
            if (index >= 0)
            {
                accounts[index] = accounts[index] with { LastCrawledUtc = whenUtc };
            }

            _accounts[slug] = accounts;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ClearAccountsLastCrawledAsync(string slug, CancellationToken cancellationToken = default)
    {
        var source = FindSource(slug);
        if (source is not null)
        {
            var accounts = MaterializeAccounts(source);
            for (var index = 0; index < accounts.Count; index++)
            {
                accounts[index] = accounts[index] with { LastCrawledUtc = null };
            }

            _accounts[slug] = accounts;
        }

        _clearedAccountStamps.Add(slug);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<CreatorProfileBuilderSummary>> ListBuildersAsync(CancellationToken cancellationToken = default)
    {
        IEnumerable<CreatorProfileSource> builders = Sources.Values;
        if (_existing is not null && !Sources.ContainsKey(_existing.Slug))
        {
            builders = builders.Append(_existing);
        }

        var summaries = builders.OrderBy(source => source.Slug, StringComparer.Ordinal).Select(source =>
        {
            var accounts = ReadAccounts(source);
            return new CreatorProfileBuilderSummary
            {
                Slug = source.Slug,
                DisplayName = source.DisplayName,
                Accounts = accounts,
                LastCrawledUtc = accounts.Max(account => account.LastCrawledUtc),
                UpdatedUtc = source.UpdatedUtc
            };
        }).ToArray();
        return Task.FromResult<IReadOnlyList<CreatorProfileBuilderSummary>>(summaries);
    }

    /// <inheritdoc />
    public Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default)
    {
        var count = 0;
        foreach (var slug in identity.FolderSlugs.Append(identity.CanonicalSlug).Distinct(StringComparer.Ordinal))
        {
            if (FindSource(slug) is not null)
            {
                count++;
                Sources.Remove(slug);
            }

            if (_existing?.Slug == slug)
            {
                _existing = null;
            }

            _accounts.Remove(slug);
        }

        return Task.FromResult(count);
    }

    private CreatorProfileSource? FindSource(string slug)
    {
        // Why: Account operations require a stored slug even when the legacy GetBySlugAsync fixture has a fallback.
        var stored = Sources.GetValueOrDefault(slug);
        if (stored?.Slug == slug)
        {
            return stored;
        }

        return _existing?.Slug == slug ? _existing : null;
    }

    private List<CreatorProfileAccount> MaterializeAccounts(CreatorProfileSource source)
    {
        // Why: A rejected mutation must leave lazy materialization uncommitted, just like the store's transaction.
        List<CreatorProfileAccount> accounts = _accounts.TryGetValue(source.Slug, out var saved) ? [.. saved] : [];
        if (!accounts.Exists(account => IsPrimary(account, source)))
        {
            accounts.Add(new CreatorProfileAccount
            {
                Slug = source.Slug,
                Platform = NormalizeStoredPlatform(source.Platform),
                Username = source.ProfileUsername,
                ProfileUrl = source.ProfileUrl,
                LastCrawledUtc = source.LastCrawledUtc,
                AddedUtc = source.UpdatedUtc
            });
        }

        return accounts;
    }

    private IReadOnlyList<CreatorProfileAccount> ReadAccounts(CreatorProfileSource source)
    {
        var accounts = MaterializeAccounts(source);
        _accounts[source.Slug] = accounts;
        return OrderAccounts(accounts.Select(account => account with { IsPrimary = IsPrimary(account, source) })).ToArray();
    }

    private static IOrderedEnumerable<CreatorProfileAccount> OrderAccounts(IEnumerable<CreatorProfileAccount> accounts)
        => accounts.OrderByDescending(account => account.IsPrimary)
            .ThenBy(account => account.AddedUtc)
            .ThenBy(account => account.Platform, StringComparer.Ordinal)
            .ThenBy(account => account.Username, StringComparer.Ordinal);

    private static bool IsPrimary(CreatorProfileAccount account, CreatorProfileSource source)
        => MatchesAccount(account, source.Platform.Trim(' '), source.ProfileUsername);

    private static bool MatchesAccount(CreatorProfileAccount account, string platform, string username)
        => CreatorAccountNames.Comparer.Equals(account.Platform, platform)
            && CreatorAccountNames.Comparer.Equals(account.Username, username);

    private static string NormalizePlatform(string platform) => platform.Trim().ToLowerInvariant();

    // Why: SQLite's lower(trim(platform)) folds ASCII and trims spaces when materializing legacy data.
    private static string NormalizeStoredPlatform(string platform)
        => string.Concat(platform.Trim(' ').Select(character => character is >= 'A' and <= 'Z' ? char.ToLowerInvariant(character) : character));
}
