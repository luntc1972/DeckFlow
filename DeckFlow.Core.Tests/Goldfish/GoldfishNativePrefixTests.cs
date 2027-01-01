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
    public void EmbeddedPrefixes_AfterLoyaltyMigration_NoNativeReservationsRemain()
    {
        using var stream = typeof(GoldfishCardRules).Assembly.GetManifestResourceStream("DeckFlow.Core.Goldfish.NativeLinePrefixes.json");
        Assert.NotNull(stream);
        using var document = JsonDocument.Parse(stream);
        var cards = document.RootElement.EnumerateObject().ToArray();
        Assert.Empty(cards);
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
            string key = definition switch
            {
                { ComboPolicy: not null } => "\0combo",
                { StackAbilities: not null } => "\0stack",
                { LandText: { } text } => "\u0001" + text,
                _ => "\u0002" + definition.Card,
            };
            cards.Add(key, definition.Digest);
        }

        using var prefixes = assembly.GetManifestResourceStream("DeckFlow.Core.Goldfish.NativeLinePrefixes.json")!;
        using var document = JsonDocument.Parse(prefixes);
        string prefixDigest = GoldfishCardRuleReader.Digest(document.RootElement);
        string expected = prefixDigest + string.Concat(cards.Values);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(expected))), GoldfishCardRules.Default.Hash);
    }

    [Theory]
    [InlineData("Ral, Crackling Wit", "+1:")]
    [InlineData("Ral, Crackling Wit", "-3:")]
    [InlineData("Ral, Crackling Wit", "−3:")]
    [InlineData("Ral, Crackling Wit", "-10:")]
    [InlineData("Ral, Crackling Wit", "−10:")]
    public void OwnsNativeLine_PreviousReservation_NowOwnedByLoyaltyRules(string card, string line)
    {
        Assert.False(GoldfishRuleOwnership.OwnsNativeLine(Blank with { Name = card }, line));
        Assert.False(GoldfishRuleOwnership.HasExclusiveModel(Blank with { Name = card }));
    }
}
