using DeckFlow.Core.CutLab;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services.CutLab;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class CutLabPlanAffinityResolverTests
{
    [Fact]
    public void Resolve_CardInCheckedTheme_UsesKnownThemeDisplayName_WhenProfileMetadataWasStripped()
    {
        var result = Resolve([Card("Theme Card"), Card("Unmatched")], Profile(themes: [Theme("theme-a", string.Empty)]), Lists(("theme-a", ["Theme Card"])), [Theme("theme-a", "Theme A")]);

        Assert.True(CutLabPlanAffinityResolver.For(result, "Theme Card").IsOnPlan);
        Assert.Equal(1, CutLabPlanAffinityResolver.For(result, "Theme Card").Score);
        Assert.Equal(1, result.Values.Count(affinity => affinity.IsOnPlan));
        Assert.Equal(1, result.Values.Count(affinity => !affinity.IsOnPlan));
    }

    [Fact]
    public void Resolve_CardInUncheckedTheme_IsOffPlanAndScoresZero()
    {
        var result = Resolve([Card("Theme Card"), Card("Unmatched")], Profile(strategies: ["unknown"]), Lists(("theme-a", ["Theme Card"])), [Theme("theme-a", "Theme A")]);

        var affinity = CutLabPlanAffinityResolver.For(result, "Theme Card");
        Assert.False(affinity.IsOnPlan);
        Assert.Equal(["Theme A"], affinity.OffPlanThemes.Select(theme => theme.DisplayName));
        Assert.Equal(0, affinity.Score);
        Assert.Equal(0, result.Values.Count(value => value.IsOnPlan));
        Assert.Equal(2, result.Values.Count(value => !value.IsOnPlan));
    }

    [Fact]
    public void Resolve_CardMatchingStrategyCategories_IsOnPlan()
    {
        var result = Resolve([Card("Tax", "tax"), Card("Unmatched")], Profile(strategies: ["stax"]), Lists(), []);

        Assert.True(CutLabPlanAffinityResolver.For(result, "Tax").IsOnPlan);
        Assert.Equal(1, CutLabPlanAffinityResolver.For(result, "Tax").Score);
        Assert.Equal(1, result.Values.Count(value => value.IsOnPlan));
        Assert.Equal(1, result.Values.Count(value => !value.IsOnPlan));
    }

    [Fact]
    public void Resolve_ThemeOnlyMatch_AndStrategyOnlyMatch_BothOnPlan()
    {
        var result = Resolve([Card("Theme Card"), Card("Tax", "tax"), Card("Unmatched")], Profile(["stax"], [Theme("theme-a", "Theme A")]), Lists(("theme-a", ["Theme Card"])), [Theme("theme-a", "Theme A")]);

        Assert.True(CutLabPlanAffinityResolver.For(result, "Theme Card").IsOnPlan);
        Assert.True(CutLabPlanAffinityResolver.For(result, "Tax").IsOnPlan);
        Assert.Equal(2, result.Values.Count(value => value.IsOnPlan));
        Assert.Equal(1, result.Values.Count(value => !value.IsOnPlan));
    }

    [Fact]
    public void Resolve_DfcName_MatchesAcrossFrontAndFullForms()
    {
        string full = "Delver of Secrets // Insectile Aberration";
        string front = CardNormalizer.Normalize(full);
        var profile = Profile(themes: [Theme("theme-a", "Theme A")]);

        var frontPool = Resolve([Card(front), Card("Unmatched")], profile, Lists(("theme-a", [full])), [Theme("theme-a", "Theme A")]);
        var fullPool = Resolve([Card(full), Card("Unmatched")], profile, Lists(("theme-a", [front])), [Theme("theme-a", "Theme A")]);

        Assert.True(CutLabPlanAffinityResolver.For(frontPool, front).IsOnPlan);
        Assert.True(CutLabPlanAffinityResolver.For(fullPool, full).IsOnPlan);
    }

    [Fact]
    public void Resolve_CurlyApostropheName_Matches()
    {
        var result = Resolve([Card("Urza’s Saga"), Card("Unmatched")], Profile(themes: [Theme("theme-a", "Theme A")]), Lists(("theme-a", ["Urza's Saga"])), [Theme("theme-a", "Theme A")]);

        Assert.True(CutLabPlanAffinityResolver.For(result, "Urza’s Saga").IsOnPlan);
        Assert.Equal(1, result.Values.Count(value => value.IsOnPlan));
        Assert.Equal(1, result.Values.Count(value => !value.IsOnPlan));
    }

    [Fact]
    public void Resolve_FourMatches_ScoreIsCappedAtOnPlanScoreCap()
    {
        var themes = new[] { Theme("theme-a", "Theme A"), Theme("theme-b", "Theme B") };
        var result = Resolve([Card("Match", "tax token"), Card("Unmatched")], Profile(["stax", "tokens"], themes), Lists(("theme-a", ["Match"]), ("theme-b", ["Match"])), themes);

        var affinity = CutLabPlanAffinityResolver.For(result, "Match");
        Assert.Equal(3, CutLabPlanAffinityResolver.OnPlanScoreCap);
        Assert.Equal(3, affinity.Score);
        Assert.True(affinity.IsOnPlan);
        Assert.Equal(1, result.Values.Count(value => value.IsOnPlan));
        Assert.Equal(1, result.Values.Count(value => !value.IsOnPlan));
    }

    [Fact]
    public void Resolve_NullProfile_AllCardsNeutral()
    {
        var result = Resolve([Card("Theme Card"), Card("Tax", "tax")], null, Lists(("theme-a", ["Theme Card"])), [Theme("theme-a", "Theme A")]);

        Assert.All(result.Values, affinity => Assert.Equal(CutLabPlanAffinity.Neutral, affinity));
    }

    [Fact]
    public void Resolve_EmptyProfile_AllCardsNeutral()
    {
        var result = Resolve([Card("Theme Card"), Card("Tax", "tax")], Profile(), Lists(("theme-a", ["Theme Card"])), [Theme("theme-a", "Theme A")]);

        Assert.All(result.Values, affinity => Assert.Equal(CutLabPlanAffinity.Neutral, affinity));
    }

    [Fact]
    public void Resolve_UnknownStrategySlug_Ignored()
    {
        var result = Resolve([Card("Card"), Card("Unmatched")], Profile(strategies: ["unknown"]), Lists(), []);

        Assert.All(result.Values, affinity => Assert.Equal(CutLabPlanAffinity.Neutral, affinity));
    }

    [Fact]
    public void Resolve_CheckedThemeWithNoFetchedCardList_DoesNotThrow()
    {
        var result = Resolve([Card("Card"), Card("Unmatched")], Profile(themes: [Theme("missing", "Missing")]), Lists(), [Theme("missing", "Missing")]);

        Assert.All(result.Values, affinity => Assert.Equal(CutLabPlanAffinity.Neutral, affinity));
    }

    [Fact]
    public void Resolve_RepeatedRuns_ProduceIdenticalLists()
    {
        var profile = Profile(["stax", "tokens"], [Theme("theme-a", "Theme A")]);
        var pool = new[] { Card("Match", "tax token"), Card("Unmatched") };
        var lists = Lists(("theme-a", ["Match"]));

        var first = Resolve(pool, profile, lists, profile.CommanderThemes);
        var second = Resolve(pool, profile, lists, profile.CommanderThemes);

        Assert.Equal(first.Keys, second.Keys);
        foreach (string key in first.Keys)
        {
            Assert.Equal(first[key].OffPlanThemes, second[key].OffPlanThemes);
            Assert.Equal(first[key].Score, second[key].Score);
            Assert.Equal(first[key].IsOnPlan, second[key].IsOnPlan);
        }
    }

    [Fact]
    public void Resolve_CheckedFoodTheme_FoodSacrificePayoffAbsentFromEdhrecList_IsInCheckedCommanderTheme()
    {
        var theme = Theme("food", "Food");
        var card = LocalCard("Astrid Peth", "Legendary Creature", "Whenever you sacrifice a Clue or Food, Astrid Peth explores.");
        var affinity = CutLabPlanAffinityResolver.For(Resolve([card], Profile(themes: [theme]), Lists(("food", ["Other"])), [theme]), card.Name);

        Assert.True(affinity.IsInCheckedCommanderTheme);
        Assert.Equal(1, affinity.Score);
    }

    [Fact]
    public void Resolve_CheckedHistoricLegendaryAbsentFromEdhrecList_IsInCheckedCommanderTheme()
    {
        var theme = Theme("historic", "Historic");
        var card = LocalCard("Legend", "Legendary Creature");
        var affinity = CutLabPlanAffinityResolver.For(Resolve([card], Profile(themes: [theme]), Lists(("historic", ["Other"])), [theme]), card.Name);

        Assert.True(affinity.IsInCheckedCommanderTheme);
        Assert.Equal(1, affinity.Score);
    }

    [Fact]
    public void Resolve_CheckedHistoricSorceryAbsentFromEdhrecList_IsNotInTheme()
    {
        var theme = Theme("historic", "Historic");
        var card = LocalCard("Spell", "Sorcery");
        var affinity = CutLabPlanAffinityResolver.For(Resolve([card], Profile(themes: [theme]), Lists(("historic", ["Other"])), [theme]), card.Name);

        Assert.False(affinity.IsInCheckedCommanderTheme);
        Assert.Equal(0, affinity.Score);
    }

    [Fact]
    public void Resolve_LocalMatchOnUncheckedTheme_DoesNotAddOffPlanTheme()
    {
        var theme = Theme("historic", "Historic");
        var checkedTheme = Theme("food", "Food");
        var card = LocalCard("Legend", "Legendary Creature");
        var affinity = CutLabPlanAffinityResolver.For(Resolve([card], Profile(themes: [checkedTheme]), Lists(("historic", ["Other"])), [theme, checkedTheme]), card.Name);

        Assert.Empty(affinity.OffPlanThemes);
    }

    [Fact]
    public void Resolve_EdhrecAndLocalMatchSameTheme_CountsOnce()
    {
        var theme = Theme("historic", "Historic");
        var card = LocalCard("Legend", "Legendary Creature");
        var affinity = CutLabPlanAffinityResolver.For(Resolve([card], Profile(themes: [theme]), Lists(("historic", [card.Name])), [theme]), card.Name);

        Assert.True(affinity.IsInCheckedCommanderTheme);
        Assert.Equal(1, affinity.Score);
    }

    [Fact]
    public void Resolve_CommanderTextImpliesHistoric_ArtifactIsInThemeWithoutCheckedThemes()
    {
        var commander = LocalCard("The Fourth Doctor", "Legendary Creature", "Once each turn, you may play a historic land or cast a historic spell from the top of your library. When you do, create a Food token.") with { IsCommander = true };
        var artifact = LocalCard("Artifact", "Artifact");
        var sorcery = LocalCard("Spell", "Sorcery");
        var result = Resolve([commander, artifact, sorcery], Profile(strategies: ["stax"]), Lists(), []);

        Assert.True(CutLabPlanAffinityResolver.For(result, artifact.Name).IsInCheckedCommanderTheme);
        Assert.True(CutLabPlanAffinityResolver.For(result, artifact.Name).IsOnPlan);
        Assert.Equal(CutLabPlanAffinity.Neutral, CutLabPlanAffinityResolver.For(result, sorcery.Name));
    }

    [Fact]
    public void Resolve_CommanderImpliedThemeKnownUnchecked_IsNotOffPlan()
    {
        var commander = LocalCard("Commander", "Legendary Creature", "Whenever you sacrifice a Food, draw a card.") with { IsCommander = true };
        var card = Card("X");
        var food = Theme("food", "Food");
        var result = Resolve([commander, card], Profile(strategies: ["stax"]), Lists(("food", ["X"])), [food]);

        Assert.DoesNotContain(CutLabPlanAffinityResolver.For(result, card.Name).OffPlanThemes, theme => theme.Slug == "food");
    }

    [Fact]
    public void Resolve_CommanderImpliedThemeAlsoChecked_CountsOnce()
    {
        var commander = LocalCard("Commander", "Legendary Creature", "Create a Food token.") with { IsCommander = true };
        var card = LocalCard("X", "Sorcery", "Create a Food token.");
        var food = Theme("food", "Food");
        var result = Resolve([commander, card], Profile(themes: [food]), Lists(("food", ["X"])), [food]);

        Assert.True(CutLabPlanAffinityResolver.For(result, card.Name).IsInCheckedCommanderTheme);
        Assert.Equal(1, CutLabPlanAffinityResolver.For(result, card.Name).Score);
    }

    [Fact]
    public void Resolve_EmptyProfile_CommanderImpliedThemesIgnored()
    {
        var commander = LocalCard("Commander", "Legendary Creature", "Create a Food token.") with { IsCommander = true };
        var card = LocalCard("X", "Sorcery", "Create a Food token.");
        var food = Theme("food", "Food");

        foreach (var profile in new[] { Profile(), null })
        {
            var result = Resolve([commander, card], profile, Lists(("food", ["X"])), [food]);

            Assert.All(result.Values, affinity => Assert.Equal(CutLabPlanAffinity.Neutral, affinity));
        }
    }

    private static CutLabAnalyzedCard LocalCard(string name, string typeLine, string? oracleText = null) => Card(name) with
    {
        TypeLine = typeLine,
        SemanticProfile = new CutLabSemanticProfile(null, null, typeLine, null, null, null, null, oracleText, null),
    };

    private static CutLabAnalyzedCard Card(string name, params string[] categories) => new(name, 1, false, [], categories);

    private static CutLabCommanderTheme Theme(string slug, string displayName) => new() { Slug = slug, DisplayName = displayName, DeckCount = 1 };

    private static CutLabPlanProfile Profile(IReadOnlyList<string>? strategies = null, IReadOnlyList<CutLabCommanderTheme>? themes = null) => new() { GenericStrategies = strategies ?? [], CommanderThemes = themes ?? [] };

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Lists(params (string Slug, string[] Names)[] entries) => entries.ToDictionary(entry => entry.Slug, entry => (IReadOnlyList<string>)entry.Names);

    private static IReadOnlyDictionary<string, CutLabPlanAffinity> Resolve(IReadOnlyList<CutLabAnalyzedCard> pool, CutLabPlanProfile? profile, IReadOnlyDictionary<string, IReadOnlyList<string>> lists, IReadOnlyList<CutLabCommanderTheme> allThemes) => CutLabPlanAffinityResolver.ResolveAll(pool, profile, lists, allThemes);
}
