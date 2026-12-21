using DeckFlow.Web.Models;
using Xunit;
using DeckFlow.Core.Analysis.Primer;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Unit tests for <see cref="PrimerSectionCatalog"/> catalog shape, bracket gating, presets, and normalization.
/// </summary>
public sealed class PrimerSectionCatalogTests
{
    [Fact]
    public void Catalog_Has31Sections()
    {
        Assert.Equal(31, PrimerSectionCatalog.AllSections.Count);
    }

    [Fact]
    public void Catalog_Has5Groups()
    {
        Assert.Equal(5, PrimerSectionCatalog.Groups.Count);
        Assert.Equal(
            ["Identity", "Combos", "Gameplay", "Matchups", "Maintenance"],
            PrimerSectionCatalog.Groups.Select(group => group.Label).ToArray());
    }

    [Fact]
    public void Catalog_EverySection_HasHelpText()
    {
        Assert.All(PrimerSectionCatalog.AllSections, section => Assert.False(string.IsNullOrWhiteSpace(section.HelpText)));
    }

    [Fact]
    public void Gates_ExactlyTwoCedhOnly_OneCasualOnly()
    {
        Assert.Equal(2, PrimerSectionCatalog.CedhOnlySectionIds.Count);
        Assert.Single(PrimerSectionCatalog.CasualOnlySectionIds);
    }

    [Fact]
    public void GetPresetForBracket_TierFiveWithIntent_IncludesEveryAvailableSection()
    {
        var preset = PrimerSectionCatalog.GetPresetForBracket("Unlimited", cedhIntent: true);

        Assert.Equal(
            PrimerSectionCatalog.AllSections.Where(section => !PrimerSectionCatalog.CasualOnlySectionIds.Contains(section.Id)).Select(section => section.Id),
            preset);
        Assert.All(PrimerSectionCatalog.CasualOnlySectionIds, id => Assert.DoesNotContain(id, preset));
    }

    [Fact]
    public void GetPreset_Casual_ExcludesCedhOnly()
    {
        var preset = PrimerSectionCatalog.GetPresetForBracket("Battlecruiser", cedhIntent: false);

        Assert.All(PrimerSectionCatalog.CedhOnlySectionIds, id => Assert.DoesNotContain(id, preset));
    }

    [Theory]
    [InlineData("Unlimited", false)]
    [InlineData("High-Power", true)]
    public void GetPresetForBracket_WithoutEffectiveIntent_UsesTierFourPreset(string bracket, bool cedhIntent)
    {
        Assert.Equal(
            PrimerSectionCatalog.GetPresetForBracket("High-Power", cedhIntent: false),
            PrimerSectionCatalog.GetPresetForBracket(bracket, cedhIntent));
    }

    [Theory]
    [InlineData("Battlecruiser", false, false)]
    [InlineData("Unlimited", false, false)]
    [InlineData("Unlimited", true, true)]
    public void NormalizeSelections_WithCedhOnlySection_KeepsItOnlyWithEffectiveIntent(string bracket, bool cedhIntent, bool expected)
    {
        var cedhOnlyId = PrimerSectionCatalog.CedhOnlySectionIds.First();
        var commonId = PrimerSectionCatalog.AllSections.First(section => !PrimerSectionCatalog.CedhOnlySectionIds.Contains(section.Id) && !PrimerSectionCatalog.CasualOnlySectionIds.Contains(section.Id)).Id;

        var normalized = PrimerSectionCatalog.NormalizeSelections([cedhOnlyId, commonId], bracket, cedhIntent);

        string[] expectedIds = expected ? [commonId, cedhOnlyId] : [commonId];
        Assert.Equal(expectedIds, normalized);
    }

    [Fact]
    public void Normalize_StripsCasualOnly_ForCedhBracket()
    {
        var casualOnlyId = PrimerSectionCatalog.CasualOnlySectionIds.First();
        var commonId = PrimerSectionCatalog.AllSections.First(section => !PrimerSectionCatalog.CedhOnlySectionIds.Contains(section.Id) && !PrimerSectionCatalog.CasualOnlySectionIds.Contains(section.Id)).Id;

        var normalized = PrimerSectionCatalog.NormalizeSelections([casualOnlyId, commonId], "Unlimited", cedhIntent: true);

        Assert.Equal([commonId], normalized);
    }

    [Fact]
    public void Normalize_DropsUnknownIds_AndDedupes()
    {
        var firstId = PrimerSectionCatalog.AllSections[0].Id;
        var secondId = PrimerSectionCatalog.AllSections[1].Id;

        var normalized = PrimerSectionCatalog.NormalizeSelections([secondId, "unknown-id", firstId, secondId], "Battlecruiser", cedhIntent: false);

        Assert.Equal([firstId, secondId], normalized);
    }
}
