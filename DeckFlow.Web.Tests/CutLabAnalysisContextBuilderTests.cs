using System.Collections.Frozen;
using System.Net;
using System.Text.Json;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Core.OracleTags;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Configuration;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.Harvest;
using DeckFlow.Web.Services.Scryfall;
using DeckFlow.Web.Tests.TestDoubles;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Tests for <see cref="CutLabAnalysisContextBuilder"/> covering cache reuse, fail-open classification, and role analysis.</summary>
public sealed class CutLabAnalysisContextBuilderTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task BuildAsync_FlagOff_RolesUnchangedAndNoProvenance(bool? flagEnabled)
    {
        var provider = new FixedOracleTagRoleProvider(Guid.NewGuid());

        CutLabAnalysisContext baseline = await BuildTagRoleContextAsync(provider);
        CutLabAnalysisContext result = await BuildTagRoleContextAsync(
            provider, new FakeFeatureFlagCache(flagEnabled.HasValue
                ? new Dictionary<string, bool> { [CutLabTagRoleMerger.OracleTagRolesFlagKey] = flagEnabled.Value }
                : null));

        Assert.Equal(baseline.RolesByCardName["Card"], result.RolesByCardName["Card"]);
        Assert.Equal(baseline.RoleCounts.ToArray(), result.RoleCounts.ToArray());
        Assert.Empty(result.TagSourcedRolesByCardName);
        Assert.Empty(result.AnalyzedCards.Single().TagSourcedRoles);
        Assert.Equal(0, provider.Lookups);
    }

    [Fact]
    public async Task BuildAsync_FlagOn_AddsTagRoleAndCountsIt()
    {
        var provider = new FixedOracleTagRoleProvider(Guid.NewGuid());

        CutLabAnalysisContext result = await BuildTagRoleContextAsync(provider, EnabledTagRoleFlag());

        Assert.Equal(["protection"], result.RolesByCardName["Card"]);
        Assert.Equal(2, result.RoleCounts["protection"]);
        Assert.Equal(["protection"], result.TagSourcedRolesByCardName["CARD"]);
        Assert.Equal(["protection"], result.AnalyzedCards.Single().TagSourcedRoles);
        Assert.Equal(1, provider.Lookups);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task BuildAsync_FlagOn_CommanderGetsNoTagRoles(bool isCommander, bool isNamedCommander)
    {
        var provider = new FixedOracleTagRoleProvider(Guid.NewGuid());

        CutLabAnalysisContext result = await BuildTagRoleContextAsync(
            provider, EnabledTagRoleFlag(), isCommander, isNamedCommander);

        Assert.DoesNotContain("protection", result.RolesByCardName["Card"]);
        Assert.Empty(result.TagSourcedRolesByCardName);
        Assert.Empty(result.AnalyzedCards.Single().TagSourcedRoles);
        Assert.Equal(0, provider.Lookups);
    }

    [Fact]
    public async Task BuildAsync_FlagOn_MissingIndex_HandRolesOnly()
    {
        var provider = new FixedOracleTagRoleProvider(Guid.NewGuid(), OracleTagRoleIndexLoadStatus.Missing);

        CutLabAnalysisContext result = await BuildTagRoleContextAsync(provider, EnabledTagRoleFlag());

        Assert.Equal(["other"], result.RolesByCardName["Card"]);
        Assert.Empty(result.TagSourcedRolesByCardName);
        Assert.Empty(result.AnalyzedCards.Single().TagSourcedRoles);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(null, false)]
    public async Task BuildAsync_OtawaraIsTargetedInteractionOnlyWhenSimFinalRolesIsOn(
        bool? flagEnabled, bool expectedInteraction)
    {
        const string name = "Otawara, Soaring City";
        const string typeLine = "Legendary Land";
        var resolver = new CountingResolver(
        [
            Spell(name, typeLine, oracleText:
                "Channel — {3}{U}, Discard Otawara, Soaring City: Return target artifact, creature, enchantment, or planeswalker to its owner’s hand. This ability costs {1} less to activate for each legendary creature you control.") with { Keywords = ["Channel"] },
        ]);
        var flags = new FakeFeatureFlagCache(new Dictionary<string, bool>
        {
            [CutLabSimPlanRoleMapper.SimFinalRolesFlagKey] = flagEnabled ?? true,
        });
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            featureFlags: flags, simMode: flagEnabled.HasValue ? new CutLabSimMode(flags) : null);

        CutLabAnalysisContext result = await builder.BuildAsync([PoolCard(name, typeLine)], "Focused", []);

        Assert.Equal(expectedInteraction, result.RolesByCardName[name].Contains("interaction-targeted"));
    }

    private static FakeFeatureFlagCache EnabledTagRoleFlag() =>
        new(new Dictionary<string, bool> { [CutLabTagRoleMerger.OracleTagRolesFlagKey] = true });

    private static Task<CutLabAnalysisContext> BuildTagRoleContextAsync(
        FixedOracleTagRoleProvider provider,
        FakeFeatureFlagCache? flags = null,
        bool isCommander = false,
        bool isNamedCommander = false)
    {
        const string typeLine = "Artifact";
        var resolver = new CountingResolver([Spell("Card", typeLine) with { OracleId = provider.OracleId.ToString() }]);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            oracleTagRoles: flags is null ? null : provider, featureFlags: flags);
        return builder.BuildAsync(
            [PoolCard("Card", typeLine, quantity: 2, isCommander: isCommander)], "Focused", isNamedCommander ? ["CARD"] : []);
    }

    private sealed class FixedOracleTagRoleProvider(
        Guid oracleId, OracleTagRoleIndexLoadStatus loadStatus = OracleTagRoleIndexLoadStatus.Loaded)
        : IOracleTagRoleIndexProvider
    {
        public Guid OracleId => oracleId;
        public int Lookups { get; private set; }
        public OracleTagRoleIndexLoadStatus LoadStatus => loadStatus;
        public OracleTagRoleIndex? Index => null;

        public IReadOnlyList<string> GetRoles(Guid id)
        {
            Lookups++;
            return id == oracleId && loadStatus == OracleTagRoleIndexLoadStatus.Loaded ? ["protection"] : [];
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task BuildAsync_CommanderTriggerFamily_ControlsEnablersAndCounts(bool active, bool commanderNamed)
    {
        var resolver = new CountingResolver([
            Spell("Commander", "Legendary Creature", oracleText: active ? "Whenever you gain life, draw a card." : "Whenever you draw a card, create a token."),
            Spell("Life", "Creature", oracleText: "You gain 1 life."),
            Spell("Miren", "Land", oracleText: "{T}: You gain 1 life."),
        ]);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new LocalSpellbookService(), new FakeCategoryKnowledgeStore());

        CutLabAnalysisContext context = await builder.BuildAsync([
            PoolCard("Commander", "Legendary Creature", isCommander: true),
            PoolCard("Life", "Creature", quantity: 2),
            PoolCard("Miren", "Land"),
        ], "Focused", commanderNamed ? ["Commander"] : []);

        Assert.Equal(active, context.ActiveTriggerFamilies.Count > 0);
        Assert.Equal(active, context.RolesByCardName["Life"].Contains("enablers"));
        Assert.Equal(active, context.RolesByCardName["Miren"].Contains("enablers"));
        Assert.Equal(active ? 3 : 0, context.RoleCounts.GetValueOrDefault("enablers"));
    }

    [Fact]
    public async Task BuildAsync_FoodMakerWithTokenManaEnabler_GrantsRampAndCountsIt()
    {
        CutLabAnalysisContext context = await BuildTokenRampContextAsync("Jaheira", "Tokens you control have \"{T}: Add {G}.\"");

        Assert.Contains("ramp", context.RolesByCardName["Rosie"]);
        Assert.Contains("ramp", context.RolesByCardName["Martha"]);
        Assert.DoesNotContain("other", context.RolesByCardName["Rosie"]);
        Assert.Equal(CutLabRoleOverrideRules.CanonicalOrder.Where(context.RolesByCardName["Rosie"].Contains), context.RolesByCardName["Rosie"]);
        Assert.Equal(3, context.RoleCounts["ramp"]);
    }

    [Fact]
    public async Task BuildAsync_FoodOnlyEnabler_GrantsRampToFoodMakerButNotClueMaker()
    {
        CutLabAnalysisContext context = await BuildTokenRampContextAsync("The Cabbage Merchant", "Tap two untapped Foods you control: Add one mana of any color.");

        Assert.Contains("ramp", context.RolesByCardName["Rosie"]);
        Assert.DoesNotContain("ramp", context.RolesByCardName["Martha"]);
        Assert.Equal(2, context.RoleCounts["ramp"]);
    }

    [Fact]
    public async Task BuildAsync_FoodMakerWithoutEnabler_DoesNotGrantRamp()
    {
        CutLabAnalysisContext context = await BuildTokenRampContextAsync(null, null);

        Assert.DoesNotContain("ramp", context.RolesByCardName["Rosie"]);
        Assert.Equal(0, context.RoleCounts.GetValueOrDefault("ramp"));
    }

    private static async Task<CutLabAnalysisContext> BuildTokenRampContextAsync(string? enablerName, string? enablerText)
    {
        List<ScryfallCard> cards =
        [
            Spell("Commander", "Legendary Creature"),
            Spell("Rosie", "Legendary Creature", oracleText: "When Rosie Cotton enters, create a Food token."),
            Spell("Martha", "Legendary Creature", oracleText: "When Martha Jones enters, investigate."),
        ];
        List<CutLabPoolCard> pool =
        [
            PoolCard("Commander", "Legendary Creature", isCommander: true),
            PoolCard("Rosie", "Legendary Creature"),
            PoolCard("Martha", "Legendary Creature"),
        ];
        if (enablerName is not null)
        {
            cards.Add(Spell(enablerName, "Legendary Creature", oracleText: enablerText));
            pool.Add(PoolCard(enablerName, "Legendary Creature"));
        }

        var resolver = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new LocalSpellbookService(), new FakeCategoryKnowledgeStore());
        return await builder.BuildAsync(pool, "Focused", ["Commander"]);
    }

    [Fact]
    public async Task BuildAsync_ReturnsAnalyzedCardsAndRoleCounts()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Forest", "Basic Land — Forest", quantity: 2),
            PoolCard("Rampant Growth", "Sorcery"),
            PoolCard("Value Engine", "Enchantment"),
        ];
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Forest", "Basic Land — Forest"),
            Spell("Rampant Growth", "Sorcery", manaCost: "{1}{G}", oracleText: "Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.", cmc: 2),
            Spell("Value Engine", "Enchantment", manaCost: "{2}{U}", oracleText: "At the beginning of your upkeep, draw a card.", cmc: 3),
        ];
        var categoryStore = new FakeCategoryKnowledgeStore();
        categoryStore.CategoriesByName["Value Engine"] = ["value engine"];
        var spellbook = new LocalSpellbookService
        {
            Result = new CommanderSpellbookResult(
                [new SpellbookCombo(["Value Engine"], ["Advantage"], "Draw cards.")],
                [new SpellbookAlmostCombo("Combo Piece", ["Value Engine"], ["Advantage"], "Missing piece.")]),
        };
        var sharedCardResolver = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(
            sharedCardResolver,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver, new ScryfallCollectionCardCache()),
            spellbook,
            categoryStore);

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"]);

        Assert.Equal(4, context.AnalyzedCards.Count);
        Assert.Equal(4, context.RolesByCardName.Count);
        Assert.Equal(2, context.RoleCounts["lands"]);
        Assert.Equal(1, context.RoleCounts["ramp"]);
        Assert.Equal(1, context.RoleCounts["draw"]);
        Assert.Equal(1, context.RoleCounts["engines"]);
        Assert.Equal(3, context.CommanderManaValue);
        Assert.Equal(ManabaseMode.Focused, context.Mode);
        Assert.True(context.Classification.ComboDataAvailable);
        Assert.True(context.Classification.CategoryDataAvailable);
        Assert.Equal(["value engine"], context.AnalyzedCards.Single(card => card.Name == "Value Engine").Categories);
    }

    [Fact]
    public async Task BuildAsync_UnresolvedEntry_ListedInUnresolvedCardNames()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("  Missing   Card  ", "Artifact"),
            PoolCard("Resolved Card", "Artifact"),
        ];
        var resolver = new CountingResolver([Spell("Resolved Card", "Artifact")]);
        var builder = new CutLabAnalysisContextBuilder(
            resolver,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync(workingList, "Focused", []);

        Assert.Equal("missing card", Assert.Single(context.UnresolvedCardNames));
    }

    [Fact]
    public async Task BuildAsync_LegacyModePreservesOutputBytesAndOnlyUsesLegacyLookup()
    {
        IReadOnlyList<CutLabPoolCard> workingList = [PoolCard("Test Card", "Artifact")];
        var card = new ScryfallCardData { Name = "Test Card", TypeLine = "Artifact" };
        var resolver = new CountingResolver([]);
        var referenceResolver = new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache());
        var categoryStore = new FakeCategoryKnowledgeStore();
        categoryStore.CategoriesByName["Test Card"] = ["rEmOvAl"];
        categoryStore.BoardRolesByName["Test Card"] = [new BoardCategoryRole("draw", 5, 20)];
        IReadOnlyList<string> oldRoles = [CutLabRoleKeys.InteractionTargeted];

        // Why: pin the pre-switch output, including the reader's original label casing.
        var expected = new CutLabAnalysisContext(
            [new CutLabAnalyzedCard("Test Card", 0, false, oldRoles, ["rEmOvAl"])
            {
                TypeLine = "Artifact",
                SemanticProfile = new CutLabSemanticProfile(null, null, "Artifact", null, null, null, null, null, null, "Test Card"),
            }],
            new Dictionary<string, IReadOnlyList<string>> { ["Test Card"] = oldRoles },
            new Dictionary<string, int> { [CutLabRoleKeys.InteractionTargeted] = 1 },
            0,
            ManabaseMode.Focused,
            new CutLabClassificationContext([], false, true,
                new Dictionary<string, IReadOnlyList<string>> { ["test card"] = ["rEmOvAl"] },
                new Dictionary<string, CutLabCardComboMembership>()),
            [card]);
        var expectedBytes = JsonSerializer.SerializeToUtf8Bytes(expected);

        var defaultBuilder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), referenceResolver,
            categoryKnowledge: categoryStore);
        var defaultContext = await defaultBuilder.BuildAsync(workingList, "Focused", [], preResolvedCards: [card]);
        Assert.Equal(expectedBytes, JsonSerializer.SerializeToUtf8Bytes(defaultContext));
        Assert.Equal(1, categoryStore.GetCategoriesForNamesCalls);

        var legacyBuilder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), referenceResolver,
            categoryKnowledge: categoryStore,
            categoryOptions: Options.Create(new CutLabCategoryOptions { Mode = CutLabCategoryLookupMode.Legacy }));
        var legacy = await legacyBuilder.BuildAsync(workingList, "Focused", [], preResolvedCards: [card]);

        Assert.Equal(expectedBytes, JsonSerializer.SerializeToUtf8Bytes(legacy));
        Assert.Equal(2, categoryStore.GetCategoriesForNamesCalls);
        Assert.Empty(categoryStore.BoardRoleLookups);
    }

    [Fact]
    public async Task BuildAsync_BoardRoleModeUsesMainboardDisplayLabelsAndHeuristicFallback()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Flagged Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Named Commander", "Legendary Creature — Human Wizard"),
            PoolCard("Tagged Artifact", "Artifact"),
            PoolCard("Untagged Enchantment", "Enchantment"),
        ];
        var resolver = new CountingResolver(
        [
            Spell("Flagged Commander", "Legendary Creature — Human Wizard"),
            Spell("Named Commander", "Legendary Creature — Human Wizard"),
            Spell("Tagged Artifact", "Artifact"),
            Spell("Untagged Enchantment", "Enchantment", oracleText: "At the beginning of your upkeep, draw a card."),
        ]);
        var categoryStore = new FakeCategoryKnowledgeStore();
        categoryStore.BoardRolesByName["Tagged Artifact"] =
            [new BoardCategoryRole("removal", 6, 20), new BoardCategoryRole("draw", 5, 20)];
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()), categoryKnowledge: categoryStore,
            categoryOptions: Options.Create(new CutLabCategoryOptions { Mode = CutLabCategoryLookupMode.BoardRole }));

        var context = await builder.BuildAsync(workingList, "Focused", ["Named Commander"]);

        var (board, names) = Assert.Single(categoryStore.BoardRoleLookups);
        Assert.Equal("mainboard", board);
        Assert.Equal(["Flagged Commander", "Named Commander", "Tagged Artifact", "Untagged Enchantment"], names);
        Assert.Equal(0, categoryStore.GetCategoriesForNamesCalls);
        Assert.True(context.Classification.CategoryDataAvailable);
        Assert.Equal(["Removal", "Draw"], context.AnalyzedCards.Single(card => card.Name == "Tagged Artifact").Categories);
        Assert.Contains(CutLabRoleKeys.InteractionTargeted, context.RolesByCardName["Tagged Artifact"]);
        Assert.Empty(context.AnalyzedCards.Single(card => card.Name == "Untagged Enchantment").Categories);
        Assert.Contains(CutLabRoleKeys.Engines, context.RolesByCardName["Untagged Enchantment"]);
    }

    [Fact]
    public async Task BuildAsync_BoardRoleModeWithConfiguredShare_PassesShareToBoardRoleLookup()
    {
        const string name = "Test Card";
        const string typeLine = "Artifact";
        var resolver = new CountingResolver([Spell(name, typeLine)]);
        var categoryStore = new ThrowingCategoryKnowledgeStore(new InvalidOperationException("db down"));
        var options = new CutLabCategoryOptions { Mode = CutLabCategoryLookupMode.BoardRole, MinimumRoleShare = 0.2 };
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()), categoryKnowledge: categoryStore,
            categoryOptions: Options.Create(options));

        await builder.BuildAsync([PoolCard(name, typeLine)], "Focused", []);

        var lookupOptions = Assert.IsType<CategoryLookupOptions>(Assert.Single(categoryStore.BoardRoleLookupOptions));
        Assert.Equal(0.2, lookupOptions.MinimumRoleShare);
        Assert.Equal(5, lookupOptions.MinimumDistinctDecks);
        Assert.Equal(3, lookupOptions.MaximumRolesPerCard);
        Assert.Empty(categoryStore.CategoryLookupOptionsReceived);
    }

    [Fact]
    public async Task BuildAsync_BoardRoleModeWithDefaultShare_PassesTwelvePercent()
    {
        const string name = "Test Card";
        const string typeLine = "Artifact";
        var resolver = new CountingResolver([Spell(name, typeLine)]);
        var categoryStore = new ThrowingCategoryKnowledgeStore(new InvalidOperationException("db down"));
        var options = new CutLabCategoryOptions { Mode = CutLabCategoryLookupMode.BoardRole };
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()), categoryKnowledge: categoryStore,
            categoryOptions: Options.Create(options));

        await builder.BuildAsync([PoolCard(name, typeLine)], "Focused", []);

        var lookupOptions = Assert.IsType<CategoryLookupOptions>(Assert.Single(categoryStore.BoardRoleLookupOptions));
        Assert.Equal(0.12, lookupOptions.MinimumRoleShare);
    }

    [Fact]
    public async Task BuildAsync_LegacyModeWithConfiguredShare_PassesCutLabMeaningfulUnchanged()
    {
        const string name = "Test Card";
        const string typeLine = "Artifact";
        var resolver = new CountingResolver([Spell(name, typeLine)]);
        var categoryStore = new ThrowingCategoryKnowledgeStore(new InvalidOperationException("db down"));
        var options = new CutLabCategoryOptions { Mode = CutLabCategoryLookupMode.Legacy, MinimumRoleShare = 0.2 };
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()), categoryKnowledge: categoryStore,
            categoryOptions: Options.Create(options));

        await builder.BuildAsync([PoolCard(name, typeLine)], "Focused", []);

        Assert.Same(CategoryLookupOptions.CutLabMeaningful, Assert.Single(categoryStore.CategoryLookupOptionsReceived));
        Assert.Empty(categoryStore.BoardRoleLookupOptions);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BuildAsync_BoardRoleModeUsesCommanderRemovalCategory(bool isCommander)
    {
        const string name = "Commander";
        const string typeLine = "Legendary Creature — Human Wizard";
        var resolver = new CountingResolver([Spell(name, typeLine, oracleText: "Flying")]);
        var categoryStore = new FakeCategoryKnowledgeStore();
        categoryStore.BoardRolesByName[name] = [new BoardCategoryRole("removal", 6, 20)];
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()), categoryKnowledge: categoryStore,
            categoryOptions: Options.Create(new CutLabCategoryOptions { Mode = CutLabCategoryLookupMode.BoardRole }));

        var context = await builder.BuildAsync([PoolCard(name, typeLine, isCommander: isCommander)],
            "Focused", isCommander ? [] : [name]);

        Assert.Contains("Removal", Assert.Single(context.AnalyzedCards).Categories);
        Assert.Contains(CutLabRoleKeys.InteractionTargeted, context.RolesByCardName[name]);
    }

    [Fact]
    public async Task BuildAsync_BoardRoleModeKeepsCommanderHeuristicWithoutBoardRoles()
    {
        const string name = "Commander";
        const string typeLine = "Legendary Creature — Human Wizard";
        var resolver = new CountingResolver(
            [Spell(name, typeLine, oracleText: "At the beginning of your upkeep, draw a card.")]);
        var categoryStore = new FakeCategoryKnowledgeStore();
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()), categoryKnowledge: categoryStore,
            categoryOptions: Options.Create(new CutLabCategoryOptions { Mode = CutLabCategoryLookupMode.BoardRole }));

        var context = await builder.BuildAsync([PoolCard(name, typeLine, isCommander: true)], "Focused", []);

        Assert.Empty(Assert.Single(context.AnalyzedCards).Categories);
        Assert.Contains(CutLabRoleKeys.Engines, context.RolesByCardName[name]);
    }

    [Fact]
    public async Task BuildAsync_LegacyModeUsesCommanderRemovalCategory()
    {
        const string name = "Commander";
        const string typeLine = "Legendary Creature — Human Wizard";
        var resolver = new CountingResolver([Spell(name, typeLine, oracleText: "Flying")]);
        var categoryStore = new FakeCategoryKnowledgeStore();
        categoryStore.CategoriesByName[name] = ["Removal"];
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()), categoryKnowledge: categoryStore,
            categoryOptions: Options.Create(new CutLabCategoryOptions { Mode = CutLabCategoryLookupMode.Legacy }));

        var context = await builder.BuildAsync([PoolCard(name, typeLine, isCommander: true)], "Focused", []);

        Assert.Contains("Removal", Assert.Single(context.AnalyzedCards).Categories);
        Assert.Contains(CutLabRoleKeys.InteractionTargeted, context.RolesByCardName[name]);
        Assert.Empty(categoryStore.BoardRoleLookups);
    }

    [Fact]
    public async Task BuildAsync_BoardRoleModeCommanderRemovalOverridesTutorHeuristic()
    {
        const string name = "Commander";
        const string typeLine = "Legendary Creature — Human Wizard";
        var resolver = new CountingResolver(
        [
            Spell(name, typeLine,
                oracleText: "{T}: Search your library for a card, put that card into your hand, then shuffle."),
        ]);
        IReadOnlyList<CutLabPoolCard> workingList = [PoolCard(name, typeLine, isCommander: true)];
        var categoryStore = new FakeCategoryKnowledgeStore();
        categoryStore.BoardRolesByName[name] = [new BoardCategoryRole("removal", 6, 20)];
        categoryStore.CategoriesByName[name] = ["Removal"];
        var referenceResolver = new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache());
        var boardRoleBuilder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            referenceResolver, categoryKnowledge: categoryStore,
            categoryOptions: Options.Create(new CutLabCategoryOptions { Mode = CutLabCategoryLookupMode.BoardRole }));
        var legacyBuilder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            referenceResolver, categoryKnowledge: categoryStore,
            categoryOptions: Options.Create(new CutLabCategoryOptions { Mode = CutLabCategoryLookupMode.Legacy }));

        var boardRole = await boardRoleBuilder.BuildAsync(workingList, "Focused", []);
        var legacy = await legacyBuilder.BuildAsync(workingList, "Focused", []);

        var heuristicBuilder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            referenceResolver, categoryKnowledge: new FakeCategoryKnowledgeStore(),
            categoryOptions: Options.Create(new CutLabCategoryOptions { Mode = CutLabCategoryLookupMode.BoardRole }));
        var heuristic = await heuristicBuilder.BuildAsync(workingList, "Focused", []);

        Assert.Empty(Assert.Single(heuristic.AnalyzedCards).Categories);
        Assert.Contains(CutLabRoleKeys.Tutor, heuristic.RolesByCardName[name]);

        Assert.Contains("Removal", Assert.Single(boardRole.AnalyzedCards).Categories);
        var boardRoles = boardRole.RolesByCardName[name];
        Assert.Contains(CutLabRoleKeys.InteractionTargeted, boardRoles);
        Assert.DoesNotContain(CutLabRoleKeys.Tutor, boardRoles);
        Assert.True(boardRoles.ToHashSet(StringComparer.Ordinal).SetEquals(legacy.RolesByCardName[name]));
    }

    /// <summary>Checks both lookup modes for distinct crowd roles across a partner pair.</summary>
    [Theory]
    [InlineData(CutLabCategoryLookupMode.BoardRole)]
    [InlineData(CutLabCategoryLookupMode.Legacy)]
    public async Task BuildAsync_PartnerCommandersUseTheirOwnCrowdData(CutLabCategoryLookupMode mode)
    {
        var (context, store) = await BuildPartnerCommandersAsync(mode);

        if (mode == CutLabCategoryLookupMode.BoardRole)
        {
            var (board, names) = Assert.Single(store.BoardRoleLookups);
            Assert.Equal("mainboard", board);
            Assert.Equal(["Removal Partner", "Recursion Partner"], names);
            Assert.Equal(0, store.GetCategoriesForNamesCalls);
        }
        else
        {
            Assert.Equal(1, store.GetCategoriesForNamesCalls);
            Assert.Empty(store.BoardRoleLookups);
        }

        Assert.Equal(["Removal"], context.AnalyzedCards.Single(card => card.Name == "Removal Partner").Categories);
        Assert.Equal(["Recursion"], context.AnalyzedCards.Single(card => card.Name == "Recursion Partner").Categories);
        Assert.Contains(CutLabRoleKeys.InteractionTargeted, context.RolesByCardName["Removal Partner"]);
        Assert.DoesNotContain(CutLabRoleKeys.Recursion, context.RolesByCardName["Removal Partner"]);
        Assert.Contains(CutLabRoleKeys.Recursion, context.RolesByCardName["Recursion Partner"]);
        Assert.DoesNotContain(CutLabRoleKeys.InteractionTargeted, context.RolesByCardName["Recursion Partner"]);
    }

    /// <summary>Checks role-set parity for both partners when the two stores express the same crowd data.</summary>
    [Fact]
    public async Task BuildAsync_PartnerCommanderRoleSetsAgreeAcrossLookupModes()
    {
        var (boardRole, _) = await BuildPartnerCommandersAsync(CutLabCategoryLookupMode.BoardRole);
        var (legacy, _) = await BuildPartnerCommandersAsync(CutLabCategoryLookupMode.Legacy);

        foreach (var name in new[] { "Removal Partner", "Recursion Partner" })
        {
            Assert.True(boardRole.RolesByCardName[name].ToHashSet(StringComparer.Ordinal)
                .SetEquals(legacy.RolesByCardName[name]), name);
        }
    }

    private static async Task<(CutLabAnalysisContext Context, FakeCategoryKnowledgeStore Store)> BuildPartnerCommandersAsync(
        CutLabCategoryLookupMode mode)
    {
        const string removalName = "Removal Partner";
        const string recursionName = "Recursion Partner";
        const string removalType = "Legendary Creature — Human Wizard";
        const string recursionType = "Legendary Creature — Elf Scout";
        var resolver = new CountingResolver([Spell(removalName, removalType), Spell(recursionName, recursionType)]);
        var store = new FakeCategoryKnowledgeStore();
        store.BoardRolesByName[removalName] = [new BoardCategoryRole("removal", 6, 20)];
        store.BoardRolesByName[recursionName] = [new BoardCategoryRole("recursion", 8, 20)];
        store.CategoriesByName[removalName] = ["Removal"];
        store.CategoriesByName[recursionName] = ["Recursion"];
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()), categoryKnowledge: store,
            categoryOptions: Options.Create(new CutLabCategoryOptions { Mode = mode }));

        var context = await builder.BuildAsync(
            [PoolCard(removalName, removalType, isCommander: true), PoolCard(recursionName, recursionType, isCommander: true)],
            "Focused", []);
        return (context, store);
    }

    [Fact]
    public async Task BuildAsync_CaseVariantCategories_ReachesAnalyzedCardAndRolesAsOneLabel()
    {
        IReadOnlyList<CutLabPoolCard> workingList = [PoolCard("Test Card", "Artifact")];
        List<ScryfallCard> cards = [Spell("Test Card", "Artifact", oracleText: "{T}: Add {C}.")];
        var categoryStore = new FakeCategoryKnowledgeStore();
        categoryStore.CategoriesByName["Test Card"] = ["Combo", "combo"];
        var resolver = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(
            resolver,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            categoryKnowledge: categoryStore);

        CutLabAnalysisContext context = await builder.BuildAsync(workingList, "Focused", []);

        CutLabAnalyzedCard card = Assert.Single(context.AnalyzedCards);
        Assert.Equal(["Combo"], card.Categories);
        Assert.Contains("ramp", context.RolesByCardName["Test Card"]);
    }

    [Fact]
    public async Task BuildAsync_DuplicateNormalizedCategoryNames_UsesLastValueWithoutThrowing()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Circle of Protection: Red", "Enchantment"),
            PoolCard("Circle of Protection Red", "Enchantment"),
        ];
        List<ScryfallCard> cards = [Spell("Circle of Protection: Red", "Enchantment")];
        var categoryStore = new FakeCategoryKnowledgeStore();
        categoryStore.CategoriesByName["Circle of Protection: Red"] = ["first"];
        categoryStore.CategoriesByName["Circle of Protection Red"] = ["second", "SECOND"];
        var resolver = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(
            resolver,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            categoryKnowledge: categoryStore);

        CutLabAnalysisContext context = await builder.BuildAsync(workingList, "Focused", []);

        Assert.Equal(["second"], context.Classification.CategoriesByName[CutLabCardNames.Normalize("Circle of Protection: Red")]);
    }

    [Fact]
    public async Task BuildAsync_CompleteComboCard_ResolvesMembershipWithCompleteCombos()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Value Engine", "Enchantment"),
            PoolCard("Combo Partner", "Artifact"),
        ];
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Value Engine", "Enchantment", manaCost: "{2}{U}", cmc: 3),
            Spell("Combo Partner", "Artifact", manaCost: "{2}", cmc: 2),
        ];
        SpellbookCombo combo = new(["Value Engine", "Combo Partner"], ["Infinite mana"], "Make infinite mana.");
        var sharedCardResolver2 = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(
            sharedCardResolver2,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver2, new ScryfallCollectionCardCache()),
            new LocalSpellbookService
            {
                Result = new CommanderSpellbookResult([combo], []),
            });

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"]);

        Assert.True(context.Classification.CardComboMembership.TryGetValue(
            CutLabCardNames.Normalize("Value Engine"),
            out CutLabCardComboMembership? membership));
        Assert.NotNull(membership);
        SpellbookCombo matchedCombo = Assert.Single(membership!.CompleteCombos);
        Assert.Equal(["Value Engine", "Combo Partner"], matchedCombo.CardNames);
        Assert.Equal(["Infinite mana"], matchedCombo.Results);
        Assert.Empty(membership.NearCombos);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BuildAsync_SpellbookVariantIdentity_FiltersUsingCommanderUnion(bool unknownCommander)
    {
        IReadOnlyList<CutLabPoolCard> pool =
        [
            PoolCard("White Commander", "Legendary Creature", isCommander: true),
            PoolCard("Black Commander", "Legendary Creature", isCommander: true),
            PoolCard("Near Piece", "Artifact"),
        ];
        var resolver = new CountingResolver(
        [
            Spell("White Commander", "Legendary Creature") with { ColorIdentity = ["W"] },
            Spell("Black Commander", "Legendary Creature") with { ColorIdentity = unknownCommander ? null : ["B"] },
            Spell("Near Piece", "Artifact"),
        ]);
        var result = CommanderSpellbookService.ParseResponse(
            """
            {"results":{"almostIncluded":[
              {"identity":"WB","uses":[{"card":{"name":"Near Piece"}},{"card":{"name":"Legal Piece"}}],
               "produces":[{"feature":{"name":"Win"}}]},
              {"identity":"G","uses":[{"card":{"name":"Near Piece"}},{"card":{"name":"Illegal Piece"}}],
               "produces":[{"feature":{"name":"Win"}}]}
            ]}}
            """, ["Near Piece"]);
        Assert.NotNull(result);
        Assert.Equal(2, result.AlmostIncludedCombos.Count);
        var logger = new CapturingLogger<CutLabAnalysisContextBuilder>();
        var builder = new CutLabAnalysisContextBuilder(
            resolver,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new LocalSpellbookService { Result = result },
            logger: logger);

        CutLabAnalysisContext context = await builder.BuildAsync(pool, "Focused", ["White Commander", "Black Commander"]);

        string[] expected = unknownCommander ? ["Legal Piece", "Illegal Piece"] : ["Legal Piece"];
        Assert.Equal(expected, context.Classification.AlmostIncludedCombos.Select(combo => combo.MissingCard));
        Assert.Equal(expected, context.Classification.CardComboMembership[CutLabCardNames.Normalize("Near Piece")]
            .NearCombos.Select(combo => combo.MissingCard));
        if (unknownCommander)
        {
            Assert.Single(logger.Entries, entry => entry.Any(value =>
                value.Key == "UnknownCommanderCount" && Equals(value.Value, 1)));
        }
    }

    [Fact]
    public async Task BuildAsync_NoCommander_KeepsColoredNearComboWithoutLogging()
    {
        IReadOnlyList<CutLabPoolCard> pool = [PoolCard("Near Piece", "Artifact")];
        var resolver = new CountingResolver([Spell("Near Piece", "Artifact")]);
        var logger = new FakeLogger<CutLabAnalysisContextBuilder>();
        var nearCombo = new SpellbookAlmostCombo("Missing Piece", ["Near Piece"], ["Win"], "Assemble both.")
        {
            VariantColorIdentity = ["U"],
        };
        var builder = new CutLabAnalysisContextBuilder(
            resolver,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new LocalSpellbookService { Result = new CommanderSpellbookResult([], [nearCombo]) },
            logger: logger);

        CutLabAnalysisContext context = await builder.BuildAsync(pool, "Focused", []);

        Assert.Equal(nearCombo, Assert.Single(context.Classification.AlmostIncludedCombos));
        Assert.Equal("Missing Piece", Assert.Single(context.Classification.CardComboMembership[CutLabCardNames.Normalize("Near Piece")].NearCombos).MissingCard);
        Assert.Empty(logger.Entries);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BuildAsync_NearComboColorFiltering_LogsOnlyWhenCommanderIdentityUnknown(bool hasCommander, bool hasNearCombo)
    {
        var pool = new List<CutLabPoolCard> { PoolCard("Near Piece", "Artifact") };
        if (hasCommander)
        {
            pool.Add(PoolCard("Unknown Commander", "Legendary Creature", isCommander: true));
        }

        var resolver = new CountingResolver(
        [
            Spell("Near Piece", "Artifact"),
            Spell("Unknown Commander", "Legendary Creature") with { ColorIdentity = null },
        ]);
        var logger = new FakeLogger<CutLabAnalysisContextBuilder>();
        var nearCombo = new SpellbookAlmostCombo("Missing Piece", ["Near Piece"], ["Win"], "Assemble both.");
        var builder = new CutLabAnalysisContextBuilder(
            resolver,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new LocalSpellbookService { Result = new CommanderSpellbookResult([], hasNearCombo ? [nearCombo] : []) },
            logger: logger);

        CutLabAnalysisContext context = await builder.BuildAsync(pool, "Focused", hasCommander ? ["Unknown Commander"] : []);

        Assert.Equal(hasNearCombo ? 1 : 0, context.Classification.AlmostIncludedCombos.Count);
        var entries = logger.Entries.Where(entry => entry.Message.StartsWith("Cut Lab: skipping near-combo color filtering", StringComparison.Ordinal));
        if (hasCommander && hasNearCombo)
        {
            var entry = Assert.Single(entries);
            Assert.Equal(LogLevel.Information, entry.Level);
            Assert.Equal("Cut Lab: skipping near-combo color filtering for 1 commanders with 1 unknown identities.", entry.Message);
        }
        else
        {
            Assert.Empty(entries);
        }
    }

    [Fact]
    public async Task BuildAsync_NearComboCard_ResolvesMembershipWithMissingCard()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Near Piece", "Artifact"),
        ];
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3) with { ColorIdentity = ["G", "U"] },
            Spell("Near Piece", "Artifact", manaCost: "{2}", cmc: 2),
        ];
        SpellbookAlmostCombo nearCombo = new("Missing Piece", ["Near Piece"], ["Draw your deck"], "Add the missing piece.");
        SpellbookAlmostCombo illegalCombo = new("Illegal Piece", ["Near Piece"], ["Win"], "Add it.");
        SpellbookAlmostCombo legalCombo = new("Legal Piece", ["Near Piece"], ["Win"], "Add it.");
        var cache = new ScryfallCollectionCardCache();
        cache.SetNamePositive("Illegal Piece", Spell("Illegal Piece", "Creature") with { ColorIdentity = ["R"] });
        cache.SetNamePositive("Legal Piece", Spell("Legal Piece", "Creature") with { ColorIdentity = ["U"] });
        var sharedCardResolver3 = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(
            sharedCardResolver3,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver3, cache),
            new LocalSpellbookService
            {
                Result = new CommanderSpellbookResult([], [nearCombo, illegalCombo, legalCombo]),
            });

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"]);

        Assert.True(context.Classification.CardComboMembership.TryGetValue(
            CutLabCardNames.Normalize("Near Piece"),
            out CutLabCardComboMembership? membership));
        Assert.NotNull(membership);
        Assert.Empty(membership!.CompleteCombos);
        Assert.Equal(["Missing Piece", "Legal Piece"], membership.NearCombos.Select(combo => combo.MissingCard));
        Assert.Equal(["Missing Piece", "Legal Piece"], context.Classification.AlmostIncludedCombos.Select(combo => combo.MissingCard));
    }

    [Fact]
    public async Task BuildAsync_AllNearCombosLegal_PreservesMembershipOrder()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Near Piece", "Artifact"),
        ];
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3) with { ColorIdentity = ["G", "U"] },
            Spell("Near Piece", "Artifact", manaCost: "{2}", cmc: 2),
        ];
        SpellbookAlmostCombo nearCombo = new("Missing Piece", ["Near Piece"], ["Draw your deck"], "Add the missing piece.");
        SpellbookAlmostCombo legalCombo = new("Legal Piece", ["Near Piece"], ["Win"], "Add it.");
        var cache = new ScryfallCollectionCardCache();
        cache.SetNamePositive("Missing Piece", Spell("Missing Piece", "Creature") with { ColorIdentity = ["G"] });
        cache.SetNamePositive("Legal Piece", Spell("Legal Piece", "Creature") with { ColorIdentity = ["U"] });
        var sharedCardResolver3 = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(
            sharedCardResolver3,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver3, cache),
            new LocalSpellbookService
            {
                Result = new CommanderSpellbookResult([], [nearCombo, legalCombo]),
            });

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"]);

        Assert.True(context.Classification.CardComboMembership.TryGetValue(
            CutLabCardNames.Normalize("Near Piece"),
            out CutLabCardComboMembership? membership));
        Assert.NotNull(membership);
        Assert.Empty(membership!.CompleteCombos);
        Assert.Equal(["Missing Piece", "Legal Piece"], membership.NearCombos.Select(combo => combo.MissingCard));
        Assert.Equal(["Missing Piece", "Legal Piece"], context.Classification.AlmostIncludedCombos.Select(combo => combo.MissingCard));
    }

    [Fact]
    public async Task BuildAsync_CardOutsideCombos_HasNoMembershipAndNoComboWinconRole()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Value Engine", "Enchantment"),
            PoolCard("Combo Partner", "Artifact"),
            PoolCard("Plain Value", "Artifact"),
        ];
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Value Engine", "Enchantment", manaCost: "{2}{U}", cmc: 3),
            Spell("Combo Partner", "Artifact", manaCost: "{2}", cmc: 2),
            Spell("Plain Value", "Artifact", manaCost: "{3}", cmc: 3),
        ];
        var sharedCardResolver4 = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(
            sharedCardResolver4,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver4, new ScryfallCollectionCardCache()),
            new LocalSpellbookService
            {
                Result = new CommanderSpellbookResult(
                    [new SpellbookCombo(["Value Engine", "Combo Partner"], ["Infinite mana"], "Make infinite mana.")],
                    []),
            });

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"]);

        Assert.False(context.Classification.CardComboMembership.ContainsKey(CutLabCardNames.Normalize("Plain Value")));
        Assert.DoesNotContain("wincons", context.RolesByCardName["Plain Value"]);
    }

    [Fact]
    public async Task BuildAsync_CompleteWinTheGameCombo_GrantsWinconsToEachPiece()
    {
        CutLabAnalysisContext context = await BuildComboContextAsync(["Win the game"]);
        Assert.True(context.Classification.ComboDataAvailable);
        Assert.Contains("wincons", context.RolesByCardName["Value Engine"]);
        Assert.DoesNotContain("other", context.RolesByCardName["Value Engine"]);
        Assert.Contains("wincons", context.RolesByCardName["Combo Partner"]);
        Assert.DoesNotContain("other", context.RolesByCardName["Combo Partner"]);
        Assert.Equal(2, context.RoleCounts["wincons"]);
    }

    [Fact]
    public async Task BuildAsync_CompleteInfiniteCountersCombo_GrantsWincons()
    {
        CutLabAnalysisContext context = await BuildComboContextAsync(["Infinite +1/+1 counters"]);
        Assert.True(context.Classification.ComboDataAvailable);
        Assert.Contains("wincons", context.RolesByCardName["Value Engine"]);
        Assert.DoesNotContain("other", context.RolesByCardName["Value Engine"]);
        Assert.Contains("wincons", context.RolesByCardName["Combo Partner"]);
        Assert.DoesNotContain("other", context.RolesByCardName["Combo Partner"]);
        Assert.Equal(2, context.RoleCounts["wincons"]);
    }

    [Fact]
    public async Task BuildAsync_ComboWithOnlyExcludedResults_DoesNotGrantWincons()
    {
        CutLabAnalysisContext context = await BuildComboContextAsync(["Draw the game", "Lose the game", "Infinite colorless mana", "Infinite Treasure tokens"]);
        Assert.True(context.Classification.ComboDataAvailable);
        Assert.DoesNotContain("wincons", context.RolesByCardName["Value Engine"]);
        Assert.DoesNotContain("wincons", context.RolesByCardName["Combo Partner"]);
        Assert.Equal(0, context.RoleCounts.GetValueOrDefault("wincons"));
    }

    [Fact]
    public async Task BuildAsync_ComboDataUnavailable_DoesNotGrantWincons()
    {
        CutLabAnalysisContext context = await BuildComboContextAsync(["Win the game"], unavailable: true);
        Assert.False(context.Classification.ComboDataAvailable);
        Assert.DoesNotContain("wincons", context.RolesByCardName["Value Engine"]);
        Assert.DoesNotContain("wincons", context.RolesByCardName["Combo Partner"]);
        Assert.Equal(0, context.RoleCounts.GetValueOrDefault("wincons"));
    }

    [Fact]
    public async Task BuildAsync_ComboWithOnlyPowerstoneOrOpponentBenefitResults_DoesNotGrantWincons()
    {
        CutLabAnalysisContext context = await BuildComboContextAsync(["Infinite Powerstone tokens", "Infinite card draw for opponents"]);
        Assert.True(context.Classification.ComboDataAvailable);
        Assert.DoesNotContain("wincons", context.RolesByCardName["Value Engine"]);
        Assert.DoesNotContain("wincons", context.RolesByCardName["Combo Partner"]);
        Assert.Equal(0, context.RoleCounts.GetValueOrDefault("wincons"));
    }

    private static async Task<CutLabAnalysisContext> BuildComboContextAsync(string[] results, bool unavailable = false)
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Value Engine", "Enchantment"),
            PoolCard("Combo Partner", "Artifact"),
        ];
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Value Engine", "Enchantment", manaCost: "{2}{U}", cmc: 3),
            Spell("Combo Partner", "Artifact", manaCost: "{2}", cmc: 2),
        ];
        var sharedCardResolver5 = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(
            sharedCardResolver5,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver5, new ScryfallCollectionCardCache()),
            new LocalSpellbookService
            {
                Exception = unavailable ? new HttpRequestException() : null,
                Result = unavailable ? null : new CommanderSpellbookResult(
                    [new SpellbookCombo(["Value Engine", "Combo Partner"], results, "Complete combo.")],
                    []),
            });

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"]);

        return context;
    }

    [Fact]
    public async Task BuildAsync_CompleteComboCard_DoesNotGrantTutorOrWinconRoles()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Value Engine", "Enchantment"),
            PoolCard("Combo Partner", "Artifact"),
        ];
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Value Engine", "Enchantment", manaCost: "{2}{U}", cmc: 3),
            Spell("Combo Partner", "Artifact", manaCost: "{2}", cmc: 2),
        ];
        var sharedCardResolver5 = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(
            sharedCardResolver5,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver5, new ScryfallCollectionCardCache()),
            new LocalSpellbookService
            {
                Result = new CommanderSpellbookResult(
                    [new SpellbookCombo(["Value Engine", "Combo Partner"], ["Infinite mana"], "Make infinite mana.")],
                    []),
            });

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"]);

        Assert.True(context.Classification.CardComboMembership.ContainsKey(CutLabCardNames.Normalize("Value Engine")));
        Assert.DoesNotContain("wincons", context.RolesByCardName["Value Engine"]);
        Assert.DoesNotContain("tutor", context.RolesByCardName["Value Engine"]);
    }

    [Fact]
    public async Task BuildAsync_CacheHit_SkipsResolver()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Arcane Signet", "Artifact"),
        ];
        List<ScryfallCardData> cachedCards =
        [
            CardData("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            CardData("Arcane Signet", "Artifact", manaCost: "{2}", cmc: 2),
        ];
        var cache = new CutLabResolvedCardCache();
        cache.Set(
            CutLabResolvedCardCache.ComputePoolKey(workingList.Select(card => (card.Name, card.Quantity)).ToArray()),
            cachedCards);
        var resolver = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(resolver, cache, new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"]);

        Assert.Equal(0, resolver.ResolveSingleCalls);
        Assert.Equal(2, context.AnalyzedCards.Count);
        Assert.Equal(3, context.CommanderManaValue);
    }

    [Theory]
    [InlineData(CutLabCategoryLookupMode.Legacy)]
    [InlineData(CutLabCategoryLookupMode.BoardRole)]
    public async Task BuildAsync_CacheMiss_ResolvesCachesAndFailsOpenWhenClassificationUnavailable(CutLabCategoryLookupMode mode)
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Rampant Growth", "Sorcery"),
        ];
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Rampant Growth", "Sorcery", manaCost: "{1}{G}", oracleText: "Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.", cmc: 2),
        ];
        var cache = new CutLabResolvedCardCache();
        var resolver = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(
            resolver,
            cache,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new LocalSpellbookService { Exception = new InvalidOperationException("spellbook down") },
            new ThrowingCategoryKnowledgeStore(new InvalidOperationException("db down")),
            categoryOptions: Options.Create(new CutLabCategoryOptions { Mode = mode }));

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"]);
        bool hit = cache.TryGet(
            CutLabResolvedCardCache.ComputePoolKey(workingList.Select(card => (card.Name, card.Quantity)).ToArray()),
            out IReadOnlyList<ScryfallCardData>? cachedCards);

        Assert.True(hit);
        Assert.NotNull(cachedCards);
        Assert.Equal(2, Assert.IsAssignableFrom<IReadOnlyList<ScryfallCardData>>(cachedCards).Count);
        Assert.Equal(1, resolver.ExecuteCollectionCalls);
        Assert.Equal(0, resolver.ResolveSingleCalls);
        Assert.False(context.Classification.ComboDataAvailable);
        Assert.False(context.Classification.CategoryDataAvailable);
        Assert.Equal(1, context.RoleCounts["ramp"]);
    }

    [Fact]
    public async Task BuildAsync_ColdPoolWithOneHundredTwentyDistinctCards_UsesTwoCollectionCalls()
    {
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
        ];
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            .. Enumerable.Range(1, 119).Select(index => PoolCard($"Card {index:000}", "Artifact")),
        ];
        cards.AddRange(Enumerable.Range(1, 119).Select(index => Spell($"Card {index:000}", "Artifact", manaCost: "{2}", cmc: 2)));
        var resolver = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"]);

        Assert.Equal(120, context.ResolvedCards.Count);
        Assert.Equal(2, resolver.ExecuteCollectionCalls);
        Assert.Equal(0, resolver.ResolveSingleCalls);
    }

    [Fact]
    public async Task BuildAsync_UsesMaxCommanderManaValueAcrossCommanders()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Kediss, Emberclaw Familiar", "Legendary Creature — Elemental Lizard", isCommander: true),
            PoolCard("Brinelin, the Moon Kraken", "Legendary Creature — Kraken", isCommander: true),
            PoolCard("Arcane Signet", "Artifact"),
        ];
        List<ScryfallCard> cards =
        [
            Spell("Kediss, Emberclaw Familiar", "Legendary Creature — Elemental Lizard", manaCost: "{1}{R}", cmc: 2),
            Spell("Brinelin, the Moon Kraken", "Legendary Creature — Kraken", manaCost: "{4}{U}", cmc: 5),
            Spell("Arcane Signet", "Artifact", manaCost: "{2}", cmc: 2),
        ];
        var sharedCardResolver6 = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(
            sharedCardResolver6,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver6, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Kediss, Emberclaw Familiar", "Brinelin, the Moon Kraken"]);

        Assert.Equal(5, context.CommanderManaValue);
    }

    [Fact]
    public async Task BuildAsync_PreResolvedDfcFrontFaceMatchAndDuplicateResolvedNames_LastWinsWithoutThrow()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Malakir Rebirth", "Instant"),
            PoolCard("Value Engine", "Enchantment"),
        ];
        IReadOnlyList<ScryfallCardData> preResolvedCards =
        [
            CardData("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            CardData("Malakir Rebirth // Malakir Mire", "Instant", manaCost: "{B}", cmc: 1),
            CardData("Value Engine", "Creature — Wall", manaCost: "{3}", cmc: 3),
            CardData("Value Engine", "Enchantment", manaCost: "{2}{U}", cmc: 4),
        ];
        var categoryStore = new FakeCategoryKnowledgeStore();
        categoryStore.CategoriesByName["Malakir Rebirth"] = ["interaction"];
        var sharedCardResolver7 = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(
            sharedCardResolver7,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver7, new ScryfallCollectionCardCache()),
            categoryKnowledge: categoryStore);

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"],
            preResolvedCards: preResolvedCards);

        CutLabAnalyzedCard malakir = Assert.Single(context.AnalyzedCards, card => card.Name == "Malakir Rebirth");
        CutLabAnalyzedCard valueEngine = Assert.Single(context.AnalyzedCards, card => card.Name == "Value Engine");
        Assert.NotEmpty(context.RolesByCardName["Malakir Rebirth"]);
        Assert.Equal(4, valueEngine.ManaValue);
    }

    [Fact]
    public async Task BuildAsync_AfterDecisionWithPreResolvedCards_UsesWarmCacheWithoutAdditionalResolverCalls()
    {
        IReadOnlyList<CutLabPoolCard> beforeWorkingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Arcane Signet", "Artifact"),
            PoolCard("Counterspell", "Instant"),
        ];
        IReadOnlyList<CutLabPoolCard> afterWorkingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Counterspell", "Instant"),
        ];
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Arcane Signet", "Artifact", manaCost: "{2}", cmc: 2),
            Spell("Counterspell", "Instant", manaCost: "{U}{U}", cmc: 2),
        ];
        var resolver = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext beforeContext = await builder.BuildAsync(
            beforeWorkingList,
            "Focused",
            ["Focused Commander"]);
        CutLabAnalysisContext afterContext = await builder.BuildAsync(
            afterWorkingList,
            "Focused",
            ["Focused Commander"],
            preResolvedCards: beforeContext.ResolvedCards);

        // Why: this count is satisfied by the shared ScryfallCollectionCardCache since 89723ba9, not
        // by preResolvedCards being honoured -- mutation-proved 2026-08-19. It still pins the warm-cache
        // no-POST property, but the reuse path itself is guarded by the cold-cache sibling below.
        Assert.Equal(1, resolver.ExecuteCollectionCalls);
        Assert.Equal(0, resolver.ResolveSingleCalls);
        Assert.Equal(["Focused Commander", "Counterspell"], afterContext.ResolvedCards.Select(card => card.Name));
    }

    [Fact]
    public async Task BuildAsync_AfterDecisionWithPreResolvedCards_ColdCollectionCache_MakesNoAdditionalResolverCalls()
    {
        // Why: the warm-cache sibling above can no longer fail when preResolvedCards is ignored,
        // because the shared collection cache serves the second build's lookups. ICutLabAnalysisContextBuilder
        // is AddScoped, so the after-decision build really does run on a fresh builder; pairing that with a
        // cold ScryfallCollectionCardCache models the post-eviction / post-restart state (24h positive TTL,
        // bounded capacity) in which preResolvedCards is the only thing standing between the request and a POST.
        IReadOnlyList<CutLabPoolCard> beforeWorkingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Arcane Signet", "Artifact"),
            PoolCard("Counterspell", "Instant"),
        ];
        IReadOnlyList<CutLabPoolCard> afterWorkingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Counterspell", "Instant"),
        ];
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Arcane Signet", "Artifact", manaCost: "{2}", cmc: 2),
            Spell("Counterspell", "Instant", manaCost: "{U}{U}", cmc: 2),
        ];
        var resolver = new CountingResolver(cards);
        var beforeBuilder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));
        var afterBuilder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext beforeContext = await beforeBuilder.BuildAsync(
            beforeWorkingList,
            "Focused",
            ["Focused Commander"]);
        CutLabAnalysisContext afterContext = await afterBuilder.BuildAsync(
            afterWorkingList,
            "Focused",
            ["Focused Commander"],
            preResolvedCards: beforeContext.ResolvedCards);

        Assert.Equal(1, resolver.ExecuteCollectionCalls);
        Assert.Equal(0, resolver.ResolveSingleCalls);
        Assert.Equal(["Focused Commander", "Counterspell"], afterContext.ResolvedCards.Select(card => card.Name));
    }

    [Fact]
    public async Task BuildAsync_AddedBasicWithoutPreResolvedCard_UsesSyntheticCardDataWithoutResolverCall()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Wastes", "Basic Land", quantity: 2),
        ];
        IReadOnlyList<ScryfallCardData> preResolvedCards =
        [
            CardData("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
        ];
        var cardResolver = new ThrowingResolver();
        var builder = new CutLabAnalysisContextBuilder(cardResolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(cardResolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"],
            preResolvedCards: preResolvedCards);

        CutLabAnalyzedCard wastes = Assert.Single(context.AnalyzedCards, card => card.Name == "Wastes");
        Assert.True(wastes.IsLand);
        Assert.Contains("lands", context.RolesByCardName["Wastes"]);
        Assert.Equal(2, context.RoleCounts["lands"]);
        Assert.Contains(context.ResolvedCards, card => card.Name == "Wastes" && card.TypeLine == "Basic Land");
    }

    [Fact]
    public async Task BuildAsync_PreResolvedCardsMissingOneCard_OnlyResolvesTheMissingCard()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Counterspell", "Instant"),
            PoolCard("Typo Card", "Sorcery"),
        ];
        IReadOnlyList<ScryfallCardData> preResolvedCards =
        [
            CardData("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            CardData("Counterspell", "Instant", manaCost: "{U}{U}", cmc: 2),
        ];
        var resolver = new CountingResolver(
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Counterspell", "Instant", manaCost: "{U}{U}", cmc: 2),
        ]);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"],
            preResolvedCards: preResolvedCards);

        // SC-1: the post-batch-miss fallback dispatches SearchFallbackCardAsync, not ResolveSingleAsync.
        Assert.Equal(0, resolver.ResolveSingleCalls);
        Assert.Equal(1, resolver.SearchFallbackCallsByName["Typo Card"]);
        Assert.DoesNotContain("Focused Commander", resolver.SearchFallbackCallsByName.Keys);
        Assert.DoesNotContain("Counterspell", resolver.SearchFallbackCallsByName.Keys);
        Assert.Equal(["Focused Commander", "Counterspell"], context.ResolvedCards.Select(card => card.Name));
    }

    /// <summary>Pre-resolved cards must not cause another lookup for a cached miss.</summary>
    [Fact]
    public async Task ResolvePoolCardsAsync_PreResolvedPoolWithKnownMiss_DoesNotRetryMissingName()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Arcane Signet", "Artifact"),
            PoolCard("Typo Card", "Sorcery"),
        ];
        IReadOnlyList<ScryfallCardData> preResolvedCards = [new() { Name = "Arcane Signet" }];
        var resolver = new CountingResolver([Spell("Arcane Signet", "Artifact", manaCost: "{2}", cmc: 2)]);
        var cache = new CutLabResolvedCardCache();
        string poolKey = CutLabResolvedCardCache.ComputePoolKey(workingList.Select(card => (card.Name, card.Quantity)).ToArray());
        cache.Set(poolKey, preResolvedCards, ["Typo Card"]);
        var builder = new CutLabAnalysisContextBuilder(resolver, cache, new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        IReadOnlyList<ScryfallCardData> result = (await builder.ResolvePoolCardsAsync(workingList, preResolvedCards: preResolvedCards)).Cards;

        Assert.DoesNotContain("Typo Card", resolver.SearchFallbackCallsByName.Keys);
        Assert.DoesNotContain("Typo Card", resolver.ResolveSingleCallsByName.Keys);
        Assert.Equal(0, resolver.ExecuteCollectionCalls);
        Assert.Equal(["Arcane Signet"], result.Select(card => card.Name));
    }

    [Fact]
    public async Task BuildAsync_SamePoolWithOneUnresolvableCard_FallsBackOnceAndCachesKnownMissing()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Arcane Signet", "Artifact"),
            PoolCard("Counterspell", "Instant"),
            PoolCard("Typo Card", "Sorcery"),
        ];
        var resolver = new CountingResolver(
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Arcane Signet", "Artifact", manaCost: "{2}", cmc: 2),
            Spell("Counterspell", "Instant", manaCost: "{U}{U}", cmc: 2),
        ]);
        var cache = new CutLabResolvedCardCache();
        var builder = new CutLabAnalysisContextBuilder(resolver, cache, new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext first = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"]);
        CutLabAnalysisContext second = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Focused Commander"]);
        string poolKey = CutLabResolvedCardCache.ComputePoolKey(workingList.Select(card => (card.Name, card.Quantity)).ToArray());

        Assert.Equal(["Focused Commander", "Arcane Signet", "Counterspell"], first.ResolvedCards.Select(card => card.Name));
        Assert.Equal(["Focused Commander", "Arcane Signet", "Counterspell"], second.ResolvedCards.Select(card => card.Name));
        Assert.Equal(1, resolver.ExecuteCollectionCalls);
        // SC-1: the post-batch-miss fallback dispatches SearchFallbackCardAsync, not ResolveSingleAsync.
        Assert.Equal(0, resolver.ResolveSingleCalls);
        Assert.Single(resolver.SearchFallbackCallsByName);
        Assert.Equal(1, resolver.SearchFallbackCallsByName["Typo Card"]);
        Assert.True(cache.TryGetKnownMissingNames(poolKey, out IReadOnlySet<string>? missingNames));
        Assert.NotNull(missingNames);
        Assert.Contains(CutLabCardNames.Normalize("Typo Card"), missingNames!);
    }

    /// <summary>
    /// SC-1: a batch-collection miss must dispatch <see cref="IScryfallCardResolver.SearchFallbackCardAsync"/>,
    /// never the two-call <see cref="IScryfallCardResolver.ResolveSingleAsync"/> path, since the identifier
    /// already failed on cards/collection moments earlier in the same batch call. OBSERVED RED TODAY
    /// (round-1 review W-7): <c>ResolveSingleCalls == 3</c> and <c>SearchFallbackCalls == 3</c> BOTH, because
    /// <see cref="CountingResolver.ResolveSingleAsync"/> delegates straight to <c>SearchFallbackCardAsync</c>.
    /// The assertion that actually goes RED is <c>ResolveSingleCalls == 0</c>.
    /// </summary>
    [Fact]
    public async Task ResolvePoolCardsAsync_UncachedPool_DelegatesCollectionSubmissionToProtocol()
    {
        IReadOnlyList<CutLabPoolCard> workingList = [PoolCard("Protocol Card", "Creature")];
        var protocol = new RecordingCollectionProtocol([Spell("Protocol Card", "Creature", "{1}{G}", cmc: 2)]);
        var builder = new CutLabAnalysisContextBuilder(
            new ThrowingResolver(),
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(protocol, new ScryfallCollectionCardCache()));

        IReadOnlyList<ScryfallCardData> result = (await builder.ResolvePoolCardsAsync(workingList)).Cards;

        ScryfallCollectionProtocolRequest request = Assert.Single(protocol.Requests);
        Assert.Equal("Protocol Card", Assert.Single(request.Identifiers).Name);
        Assert.Equal("Protocol Card", Assert.Single(result).Name);
    }

    [Fact]
    public async Task ResolvePoolCardsAsync_BatchMiss_DispatchesSearchFallbackNotResolveSingle()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Phase 111.1 Probe Alpha", "Creature"),
            PoolCard("Phase 111.1 Probe Beta", "Creature"),
            PoolCard("Phase 111.1 Probe Gamma", "Creature"),
        ];
        var resolver = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        await builder.ResolvePoolCardsAsync(workingList);

        Assert.Equal(0, resolver.ResolveSingleCalls);
        Assert.Equal(3, resolver.SearchFallbackCalls);
        Assert.Contains("Phase 111.1 Probe Alpha", resolver.SearchFallbackCallsByName.Keys);
        Assert.Contains("Phase 111.1 Probe Beta", resolver.SearchFallbackCallsByName.Keys);
        Assert.Contains("Phase 111.1 Probe Gamma", resolver.SearchFallbackCallsByName.Keys);
        Assert.Equal(1, resolver.ExecuteCollectionCalls);
    }

    /// <summary>
    /// SC-1 (round-1 review W-3): built against a REAL <see cref="ScryfallCardResolver"/> (not the
    /// <see cref="CountingResolver"/> double) with counting collection/search delegate overrides, so the
    /// reduced live-call count is observed end-to-end through <c>ScryfallReferenceResolver</c>, not
    /// merely inferred. Phase 6 wave 2: three misses in one chunk now cost exactly ONE batched
    /// <c>cards/search</c> request (not one per miss), because <c>CutLabAnalysisContextBuilder</c>
    /// passes <see cref="IScryfallCardResolver.SearchFallbackCardsAsync"/> as the batch delegate.
    /// The chunk's all-miss outcome (the search override returns zero cards) leaves nothing
    /// unattributed, so the residual per-name guard never opens and no second request is issued.
    /// <c>collectionCalls == 1</c> (unchanged) and <c>searchCalls == 1</c> (was 3).
    /// </summary>
    [Fact]
    public async Task ResolvePoolCardsAsync_BatchMiss_IssuesExactlyOneLiveCallForAllMisses()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Phase 111.1 Probe Alpha", "Creature"),
            PoolCard("Phase 111.1 Probe Beta", "Creature"),
            PoolCard("Phase 111.1 Probe Gamma", "Creature"),
        ];
        int collectionCalls = 0;
        int searchCalls = 0;
        var cardResolver = new ScryfallCardResolver(
            new FakeScryfallRestClientFactory(new HttpClient { BaseAddress = new Uri("https://api.scryfall.com/") }),
            new FakeResiliencePipelineProvider(),
            collectionCardCache: new ScryfallCollectionCardCache(),
            executeCollectionAsyncOverride: (request, _) =>
            {
                collectionCalls++;
                return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
                {
                    StatusCode = HttpStatusCode.OK,
                    Data = new ScryfallCollectionResponse([], []),
                });
            },
            executeSearchAsyncOverride: (request, _) =>
            {
                searchCalls++;
                return Task.FromResult(new RestResponse<ScryfallSearchResponse>(request)
                {
                    StatusCode = HttpStatusCode.OK,
                    Data = new ScryfallSearchResponse([]),
                });
            });
        var builder = new CutLabAnalysisContextBuilder(cardResolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(cardResolver, new ScryfallCollectionCardCache()));

        await builder.ResolvePoolCardsAsync(workingList);

        Assert.Equal(1, collectionCalls);
        Assert.Equal(1, searchCalls);
    }

    /// <summary>
    /// SC-2: a transient HTTP 429 raised by the per-card fallback delegate during
    /// <c>failOpenOnLookupErrors: false</c> pool intake must NOT abort the resolution — the affected
    /// card is simply absent from the resolved set. RED today: throws.
    /// </summary>
    [Fact]
    public async Task ResolvePoolCardsAsync_FailClosed_RateLimitDuringFallback_DoesNotThrow()
    {
        IReadOnlyList<CutLabPoolCard> workingList = [PoolCard("Phase 111.1 Probe Delta", "Creature")];
        var resolver = new CountingResolver([])
        {
            FallbackException = new HttpRequestException("429", null, HttpStatusCode.TooManyRequests),
        };
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        IReadOnlyList<ScryfallCardData> result = (await builder.ResolvePoolCardsAsync(
            workingList,
            failOpenOnLookupErrors: false)).Cards;

        Assert.DoesNotContain(result, card => string.Equals(card.Name, "Phase 111.1 Probe Delta", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// SC-2 guard: a NON-429 failure during fallback dispatch must still fail closed. This must stay
    /// GREEN before and after the fix — it is the guard against over-widening the fail-open predicate.
    /// </summary>
    [Fact]
    public async Task ResolvePoolCardsAsync_FailClosed_NonRateLimitDuringFallback_StillThrows()
    {
        IReadOnlyList<CutLabPoolCard> workingList = [PoolCard("Phase 111.1 Probe Epsilon", "Creature")];
        var resolver = new CountingResolver([])
        {
            FallbackException = new HttpRequestException("503", null, HttpStatusCode.ServiceUnavailable),
        };
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            builder.ResolvePoolCardsAsync(workingList, failOpenOnLookupErrors: false));
    }

    /// <summary>
    /// SC-2: a 429 raised by the BATCH <c>cards/collection</c> call itself (surfaced as
    /// <c>ScryfallReferenceCollectionException</c>, which derives from <see cref="HttpRequestException"/>)
    /// must be treated identically to a 429 on the per-card fallback — fail-open, not fail-closed.
    /// RED today: throws.
    /// </summary>
    [Fact]
    public async Task ResolvePoolCardsAsync_FailClosed_BatchCollectionRateLimit_DoesNotThrow()
    {
        IReadOnlyList<CutLabPoolCard> workingList = [PoolCard("Phase 111.1 Probe Zeta", "Creature")];
        var resolver = new CountingResolver([]) { CollectionStatusCode = HttpStatusCode.TooManyRequests };
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        IReadOnlyList<ScryfallCardData> result = (await builder.ResolvePoolCardsAsync(
            workingList,
            failOpenOnLookupErrors: false)).Cards;

        Assert.DoesNotContain(result, card => string.Equals(card.Name, "Phase 111.1 Probe Zeta", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// B-1 (round-1 review): a transient failure must never be memoized as a permanent miss. A card
    /// left unattempted by a swallowed 429 on the first pass must be re-attempted (not silently
    /// short-circuited) by the next resolution of the same pool, and must appear once the upstream
    /// recovers. Uses a batch-collection 429 (rather than a fallback exception) to force a genuine
    /// collection miss on pass 1: the double's <see cref="CountingResolver.ExecuteCollectionAsync"/>
    /// always echoes its full <c>cards</c> list regardless of the request, so a card already present in
    /// that list would otherwise resolve via a direct collection hit on every pass and never reach
    /// the fallback delegate at all.
    /// </summary>
    [Fact]
    public async Task ResolvePoolCardsAsync_AfterSwallowedRateLimit_SecondResolveReattemptsTheCasualty()
    {
        ScryfallCard targetCard = Spell("Phase 111.1 Probe Eta", "Creature");
        IReadOnlyList<CutLabPoolCard> workingList = [PoolCard("Phase 111.1 Probe Eta", "Creature")];
        var resolver = new CountingResolver([targetCard]) { CollectionStatusCode = HttpStatusCode.TooManyRequests };
        var cache = new CutLabResolvedCardCache();
        var builder = new CutLabAnalysisContextBuilder(resolver, cache, new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        IReadOnlyList<ScryfallCardData> firstPass = (await builder.ResolvePoolCardsAsync(
            workingList,
            failOpenOnLookupErrors: false)).Cards;

        Assert.DoesNotContain(firstPass, card => string.Equals(card.Name, "Phase 111.1 Probe Eta", StringComparison.OrdinalIgnoreCase));

        resolver.CollectionStatusCode = HttpStatusCode.OK;
        int collectionCallsAfterFirstPass = resolver.ExecuteCollectionCalls;

        IReadOnlyList<ScryfallCardData> secondPass = (await builder.ResolvePoolCardsAsync(
            workingList,
            failOpenOnLookupErrors: false)).Cards;

        Assert.True(resolver.ExecuteCollectionCalls > collectionCallsAfterFirstPass);
        Assert.Contains(secondPass, card => string.Equals(card.Name, "Phase 111.1 Probe Eta", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ResolvePoolCardsAsync_FlavorName_DoesNotMarkSuccessfulResolutionUnattempted()
    {
        const string flavorName = "Dol Amroth";
        const string oracleName = "Minamo, School at Water's Edge";
        ScryfallCard card = Spell(oracleName, "Land");
        IReadOnlyList<CutLabPoolCard> pool = [PoolCard(flavorName, "Land")];
        var resolver = new CountingResolver([card]) { FallbackAlias = (flavorName, oracleName) };
        var logger = new FakeLogger<CutLabAnalysisContextBuilder>();
        var cache = new CutLabResolvedCardCache();
        var builder = new CutLabAnalysisContextBuilder(
            resolver,
            cache,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            logger: logger);

        CutLabPoolResolution result = await builder.ResolvePoolCardsAsync(pool);
        int fallbackCallsAfterFirstPass = resolver.SearchFallbackCalls;

        Assert.False(builder.HasUnattemptedCards(pool));
        Assert.Equal(oracleName, Assert.Single(result.Cards).Name);
        Assert.Equal(oracleName, Assert.Single(result.OracleNamesByRequest).Value);
        Assert.Equal(oracleName, result.OracleNamesByRequest[CutLabCardNames.Normalize(flavorName)]);

        // Why: a fresh builder must recover the pairing from the shared per-card cache.
        var cachedBuilder = new CutLabAnalysisContextBuilder(
            resolver,
            cache,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));
        CutLabPoolResolution cached = await cachedBuilder.ResolvePoolCardsAsync(pool);
        Assert.Equal(oracleName, Assert.Single(cached.Cards).Name);
        Assert.Equal(oracleName, cached.OracleNamesByRequest[CutLabCardNames.Normalize(flavorName)]);
        // Why: the cached pass must reuse the flavor-name mapping without another fallback call.
        Assert.Equal(fallbackCallsAfterFirstPass, resolver.SearchFallbackCalls);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Warning
            && entry.Message.Contains("unattempted after a transient failure", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TrySeedDerivedPool_RestoreWithWarmFullPoolCache_AvoidsAdditionalResolverCalls()
    {
        IReadOnlyList<CutLabPoolCard> fullPool =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Arcane Signet", "Artifact"),
            PoolCard("Counterspell", "Instant"),
        ];
        IReadOnlyList<CutLabPoolCard> beforeRestoreWorkingList =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Counterspell", "Instant"),
        ];
        var resolver = new CountingResolver(
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Arcane Signet", "Artifact", manaCost: "{2}", cmc: 2),
            Spell("Counterspell", "Instant", manaCost: "{U}{U}", cmc: 2),
        ]);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext fullPoolContext = await builder.BuildAsync(
            fullPool,
            "Focused",
            ["Focused Commander"]);
        bool seededBeforeRestore = builder.TrySeedDerivedPool(
            beforeRestoreWorkingList,
            fullPoolContext.ResolvedCards,
            out IReadOnlyList<ScryfallCardData>? beforeRestoreCards);
        CutLabAnalysisContext beforeRestoreContext = await builder.BuildAsync(
            beforeRestoreWorkingList,
            "Focused",
            ["Focused Commander"],
            preResolvedCards: beforeRestoreCards);
        bool seeded = builder.TrySeedDerivedPool(fullPool, fullPoolContext.ResolvedCards, out IReadOnlyList<ScryfallCardData>? restoredCards);
        CutLabAnalysisContext restoredContext = await builder.BuildAsync(
            fullPool,
            "Focused",
            ["Focused Commander"],
            preResolvedCards: restoredCards);

        Assert.True(seededBeforeRestore);
        Assert.True(seeded);
        Assert.NotNull(restoredCards);
        // Why: as in the pre-resolved pair above, this count is now held up by the shared
        // ScryfallCollectionCardCache rather than by the seeded cards being consumed -- mutation-proved
        // 2026-08-19. The consumption itself is guarded by the cold-cache sibling below.
        Assert.Equal(1, resolver.ExecuteCollectionCalls);
        Assert.Equal(0, resolver.ResolveSingleCalls);
        Assert.Equal(2, beforeRestoreContext.ResolvedCards.Count);
        Assert.Equal(3, restoredContext.ResolvedCards.Count);
    }

    [Fact]
    public async Task TrySeedDerivedPool_RestoreWithColdCollectionCache_AvoidsAdditionalResolverCalls()
    {
        // Why: the warm-cache sibling above cannot fail when the seeded cards go unconsumed, because the
        // shared collection cache answers the restore build's lookups. The restore arrives on a later
        // request and therefore a fresh AddScoped builder; a cold cache alongside it is the state in which
        // seeding is load-bearing, so this is the assertion that actually guards TrySeedDerivedPool reuse.
        IReadOnlyList<CutLabPoolCard> fullPool =
        [
            PoolCard("Focused Commander", "Legendary Creature — Human Wizard", isCommander: true),
            PoolCard("Arcane Signet", "Artifact"),
            PoolCard("Counterspell", "Instant"),
        ];
        var resolver = new CountingResolver(
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Arcane Signet", "Artifact", manaCost: "{2}", cmc: 2),
            Spell("Counterspell", "Instant", manaCost: "{U}{U}", cmc: 2),
        ]);
        var fullPoolBuilder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));
        var restoreBuilder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext fullPoolContext = await fullPoolBuilder.BuildAsync(
            fullPool,
            "Focused",
            ["Focused Commander"]);
        bool seeded = restoreBuilder.TrySeedDerivedPool(fullPool, fullPoolContext.ResolvedCards, out IReadOnlyList<ScryfallCardData>? restoredCards);
        CutLabAnalysisContext restoredContext = await restoreBuilder.BuildAsync(
            fullPool,
            "Focused",
            ["Focused Commander"],
            preResolvedCards: restoredCards);

        Assert.True(seeded);
        Assert.NotNull(restoredCards);
        Assert.Equal(1, resolver.ExecuteCollectionCalls);
        Assert.Equal(0, resolver.ResolveSingleCalls);
        Assert.Equal(3, restoredContext.ResolvedCards.Count);
    }

    [Fact]
    public async Task BuildAsync_CopiesTypeLineLockAndCommanderOntoAnalyzedCards()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Locked Card", "Artifact", isLocked: true),
            PoolCard("Commander Card", "Legendary Creature - Human", isCommander: true),
            PoolCard("Plain Card", "Enchantment"),
        ];
        var cardResolver = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(cardResolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(cardResolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Commander Card"],
            preResolvedCards:
            [
                CardData("Locked Card", "Artifact"),
                CardData("Commander Card", "Legendary Creature - Human"),
                CardData("Plain Card", "Enchantment"),
            ]);

        foreach (CutLabPoolCard source in workingList)
        {
            CutLabAnalyzedCard analyzed = Assert.Single(context.AnalyzedCards, card => card.Name == source.Name);
            Assert.Equal(source.TypeLine, analyzed.TypeLine);
            Assert.Equal(source.IsLocked, analyzed.IsLocked);
            Assert.Equal(source.IsCommander, analyzed.IsCommander);
        }
    }

    [Fact]
    public async Task BuildAsync_CommanderFlaggedOnPoolCardButNotInCommanderNames_IsStillMarkedCommander()
    {
        IReadOnlyList<CutLabPoolCard> workingList = [PoolCard("Flagged Commander", "Creature", isCommander: true)];
        var cardResolver = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(cardResolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(cardResolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            [],
            preResolvedCards: [CardData("Flagged Commander", "Creature")]);

        Assert.True(Assert.Single(context.AnalyzedCards).IsCommander);
    }

    [Fact]
    public async Task BuildAsync_CommanderNamedInCommanderNamesButNotFlagged_IsStillMarkedCommander()
    {
        IReadOnlyList<CutLabPoolCard> workingList = [PoolCard("Named Commander", "Creature")];
        var cardResolver = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(cardResolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(cardResolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Named Commander"],
            preResolvedCards: [CardData("Named Commander", "Creature")]);

        Assert.True(Assert.Single(context.AnalyzedCards).IsCommander);
    }

    [Fact]
    public async Task BuildAsync_UnresolvedCard_StillProducesAnAnalyzedCardWithCommanderStateApplied()
    {
        IReadOnlyList<CutLabPoolCard> workingList = [PoolCard("Unresolved Commander", "Artifact")];
        var cardResolver = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(cardResolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(cardResolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Unresolved Commander"],
            preResolvedCards: []);

        CutLabAnalyzedCard analyzed = Assert.Single(context.AnalyzedCards);
        Assert.Empty(context.ResolvedCards);
        Assert.Equal("Unresolved Commander", analyzed.Name);
        Assert.True(analyzed.IsCommander);
    }

    [Fact]
    public async Task BuildAsync_EmitsOneAnalyzedCardPerWorkingListEntry()
    {
        IReadOnlyList<CutLabPoolCard> workingList =
        [
            PoolCard("Locked Card", "Artifact", isLocked: true),
            PoolCard("Commander Card", "Creature", isCommander: true),
            PoolCard("Plain Card", "Enchantment"),
        ];
        var cardResolver = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(cardResolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(cardResolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync(
            workingList,
            "Focused",
            ["Commander Card"],
            preResolvedCards:
            [
                CardData("Locked Card", "Artifact"),
                CardData("Commander Card", "Creature"),
                CardData("Plain Card", "Enchantment"),
            ]);

        Assert.Equal(workingList.Count, context.AnalyzedCards.Count);
    }

    // Why (WR-07): every proven-equivalence unit test constructs CutLabSemanticProfile by hand, so
    // nothing exercised the real chain ScryfallCard -> ScryfallCardDataMapper.ToCardData ->
    // ScryfallCardData -> CutLabAnalysisContextBuilder.BuildAsync -> CutLabSemanticProfile. A future
    // regression that drops OracleId, Keywords, or ColorIdentity in the mapper would pass every
    // hand-built-profile test while silently breaking production. Also confirms OracleName is wired
    // from the resolved Scryfall card, not the pool entry's raw decklist string.
    [Fact]
    public async Task BuildAsync_ResolvedSingleFacedCard_CarriesSemanticProfileVerbatimThroughTheRealMappingChain()
    {
        IReadOnlyList<CutLabPoolCard> workingList = [PoolCard("Ramp Dork", "Creature — Elf Shaman")];
        ScryfallCard card = new(
            "Ramp Dork",
            "{1}{G}",
            "Creature — Elf Shaman",
            "When this creature enters, add {G}{G}.",
            "2",
            "2",
            ["Reach"],
            ["G"],
            null,
            null,
            null,
            OracleId: "oracle-ramp-dork",
            Layout: "normal",
            Cmc: 2);
        var resolver = new CountingResolver([card]);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync(workingList, "Focused", []);

        CutLabAnalyzedCard analyzed = Assert.Single(context.AnalyzedCards);
        Assert.NotNull(analyzed.SemanticProfile);
        Assert.Equal("oracle-ramp-dork", analyzed.SemanticProfile!.OracleId);
        Assert.Equal("{1}{G}", analyzed.SemanticProfile.ManaCost);
        Assert.Equal(["Reach"], analyzed.SemanticProfile.Keywords);
        Assert.Equal(["G"], analyzed.SemanticProfile.ColorIdentity);
        Assert.Equal("2", analyzed.SemanticProfile.Power);
        Assert.Equal("2", analyzed.SemanticProfile.Toughness);
        Assert.Equal("normal", analyzed.SemanticProfile.Layout);
        Assert.Equal("Ramp Dork", analyzed.SemanticProfile.OracleName);
    }

    // Why (WR-07): card.CardFaces is not { Count: > 0 } is D-03's only implementation of the
    // "multiple faces" lock and had zero coverage; it is redundant with the Layout != "normal" check
    // (covered by abstain-non-normal-layout-* fixture cases), so this pins that the redundancy is
    // deliberate defense-in-depth rather than accidental dead code that could be removed unnoticed.
    [Fact]
    public async Task BuildAsync_MultiFacedResolvedCard_LeavesSemanticProfileNull()
    {
        IReadOnlyList<CutLabPoolCard> workingList = [PoolCard("Fable Face", "Creature — Human // Land")];
        ScryfallCard card = new(
            "Fable Face",
            "{1}{G}",
            "Creature — Human // Land",
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            [
                new ScryfallCardFace("Fable Face", "{1}{G}", "Creature — Human", "Text.", "1", "1"),
                new ScryfallCardFace("Fable Back", null, "Land", "Text.", null, null),
            ],
            Layout: "transform",
            Cmc: 2);
        var resolver = new CountingResolver([card]);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync(workingList, "Focused", []);

        CutLabAnalyzedCard analyzed = Assert.Single(context.AnalyzedCards);
        Assert.Null(analyzed.SemanticProfile);
    }

    [Fact]
    public async Task BuildAsync_SoloCommanderWithProvider_PopulatesStapleCardNames()
    {
        var resolver = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()), commanderStapleProvider: new FixedCommanderStapleProvider(new HashSet<string>(["Esper Sentinel"], StringComparer.Ordinal)));

        CutLabAnalysisContext context = await builder.BuildAsync([PoolCard("Commander", "Creature")], "Focused", ["Commander"], preResolvedCards: [CardData("Commander", "Creature")]);

        Assert.Contains("Esper Sentinel", context.Classification.StapleCardNames);
    }

    [Fact]
    public async Task BuildAsync_NoProvider_UsesEmptyStapleCardNames()
    {
        var resolver = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        CutLabAnalysisContext context = await builder.BuildAsync([PoolCard("Commander", "Creature")], "Focused", ["Commander"], preResolvedCards: [CardData("Commander", "Creature")]);

        Assert.Empty(context.Classification.StapleCardNames);
    }

    [Fact]
    public async Task BuildAsync_TwoCommanders_UsesEmptyStapleCardNames()
    {
        var resolver = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(), new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()), commanderStapleProvider: new FixedCommanderStapleProvider(new HashSet<string>(["Esper Sentinel"], StringComparer.Ordinal)));

        CutLabAnalysisContext context = await builder.BuildAsync([PoolCard("Commander", "Creature")], "Focused", ["Commander", "Partner"], preResolvedCards: [CardData("Commander", "Creature")]);

        Assert.Empty(context.Classification.StapleCardNames);
    }

    [Fact]
    public async Task ResolvePoolCardsAsync_CanonicalFullHit_LogsExactlyOneHit()
    {
        var logger = new CapturingLogger<CutLabResolvedCardCache>();
        var cache = new CutLabResolvedCardCache(logger);
        IReadOnlyList<CutLabPoolCard> pool = [PoolCard("Arcane Signet", "Artifact")];
        IReadOnlyList<ScryfallCardData> cards = [new ScryfallCardData { Name = "Arcane Signet" }];
        cache.Set(CutLabResolvedCardCache.ComputePoolKey(pool), cards);
        logger.Entries.Clear();
        var resolver = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(resolver, cache,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));

        var result = (await builder.ResolvePoolCardsAsync(pool)).Cards;

        Assert.Same(cards, result);
        Assert.Equal(0, resolver.ExecuteCollectionCalls);
        Assert.Equal(0, resolver.ResolveSingleCalls);
        Assert.Equal(0, resolver.SearchFallbackCalls);
        Assert.Single(logger.Entries.ToArray(), entry =>
            entry.Any(value => value.Key == "Outcome" && Equals(value.Value, "hit")));
    }

    [Fact]
    public async Task ResolvePoolCardsAsync_FullHit_RefreshesExpiryWithoutCopying()
    {
        var clock = new RefreshClock();
        var memory = new Microsoft.Extensions.Caching.Memory.MemoryCache(
            new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions { Clock = clock, SizeLimit = 100000, TrackStatistics = true });
        var cache = new CutLabResolvedCardCache();
        var cacheField = typeof(CutLabResolvedCardCache).GetField("_cache", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        ((IDisposable)cacheField.GetValue(cache)!).Dispose();
        cacheField.SetValue(cache, memory);
        IReadOnlyList<CutLabPoolCard> pool = [PoolCard("Arcane Signet", "Artifact"), PoolCard("Typo", "Instant")];
        IReadOnlyList<ScryfallCardData> cards = [new ScryfallCardData { Name = "Arcane Signet" }];
        string key = CutLabResolvedCardCache.ComputePoolKey(pool);
        cache.Set(key, cards, ["Typo"]);
        var originalSize = memory.GetCurrentStatistics()!.CurrentEstimatedSize;
        Assert.True(cache.TryGetKnownMissingNames(key, out var missing));
        var resolver = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(resolver, cache,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));
        clock.UtcNow += TimeSpan.FromMinutes(29);

        var result = (await builder.ResolvePoolCardsAsync(pool)).Cards;

        Assert.Same(cards, result);
        Assert.True(cache.TryGet(key, out var refreshed));
        Assert.Same(cards, refreshed);
        Assert.True(cache.TryGetKnownMissingNames(key, out var refreshedMissing));
        Assert.Same(missing, refreshedMissing);
        Assert.Equal(originalSize, memory.GetCurrentStatistics()!.CurrentEstimatedSize);
        clock.UtcNow += TimeSpan.FromMinutes(2);
        Assert.True(cache.TryGet(key, out _));
        clock.UtcNow += TimeSpan.FromMinutes(28);
        Assert.False(cache.TryGet(key, out _));
        memory.Dispose();
    }

    [Fact]
    public async Task ResolvePoolCardsAsync_ReorderedFullHit_UsesWorkingOrderWithoutResolving()
    {
        IReadOnlyList<CutLabPoolCard> pool = [PoolCard("Island", "Basic Land — Island"), PoolCard("Sol Ring", "Artifact")];
        var solRing = new ScryfallCardData { Name = "Sol Ring", TypeLine = "Artifact" };
        var island = Assert.Single(CutLabAnalysisContextBuilder.AugmentResolvedCardsWithSyntheticBasics([pool[0]], []));
        var cache = new CutLabResolvedCardCache();
        cache.Set(CutLabResolvedCardCache.ComputePoolKey(pool), [solRing, island]);
        var resolver = new CountingResolver([]);
        var builder = new CutLabAnalysisContextBuilder(resolver, cache,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));
        var oldPathBuilder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));
        var expected = (await oldPathBuilder.ResolvePoolCardsAsync(pool, preResolvedCards: [solRing, island])).Cards;

        var actual = (await builder.ResolvePoolCardsAsync(pool)).Cards;

        Assert.Equal(new[] { "Island", "Sol Ring" }, actual.Select(card => card.Name));
        Assert.Equal(expected, actual);
        Assert.Equal(0, resolver.ExecuteCollectionCalls);
        Assert.Equal(0, resolver.ResolveSingleCalls);
        Assert.Equal(0, resolver.SearchFallbackCalls);
    }

    [Fact]
    public async Task ResolvePoolCardsAsync_PartialHit_ResolvesOnlyUnknownNames()
    {
        IReadOnlyList<CutLabPoolCard> pool = [PoolCard("Sol Ring", "Artifact"), PoolCard("Arcane Signet", "Artifact")];
        var solRing = new ScryfallCardData { Name = "Sol Ring", TypeLine = "Artifact" };
        var signet = Spell("Arcane Signet", "Artifact");
        var cache = new CutLabResolvedCardCache();
        cache.Set(CutLabResolvedCardCache.ComputePoolKey(pool), [solRing]);
        var resolver = new CountingResolver([]);
        var protocol = new RecordingCollectionProtocol([signet]);
        var builder = new CutLabAnalysisContextBuilder(resolver, cache,
            new ScryfallReferenceResolver(protocol, new ScryfallCollectionCardCache()));
        var oldPathResolver = new CountingResolver([]);
        var oldPathProtocol = new RecordingCollectionProtocol([signet]);
        var oldPathBuilder = new CutLabAnalysisContextBuilder(oldPathResolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(oldPathProtocol, new ScryfallCollectionCardCache()));
        var expected = (await oldPathBuilder.ResolvePoolCardsAsync(pool, preResolvedCards: [solRing])).Cards;

        var actual = (await builder.ResolvePoolCardsAsync(pool)).Cards;

        Assert.Equal(new[] { "Sol Ring", "Arcane Signet" }, actual.Select(card => card.Name));
        Assert.Equal(expected, actual);
        var request = Assert.Single(protocol.Requests);
        Assert.Equal("Arcane Signet", Assert.Single(request.Identifiers).Name);
        Assert.Equal(Assert.Single(oldPathProtocol.Requests).Identifiers, request.Identifiers);
        Assert.Equal(0, resolver.ExecuteCollectionCalls);
        Assert.Equal(oldPathResolver.ExecuteCollectionCalls, resolver.ExecuteCollectionCalls);
        Assert.Equal(0, resolver.ResolveSingleCalls);
        Assert.Equal(0, resolver.SearchFallbackCalls);
    }

    private sealed class RefreshClock : Microsoft.Extensions.Internal.ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    }

    private static CutLabPoolCard PoolCard(string name, string typeLine, int quantity = 1, bool isCommander = false, bool isLocked = false)
        => new()
        {
            Name = name,
            Quantity = quantity,
            TypeLine = typeLine,
            IsCommander = isCommander,
            IsLocked = isLocked,
        };

    private static ScryfallCard Spell(
        string name,
        string typeLine,
        string? manaCost = null,
        string? oracleText = null,
        double cmc = 0)
        => new(
            name,
            manaCost,
            typeLine,
            oracleText,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            Cmc: cmc);

    private static ScryfallCardData CardData(
        string name,
        string typeLine,
        string? manaCost = null,
        double cmc = 0)
        => new()
        {
            Name = name,
            TypeLine = typeLine,
            ManaCost = manaCost,
            Cmc = cmc,
        };

    /// <summary>
    /// UAT Finding 2 (2026-08-19): chunking the missing-name list BEFORE calling
    /// <c>ResolveBatchAsync</c> pinned the POST count at the OUTER chunk count, so the
    /// partition-before-chunking fix inside the resolver could never collapse POSTs across those
    /// chunks -- each outer chunk kept a cold member and each still POSTed. With 150 pool cards of
    /// which every other one is already warm, the cold remainder is exactly one 75-identifier chunk
    /// and must cost ONE POST.
    /// </summary>
    [Fact]
    public async Task BuildAsync_PartialWarmthAcrossChunkBoundaries_PostsOnceForTheColdRemainder()
    {
        const int poolSize = 150;
        List<string> allNames = Enumerable.Range(0, poolSize).Select(index => $"Pool Card {index:D3}").ToList();
        List<string> warmNames = allNames.Where((_, index) => index % 2 == 0).ToList();
        Assert.Equal(75, warmNames.Count);

        List<ScryfallCard> cards = allNames
            .Select(name => Spell(name, "Artifact", manaCost: "{2}", cmc: 2))
            .ToList();

        var sharedCardResolver = new CountingResolver(cards);
        var builder = new CutLabAnalysisContextBuilder(
            sharedCardResolver,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver, new ScryfallCollectionCardCache()),
            new LocalSpellbookService());

        // Warm exactly the even-indexed half: 75 identifiers, one chunk, one POST.
        await builder.BuildAsync(
            warmNames.Select((name, index) => PoolCard(name, "Artifact", isCommander: index == 0)).ToArray(),
            "Focused",
            [warmNames[0]]);
        Assert.Equal(1, sharedCardResolver.ExecuteCollectionCalls);

        // Same resolver, so the collection cache stays warm; a different pool key forces a re-resolve.
        // The 75 cold names interleave with the warm ones across BOTH 75-name chunk boundaries.
        await builder.BuildAsync(
            allNames.Select((name, index) => PoolCard(name, "Artifact", isCommander: index == 0)).ToArray(),
            "Focused",
            [allNames[0]]);

        Assert.Equal(2, sharedCardResolver.ExecuteCollectionCalls);
    }

    private sealed class FixedCommanderStapleProvider(IReadOnlySet<string> staples) : ICommanderStapleProvider
    {
        public void EnsureLoaded() { }

        public IReadOnlySet<string> GetStapleCardNames(IReadOnlyList<string> commanderNames)
            => commanderNames.Count == 1 ? staples : FrozenSet<string>.Empty;
    }

    private sealed class CountingResolver(IReadOnlyList<ScryfallCard> cards) : IScryfallCardResolver
    {
        public (string RequestName, string OracleName)? FallbackAlias { get; init; }

        public int ExecuteCollectionCalls { get; private set; }

        public int ResolveSingleCalls { get; private set; }

        public Dictionary<string, int> ResolveSingleCallsByName { get; } = new(StringComparer.OrdinalIgnoreCase);

        public int SearchFallbackCalls { get; private set; }

        public Dictionary<string, int> SearchFallbackCallsByName { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>When set, <see cref="SearchFallbackCardAsync"/> throws this instead of returning a match.</summary>
        public Exception? FallbackException { get; set; }

        /// <summary>When outside [200,300), <see cref="ExecuteCollectionAsync"/> returns this status with a null payload, simulating a batch-call failure (e.g. a 429 on cards/collection).</summary>
        public HttpStatusCode CollectionStatusCode { get; set; } = HttpStatusCode.OK;

        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted = null)
        {
            ExecuteCollectionCalls++;
            if ((int)CollectionStatusCode is < 200 or >= 300)
            {
                return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
                {
                    StatusCode = CollectionStatusCode,
                    Data = null,
                });
            }

            return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse(cards.ToList(), []),
            });
        }

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
        {
            SearchFallbackCalls++;
            SearchFallbackCallsByName[cardName] = SearchFallbackCallsByName.TryGetValue(cardName, out int count)
                ? count + 1
                : 1;
            if (FallbackException is not null)
            {
                throw FallbackException;
            }

            string name = FallbackAlias is { } alias && string.Equals(cardName, alias.RequestName, StringComparison.OrdinalIgnoreCase)
                ? alias.OracleName
                : cardName;
            return Task.FromResult(cards.FirstOrDefault(card => string.Equals(card.Name, name, StringComparison.OrdinalIgnoreCase)));
        }

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => SearchFallbackCardAsync(cardName, cancellationToken);

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken)
        {
            ResolveSingleCalls++;
            ResolveSingleCallsByName[cardName] = ResolveSingleCallsByName.TryGetValue(cardName, out int count)
                ? count + 1
                : 1;
            return SearchFallbackCardAsync(cardName, cancellationToken);
        }
    }

    private sealed class RecordingCollectionProtocol : IScryfallCollectionProtocol
    {
        private readonly IReadOnlyList<ScryfallCard> _cards;

        public RecordingCollectionProtocol(IReadOnlyList<ScryfallCard> cards)
        {
            _cards = cards;
        }

        public List<ScryfallCollectionProtocolRequest> Requests { get; } = [];

        public Task<ScryfallCollectionProtocolResponse> ResolveAsync(
            ScryfallCollectionProtocolRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new ScryfallCollectionProtocolResponse(HttpStatusCode.OK, _cards, [], HasPayload: true));
        }
    }

    private sealed class ThrowingResolver : IScryfallCardResolver
    {
        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted = null)
            => throw new Xunit.Sdk.XunitException("ExecuteCollectionAsync should not be called for synthetic basics.");

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => throw new Xunit.Sdk.XunitException("SearchFallbackCardAsync should not be called for synthetic basics.");

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => throw new Xunit.Sdk.XunitException("SearchPrintingFallbackCardAsync should not be called for synthetic basics.");

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken)
            => throw new Xunit.Sdk.XunitException("ResolveSingleAsync should not be called for synthetic basics.");
    }

    private sealed class LocalSpellbookService : ICommanderSpellbookService
    {
        public CommanderSpellbookResult? Result { get; set; } = new([], []);

        public Exception? Exception { get; set; }

        public Task<CommanderSpellbookResult?> FindCombosAsync(IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
            => Exception is null
                ? Task.FromResult(Result)
                : Task.FromException<CommanderSpellbookResult?>(Exception);
    }

    private sealed class ThrowingCategoryKnowledgeStore(Exception exception) : ICategoryKnowledgeStore
    {
        public List<CategoryLookupOptions> CategoryLookupOptionsReceived { get; } = [];
        public List<CategoryLookupOptions?> BoardRoleLookupOptions { get; } = [];

        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, int maxRows, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> GetCommanderDeckCountAsync(string commanderName, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ArchidektCacheRunResult> RunCacheSweepAsync(ILogger logger, int durationSeconds, CancellationToken cancellationToken = default, IProgress<int>? progress = null)
            => throw new NotSupportedException();

        public Task<ArchidektUpdateRunResult> RunUpdateSweepAsync(ILogger logger, int durationSeconds, CancellationToken cancellationToken = default, IProgress<int>? progress = null)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> GetCategoriesAsync(string cardName, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsAsync(string cardName, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CategoryLookupOptions options, CancellationToken cancellationToken = default)
        {
            CategoryLookupOptionsReceived.Add(options);
            return GetCategoriesForNamesAsync(cardNames, cancellationToken);
        }

        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CancellationToken cancellationToken = default)
            => Task.FromException<IReadOnlyDictionary<string, IReadOnlyList<string>>>(exception);

        public Task<UrlImportPersistResult> PersistUrlImportDeckAsync(string url, IReadOnlyList<DeckFlow.Core.Models.DeckEntry> entries, CancellationToken cancellationToken = default)
            => throw exception;

        public Task PersistObservedCategoriesAsync(string source, string cardName, IReadOnlyList<string> categories, int quantity = 1, string board = "mainboard", int deckCountIncrement = 0, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task MarkUrlDeckProcessedAsync(string deckId, string? commanderName, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task MarkUrlDeckProcessedAsync(string deckId, string? commanderName, DeckFlow.Core.Integration.ArchidektDeckMetadata? metadata, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<HarvestedCommanderRow>> GetFilteredProcessedCommandersAsync(int page, int pageSize, CommanderGridQuery query, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<HarvestedCommanderRow>>(Array.Empty<HarvestedCommanderRow>());
        public Task<IReadOnlyList<HarvestedCommanderRow>> GetAllFilteredProcessedCommandersAsync(CommanderGridQuery query, int maxRows, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<HarvestedCommanderRow>>(Array.Empty<HarvestedCommanderRow>());
        public Task<int> GetFilteredProcessedCommanderCountAsync(CommanderGridQuery query, CancellationToken cancellationToken = default) => Task.FromResult(0);

        public Task<int> GetTotalProcessedDeckCountAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> GetTotalProcessedDeckCountSinceAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> GetTotalObservationCountAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> GetUnprocessedCountAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<HarvestedCommanderRow>> GetPagedProcessedCommandersAsync(int page, int pageSize, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> GetDistinctProcessedCommanderCountAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<long?> GetDatabaseSizeBytesAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        /// <inheritdoc/>
        public Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetBoardRolesForNamesAsync(
            IReadOnlyCollection<string> cardNames, string board, CategoryLookupOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            BoardRoleLookupOptions.Add(options);
            return Task.FromException<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>>(exception);
        }

        public Task<CardDeckTotals> GetCardDeckTotalsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
