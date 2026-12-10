using DeckFlow.Core.Knowledge;
using DeckFlow.Studio.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Tests.Services;

public sealed class PublishedArtifactMoverTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private IPrivateKbRootProvider Provider => new StudioPrivateKbRootProvider(null, _root);
    private PublishedArtifactMover Mover => new(Provider, NullLogger<PublishedArtifactMover>.Instance);
    private PublishedArtifactCatalog Catalog => new(Provider);

    [Fact]
    public async Task UnpublishAndRestore_MoveBothFilesAndUpdateCatalogAndReaders()
    {
        await WriteAsync("content-kb/creator/a.md", "---\ntitle: Artifact A\nsource: Creator\n---\nNotes");
        await WriteAsync("content-kb/creator/a.prompt.md", "Exact prompt");
        Assert.True((await Mover.UnpublishAsync("content-kb/creator/a.md")).Success);
        Assert.False(Directory.Exists(Full("content-kb/creator")));
        Assert.Empty((await Catalog.ListAsync()).Items);
        var item = Assert.Single((await Catalog.ListAsync(PublishedArea.Unpublished)).Items);
        Assert.Equal("unpublished/creator/a.md", item.RelativePath);
        Assert.Equal("Notes", await Catalog.GetBodyAsync(item.RelativePath));
        Assert.Equal("Exact prompt", await Catalog.GetPromptAsync(item));
        Assert.True((await Mover.RestoreAsync(item.RelativePath)).Success);
        Assert.False(Directory.Exists(Full("unpublished/creator")));
        Assert.Single((await Catalog.ListAsync()).Items);
        Assert.Empty((await Catalog.ListAsync(PublishedArea.Unpublished)).Items);
        Assert.Equal("Exact prompt", await File.ReadAllTextAsync(Full("content-kb/creator/a.prompt.md")));
    }

    [Fact]
    public async Task MissingUnpublishedArea_IsEmptyAndConfigured()
    {
        await WriteAsync("content-kb/creator/a.md", "notes");
        var result = await Catalog.ListAsync(PublishedArea.Unpublished);
        Assert.False(result.NotConfigured);
        Assert.Empty(result.Items);
    }

    [Theory]
    [InlineData("content-kb", "unpublished", "a.md")]
    [InlineData("content-kb", "unpublished", "a.prompt.md")]
    [InlineData("unpublished", "content-kb", "a.md")]
    [InlineData("unpublished", "content-kb", "a.prompt.md")]
    public async Task DestinationCollision_LeavesBothSourcesAndDestinationUntouched(string sourceArea, string destinationArea, string collision)
    {
        await WriteAsync(sourceArea + "/creator/a.md", "notes");
        await WriteAsync(sourceArea + "/creator/a.prompt.md", "prompt");
        await WriteAsync(destinationArea + "/creator/" + collision, "existing");
        var result = sourceArea == "content-kb"
            ? await Mover.UnpublishAsync(sourceArea + "/creator/a.md")
            : await Mover.RestoreAsync(sourceArea + "/creator/a.md");
        Assert.False(result.Success);
        Assert.Contains("already exists", result.Message);
        Assert.Equal("notes", await File.ReadAllTextAsync(Full(sourceArea + "/creator/a.md")));
        Assert.Equal("prompt", await File.ReadAllTextAsync(Full(sourceArea + "/creator/a.prompt.md")));
        Assert.Equal("existing", await File.ReadAllTextAsync(Full(destinationArea + "/creator/" + collision)));
    }

    [Theory]
    [InlineData("content-kb/creator/../creator/a.md")]
    [InlineData("outside/creator/a.md")]
    [InlineData("content-kb/creator/nested/a.md")]
    [InlineData("content-kb/creator/a.prompt.md")]
    [InlineData("content-kb/./a.md")]
    [InlineData("content-kb/creator/a:stream.md")]
    public async Task UnsafePaths_AreRefused(string path)
    {
        await WriteAsync("content-kb/creator/a.md", "notes");
        Assert.False((await Mover.UnpublishAsync(path)).Success);
        Assert.False((await Mover.UnpublishAsync(Full("content-kb/creator/a.md"))).Success);
        Assert.Equal("notes", await File.ReadAllTextAsync(Full("content-kb/creator/a.md")));
    }

    [Fact]
    public async Task MissingSourceWrongAreaAndCancellation_DoNotMoveFiles()
    {
        Assert.False((await Mover.UnpublishAsync("content-kb/creator/missing.md")).Success);
        await WriteAsync("content-kb/creator/a.md", "notes");
        Assert.False((await Mover.RestoreAsync("content-kb/creator/a.md")).Success);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Mover.UnpublishAsync("content-kb/creator/a.md", cancellation.Token));
        Assert.True(File.Exists(Full("content-kb/creator/a.md")));
    }

    [Theory]
    [InlineData(false, "unpublished/creator/a.md")]
    [InlineData(true, "unpublished/creator/../creator/a.md")]
    [InlineData(true, "unpublished/creator/a.prompt.md")]
    public async Task InvalidUnpublishedPaths_LeaveBothFilesUntouched(bool restore, string path)
    {
        await WriteAsync("unpublished/creator/a.md", "notes");
        await WriteAsync("unpublished/creator/a.prompt.md", "prompt");
        var result = restore ? await Mover.RestoreAsync(path) : await Mover.UnpublishAsync(path);
        Assert.False(result.Success);
        Assert.Equal("notes", await File.ReadAllTextAsync(Full("unpublished/creator/a.md")));
        Assert.Equal("prompt", await File.ReadAllTextAsync(Full("unpublished/creator/a.prompt.md")));
        Assert.False(Directory.Exists(Full("content-kb/creator")));
    }

    [Fact]
    public async Task AlternateCaseSource_LeavesBothFilesUntouched()
    {
        await WriteAsync("content-kb/creator/a.md", "notes");
        await WriteAsync("content-kb/creator/a.prompt.md", "prompt");
        var caseInsensitive = File.Exists(Full("content-kb/creator/A.md"));
        var result = await Mover.UnpublishAsync("content-kb/creator/A.md");
        Assert.False(result.Success);
        Assert.Equal(caseInsensitive ? "The artifact path does not match the file on disk."
            : "The source notes file is missing.", result.Message);
        Assert.Equal("notes", await File.ReadAllTextAsync(Full("content-kb/creator/a.md")));
        Assert.Equal("prompt", await File.ReadAllTextAsync(Full("content-kb/creator/a.prompt.md")));
        Assert.False(Directory.Exists(Full("unpublished/creator")));
    }

    [Fact]
    public async Task NoSibling_MovesNotesAndPreservesNonemptySourceDirectory()
    {
        await WriteAsync("content-kb/creator/a.md", "notes");
        await WriteAsync("content-kb/creator/other.md", "other");
        Assert.True((await Mover.UnpublishAsync("content-kb/creator/a.md")).Success);
        Assert.True(File.Exists(Full("content-kb/creator/other.md")));
        Assert.True(File.Exists(Full("unpublished/creator/a.md")));
    }

    [Theory]
    [InlineData("content-kb")]
    [InlineData("content-kb/creator")]
    [InlineData("content-kb/creator/a.md")]
    [InlineData("content-kb/creator/a.prompt.md")]
    [InlineData("unpublished")]
    [InlineData("unpublished/creator")]
    [InlineData("unpublished/creator/a.md")]
    [InlineData("unpublished/creator/a.prompt.md")]
    public async Task LinkedFilesAndDirectories_AreRefused(string linkedPath)
    {
        await WriteAsync("outside/creator/a.md", "outside notes");
        await WriteAsync("outside/creator/a.prompt.md", "outside prompt");
        var target = Full(linkedPath.EndsWith(".md", StringComparison.Ordinal)
            ? "outside/creator/" + Path.GetFileName(linkedPath)
            : linkedPath.EndsWith("creator", StringComparison.Ordinal) ? "outside/creator" : "outside");
        Directory.CreateDirectory(Path.GetDirectoryName(Full(linkedPath))!);
        if (linkedPath.EndsWith(".md", StringComparison.Ordinal)) File.CreateSymbolicLink(Full(linkedPath), target);
        else Directory.CreateSymbolicLink(Full(linkedPath), target);
        if (!linkedPath.StartsWith("content-kb", StringComparison.Ordinal))
            await WriteAsync("content-kb/creator/a.md", "source notes");
        else if (linkedPath.EndsWith("a.prompt.md", StringComparison.Ordinal))
            await WriteAsync("content-kb/creator/a.md", "source notes");
        Assert.False((await Mover.UnpublishAsync("content-kb/creator/a.md")).Success);
        Assert.Equal("outside notes", await File.ReadAllTextAsync(Full("outside/creator/a.md")));
        Assert.Equal("outside prompt", await File.ReadAllTextAsync(Full("outside/creator/a.prompt.md")));
        Assert.Null(await Catalog.GetBodyAsync(linkedPath));
    }

    [WindowsFact]
    public async Task LockedSibling_RollsBackNotes()
    {
        await WriteAsync("content-kb/creator/a.md", "notes");
        await WriteAsync("content-kb/creator/a.prompt.md", "prompt");
        using (File.Open(Full("content-kb/creator/a.prompt.md"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False((await Mover.UnpublishAsync("content-kb/creator/a.md")).Success);
        }
        Assert.Equal("notes", await File.ReadAllTextAsync(Full("content-kb/creator/a.md")));
        Assert.Equal("prompt", await File.ReadAllTextAsync(Full("content-kb/creator/a.prompt.md")));
        Assert.False(File.Exists(Full("unpublished/creator/a.md")));
    }

    private string Full(string path) => Path.Combine(_root, path);
    private async Task WriteAsync(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(path))!);
        await File.WriteAllTextAsync(Full(path), contents);
    }

    public void Dispose() => Directory.Delete(_root, true);

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows()) Skip = "Exclusive file locks prevent rename only on Windows.";
        }
    }
}
