using System.IO.Compression;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using Xunit;
using DeckFlow.Core.Analysis.Comparison;
using DeckFlow.Core.Analysis.Primer;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Analysis.Packets;

namespace DeckFlow.Web.Tests;

public sealed class PacketTierIdentityTests
{
    [Fact]
    public void Resolve_UnmatchedTierNumberWithCurrentName_RestoresByNameWithNotice()
    {
        var (tier, notice) = PacketBracketResolver.Resolve(9, "High-Power");

        Assert.NotNull(tier);
        Assert.Equal(4, tier.Number);
        Assert.Equal("High-Power", tier.Name);
        Assert.Equal("The stored bracket number 9 could not be matched and the bracket was restored by name.", notice);
    }

    private const string CurrentRulesetId = "commander-2026-12-14";
    private const string RequestContextEntry = "01-request-context.txt";
    private const string PrimerRequestContextEntry = "01-primer-request-context.txt";

    [Theory]
    [InlineData("Clash", null, 3, "Clash")]
    [InlineData("Clash", 4, 4, "High-Power")]
    [InlineData("Unknown bracket", null, null, "")]
    public void BuildRequestContextText_AnalysisRequest_RoundTripsResolvedTier(
        string displayName, int? requestedTier, int? expectedTier, string restoredName)
    {
        var request = new DeckAnalysisRequest
        {
            TargetCommanderBracket = displayName,
            TargetCommanderBracketTier = requestedTier,
            CommanderRulesetId = "stored-ruleset",
        };

        var text = DeckAnalysisPacketService.BuildRequestContextText(request, "Kraum");
        Assert.Contains($"target_commander_bracket: {displayName}", text);
        if (expectedTier is null)
        {
            Assert.DoesNotContain("target_commander_bracket_tier:", text);
        }

        var parsed = RequestContextParser.Parse(text);
        Assert.Equal(expectedTier, parsed.TargetCommanderBracketTier);
        Assert.Equal(CurrentRulesetId, parsed.CommanderRulesetId);

        using var zip = CreateContextZip(RequestContextEntry, text);
        var restored = new DeckAnalysisRequest();
        PacketArtifactStore.LoadFromZip(zip, restored);
        Assert.Equal(restoredName, restored.TargetCommanderBracket);
        Assert.Equal(expectedTier, restored.TargetCommanderBracketTier);
        Assert.Equal(CurrentRulesetId, restored.CommanderRulesetId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("6")]
    [InlineData("not-an-integer")]
    public void LoadFromZip_MissingOrInvalidAnalysisTier_ResolvesLegacyName(string? rawTier)
    {
        var text = "target_commander_bracket: Upgraded\n";
        var expectedRuleset = rawTier is null ? null : CurrentRulesetId;
        if (rawTier is not null)
        {
            text += $"target_commander_bracket_tier: {rawTier}\ncommander_ruleset: {expectedRuleset}\n";
        }

        var parsed = RequestContextParser.Parse(text);
        Assert.Null(parsed.TargetCommanderBracketTier);
        Assert.Equal(expectedRuleset, parsed.CommanderRulesetId);

        using var zip = CreateContextZip(RequestContextEntry, text);
        var restored = new DeckAnalysisRequest();
        var notice = PacketArtifactStore.LoadFromZip(zip, restored);
        Assert.Equal("Clash", restored.TargetCommanderBracket);
        Assert.Equal(3, restored.TargetCommanderBracketTier);
        Assert.Contains("Upgraded", notice);
        Assert.Equal(expectedRuleset, restored.CommanderRulesetId);
    }

    [Theory]
    [InlineData("High-Power", 4)]
    [InlineData("Unknown bracket", null)]
    public void BuildRequestContextText_ComparisonRequest_RoundTripsBothTiers(string deckBBracket, int? deckBTier)
    {
        var request = new DeckComparisonRequest
        {
            DeckABracket = "Clash",
            DeckABracketTier = 2,
            DeckBBracket = deckBBracket,
            CommanderRulesetId = "stored-ruleset",
        };

        var text = DeckComparisonService.BuildRequestContextText(request);
        Assert.Single(text.Split('\n'), line => line.StartsWith("commander_ruleset:", StringComparison.Ordinal));
        if (deckBTier is null)
        {
            Assert.DoesNotContain("deck_b_bracket_tier:", text);
        }

        var parsed = RequestContextParser.Parse(text);
        Assert.Equal(2, parsed.DeckABracketTier);
        Assert.Equal(deckBTier, parsed.DeckBBracketTier);
        Assert.Equal(CurrentRulesetId, parsed.CommanderRulesetId);

        using var zip = CreateContextZip(RequestContextEntry, text);
        var restored = new DeckComparisonRequest();
        PacketArtifactStore.LoadComparisonFromZip(zip, restored);
        Assert.Equal("Battlecruiser", restored.DeckABracket);
        Assert.Equal(deckBTier.HasValue ? deckBBracket : string.Empty, restored.DeckBBracket);
        Assert.Equal(2, restored.DeckABracketTier);
        Assert.Equal(deckBTier, restored.DeckBBracketTier);
        Assert.Equal(CurrentRulesetId, restored.CommanderRulesetId);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("0", "2147483648")]
    public void LoadComparisonFromZip_MissingOrInvalidComparisonTiers_ResolvesBothLegacyNames(string? rawDeckATier, string? rawDeckBTier)
    {
        var text = "deck_a_bracket: Core\ndeck_b_bracket: Optimized\n";
        var expectedRuleset = rawDeckATier is null ? null : CurrentRulesetId;
        if (rawDeckATier is not null)
        {
            text += $"deck_a_bracket_tier: {rawDeckATier}\ndeck_b_bracket_tier: {rawDeckBTier}\ncommander_ruleset: {expectedRuleset}\n";
        }

        var parsed = RequestContextParser.Parse(text);
        Assert.Null(parsed.DeckABracketTier);
        Assert.Null(parsed.DeckBBracketTier);
        Assert.Equal(expectedRuleset, parsed.CommanderRulesetId);

        using var zip = CreateContextZip(RequestContextEntry, text);
        var restored = new DeckComparisonRequest();
        var artifacts = PacketArtifactStore.LoadComparisonFromZip(zip, restored);
        Assert.Equal("Battlecruiser", restored.DeckABracket);
        Assert.Equal("High-Power", restored.DeckBBracket);
        Assert.Equal(2, restored.DeckABracketTier);
        Assert.Equal(4, restored.DeckBBracketTier);
        Assert.Contains("Core", artifacts.DeckABracketNotice);
        Assert.Contains("Optimized", artifacts.DeckBBracketNotice);
        Assert.Equal(expectedRuleset, restored.CommanderRulesetId);
    }

    [Theory]
    [InlineData(true, 5, 5, "Unlimited")]
    [InlineData(false, null, 3, "Clash")]
    public async Task BuildAsync_PrimerRequest_RoundTripsTierRulesetAndIntent(bool intent, int? requestedTier, int expectedTier, string restoredName)
    {
        var request = new DeckPrimerRequest
        {
            DeckText = "Commander\n1 Kraum, Ludevic's Opus\n\n1 Sol Ring\n1 Arcane Signet\n1 Command Tower",
            TargetCommanderBracket = "Clash",
            TargetCommanderBracketTier = requestedTier,
            CommanderRulesetId = "stored-ruleset",
            CedhIntent = intent,
            SelectedSectionIds = ["verified-combos"],
        };

        var result = await PacketByteIdentityFixtures.CreatePrimerService().BuildAsync(request);
        var text = result.RequestContextText;
        Assert.Contains(intent ? "cedh_intent: true" : "cedh_intent: false", text);

        var parsed = RequestContextParser.Parse(text);
        Assert.Equal(expectedTier, parsed.TargetCommanderBracketTier);
        Assert.Equal(CurrentRulesetId, parsed.CommanderRulesetId);
        Assert.Equal(intent, parsed.CedhIntent);

        using var zip = CreateContextZip(PrimerRequestContextEntry, text);
        var restored = new DeckPrimerRequest();
        var restore = PacketArtifactStore.LoadPrimerFromZip(zip, restored);
        Assert.Equal(restoredName, restored.TargetCommanderBracket);
        Assert.Equal(expectedTier, restored.TargetCommanderBracketTier);
        Assert.Equal(CurrentRulesetId, restored.CommanderRulesetId);
        Assert.Equal(intent, restored.CedhIntent);
        Assert.Equal(expectedTier, restore.TargetCommanderBracketTier);
        Assert.Equal(CurrentRulesetId, restore.CommanderRulesetId);
        Assert.Equal(intent, restore.CedhIntent);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("-1")]
    [InlineData("not-an-integer")]
    public void LoadPrimerFromZip_MissingOrInvalidPrimerTier_ResolvesLegacyName(string? rawTier)
    {
        var text = "target_commander_bracket: Upgraded\n";
        var expectedRuleset = rawTier is null ? null : CurrentRulesetId;
        if (rawTier is not null)
        {
            text += $"target_commander_bracket_tier: {rawTier}\ncommander_ruleset: {expectedRuleset}\n";
        }

        var parsed = RequestContextParser.Parse(text);
        Assert.Null(parsed.TargetCommanderBracketTier);
        Assert.Equal(expectedRuleset, parsed.CommanderRulesetId);
        Assert.Null(parsed.CedhIntent);

        using var zip = CreateContextZip(PrimerRequestContextEntry, text);
        var restored = new DeckPrimerRequest();
        var restore = PacketArtifactStore.LoadPrimerFromZip(zip, restored);
        Assert.Equal("Clash", restored.TargetCommanderBracket);
        Assert.Equal(3, restored.TargetCommanderBracketTier);
        Assert.Contains("Upgraded", restore.BracketNotice);
        Assert.Equal(expectedRuleset, restored.CommanderRulesetId);
        Assert.False(restored.CedhIntent);
        Assert.Equal(3, restore.TargetCommanderBracketTier);
        Assert.Equal(expectedRuleset, restore.CommanderRulesetId);
        Assert.False(restore.CedhIntent);
    }

    [Theory]
    [InlineData("cEDH", "", true)]
    [InlineData("cEDH", "cedh_intent: false\n", false)]
    [InlineData("Unlimited", "cedh_intent: true\n", true)]
    [InlineData("Unlimited", "", false)]
    [InlineData("5", "", false)]
    public void LoadPrimerFromZip_TierFiveContext_RestoresExplicitOrLegacyIntent(
        string bracket, string intentLine, bool expectedIntent)
    {
        using var zip = CreateContextZip(PrimerRequestContextEntry, $"target_commander_bracket: {bracket}\n{intentLine}");
        var request = new DeckPrimerRequest();

        var restore = PacketArtifactStore.LoadPrimerFromZip(zip, request);

        Assert.Equal("Unlimited", request.TargetCommanderBracket);
        Assert.Equal(5, request.TargetCommanderBracketTier);
        Assert.Equal(expectedIntent, request.CedhIntent);
        Assert.Equal(expectedIntent, restore.CedhIntent);
        if (bracket == "cEDH")
        {
            Assert.Equal("This packet's old cEDH target is now Unlimited (Bracket 5).", restore.BracketNotice);
        }
    }

    [Fact]
    public void LoadPrimerFromZip_TierFourContext_DropsStoredCedhIntent()
    {
        using var zip = CreateContextZip(PrimerRequestContextEntry, "target_commander_bracket_tier: 4\ncedh_intent: true\n");
        var request = new DeckPrimerRequest();

        var restore = PacketArtifactStore.LoadPrimerFromZip(zip, request);

        Assert.Equal(4, request.TargetCommanderBracketTier);
        Assert.Equal(4, restore.TargetCommanderBracketTier);
        Assert.False(request.CedhIntent);
        Assert.False(restore.CedhIntent);
    }

    private static MemoryStream CreateContextZip(string entryName, string text)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry(entryName);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(text);
        }

        stream.Position = 0;
        return stream;
    }
}
