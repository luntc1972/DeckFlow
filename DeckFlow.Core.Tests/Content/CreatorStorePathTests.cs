using DeckFlow.Core.Content;
using Xunit;

namespace DeckFlow.Core.Tests.Content;

public sealed class CreatorStorePathTests
{
    private static readonly Action<string>[] StoreConstructors =
    [
        path => _ = new CreatorSourceStore(path),
        path => _ = new CreatorProfileSourceStore(path),
        path => _ = new CreatorDeckCacheStore(path),
        path => _ = new CreatorStyleProfileStore(path),
        path => _ = new CreatorStyleStatedRuleStore(path),
        path => _ = new SkippedVideoStore(path)
    ];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Constructor_NestedPath_CreatesDirectory(int storeIndex)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var directory = Path.Combine(root, "nested");
        try
        {
            StoreConstructors[storeIndex](Path.Combine(directory, "creator.db"));
            Assert.True(Directory.Exists(directory));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Constructor_InvalidPath_Throws(int storeIndex)
    {
        Assert.Throws<ArgumentNullException>(() => StoreConstructors[storeIndex](null!));
        Assert.Throws<ArgumentException>(() => StoreConstructors[storeIndex](string.Empty));
    }
}
