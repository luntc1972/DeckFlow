using System.Globalization;
using System.Text.Json;
using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;

namespace DeckFlow.Studio.Services;

/// <summary>Reads the local published artifact catalog without modifying it.</summary>
/// <param name="rootProvider">Provider for the private knowledge base root.</param>
public sealed class PublishedArtifactCatalog(IPrivateKbRootProvider rootProvider)
{
    /// <summary>Lists published Markdown artifacts and parses their metadata.</summary>
    /// <param name="cancellationToken">Token to cancel asynchronous file reads.</param>
    public Task<PublishedArtifactCatalogResult> ListAsync(CancellationToken cancellationToken) => ListAsync(PublishedArea.Published, cancellationToken);

    /// <summary>Lists Markdown artifacts in the selected area.</summary>
    /// <param name="area">Area to list.</param>
    /// <param name="cancellationToken">Token to cancel asynchronous file reads.</param>
    public async Task<PublishedArtifactCatalogResult> ListAsync(PublishedArea area = PublishedArea.Published, CancellationToken cancellationToken = default)
    {
        string? root = null;
        try
        {
            var kb = rootProvider.GetRoot();
            root = kb.Root;
            var areaDirectory = Path.Combine(root, PublishedArtifactPaths.AreaName(area));
            if (!Directory.Exists(areaDirectory) || PublishedArtifactPaths.IsLink(areaDirectory))
            {
                return new(root, area == PublishedArea.Published, []);
            }

            var items = new List<PublishedArtifactSummary>();
            foreach (var directory in Directory.EnumerateDirectories(areaDirectory))
            {
                if (PublishedArtifactPaths.IsLink(directory))
                {
                    continue;
                }

                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    if (!IsMarkdown(file) || !PublishedArtifactPaths.TryResolve(kb, Path.GetRelativePath(root, file).Replace('\\', '/'), true, out _)
                        || file.EndsWith(ContentKbPromptResolver.PromptSuffix, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var relativePath = Path.GetRelativePath(root, file).Replace('\\', '/');
                    var slug = Path.GetFileName(directory);
                    try
                    {
                        items.Add(Parse(relativePath, slug, await File.ReadAllTextAsync(file, cancellationToken)));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        items.Add(Parse(relativePath, slug, ""));
                    }
                }
            }

            return new(root, false, items);
        }
        catch (InvalidOperationException)
        {
            return new(root, true, []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(root, false, [], "Unable to read published artifacts.");
        }
    }

    /// <summary>Reads the Markdown body of a published artifact, or returns null if unavailable.</summary>
    /// <param name="relativePath">Artifact path relative to the knowledge base root.</param>
    /// <param name="cancellationToken">Token to cancel the asynchronous file read.</param>
    public async Task<string?> GetBodyAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        try
        {
            var root = rootProvider.GetRoot();
            if (!TryResolveArtifact(root, relativePath, out var file))
            {
                return null;
            }

            return ContentArtifactParser.SplitHeader(await File.ReadAllTextAsync(file, cancellationToken)).Body;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Reads the baked prompt or reconstructs it from the published notes.</summary>
    /// <param name="item">Published artifact metadata and relative path.</param>
    /// <param name="cancellationToken">Token to cancel asynchronous file reads.</param>
    public async Task<string?> GetPromptAsync(PublishedArtifactSummary item, CancellationToken cancellationToken = default)
    {
        try
        {
            var root = rootProvider.GetRoot();
            if (!TryResolveArtifact(root, item.RelativePath, out var file))
            {
                return null;
            }

            var notesRaw = await File.ReadAllTextAsync(file, cancellationToken);
            var siblingPath = ContentKbPromptResolver.PromptPathFor(item.RelativePath);
            var sibling = siblingPath is not null && TryResolveArtifact(root, siblingPath, out var siblingFile)
                ? await File.ReadAllTextAsync(siblingFile, cancellationToken)
                : null;
            return ContentKbPromptResolver.BuildOrReconstruct(sibling, notesRaw, item.Title, item.Source, item.Url ?? "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static bool TryResolveArtifact(PrivateKbRoot root, string relativePath, out string file) =>
        PublishedArtifactPaths.TryResolve(root, relativePath, true, out file);

    private static bool IsMarkdown(string path) => string.Equals(Path.GetExtension(path), ".md", StringComparison.OrdinalIgnoreCase);

    private static PublishedArtifactSummary Parse(string path, string slug, string raw)
    {
        var (header, body) = ContentArtifactParser.SplitHeader(raw);
        var warning = header.Count == 0;
        string? Value(string key)
        {
            if (!header.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            if (!value.StartsWith('"'))
            {
                return value.Trim('\'');
            }

            try
            {
                return JsonSerializer.Deserialize<string>(value);
            }
            catch (JsonException)
            {
                warning = true;
                return value.Trim('"');
            }
        }

        IReadOnlyList<string> Tags(string key)
        {
            if (!header.TryGetValue(key, out var value))
            {
                return [];
            }

            try
            {
                var tags = JsonSerializer.Deserialize<string?[]>(value);
                if (tags is null || tags.Any(string.IsNullOrWhiteSpace))
                {
                    warning = true;
                }

                return tags?.OfType<string>().Where(tag => !string.IsNullOrWhiteSpace(tag)).ToArray() ?? [];
            }
            catch (JsonException)
            {
                warning = true;
                return [];
            }
        }

        var source = Value("source");
        var title = Value("title");
        warning |= string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(title);
        source = string.IsNullOrWhiteSpace(source) ? slug : source;
        title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(path) : title;
        var date = Value("generated_utc");
        DateTimeOffset? generated = DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;
        warning |= date is not null && generated is null;
        var archetype = Tags("archetype");
        var bracket = Tags("bracket");
        var category = Tags("card_category");
        return new(path, slug, source, title, Value("url"), Value("video_id"), generated,
            archetype, bracket, category, $"{title} {source} {body}", warning);
    }
}
