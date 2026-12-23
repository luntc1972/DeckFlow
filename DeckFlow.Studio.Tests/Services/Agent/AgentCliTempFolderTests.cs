using System.Text;
using DeckFlow.Studio.Services.Agent;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Tests.Services.Agent;

/// <summary>Checks that the CLI temporary folder owns the files it writes.</summary>
public sealed class AgentCliTempFolderTests
{
    /// <summary>Checks the output path and the exact bytes of non-Latin text.</summary>
    [Fact]
    public async Task WriteAllTextAsync_PlainNameAndNonLatinText_WritesUtf8WithoutBomInsideFolder()
    {
        using var folder = new AgentCliTempFolder(TimeProvider.System, NullLogger.Instance);
        const string fileName = "run-spec.json";
        const string text = """{"card":"稲妻"}""";

        var path = await folder.WriteAllTextAsync(fileName, text, CancellationToken.None);

        Assert.True(Path.IsPathFullyQualified(path));
        Assert.Equal(folder.GetPath(fileName), path);
        Assert.Equal(Encoding.UTF8.GetBytes(text), File.ReadAllBytes(path));
    }

    /// <summary>Checks both path styles and the parent directory segment.</summary>
    [Theory]
    [InlineData("child/file.json")]
    [InlineData("child\\file.json")]
    [InlineData("C:file.json")]
    [InlineData("..")]
    public async Task WriteAllTextAsync_NameWithSeparatorDriveOrParentSegment_RejectsWithoutWriting(string fileName)
    {
        using var folder = new AgentCliTempFolder(TimeProvider.System, NullLogger.Instance);
        var folderPath = Path.GetDirectoryName(folder.GetPath("budget.json"))!;

        await Assert.ThrowsAsync<ArgumentException>("fileName",
            () => folder.WriteAllTextAsync(fileName, "{}", CancellationToken.None));

        Assert.Empty(Directory.EnumerateFileSystemEntries(folderPath));
    }

    /// <summary>Checks that a duplicate leaves the original contents and no extra file.</summary>
    [Fact]
    public async Task WriteAllTextAsync_DuplicateName_RejectsWithoutReplacingOriginal()
    {
        using var folder = new AgentCliTempFolder(TimeProvider.System, NullLogger.Instance);
        const string fileName = "budget.json";
        var path = await folder.WriteAllTextAsync(fileName, "original", CancellationToken.None);

        await Assert.ThrowsAsync<IOException>(
            () => folder.WriteAllTextAsync(fileName, "replacement", CancellationToken.None));

        Assert.Equal("original", File.ReadAllText(path));
        Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path)!)));
    }

    /// <summary>Checks cancellation before any file is created.</summary>
    [Fact]
    public async Task WriteAllTextAsync_CanceledToken_LeavesFolderEmpty()
    {
        using var folder = new AgentCliTempFolder(TimeProvider.System, NullLogger.Instance);
        const string fileName = "budget.json";
        var folderPath = Path.GetDirectoryName(folder.GetPath(fileName))!;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => folder.WriteAllTextAsync(fileName, "{}", new CancellationToken(canceled: true)));

        Assert.Empty(Directory.EnumerateFileSystemEntries(folderPath));
    }

    /// <summary>Checks that disposal deletes the written file with its folder and prevents further writes.</summary>
    [Fact]
    public async Task WriteAllTextAsync_DisposedFolder_RemovesFilesAndRejectsFurtherWrites()
    {
        using var folder = new AgentCliTempFolder(TimeProvider.System, NullLogger.Instance);
        var path = await folder.WriteAllTextAsync("budget.json", "{}", CancellationToken.None);
        Assert.True(File.Exists(path));

        folder.Dispose();

        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => folder.WriteAllTextAsync("run-spec.json", "{}", CancellationToken.None));
    }
}
