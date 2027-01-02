using System.Runtime.CompilerServices;
using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishOracleSnapshotTests
{
    // Five complete entries from the T14 replay's cards_full.json, verified 2027-01-01.
    // Source SHA-256 ee30900073c03b5b380992f31eeb3efe1b66c13c2e3566648527831a2671c5a3.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProfileCards_ScryfallSnapshot_BindsEveryPrintedAbilityOnce(bool useArtifactWording)
    {
        var snapshot = JsonSerializer.Deserialize<ScryfallCard[]>(File.ReadAllText(FixturePath()), JsonSerializerOptions.Web)!;
        if (useArtifactWording)
        {
            snapshot = snapshot.Select(card => card with
            {
                OracleText = card.OracleText?.Replace("Sacrifice this token", "Sacrifice this artifact", StringComparison.Ordinal),
            }).ToArray();
        }
        var entries = snapshot.Select(card => new DeckCardEntry
        {
            Card = ScryfallCardDataMapper.ToCardData(card),
            Quantity = 1,
        }).ToArray();
        var (_, cards) = GoldfishCardProfiler.ProfileCards(entries, GoldfishCardRules.Default);

        Assert.Equal(5, snapshot.Length);
        Assert.Equal(snapshot.Length, cards.Count);
        Check("Nuka-Cola Vending Machine", EffectKind.Food, EffectKind.Treasure);
        Check("Smothering Tithe", EffectKind.OpponentDrawTax);
        Check("Peregrin Took", EffectKind.ReplaceTokens, EffectKind.SacrificeFoodForDraw);
        Check("Rosie Cotton of South Lane", EffectKind.Food, EffectKind.OtherCreatureCounter);
        Check("Aetherize", EffectKind.ReturnAttackers);

        void Check(string name, params EffectKind[] expected)
        {
            var source = Assert.Single(snapshot, item => item.Name == name);
            var profile = Assert.Single(cards, item => item.Name == name);
            Assert.Equal(source.OracleText, profile.OracleText);
            Assert.True(profile.IsModelled, name);
            Assert.Equal(GoldfishCardStatus.Full, profile.ReadingStatus);
            Assert.Equal(expected.Length, profile.Lines.Count);
            Assert.All(profile.Lines, line => Assert.Equal(GoldfishLineStatus.Read, line.Status));
            Assert.Equal(expected, profile.Effects.Select(effect => effect.Kind));
        }
    }

    private static string FixturePath([CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "Fixtures", "goldfish-oracle-sample.json");
}
