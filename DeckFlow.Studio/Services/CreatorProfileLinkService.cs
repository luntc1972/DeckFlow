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
            var bySlug = profiles.GroupBy(profile => Normalize(profile.Slug), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            foreach (var slug in slugs.Select(Normalize).Where(slug => slug.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var source = await sourceStore.GetBySlugAsync(slug, cancellationToken);
                bySlug.TryGetValue(slug, out var profile);
                links[slug] = new CreatorProfileLink
                {
                    Platform = source?.Platform,
                    Username = source?.ProfileUsername,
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
            return await sourceStore.GetBySlugAsync(Normalize(slug), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not load creator profile source for {Slug}", slug);
            return null;
        }
    }

    private static string Normalize(string slug) => slug.Trim().ToLowerInvariant();
}
