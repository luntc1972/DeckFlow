using DeckFlow.Core.Content;

namespace DeckFlow.Studio.Services;

/// <summary>Joins creator profile sources and measured profiles across their stores.</summary>
public sealed class CreatorProfileLinkService(
    ICreatorProfileSourceStore sourceStore,
    ICreatorStyleProfileStore profileStore,
    ILogger<CreatorProfileLinkService> logger)
{
    /// <summary>Loads source and measurement state once per normalized creator slug.</summary>
    public async Task<IReadOnlyDictionary<string, CreatorProfileLink>> GetLinksAsync(
        IReadOnlyCollection<string> slugs, CancellationToken cancellationToken = default)
    {
        var links = new Dictionary<string, CreatorProfileLink>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var profiles = await profileStore.GetAllAsync(cancellationToken);
            var bySlug = profiles.GroupBy(profile => NormalizeSlug(profile.Slug), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            // Why: bulk source reads would require a Core store interface change (D2).
            foreach (var slug in slugs.Select(NormalizeSlug).Where(slug => slug.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var source = await sourceStore.GetBySlugAsync(slug, cancellationToken);
                // Why: Listing accounts materializes the primary for sources saved before account rows existed.
                IReadOnlyList<CreatorProfileAccount> accounts = source is null ? [] : await sourceStore.ListAccountsAsync(slug, cancellationToken);
                bySlug.TryGetValue(slug, out var profile);
                links[slug] = new CreatorProfileLink
                {
                    Platform = source?.Platform,
                    Username = source?.ProfileUsername,
                    Accounts = accounts,
                    LastCrawledUtc = source?.LastCrawledUtc,
                    MeasuredUtc = profile?.UpdatedUtc,
                    InsufficientSample = profile?.InsufficientSample ?? false,
                };
            }
        }
        catch (OperationCanceledException)
        {
            links.Clear();
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not load creator profile links for {SlugCount} slugs", slugs.Count);
            links.Clear();
        }

        return links;
    }

    /// <summary>Loads a saved source for form prefill, treating failures as missing sources.</summary>
    public async Task<CreatorProfileSource?> GetSourceAsync(string slug, CancellationToken cancellationToken = default)
    {
        try
        {
            return await sourceStore.GetBySlugAsync(NormalizeSlug(slug), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not load creator profile source for {Slug}", StudioRequestGuard.SanitizeForLog(slug));
            return null;
        }
    }

    /// <summary>Loads the accounts for a builder, including a lazily materialized legacy primary.</summary>
    public async Task<IReadOnlyList<CreatorProfileAccount>> GetAccountsAsync(string slug, CancellationToken cancellationToken = default)
    {
        string normalizedSlug = NormalizeSlug(slug);
        if (normalizedSlug.Length == 0)
        {
            return [];
        }

        try
        {
            return await sourceStore.ListAccountsAsync(normalizedSlug, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return [];
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not load creator profile accounts for {Slug}", StudioRequestGuard.SanitizeForLog(normalizedSlug));
            return [];
        }
    }

    /// <summary>Normalizes a creator slug for profile lookups.</summary>
    public static string NormalizeSlug(string? slug) => slug?.Trim().ToLowerInvariant() ?? string.Empty;
}
