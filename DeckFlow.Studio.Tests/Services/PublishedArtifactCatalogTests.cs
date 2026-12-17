using DeckFlow.Studio.Services;

namespace DeckFlow.Studio.Tests.Services;

public sealed class PublishedArtifactCatalogTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;

    private PublishedArtifactCatalog Catalog => new(new StudioPrivateKbRootProvider(null, _root));

    [Fact]
    public async Task ListAsync_ListsAndParsesOnlyPublishedMarkdown()
    {
        await WriteAsync("first/a.md", """
            ---
            source: "Creator One"
            title: "Artifact A"
            url: "https://example.com/a"
            video_id: "abc"
            generated_utc: "2026-12-09T21:12:26Z"
            tags:
              archetype: ["midrange"]
              bracket: ["Battlecruiser"]
              card_category: ["draw"]
            ---
            ## Summary
            searchable body
            """);
        await WriteAsync("second/b.md", "---\nsource: Creator Two\ntitle: Podcast\n---\nPodcast body");
        await WriteAsync("second/bad.md", "---\ntitle: Broken");
        await WriteAsync("first/ignore.txt", "ignored");
        await WriteAsync("first/a.prompt.md", "baked prompt");
        await WriteAsync("second/b.PROMPT.MD", "ignored prompt");
        await WriteAsync("first/deeper/ignore.md", "ignored");
        var result = await Catalog.ListAsync(cancellationToken: CancellationToken.None);

        Assert.False(result.NotConfigured);
        Assert.Equal(3, result.Items.Count);
        var a = Assert.Single(result.Items, i => i.SourceSlug == "first");
        Assert.Equal("content-kb/first/a.md", a.RelativePath);
        Assert.Equal("Creator One", a.Source);
        Assert.Equal("Artifact A", a.Title);
        Assert.Equal("https://example.com/a", a.Url);
        Assert.Equal("abc", a.VideoId);
        Assert.Equal(DateTimeOffset.Parse("2026-12-09T21:12:26Z"), a.GeneratedUtc);
        Assert.Equal(["midrange"], a.Archetype);
        Assert.Equal(["Battlecruiser"], a.Bracket);
        Assert.Equal(["draw"], a.CardCategory);
        Assert.Contains("searchable body", a.SearchText);
        Assert.False(a.ParseWarning);
        var b = Assert.Single(result.Items, i => i.Title == "Podcast");
        Assert.Null(b.Url);
        Assert.Null(b.VideoId);
        Assert.Null(b.GeneratedUtc);
        Assert.Empty(b.Archetype);
        Assert.False(b.ParseWarning);
        Assert.True(Assert.Single(result.Items, i => i.Title == "bad").ParseWarning);
        Assert.Contains("searchable body", await Catalog.GetBodyAsync(a.RelativePath, CancellationToken.None));
    }

    [Fact]
    public async Task ListAsync_MissingRootOrContentFolderIsNotConfigured()
    {
        Assert.True((await Catalog.ListAsync()).NotConfigured);
        var missing = new PublishedArtifactCatalog(new StudioPrivateKbRootProvider(null, Path.Combine(_root, "missing")));
        Assert.True((await missing.ListAsync()).NotConfigured);
    }

    [Fact]
    public async Task GetBodyAsync_RejectsUnsafeAndNonMarkdownPaths()
    {
        await WriteAsync("first/a.md", "body");
        await WriteAsync("first/a.txt", "body");
        Assert.Equal("body", await Catalog.GetBodyAsync("content-kb/first/a.md"));
        Assert.Null(await Catalog.GetBodyAsync("content-kb/first/../first/a.md"));
        Assert.Null(await Catalog.GetBodyAsync(Path.Combine(_root, "content-kb", "first", "a.md")));
        Assert.Null(await Catalog.GetBodyAsync("content-kb/first/a.txt"));
    }

    [Fact]
    public async Task GetPromptAsync_PrefersBakedSiblingAndReconstructsWhenAbsent()
    {
        await WriteAsync("first/a.md", "---\ntitle: Artifact A\nsource: Creator\n---\nNotes body");
        var item = Assert.Single((await Catalog.ListAsync()).Items);
        var reconstructed = await Catalog.GetPromptAsync(item);
        Assert.Contains("Notes body", reconstructed);
        Assert.Contains("Artifact A", reconstructed);

        await WriteAsync("first/a.prompt.md", "Exact baked prompt\n");
        Assert.Equal("Exact baked prompt\n", await Catalog.GetPromptAsync(item));
    }

    [Fact]
    public async Task GetPromptAsync_RejectsUnsafePathsAndMissingNotes()
    {
        await WriteAsync("first/a.md", "notes");
        await WriteAsync("first/a.prompt.md", "prompt");
        var item = Assert.Single((await Catalog.ListAsync()).Items);
        var outside = Path.Combine(_root, "outside", "first");
        Directory.CreateDirectory(outside);
        await File.WriteAllTextAsync(Path.Combine(outside, "a.md"), "outside notes");
        Assert.Null(await Catalog.GetPromptAsync(item with { RelativePath = "outside/first/a.md" }));
        Assert.Null(await Catalog.GetPromptAsync(item with { RelativePath = "content-kb/first/../first/a.md" }));
        Assert.Null(await Catalog.GetPromptAsync(item with { RelativePath = Path.Combine(outside, "a.md") }));
        File.Delete(Path.Combine(_root, "content-kb", "first", "a.md"));
        Assert.Null(await Catalog.GetPromptAsync(item));
    }

    [Fact]
    public async Task Reads_PropagateCancellation()
    {
        await WriteAsync("first/a.md", "body");
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Catalog.ListAsync(cancellationToken: source.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Catalog.GetBodyAsync("content-kb/first/a.md", source.Token));
    }

    private async Task WriteAsync(string relative, string text)
    {
        var path = Path.Combine(_root, "content-kb", relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, text);
    }

    public void Dispose() => Directory.Delete(_root, true);
}
