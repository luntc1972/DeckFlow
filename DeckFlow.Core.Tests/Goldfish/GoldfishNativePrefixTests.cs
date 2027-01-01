using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks the boundary between embedded abilities and lines still owned by C#.</summary>
public sealed class GoldfishNativePrefixTests
{
    [Fact]
    public void EmbeddedPrefixes_EachEntry_ProtectsItsNativeLinesOnly()
    {
        using var stream = typeof(GoldfishCardRules).Assembly.GetManifestResourceStream("DeckFlow.Core.Goldfish.NativeLinePrefixes.json");
        Assert.NotNull(stream);
        using var document = JsonDocument.Parse(stream);
        var cards = document.RootElement.EnumerateObject().ToArray();
        Assert.NotEmpty(cards);
        foreach (var entry in cards)
        {
            var card = Blank with { Name = entry.Name };
            Assert.NotNull(GoldfishPlayer.ModelFor(card.Name));
            Assert.False(GoldfishRuleOwnership.HasExclusiveModel(card));
            Assert.False(GoldfishRuleOwnership.OwnsNativeLine(card, "When this creature enters, draw a card."));
            var prefixes = entry.Value.EnumerateArray().Select(value => value.GetString()).ToArray();
            Assert.NotEmpty(prefixes);
            foreach (string? prefix in prefixes)
            {
                Assert.False(string.IsNullOrWhiteSpace(prefix));
                Assert.True(GoldfishRuleOwnership.OwnsNativeLine(card, prefix + " additional text"));
                Assert.False(GoldfishRuleOwnership.OwnsNativeLine(Blank, prefix));
            }
        }
    }

    [Fact]
    public void DefaultHash_IncludesNativeReservationsAlongsideCardDocuments()
    {
        var assembly = typeof(GoldfishCardRules).Assembly;
        const string folder = "DeckFlow.Core.Goldfish.CardRules.";
        var cards = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string path in assembly.GetManifestResourceNames().Where(path => path.StartsWith(folder, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(path)!;
            var definition = new GoldfishCardRuleReader(path, []).Read(stream, local: false)!;
            cards.Add(definition.LandText is { } text ? "\0" + text : definition.Card, definition.Digest);
        }

        using var prefixes = assembly.GetManifestResourceStream("DeckFlow.Core.Goldfish.NativeLinePrefixes.json")!;
        using var document = JsonDocument.Parse(prefixes);
        string prefixDigest = GoldfishCardRuleReader.Digest(document.RootElement);
        string expected = prefixDigest + string.Concat(cards.Values);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(expected))), GoldfishCardRules.Default.Hash);
    }

    [Theory]
    [InlineData("Urza, Lord High Artificer", "Tap an untapped artifact you control: Add {U}.")]
    [InlineData("Urza, Lord High Artificer", "{5}: Shuffle your library.")]
    [InlineData("Captain Sisay", "{T}: Search your library for a legendary card.")]
    [InlineData("Lieutenant Commander Data", "{1}, Remove three counters from this creature: Draw a card.")]
    [InlineData("Ral, Crackling Wit", "+1:")]
    [InlineData("Ral, Crackling Wit", "-3:")]
    [InlineData("Ral, Crackling Wit", "−3:")]
    [InlineData("Ral, Crackling Wit", "-10:")]
    [InlineData("Ral, Crackling Wit", "−10:")]
    public void OwnsNativeLine_PreviousReservation_StillProtected(string card, string line)
    {
        Assert.True(GoldfishRuleOwnership.OwnsNativeLine(Blank with { Name = card }, line));
    }
}
