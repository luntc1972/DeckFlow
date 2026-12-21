using System.Net;
using DeckFlow.Core.Commander;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Core.Parsing;
using DeckFlow.Core.Reporting;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.Api;
using DeckFlow.Web.Models.CutLab;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Services.Harvest;
using DeckFlow.Web.Services.Scryfall;
using DeckFlow.Web.Tests.TestDoubles;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Tests for <see cref="CutLabPageService"/> covering orchestration, validation, and state round-trip behavior.</summary>
public sealed class CutLabPageServiceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void From_ConditionalEnablers_ControlsGroupAndOverrideOption(bool active)
    {
        CutLabProcessResult result = new() { ActiveTriggerFamilies = active ? ["lifegain"] : [] };

        CutLabViewModel model = CutLabViewModel.From(new CutLabRequest(), result);

        Assert.Equal(CutLabRoleKeys.Display.Where(key => active || key != "enablers"), model.RoleGroups.Select(group => group.RoleKey));
        Assert.Equal(active, model.RoleOverrideRoleOptions.Any(option => option.Key == "enablers"));
        Assert.Equal("Enablers", model.RoleLabelsByKey["enablers"]);
        if (active)
        {
            var group = Assert.Single(model.RoleGroups, group => group.RoleKey == "enablers");
            Assert.Empty(group.Members);
            Assert.True(group.IsLockable);
        }
    }

    [Fact]
    public async Task ProcessAsync_ImportedDeckName_ReachesViewModel()
    {
        var entries = new List<DeckEntry> { Entry("Atraxa, Praetors' Voice", "commander") };
        entries.AddRange(BuildBasicMainboard(start: 1, count: 120));
        var service = new CutLabPageService(new FakeLoader(entries, deckName: "My Deck"),
            new FakeResolver(BuildResolvedCards(entries)), new FakeBanListService([]));
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PublicUrl, DeckUrl = "https://archidekt.com/decks/123" };
        var model = CutLabViewModel.From(request, await service.ProcessAsync(request));
        Assert.Equal("My Deck", model.DeckName);
    }

    [Fact]
    public async Task AnalyzeAsync_OversizedPool_MatchesPageAdapterCountCommanderAndRoles()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var page = new CutLabPageService(new FakeLoader(entries), new FakeResolver(cards), new FakeBanListService([]));
        var typed = CutLabAnalysisComposition.Create(new FakeResolver(cards), new FakeBanListService([]));

        var pageResult = await page.ProcessAsync(new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        });
        var typedResult = await typed.AnalyzeAsync(entries, new CutLabAnalysisOptions());

        Assert.True(pageResult.HasResult);
        Assert.True(typedResult.Facts.HasResult);
        Assert.Equal(120, typedResult.Facts.CardCount);
        Assert.Equal(pageResult.CardCount, typedResult.Facts.CardCount);
        Assert.Equal(pageResult.BoardCounts.MainboardCount, typedResult.Facts.BoardCounts.MainboardCount);
        Assert.Equal("Atraxa, Praetors' Voice", typedResult.Facts.State!.Commander);
        Assert.Equal(pageResult.State!.Commander, typedResult.Facts.State.Commander);
        Assert.Equal(FlattenRoles(pageResult.RoleAssignmentsByCardName), FlattenRoles(typedResult.Facts.RoleAssignmentsByCardName));
        Assert.Equal(pageResult.Warnings, typedResult.Facts.Warnings);
    }

    [Fact]
    public async Task AnalyzeAsync_TypedEntries_NeedNoLoaderReturnNoPageSessionAndKeepInputOrder()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        string[] orderBefore = entries.Select(entry => $"{entry.Name}|{entry.Board}|{entry.Quantity}").ToArray();
        // No IDeckEntryLoader exists anywhere in this construction: the typed path cannot load sources.
        var typed = CutLabAnalysisComposition.Create(new FakeResolver(BuildResolvedCards(entries)), new FakeBanListService([]));

        var result = await typed.AnalyzeAsync(entries, new CutLabAnalysisOptions());

        Assert.True(result.Facts.HasResult);
        Assert.Null(typeof(CutLabAnalysisResult).GetProperty(nameof(CutLabProcessResult.SerializedStateJson)));
        Assert.Null(typeof(CutLabAnalysisResult).GetProperty(nameof(CutLabProcessResult.DeckName)));
        Assert.Equal(orderBefore, entries.Select(entry => $"{entry.Name}|{entry.Board}|{entry.Quantity}").ToArray());
        // A null prior state is a fresh December 2026 session, so the legacy-scale notice stays silent.
        Assert.DoesNotContain(CutLabPageService.LegacyBracketScaleNotice, result.Facts.Warnings);
    }

    [Fact]
    public void AnalysisFacts_CarryNoPageViewDictionaries()
    {
        // The portable facts must not know about page presentation; the Web adapter alone builds these.
        foreach (Type type in new[] { typeof(CutLabAnalysisFacts), typeof(CutLabAnalysisResult) })
        {
            Assert.Null(type.GetProperty(nameof(CutLabProcessResult.CardTextByCardName)));
            Assert.Null(type.GetProperty(nameof(CutLabProcessResult.ComboBadgeByCardName)));
        }
    }

    [Fact]
    public async Task ProcessAsync_ComboMembership_ProjectsCompleteAndNeedsPartnerBadges()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        const string completePiece = "Card 001";
        const string nearPiece = "Card 002";
        var membership = new Dictionary<string, CutLabCardComboMembership>(CutLabCardNames.Comparer)
        {
            [CutLabCardNames.Normalize(completePiece)] = new(
                [new SpellbookCombo([completePiece, "Card 003"], ["Win the game"], "Complete line.")],
                []),
            [CutLabCardNames.Normalize(nearPiece)] = new(
                [],
                [new SpellbookAlmostCombo("Missing Piece", [nearPiece], ["Draw cards"], "Near line.")]),
        };
        var contextBuilder = new FakeAnalysisContextBuilder((workingList, _, commanders) =>
        {
            CutLabAnalysisContext context = BuildAnalysisContext(workingList, commanders, comboDataAvailable: true);
            return context with { Classification = context.Classification with { CardComboMembership = membership } };
        });
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(cards),
            new FakeBanListService([]), analysisContextBuilder: contextBuilder);

        var result = await service.ProcessAsync(new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        });

        Assert.True(result.HasResult);
        Assert.Equal(2, result.ComboBadgeByCardName.Count);
        var complete = result.ComboBadgeByCardName[CutLabCardNames.Normalize(completePiece)];
        Assert.Equal(ComboBadgeState.CompletePiece, complete.BadgeState);
        Assert.Equal("Win the game", complete.Context);
        var near = result.ComboBadgeByCardName[CutLabCardNames.Normalize(nearPiece)];
        Assert.Equal(ComboBadgeState.NeedsPartner, near.BadgeState);
        Assert.Equal("Combo option: add Missing Piece", near.Context);
        Assert.False(result.ComboBadgeByCardName.ContainsKey(completePiece));
    }

    [Fact]
    public async Task AnalyzeAsync_NoEntries_ReturnsEmptyAnalyzedBoardError()
    {
        var typed = CutLabAnalysisComposition.Create(new FakeResolver([]), new FakeBanListService([]));

        var result = await typed.AnalyzeAsync([], new CutLabAnalysisOptions());

        Assert.False(result.Facts.HasResult);
        Assert.Equal("No mainboard or commander cards were found in that deck.", result.Facts.ErrorMessage);
    }

    [Fact]
    public async Task AnalyzeAsync_CancelledToken_ThrowsBeforeAnalysis()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var typed = CutLabAnalysisComposition.Create(new FakeResolver(BuildResolvedCards(entries)), new FakeBanListService([]));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => typed.AnalyzeAsync(entries, new CutLabAnalysisOptions(), cancelled.Token));
    }

    private static string[] FlattenRoles(IReadOnlyDictionary<string, IReadOnlyList<string>> roles) =>
        roles.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => $"{pair.Key}:{string.Join(',', pair.Value.Order(StringComparer.Ordinal))}")
            .ToArray();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProcessAsync_FallbackBuilderDisplaysOtawaraAsTargetedInteractionOnlyWhenSimFinalRolesIsOn(
        bool flagEnabled)
    {
        const string name = "Otawara, Soaring City";
        var entries = BuildPoolEntries(nonCommanderCount: 119, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        entries.Add(Entry(name, "mainboard"));
        cards.Add(Spell(name, "Legendary Land", oracleText:
            "Channel — {3}{U}, Discard Otawara, Soaring City: Return target artifact, creature, enchantment, or planeswalker to its owner’s hand. This ability costs {1} less to activate for each legendary creature you control.") with
        { Keywords = ["Channel"] });
        var flags = new FakeFeatureFlagCache(new Dictionary<string, bool>
        {
            [CutLabSimPlanRoleMapper.SimFinalRolesFlagKey] = flagEnabled,
        });
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(cards),
            new FakeBanListService([]), simMode: new CutLabSimMode(flags));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var model = CutLabViewModel.From(request, await service.ProcessAsync(request));

        Assert.Contains(model.Pool, card => card.Name == name);
        Assert.Equal(flagEnabled, model.RoleGroups.Any(group => group.RoleKey == "interaction-targeted"
            && group.Members.Any(member => member.Name == name)));
    }

    [Fact]
    public async Task ProcessAsync_RoleOverride_ForwardsToSimulation()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var priorState = new CutLabState
        {
            Pool = [new CutLabPoolCard { Name = "Card 001" }],
            RoleOverrides = [new CutLabRoleOverride { Name = "Card 001", Added = ["ramp"], Removed = ["draw"] }],
        };
        var simulation = new FakeSimulationService();
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            simulationService: simulation,
            analysisContextBuilder: new FakeAnalysisContextBuilder((workingList, _, commanderNames) => BuildAnalysisContext(workingList, commanderNames)));

        var result = await service.ProcessAsync(new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        });

        Assert.NotNull(simulation.RoleOverrides);
        Assert.Same(result.State!.RoleOverrides, simulation.RoleOverrides);
    }

    [Fact]
    public async Task ProcessAsync_HappyPath_ReturnsCountLegalityIntentAndLockedCommander()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            PrimaryPlan = "Counters",
            SecondaryPlan = "Blink",
            Bracket = 3,
            PlayExperience = "Resilient midrange",
        };

        var result = await service.ProcessAsync(request);
        var viewModel = CutLabViewModel.From(request, result);

        Assert.Null(result.ErrorMessage);
        Assert.True(result.HasResult);
        Assert.Equal(120, result.CardCount);
        Assert.True(result.IsLegal);
        Assert.Empty(result.BannedCardsPresent);
        Assert.Equal("Counters", result.State!.Intent.PrimaryPlan);
        Assert.Equal("Blink", result.State.Intent.SecondaryPlan);
        Assert.Equal(3, result.State.Intent.Bracket);
        Assert.Equal("Resilient midrange", result.State.Intent.PlayExperience);
        Assert.True(Assert.Single(result.State.Pool, card => card.IsCommander).IsLocked);
        Assert.False(result.CommanderSelectionRequired);
        Assert.NotNull(result.SerializedStateJson);
        Assert.Equal(DeckPageTab.CutLab, viewModel.ActiveTab);
        Assert.Equal(120, viewModel.CardCount);
        Assert.Equal(1, Assert.Single(viewModel.Pool, card => card.IsLocked).Quantity);
    }

    [Fact]
    public async Task ProcessAsync_UnknownPlanStrategySlug_IsDiscardedFromPlanProfile()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            PlanStrategies = ["combo", "not-a-real-strategy"],
        };

        var result = await service.ProcessAsync(request);

        Assert.NotNull(result.State?.Intent.PlanProfile);
        Assert.Contains("combo", result.State!.Intent.PlanProfile!.GenericStrategies);
        Assert.DoesNotContain("not-a-real-strategy", result.State.Intent.PlanProfile!.GenericStrategies);
    }

    [Fact]
    public async Task ProcessAsync_FirstPresentation_PreChecksTopThemesAboveFivePercentShare()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var themeService = new FakeEdhrecCommanderThemeService
        {
            ThemesResult = new EdhrecThemeResult(
                [
                    new CutLabCommanderTheme { Slug = "superfriends", DisplayName = "Superfriends", DeckCount = 500 },
                    new CutLabCommanderTheme { Slug = "counters", DisplayName = "Counters", DeckCount = 300 },
                    new CutLabCommanderTheme { Slug = "lifegain", DisplayName = "Lifegain", DeckCount = 150 },
                    new CutLabCommanderTheme { Slug = "control", DisplayName = "Control", DeckCount = 50 },
                ],
                false),
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            themeService: themeService);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        IReadOnlyList<string> checkedSlugs = result.State!.Intent.PlanProfile!.CommanderThemes
            .Select(theme => theme.Slug)
            .ToArray();
        Assert.Equal(["superfriends", "counters", "lifegain"], checkedSlugs);
    }

    [Fact]
    public async Task ProcessAsync_AlreadyPresentedEmptyProfile_DoesNotReCheckDefaultThemes()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var themeService = new FakeEdhrecCommanderThemeService
        {
            ThemesResult = new EdhrecThemeResult(
                [
                    new CutLabCommanderTheme { Slug = "superfriends", DisplayName = "Superfriends", DeckCount = 500 },
                ],
                false),
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            themeService: themeService);
        var priorState = new CutLabState
        {
            Intent = new CutLabIntent { PlanProfile = new CutLabPlanProfile() },
        };
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        };

        var result = await service.ProcessAsync(request);

        Assert.NotNull(result.State?.Intent.PlanProfile);
        Assert.Empty(result.State!.Intent.PlanProfile!.CommanderThemes);
    }

    [Fact]
    public async Task ProcessAsync_ThemeServiceUnavailable_PreservesPriorCheckedThemes()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var themeService = new FakeEdhrecCommanderThemeService { ThemesResult = new EdhrecThemeResult([], true) };
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(BuildResolvedCards(entries)), new FakeBanListService([]), themeService: themeService);
        var priorState = new CutLabState { Intent = new CutLabIntent { PlanProfile = new CutLabPlanProfile { CommanderThemes = [new CutLabCommanderTheme { Slug = "voltron" }, new CutLabCommanderTheme { Slug = "stax" }] } } };
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool", CutLabStateJson = CutLabStateSerializer.Serialize(priorState) };

        var result = await service.ProcessAsync(request);

        CutLabPlanProfile profile = result.State!.Intent.PlanProfile!;
        Assert.Equal(["stax", "voltron"], profile.CommanderThemes.Select(theme => theme.Slug).OrderBy(slug => slug));
        Assert.True(profile.CommanderThemesUnavailable);

        CutLabState roundTrippedState = CutLabStateSerializer.Deserialize(CutLabStateSerializer.Serialize(result.State));
        Assert.Equal(["stax", "voltron"], roundTrippedState.Intent.PlanProfile!.CommanderThemes.Select(theme => theme.Slug).OrderBy(slug => slug));
    }

    [Fact]
    public async Task ProcessAsync_CardTextByCardName_UsesDisplayNameKeyAndResolvedFields()
    {
        const string commanderName = "Atraxa, Praetors' Voice";
        var entries = new List<DeckEntry> { Entry(commanderName, "commander") };
        entries.AddRange(BuildBasicMainboard(start: 1, count: 120));
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => string.Equals(card.Name, commanderName, StringComparison.OrdinalIgnoreCase));
        cards.Add(Spell(
            commanderName,
            "Legendary Creature — Phyrexian Angel Horror",
            set: "one",
            collectorNumber: "196",
            manaCost: "{G}{W}{U}{B}",
            oracleText: "Flying, vigilance, deathtouch, lifelink",
            power: "4",
            toughness: "4",
            cmc: 4));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);
        var viewModel = CutLabViewModel.From(request, result);

        Assert.True(result.CardTextByCardName.TryGetValue(commanderName, out CutLabCardTextView? cardText));
        Assert.NotNull(cardText);
        Assert.Equal("Legendary Creature — Phyrexian Angel Horror", cardText.TypeLine);
        Assert.Equal("{G}{W}{U}{B}", cardText.ManaCost);
        Assert.Equal("one", cardText.SetCode);
        Assert.Equal("196", cardText.CollectorNumber);
        Assert.Equal("Flying, vigilance, deathtouch, lifelink", cardText.OracleText);
        Assert.Equal("4", cardText.Power);
        Assert.Equal("4", cardText.Toughness);
        Assert.True(viewModel.CardTextByCardName.TryGetValue(commanderName, out CutLabCardTextView? viewModelEntry));
        Assert.Equal(cardText, viewModelEntry);
    }

    [Fact]
    public async Task ProcessAsync_CardTextByCardName_OmitsPowerAndToughnessForNonCreatureCards()
    {
        const string commanderName = "Atraxa, Praetors' Voice";
        const string spellName = "Counterspell";
        var entries = new List<DeckEntry> { Entry(commanderName, "commander"), Entry(spellName, "mainboard") };
        entries.AddRange(BuildBasicMainboard(start: 1, count: 119));
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => string.Equals(card.Name, spellName, StringComparison.OrdinalIgnoreCase));
        cards.Add(Spell(
            spellName,
            "Instant",
            set: "7ed",
            collectorNumber: "67",
            manaCost: "{U}{U}",
            oracleText: "Counter target spell.",
            cmc: 2));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.CardTextByCardName.TryGetValue(spellName, out CutLabCardTextView? cardText));
        Assert.NotNull(cardText);
        Assert.Null(cardText.Power);
        Assert.Null(cardText.Toughness);
    }

    [Fact]
    public async Task ProcessAsync_CardTextByCardName_CarriesCmcAndCastPercentWhenPresentAndLeavesLandsNull()
    {
        const string commanderName = "Atraxa, Praetors' Voice";
        const string spellName = "Counterspell";
        const string landName = "Command Tower";
        var entries = new List<DeckEntry>
        {
            Entry(commanderName, "commander"),
            Entry(spellName, "mainboard"),
            Entry(landName, "mainboard"),
        };
        entries.AddRange(BuildBasicMainboard(start: 1, count: 118));
        var cards = BuildResolvedCards(entries);
        var simulation = new FakeSimulationService
        {
            SnapshotResultFactory = (_, _, _, _) => new CutLabSimulationResult
            {
                Snapshot = BuildSevenMetricSnapshot(10),
                CastabilityByCardName = new Dictionary<string, CutLabSimulationCardView>(StringComparer.OrdinalIgnoreCase)
                {
                    [spellName] = new CutLabSimulationCardView
                    {
                        Cmc = 2,
                        CastPercent = 82,
                    },
                },
            },
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            simulationService: simulation);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.CardTextByCardName.TryGetValue(spellName, out CutLabCardTextView? spellText));
        Assert.NotNull(spellText);
        Assert.Equal(2, spellText.Cmc);
        Assert.Equal(82, spellText.CastPercent);

        Assert.True(result.CardTextByCardName.TryGetValue(landName, out CutLabCardTextView? landText));
        Assert.NotNull(landText);
        Assert.Null(landText.Cmc);
        Assert.Null(landText.CastPercent);
    }

    [Fact]
    public async Task ProcessAsync_CardTextByCardName_UsesFaceOracleTextWhenTopLevelOracleTextIsBlank()
    {
        const string commanderName = "Atraxa, Praetors' Voice";
        const string dfcName = "Invasion of Arcavios // Invocation of the Founders";
        var entries = new List<DeckEntry> { Entry(commanderName, "commander"), Entry(dfcName, "mainboard") };
        entries.AddRange(BuildBasicMainboard(start: 1, count: 119));
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => string.Equals(card.Name, dfcName, StringComparison.OrdinalIgnoreCase));
        cards.Add(new ScryfallCard(
            dfcName,
            "{3}{U}{U}",
            "Battle — Siege // Enchantment",
            null,
            null,
            null,
            null,
            null,
            "mom",
            null,
            "61",
            [
                new ScryfallCardFace(
                    "Invasion of Arcavios",
                    "{3}{U}{U}",
                    "Battle — Siege",
                    "When Invasion of Arcavios enters, search your library, graveyard, and/or outside the game for an instant or sorcery card you own, reveal it, and put it into your hand. If you search your library this way, shuffle.",
                    null,
                    null),
                new ScryfallCardFace(
                    "Invocation of the Founders",
                    null,
                    "Enchantment",
                    "Whenever you cast an instant or sorcery spell from your hand, you may copy that spell. You may choose new targets for the copy.",
                    null,
                    null),
            ],
            Cmc: 5));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.CardTextByCardName.TryGetValue(dfcName, out CutLabCardTextView? cardText));
        Assert.NotNull(cardText);
        Assert.False(string.IsNullOrWhiteSpace(cardText.OracleText));
        Assert.Contains("When Invasion of Arcavios enters", cardText.OracleText, StringComparison.Ordinal);
        Assert.Contains("Whenever you cast an instant or sorcery spell from your hand", cardText.OracleText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessAsync_CardTextByCardName_PreservesTopLevelOracleTextForSingleFacedCards()
    {
        const string commanderName = "Atraxa, Praetors' Voice";
        const string singleFacedName = "Esper Sentinel";
        var entries = new List<DeckEntry> { Entry(commanderName, "commander"), Entry(singleFacedName, "mainboard") };
        entries.AddRange(BuildBasicMainboard(start: 1, count: 119));
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => string.Equals(card.Name, singleFacedName, StringComparison.OrdinalIgnoreCase));
        cards.Add(Spell(
            singleFacedName,
            "Artifact Creature — Human Soldier",
            set: "mh2",
            collectorNumber: "12",
            manaCost: "{W}",
            oracleText: "Whenever an opponent casts their first noncreature spell each turn, draw a card unless that player pays {X}, where X is Esper Sentinel's power.",
            power: "1",
            cmc: 1));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.CardTextByCardName.TryGetValue(singleFacedName, out CutLabCardTextView? cardText));
        Assert.NotNull(cardText);
        Assert.Equal(
            "Whenever an opponent casts their first noncreature spell each turn, draw a card unless that player pays {X}, where X is Esper Sentinel's power.",
            cardText.OracleText);
    }

    [Fact]
    public async Task ProcessAsync_CardTextByCardName_UsesFrontFacePowerAndToughnessFallbackWhenParentAndOracleAreBlank()
    {
        const string commanderName = "Atraxa, Praetors' Voice";
        const string dfcName = "Delver of Secrets // Insectile Aberration";
        var entries = new List<DeckEntry> { Entry(commanderName, "commander"), Entry(dfcName, "mainboard") };
        entries.AddRange(BuildBasicMainboard(start: 1, count: 119));
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => string.Equals(card.Name, dfcName, StringComparison.OrdinalIgnoreCase));
        cards.Add(new ScryfallCard(
            dfcName,
            "{U}",
            "Creature — Human Wizard // Creature — Human Insect",
            null,
            null,
            null,
            null,
            null,
            "isd",
            null,
            "51",
            [
                new ScryfallCardFace(
                    "Delver of Secrets",
                    "{U}",
                    "Creature — Human Wizard",
                    "At the beginning of your upkeep, look at the top card of your library.",
                    "1",
                    "1"),
                new ScryfallCardFace(
                    "Insectile Aberration",
                    null,
                    "Creature — Human Insect",
                    "Flying",
                    "3",
                    "2"),
            ],
            Cmc: 1));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.CardTextByCardName.TryGetValue(dfcName, out CutLabCardTextView? cardText));
        Assert.NotNull(cardText);
        Assert.Equal("1", cardText.Power);
        Assert.Equal("1", cardText.Toughness);
    }

    [Fact]
    public async Task ProcessAsync_CardTextByCardName_OmitsUnresolvedCards()
    {
        const string unresolvedCardName = "Unresolved, Punctuated Card";
        var entries = BuildPoolEntries(nonCommanderCount: 119, commanderName: "Atraxa, Praetors' Voice");
        entries.Add(Entry(unresolvedCardName, "mainboard"));
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => string.Equals(card.Name, unresolvedCardName, StringComparison.OrdinalIgnoreCase));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.False(result.CardTextByCardName.TryGetValue(unresolvedCardName, out _));
    }

    /// <summary>
    /// SC-3, W-1 (round-1 review): a per-card fallback 429 during pool resolution must never reach
    /// <see cref="CutLabProcessResult.ErrorMessage"/> -- the fixture is 101 non-commander cards
    /// (inside <see cref="CutLabPoolValidator"/>'s supported range) so validation cannot manufacture
    /// a false failure (round-1 review B-2). Also locks W-1: the degraded import still surfaces a
    /// user-visible warning naming the affected cards.
    /// </summary>
    /// <remarks>
    /// The 101 non-commander cards plus the commander (102 pool names) resolve as a 75-name group
    /// and a 27-name group (<c>ScryfallReferenceResolver</c>'s internal batch size). A single
    /// throwing fallback call still aborts <c>ResolveBatchAsync</c> before it returns ANY resolution
    /// for that call, so the missing card is deliberately placed in the LAST (27-card) group: the
    /// first (75-card) group resolves cleanly before the swallow, proving the failure did not blank
    /// out the whole import.
    ///
    /// The casualty is ONE card, not the whole 27-card group (changed by the UAT finding-2 fix,
    /// 2026-08-19). The aborted call had already cached the 26 cards its collection POST returned,
    /// so when the pool is re-resolved <c>PlanBatchResolveGroups</c> puts those 26 in their own warm
    /// group, which resolves with no POST and cannot be aborted by the cold casualty's fallback.
    /// Before the fix, warm and cold shared one call and a single 429 threw away 26 cards that were
    /// already sitting in the cache.
    /// </remarks>
    [Fact]
    public async Task ProcessAsync_ScryfallRateLimitsDuringFallback_ImportSucceedsWithoutBanner()
    {
        const string missingCardName = "Card 090";
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => string.Equals(card.Name, missingCardName, StringComparison.OrdinalIgnoreCase));
        var resolver = new FakeResolver(cards)
        {
            FallbackException = new HttpRequestException(
                $"Scryfall fallback lookup failed while resolving {missingCardName} with HTTP 429.",
                null,
                HttpStatusCode.TooManyRequests),
        };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" };

        var result = await service.ProcessAsync(request);

        Assert.True(string.IsNullOrEmpty(result.ErrorMessage));
        Assert.True(result.HasResult);
        Assert.False(result.CardTextByCardName.TryGetValue(missingCardName, out _));
        Assert.True(result.CardTextByCardName.TryGetValue("Card 001", out _));
        // Only the genuine casualty is lost: the 26 cards its group's POST had already cached come
        // back from the warm group, so they must NOT appear in the warning (see remarks).
        Assert.True(result.CardTextByCardName.TryGetValue("Card 075", out _));
        Assert.Equal(101, result.CardTextByCardName.Count);
        Assert.Contains(result.Warnings, warning =>
            warning.Contains("could not be looked up", StringComparison.Ordinal)
            && warning.Contains(missingCardName, StringComparison.Ordinal));
    }

    /// <summary>
    /// SC-3 (round-1 review B-3): a batch <c>cards/collection</c> 429 is a DISTINCT code path from
    /// the per-card fallback 429 above and must ALSO never reach
    /// <see cref="CutLabProcessResult.ErrorMessage"/>.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_ScryfallRateLimitsOnBatchCollection_ImportSucceedsWithoutBanner()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var resolver = new FakeResolver(cards) { CollectionStatusCode = HttpStatusCode.TooManyRequests };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" };

        var result = await service.ProcessAsync(request);

        Assert.True(string.IsNullOrEmpty(result.ErrorMessage));
        Assert.True(result.HasResult);
    }

    /// <summary>
    /// Inverse lock (round-1 review B-3): a genuine 503 during per-card fallback must still reach
    /// <see cref="CutLabProcessResult.ErrorMessage"/> with the FALLBACK path's exact wording,
    /// proving the SC-2 429-only fail-open did not blanket-suppress upstream errors.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_ScryfallServerErrorDuringFallback_StillRendersBanner()
    {
        const string missingCardName = "Card 050";
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => string.Equals(card.Name, missingCardName, StringComparison.OrdinalIgnoreCase));
        var resolver = new FakeResolver(cards)
        {
            FallbackException = new HttpRequestException(
                $"Scryfall fallback lookup failed while resolving {missingCardName} with HTTP 503.",
                null,
                HttpStatusCode.ServiceUnavailable),
        };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" };

        var result = await service.ProcessAsync(request);

        Assert.Equal("Scryfall returned HTTP 503. Try again shortly.", result.ErrorMessage);
    }

    /// <summary>
    /// Inverse lock (round-1 review B-3): a genuine 503 on the batch <c>cards/collection</c> call
    /// must still reach <see cref="CutLabProcessResult.ErrorMessage"/> with the BATCH path's
    /// DIFFERENT exact wording -- not the fallback path's.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_ScryfallServerErrorOnBatchCollection_StillRendersBanner()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var resolver = new FakeResolver(cards) { CollectionStatusCode = HttpStatusCode.ServiceUnavailable };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" };

        var result = await service.ProcessAsync(request);

        Assert.Equal(
            "Scryfall card reference lookup failed while building the analysis packet with HTTP 503. Try again shortly.",
            result.ErrorMessage);
    }

    /// <summary>
    /// B-1, end to end (round-1 review): a swallowed 429 casualty must never be memoized as a
    /// permanent Scryfall miss. A second <c>ProcessAsync</c> of the SAME pool on the SAME service
    /// instance must re-attempt it, not replay a degraded cached pool for 30 minutes.
    /// </summary>
    /// <remarks>
    /// The missing card is placed in the LAST (27-card) Scryfall batch group -- see the remarks on
    /// <see cref="ProcessAsync_ScryfallRateLimitsDuringFallback_ImportSucceedsWithoutBanner"/> for
    /// what a throwing fallback call does and does not discard.
    /// </remarks>
    [Fact]
    public async Task ProcessAsync_SecondImportAfterSwallowedRateLimit_ReattemptsTheCasualty()
    {
        const string missingCardName = "Card 090";
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var fullCards = BuildResolvedCards(entries);
        var cardsMissingOne = fullCards
            .Where(card => !string.Equals(card.Name, missingCardName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var resolver = new FakeResolver(cardsMissingOne)
        {
            FallbackException = new HttpRequestException(
                $"Scryfall fallback lookup failed while resolving {missingCardName} with HTTP 429.",
                null,
                HttpStatusCode.TooManyRequests),
        };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" };

        var firstResult = await service.ProcessAsync(request);

        Assert.True(string.IsNullOrEmpty(firstResult.ErrorMessage));
        Assert.False(firstResult.CardTextByCardName.TryGetValue(missingCardName, out _));

        resolver.FallbackException = null;
        resolver.Cards = fullCards;

        var secondResult = await service.ProcessAsync(request);

        Assert.True(secondResult.CardTextByCardName.TryGetValue(missingCardName, out CutLabCardTextView? cardText));
        Assert.NotNull(cardText);
    }

    /// <summary>
    /// GAP-1 (blind verification of wave 1): locks
    /// <c>CutLabAnalysisContextBuilder.PrimeResolvedCardsCache</c>'s <c>_unattemptedNamesByPoolKey</c>
    /// subtraction. Without it, <c>ProcessAsync</c>'s <c>unresolvedEntryNames</c> (every card left
    /// unresolved by the swallowed batch 429, with nothing else to distinguish "never attempted"
    /// from "confirmed missing") would be written to the resolved-card cache's known-missing set
    /// UNCHANGED -- permanently poisoning every card in the pool as a Scryfall miss for the cache's
    /// lifetime, even once Scryfall recovers. This is mutation-tested: temporarily deleting the
    /// subtraction (restoring the code before commit) makes this test RED; restoring it makes this
    /// test GREEN. Both observations are recorded verbatim in 111.1-02-SUMMARY.md.
    /// </summary>
    /// <remarks>
    /// Deliberately uses the BATCH-level 429 knob (<c>CollectionStatusCode</c>), not the per-card
    /// fallback knob used by the tests above: a batch 429 swallows the WHOLE pool (all 102 names,
    /// including the commander) in one predictable shot, which keeps this test's mutation evidence
    /// simple to reason about -- no partial per-chunk cascade to account for.
    /// </remarks>
    [Fact]
    public async Task ProcessAsync_SecondImportAfterSwallowedRateLimit_DoesNotPoisonKnownMissingCache()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var resolver = new FakeResolver(cards) { CollectionStatusCode = HttpStatusCode.TooManyRequests };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" };

        var firstResult = await service.ProcessAsync(request);

        Assert.True(string.IsNullOrEmpty(firstResult.ErrorMessage));
        Assert.False(firstResult.CardTextByCardName.TryGetValue("Atraxa, Praetors' Voice", out _));

        resolver.CollectionStatusCode = HttpStatusCode.OK;

        var secondResult = await service.ProcessAsync(request);

        Assert.True(secondResult.CardTextByCardName.TryGetValue("Atraxa, Praetors' Voice", out _));
        Assert.True(secondResult.CardTextByCardName.TryGetValue("Card 001", out _));
    }

    /// <summary>
    /// GAP-2 (blind verification of wave 1): <c>BuildUnresolvedCardsWarning</c>'s full contract on
    /// the degraded path -- names at most 5 unresolved cards with an "and N more" overflow for the
    /// remainder, and rides a SUCCESS result (<c>HasResult=true</c>, no <c>ErrorMessage</c>) rather
    /// than an error result. Seven cards are genuinely absent from the resolver's card list (a plain
    /// "not found", not a swallowed exception) so the batch resolves normally with no per-chunk
    /// cascade to account for.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_DegradedImportWarning_NamesUpToFiveCardsWithOverflowOnSuccessResult()
    {
        string[] missingCardNames =
        [
            "Card 010", "Card 011", "Card 012", "Card 013", "Card 014", "Card 015", "Card 016",
        ];
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => missingCardNames.Contains(card.Name, StringComparer.OrdinalIgnoreCase));
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(cards), new FakeBanListService([]));
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" };

        var result = await service.ProcessAsync(request);

        Assert.Null(result.ErrorMessage);
        Assert.True(result.HasResult);
        Assert.Contains(result.Warnings, warning =>
            warning.StartsWith("7 cards could not be looked up (", StringComparison.Ordinal)
            && warning.Contains("Card 010", StringComparison.Ordinal)
            && warning.Contains("Card 014", StringComparison.Ordinal)
            && warning.Contains("and 2 more", StringComparison.Ordinal)
            && !warning.Contains("Card 015", StringComparison.Ordinal)
            && !warning.Contains("Card 016", StringComparison.Ordinal));
    }

    /// <summary>
    /// Intra-request recovery lock (external review, 2026-07-31).
    ///
    /// ProcessAsync resolves twice in one request: ResolveEntriesAsync, then BuildAsync. B-1
    /// deliberately leaves a swallowed 429's casualties re-attemptable, so BuildAsync retries them --
    /// and at the 500ms pacing floor a transient 429 has usually cleared by then, making recovery
    /// the EXPECTED path, not a corner case.
    ///
    /// Deriving the user-visible warning and the card-text map from the first-pass snapshot alone
    /// therefore told the user a card "could not be looked up", and dropped its card text, for a
    /// card that had resolved moments earlier in the same request. Both must reflect the FINAL
    /// state, not the first attempt.
    ///
    /// This test fails if either output is rewired back to the pre-BuildAsync snapshot.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_TransientRateLimitRecoveredDuringBuild_HasNoStaleWarningAndKeepsCardText()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var resolver = new FakeResolver(BuildResolvedCards(entries))
        {
            // Fail only the first collection call: pass 1 swallows a 429 and resolves nothing,
            // pass 2 (inside BuildAsync) sees a recovered upstream and resolves the whole pool.
            TransientCollectionFailures = 1,
        };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));

        var result = await service.ProcessAsync(
            new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.Null(result.ErrorMessage);
        Assert.True(result.HasResult);
        Assert.DoesNotContain(result.Warnings, warning =>
            warning.Contains("could not be looked up", StringComparison.Ordinal));
        Assert.NotEmpty(result.CardTextByCardName);
        Assert.True(
            result.CardTextByCardName.ContainsKey("Card 001"),
            "Card text must come from the post-BuildAsync state; a card recovered on the second pass was dropped.");
    }

    /// <summary>
    /// A transient collection 429 can clear during the same import, but commander selection was
    /// previously derived from the stale first-pass snapshot. Recovery must retain the flagged,
    /// eligible commander instead of showing the fallback picker for every card in the pool.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_TransientRateLimitRecoveredDuringBuild_ResolvesCommanderFromRecoveredData()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var resolver = new FakeResolver(BuildResolvedCards(entries))
        {
            TransientCollectionFailures = 1,
        };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));

        var result = await service.ProcessAsync(
            new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.Null(result.ErrorMessage);
        Assert.True(result.HasResult);
        Assert.False(result.CommanderSelectionRequired);
        Assert.Equal("Atraxa, Praetors' Voice", Assert.Single(result.State!.Pool, card => card.IsCommander).Name);
        Assert.DoesNotContain("Card 001", result.CommanderChoices);
    }

    /// <summary>
    /// When a transient collection 429 clears within the import, the recovered commander must be
    /// locked in the returned pool; otherwise Cut Lab offers the commander as a cut candidate.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_TransientRateLimitRecoveredDuringBuild_KeepsCommanderOutOfTheCuttablePool()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var resolver = new FakeResolver(BuildResolvedCards(entries))
        {
            TransientCollectionFailures = 1,
        };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));

        var result = await service.ProcessAsync(
            new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        CutLabPoolCard commander = Assert.Single(result.State!.Pool, card => card.Name == "Atraxa, Praetors' Voice");
        Assert.True(commander.IsCommander);
        Assert.True(commander.IsLocked);
    }

    /// <summary>
    /// A board flag alone must never promote a card whose resolved type line is genuinely
    /// ineligible, preserving the eligibility check while recovery re-attempts transient misses.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_FlaggedIneligibleCommander_RemainsUnresolvedForSelection()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Ineligible Commander");
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => string.Equals(card.Name, "Ineligible Commander", StringComparison.OrdinalIgnoreCase));
        cards.Add(Spell("Ineligible Commander", "Artifact"));
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(cards), new FakeBanListService([]));

        var result = await service.ProcessAsync(
            new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.True(result.CommanderSelectionRequired);
        Assert.DoesNotContain(result.State!.Pool, card => card.IsCommander);
    }

    /// <summary>
    /// GAP-2 inverse lock: on a fully-resolved pool, no degraded-import warning is added at all --
    /// proving the warning is conditional on an actual gap, not always-on boilerplate.
    /// </summary>
    [Fact]
    public async Task ProcessAsync_FullyResolvedPool_HasNoDegradedImportWarning()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(cards), new FakeBanListService([]));
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" };

        var result = await service.ProcessAsync(request);

        Assert.Null(result.ErrorMessage);
        Assert.True(result.HasResult);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("could not be looked up", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessAsync_UnderMinimumWithExcludedSideboard_ErrorMentionsSideboardCount()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 98, commanderName: "Atraxa, Praetors' Voice");
        entries.Add(Entry("Sideboard Card", "sideboard") with { Quantity = 37 });
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(BuildResolvedCards(entries)), new FakeBanListService([]));

        var result = await service.ProcessAsync(new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.False(result.HasResult);
        Assert.Contains("37 sideboard cards", result.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("Include sideboard", result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessAsync_ExcludedSideboardIncluded_PoolAccepted()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 98, commanderName: "Atraxa, Praetors' Voice");
        entries.Add(Entry("Sideboard Card", "sideboard") with { Quantity = 37 });
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(BuildResolvedCards(entries)), new FakeBanListService([]));

        var result = await service.ProcessAsync(new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool", IncludeSideboard = true });

        Assert.True(result.HasResult);
        Assert.Null(result.ErrorMessage);
    }

    [Fact]
    public async Task ProcessAsync_FallbackImportUnderMinimum_ErrorExplainsBlockAndKeepsWarning()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 98, commanderName: "Atraxa, Praetors' Voice");
        var service = new CutLabPageService(new FakeLoader(entries, includedBoardsUnavailable: true), new FakeResolver(BuildResolvedCards(entries)), new FakeBanListService([]));

        var result = await service.ProcessAsync(new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.False(result.HasResult);
        Assert.EndsWith(" Moxfield blocked our server, so sideboard and considering cards could not be loaded — paste the Moxfield export text or use the DeckFlow Bridge extension.", result.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("Moxfield blocked this request, so sideboard and considering cards were not loaded. Paste the Moxfield export text or use the DeckFlow Bridge extension to include them.", result.Warnings);
    }

    [Theory]
    [InlineData(true, false, "sideboard", "considering")]
    [InlineData(false, true, "considering", "sideboard")]
    [InlineData(true, true, "sideboard and considering", "")]
    [InlineData(false, false, "sideboard and considering", "")]
    public async Task ProcessAsync_FallbackImport_WarnsForRequestedOrAllBoards(bool includeSideboard, bool includeMaybeboard, string expectedBoards, string excludedBoard)
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var service = new CutLabPageService(new FakeLoader(entries, includedBoardsUnavailable: true), new FakeResolver(BuildResolvedCards(entries)), new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            IncludeSideboard = includeSideboard,
            IncludeMaybeboard = includeMaybeboard,
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        string warning = Assert.Single(result.Warnings, warning => warning.Contains("Moxfield blocked", StringComparison.Ordinal));
        Assert.Contains(expectedBoards, warning, StringComparison.Ordinal);
        Assert.Contains("Paste the Moxfield export text", warning, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(excludedBoard))
        {
            Assert.DoesNotContain(excludedBoard, warning, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ProcessAsync_IncludeSideboardAndMaybeboardOff_ExcludesExtraBoardsFromPool()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        entries.Add(Entry("Sideboard Card", "sideboard") with { Quantity = 2 });
        entries.Add(Entry("Maybeboard Card", "maybeboard"));
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.Equal(101, result.CardCount);
        Assert.DoesNotContain(result.State!.Pool, card => card.Name == "Sideboard Card");
        Assert.DoesNotContain(result.State.Pool, card => card.Name == "Maybeboard Card");
        Assert.False(result.State.Intent.IncludeSideboard);
        Assert.False(result.State.Intent.IncludeMaybeboard);
        Assert.Equal(101, result.BoardCounts.MainboardCount);
        Assert.Equal(2, result.BoardCounts.SideboardCount);
        Assert.Equal(1, result.BoardCounts.MaybeboardCount);
    }

    [Fact]
    public async Task ProcessAsync_SideboardDuplicatesRejectPoolOfOneHundred()
    {
        const string commander = "Atraxa, Praetors' Voice";
        var entries = BuildPoolEntries(nonCommanderCount: 99, commanderName: commander);
        foreach (DeckEntry entry in entries.Where(entry => entry.Board == "mainboard").Take(2).ToArray())
        {
            entries.Add(entry with { Board = "sideboard" });
        }

        entries.Add(Entry("Sideboard Card", "sideboard"));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(BuildResolvedCards(entries.DistinctBy(entry => entry.Name))),
            new FakeBanListService([]));

        var result = await service.ProcessAsync(new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            IncludeSideboard = true,
        });

        Assert.Contains("100 cards or fewer", result.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessAsync_IncludedBoardsDeduplicateNamesAndKeepPreferredQuantities()
    {
        const string commander = "Atraxa, Praetors' Voice";
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: commander);
        entries.InsertRange(0,
        [
            Entry(commander, "sideboard"),
            Entry("Island", "sideboard") with { Quantity = 8 },
            Entry("island", "mainboard") with { Quantity = 3 },
            Entry("Shared Extra", "maybeboard") with { Quantity = 4 },
            Entry("Shared Extra", "sideboard"),
            Entry("Maybe Extra", "maybeboard"),
        ]);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(BuildResolvedCards(entries.DistinctBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase))),
            new FakeBanListService([]));

        var result = await service.ProcessAsync(new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            IncludeSideboard = true,
            IncludeMaybeboard = true,
        });

        Assert.True(result.HasResult, result.ErrorMessage);
        Assert.Equal(106, result.CardCount);
        Assert.Equal(104, result.BoardCounts.MainboardCount);
        Assert.Equal(1, result.BoardCounts.SideboardCount);
        Assert.Equal(1, result.BoardCounts.MaybeboardCount);
        Assert.Equal(3, Assert.Single(result.State!.Pool, card => card.Name.Equals("Island", StringComparison.OrdinalIgnoreCase)).Quantity);
        Assert.Equal(1, Assert.Single(result.State.Pool, card => card.Name == "Shared Extra").Quantity);
    }

    [Fact]
    public async Task ProcessAsync_IncludeSideboardOnly_IncludesSideboardExcludesMaybeboardAndPersistsIntent()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        entries.Add(Entry("Sideboard Card", "sideboard") with { Quantity = 2 });
        entries.Add(Entry("Maybeboard Card", "maybeboard"));
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            IncludeSideboard = true,
        };

        var result = await service.ProcessAsync(request);
        var roundTrippedState = CutLabStateSerializer.Deserialize(result.SerializedStateJson);

        Assert.True(result.HasResult);
        Assert.Equal(103, result.CardCount);
        Assert.Contains(result.State!.Pool, card => card.Name == "Sideboard Card" && card.Quantity == 2);
        Assert.DoesNotContain(result.State.Pool, card => card.Name == "Maybeboard Card");
        Assert.True(result.State.Intent.IncludeSideboard);
        Assert.False(result.State.Intent.IncludeMaybeboard);
        Assert.True(roundTrippedState.Intent.IncludeSideboard);
        Assert.False(roundTrippedState.Intent.IncludeMaybeboard);
    }

    [Fact]
    public async Task ProcessAsync_IncludeMaybeboardOnly_IncludesMaybeboardExcludesSideboardAndPersistsIntent()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        entries.Add(Entry("Sideboard Card", "sideboard") with { Quantity = 2 });
        entries.Add(Entry("Maybeboard Card", "maybeboard"));
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            IncludeMaybeboard = true,
        };

        var result = await service.ProcessAsync(request);
        var roundTrippedState = CutLabStateSerializer.Deserialize(result.SerializedStateJson);

        Assert.True(result.HasResult);
        Assert.Equal(102, result.CardCount);
        Assert.DoesNotContain(result.State!.Pool, card => card.Name == "Sideboard Card");
        Assert.Contains(result.State.Pool, card => card.Name == "Maybeboard Card");
        Assert.False(result.State.Intent.IncludeSideboard);
        Assert.True(result.State.Intent.IncludeMaybeboard);
        Assert.False(roundTrippedState.Intent.IncludeSideboard);
        Assert.True(roundTrippedState.Intent.IncludeMaybeboard);
    }

    [Fact]
    public async Task ProcessAsync_IncludeSideboardAndMaybeboardTogether_IncludesBothBoards()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        entries.Add(Entry("Sideboard Card", "sideboard") with { Quantity = 2 });
        entries.Add(Entry("Maybeboard Card", "maybeboard"));
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            IncludeSideboard = true,
            IncludeMaybeboard = true,
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.Equal(104, result.CardCount);
        Assert.Contains(result.State!.Pool, card => card.Name == "Sideboard Card" && card.Quantity == 2);
        Assert.Contains(result.State.Pool, card => card.Name == "Maybeboard Card");
    }

    [Fact]
    public async Task ProcessAsync_IncludeMaybeboardOn_DoesNotAutoFlagMaybeboardCommander()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        entries.Add(Entry("Captain Sisay", "maybeboard"));
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => string.Equals(card.Name, "Captain Sisay", StringComparison.OrdinalIgnoreCase));
        cards.Add(Spell("Captain Sisay", "Legendary Creature — Human Soldier"));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            IncludeMaybeboard = true,
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.Contains(result.State!.Pool, card => card.Name == "Captain Sisay" && !card.IsCommander);
        Assert.Equal("Atraxa, Praetors' Voice", Assert.Single(result.State.Pool, card => card.IsCommander).Name);
    }

    [Fact]
    public async Task ProcessAsync_BoardCounts_AppearOnResultAndViewModel()
    {
        var entries = new List<DeckEntry>
        {
            Entry("Atraxa, Praetors' Voice", "commander"),
            Entry("Main Stack", "mainboard") with { Quantity = 101 },
            Entry("Sideboard Card", "sideboard") with { Quantity = 3 },
            Entry("Maybe Card", "maybeboard") with { Quantity = 4 },
        };
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);
        var model = CutLabViewModel.From(request, result);

        Assert.True(result.HasResult);
        Assert.Equal(101, result.BoardCounts.MainboardCount);
        Assert.Equal(3, result.BoardCounts.SideboardCount);
        Assert.Equal(4, result.BoardCounts.MaybeboardCount);
        Assert.Equal(101, model.BoardCounts.MainboardCount);
        Assert.Equal(3, model.BoardCounts.SideboardCount);
        Assert.Equal(4, model.BoardCounts.MaybeboardCount);
    }

    [Fact]
    public async Task ProcessAsync_TooManyPoolCount_ReturnsBoardBreakdownMessage()
    {
        var entries = new List<DeckEntry>
        {
            Entry("Atraxa, Praetors' Voice", "commander"),
            Entry("Main Stack", "mainboard") with { Quantity = 130 },
            Entry("Sideboard Card", "sideboard") with { Quantity = 12 },
            Entry("Maybe Card", "maybeboard") with { Quantity = 11 },
        };
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            IncludeSideboard = true,
            IncludeMaybeboard = true,
        };

        var result = await service.ProcessAsync(request);

        Assert.Equal(
            "This pool has 153 non-commander cards — over Cut Lab's 150 max. Main 130 · Sideboard 12 · Considering/Maybe 11. Deselect the sideboard or considering list to fit.",
            result.ErrorMessage);
        Assert.False(result.HasResult);
    }

    [Fact]
    public void CutLabStateSerializer_LegacyCombinedBoardFlag_DeserializesToBothNewFlags()
    {
        const string legacyJson = """
            {
              "commander": "Atraxa, Praetors' Voice",
              "pool": [],
              "packages": [],
              "decisions": [],
              "roleFloors": [],
              "intent": {
                "primaryPlan": "Counters",
                "includeSideboardAndMaybeboard": true
              }
            }
            """;

        var state = CutLabStateSerializer.Deserialize(legacyJson);

        Assert.True(state.Intent.IncludeSideboard);
        Assert.True(state.Intent.IncludeMaybeboard);
    }

    [Fact]
    public void CutLabStateSerializer_MissingBoardFlags_DefaultsBothToFalse()
    {
        const string legacyJson = """
            {
              "commander": "Atraxa, Praetors' Voice",
              "pool": [],
              "packages": [],
              "decisions": [],
              "roleFloors": [],
              "intent": {
                "primaryPlan": "Counters"
              }
            }
            """;

        var state = CutLabStateSerializer.Deserialize(legacyJson);

        Assert.False(state.Intent.IncludeSideboard);
        Assert.False(state.Intent.IncludeMaybeboard);
    }

    [Fact]
    public void From_GroupsWeakFloorFindingsIntoSingleBlock()
    {
        var request = new CutLabRequest();
        var result = new CutLabProcessResult
        {
            HasResult = true,
            Findings = new CutLabStructuralFindingsResult(
                [
                    new CutLabFinding(
                        CutLabFindingKind.WeakFloorCase,
                        "Weak floor cases",
                        "Interaction is at 8 against a floor of 7 — every card in this role is effectively protected already.",
                        [new CutLabFindingEvidence("Swords to Plowshares", null)]),
                    new CutLabFinding(
                        CutLabFindingKind.WeakFloorCase,
                        "Weak floor cases",
                        "Payoffs is at 0 against a floor of 6 — every card in this role is effectively protected already.",
                        []),
                    new CutLabFinding(
                        CutLabFindingKind.RedundantFinishers,
                        "Redundant finishers",
                        "6 win conditions against a floor of 3 — more than one game usually needs.",
                        [new CutLabFindingEvidence("Torment of Hailfire", null)]),
                ],
                true,
                true),
        };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        Assert.Equal(2, model.FindingGroups.Count);
        CutLabFindingGroupView weakFloorGroup = Assert.Single(model.FindingGroups, group => group.Kind == CutLabFindingKind.WeakFloorCase);
        Assert.Equal("Weak floor cases", weakFloorGroup.Heading);
        Assert.Equal(2, weakFloorGroup.Items.Count);
        Assert.Equal(
            [
                "Interaction is at 8 against a floor of 7 — every card in this role is effectively protected already.",
                "Payoffs is at 0 against a floor of 6 — every card in this role is effectively protected already.",
            ],
            weakFloorGroup.Items.Select(item => item.Lead));
        Assert.Equal(["Swords to Plowshares"], weakFloorGroup.Items[0].Evidence);
        Assert.Empty(weakFloorGroup.Items[1].Evidence);
    }

    [Fact]
    public async Task ProcessAsync_BannedCardsPresent_ReturnsIllegalSummary()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService(["Card 017", "Black Lotus"]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.False(result.IsLegal);
        Assert.Equal(["Card 017"], result.BannedCardsPresent);
    }

    [Fact]
    public async Task ProcessAsync_StartsBanCheckBeforeCardCollectionAndPreservesState()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var priorState = new CutLabState
        {
            Commander = "Atraxa, Praetors' Voice",
            Pool =
            [
                new CutLabPoolCard
                {
                    Name = "Atraxa, Praetors' Voice",
                    Quantity = 1,
                    TypeLine = "Legendary Creature — Phyrexian Angel Horror",
                    IsCommander = true,
                    IsLocked = true,
                },
                new CutLabPoolCard
                {
                    Name = "Card 010",
                    Quantity = 1,
                    TypeLine = "Artifact",
                    IsLocked = true,
                    PackageId = "ramp",
                },
            ],
            Packages =
            [
                new CutLabPackage
                {
                    Id = "ramp",
                    Name = "Ramp Core",
                    Locked = true,
                },
            ],
        };
        var banList = new FakeBanListService([]);
        var resolver = new FakeResolver(cards) { OnCollection = () => Assert.True(banList.Called) };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            resolver,
            banList);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.True(result.IsLegal);
        Assert.Empty(result.BannedCardsPresent);
        var carriedCard = Assert.Single(result.State!.Pool, card => card.Name == "Card 010");
        Assert.True(carriedCard.IsLocked);
        Assert.Equal("ramp", carriedCard.PackageId);
        var roundTrippedState = CutLabStateSerializer.Deserialize(result.SerializedStateJson);
        Assert.Equal("Atraxa, Praetors' Voice", roundTrippedState.Commander);
        Assert.Contains(roundTrippedState.Pool, card => card.Name == "Card 010" && card.IsLocked && card.PackageId == "ramp");
        Assert.Contains(roundTrippedState.Packages, package => package.Id == "ramp" && package.Locked);
    }

    [Theory]
    [InlineData(null, ManabaseBaselineScale.December2026, false)]
    [InlineData("""{"intent":{"bracket":5}}""", null, true)]
    [InlineData("""{"bracketScale":"December2026","intent":{"bracket":5}}""", ManabaseBaselineScale.December2026, false)]
    public async Task ProcessAsync_SessionBracketScale_PreservesTierAndShowsNoticeForUnmarkedRestore(
        string? priorJson, ManabaseBaselineScale? expectedScale, bool expectNotice)
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(BuildResolvedCards(entries)),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            Bracket = 5,
            CutLabStateJson = priorJson ?? string.Empty,
        };

        var result = await service.ProcessAsync(request);
        var state = Assert.IsType<CutLabState>(result.State);
        var roundTrip = CutLabStateSerializer.Deserialize(result.SerializedStateJson);
        var model = CutLabViewModel.From(request, result);

        Assert.Equal(expectedScale, state.BracketScale);
        Assert.Equal(expectedScale, roundTrip.BracketScale);
        Assert.Equal(5, state.Intent.Bracket);
        Assert.Equal(5, roundTrip.Intent.Bracket);
        Assert.Equal(expectNotice, model.Warnings.Contains(CutLabPageService.LegacyBracketScaleNotice));
    }

    [Theory]
    [InlineData("""{"intent":{"bracket":4,"playExperience":"cEDH"}}""", null)]
    [InlineData("""{"bracketScale":"December2026","intent":{"bracket":4,"playExperience":"cEDH"}}""", ManabaseBaselineScale.December2026)]
    public void Serialize_RestoredBracketScale_RoundTripsMarkerAndIntent(string json, ManabaseBaselineScale? expectedScale)
    {
        var restored = CutLabStateSerializer.Deserialize(json);
        var serialized = CutLabStateSerializer.Serialize(restored);
        var roundTrip = CutLabStateSerializer.Deserialize(serialized);

        Assert.Equal(expectedScale, restored.BracketScale);
        Assert.Equal(expectedScale, roundTrip.BracketScale);
        Assert.Equal(4, roundTrip.Intent.Bracket);
        Assert.Equal("cEDH", roundTrip.Intent.PlayExperience);
        Assert.Equal(expectedScale.HasValue, serialized.Contains("\"bracketScale\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessAsync_SubmittedStateJsonCarriesForwardLocksAndPackages()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var priorState = new CutLabState
        {
            Commander = "Atraxa, Praetors' Voice",
            Pool =
            [
                new CutLabPoolCard
                {
                    Name = "Atraxa, Praetors' Voice",
                    Quantity = 1,
                    TypeLine = "Legendary Creature — Phyrexian Angel Horror",
                    IsCommander = true,
                    IsLocked = false,
                },
                new CutLabPoolCard
                {
                    Name = "Card 010",
                    Quantity = 1,
                    TypeLine = "Artifact",
                    IsLocked = true,
                    PackageId = "ramp",
                },
            ],
            Packages =
            [
                new CutLabPackage
                {
                    Id = "ramp",
                    Name = "Ramp Core",
                    Locked = true,
                },
            ],
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        };

        var result = await service.ProcessAsync(request);

        var carriedCard = Assert.Single(result.State!.Pool, card => card.Name == "Card 010");
        Assert.True(carriedCard.IsLocked);
        Assert.Equal("ramp", carriedCard.PackageId);
        Assert.True(Assert.Single(result.State.Packages).Locked);
        Assert.True(Assert.Single(result.State.Pool, card => card.IsCommander).IsLocked);
    }

    [Fact]
    public async Task ProcessAsync_SubmittedStateJsonCarriesForwardGoals()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var priorState = new CutLabState
        {
            Commander = "Atraxa, Praetors' Voice",
            Goals = new CutLabGoalSettings
            {
                CommanderByTurn = 5,
                EngineByTurn = 7,
                RepresentativeLineByTurn = 9,
            },
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        };

        var result = await service.ProcessAsync(request);

        Assert.Equal(5, result.State!.Goals.CommanderByTurn);
        Assert.Equal(5, CutLabStateSerializer.Deserialize(result.SerializedStateJson).Goals.CommanderByTurn);
    }

    [Fact]
    public async Task ProcessAsync_SubmittedStateJsonCarriesForwardQuantityAdjustmentsAtTargetCount()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var priorState = new CutLabState
        {
            Commander = "Atraxa, Praetors' Voice",
            Decisions =
            [
                new CutLabDecision
                {
                    CardName = "Card 001",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = 1,
                },
            ],
            QuantityAdjustments =
            [
                new CutLabQuantityAdjustment
                {
                    Name = "Card 002",
                    Delta = -1,
                },
            ],
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        };

        var result = await service.ProcessAsync(request);
        CutLabState roundTrippedState = CutLabStateSerializer.Deserialize(result.SerializedStateJson);
        IReadOnlyList<CutLabPoolCard> derivedWorkingList = CutLabWorkingList.Derive(
            result.State!.Pool,
            result.State.Decisions,
            result.State.QuantityAdjustments);

        CutLabQuantityAdjustment adjustment = Assert.Single(result.State.QuantityAdjustments);
        Assert.Equal("Card 002", adjustment.Name);
        Assert.Equal(-1, adjustment.Delta);
        Assert.Equal(100, derivedWorkingList.Sum(card => card.Quantity));
        Assert.NotNull(result.RoundPlan);
        Assert.Equal(0, result.RoundPlan!.CardsRemainingToTarget);
        Assert.Single(roundTrippedState.QuantityAdjustments);
        Assert.Equal("Card 002", roundTrippedState.QuantityAdjustments[0].Name);
    }

    [Fact]
    public async Task ProcessAsync_QuantityAdjustmentRaisesDerivedCountAndCardsRemainingToTarget()
    {
        var entries = new List<DeckEntry>
        {
            Entry("Focused Commander", "commander"),
            Entry("Island", "mainboard") with { Quantity = 101 },
        };
        var cards = new List<ScryfallCard>
        {
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Island", "Basic Land — Island"),
        };
        var priorState = new CutLabState
        {
            Commander = "Focused Commander",
            QuantityAdjustments =
            [
                new CutLabQuantityAdjustment
                {
                    Name = "Island",
                    Delta = 2,
                },
            ],
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            PlayExperience = "Focused",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        };

        var result = await service.ProcessAsync(request);
        IReadOnlyList<CutLabPoolCard> derivedWorkingList = CutLabWorkingList.Derive(
            result.State!.Pool,
            result.State.Decisions,
            result.State.QuantityAdjustments);

        Assert.Equal(104, derivedWorkingList.Sum(card => card.Quantity));
        Assert.NotNull(result.RoundPlan);
        Assert.Equal(4, result.RoundPlan!.CardsRemainingToTarget);
    }

    [Fact]
    public async Task BuildExportAsync_QuantityAdjustmentAddedBasicAppearsInFinalEntries()
    {
        CutLabState state = new()
        {
            Commander = "Focused Commander",
            Pool =
            [
                new CutLabPoolCard
                {
                    Name = "Focused Commander",
                    Quantity = 1,
                    TypeLine = "Legendary Creature — Human Wizard",
                    IsCommander = true,
                    IsLocked = true,
                },
                new CutLabPoolCard
                {
                    Name = "Arcane Signet",
                    Quantity = 98,
                    TypeLine = "Artifact",
                },
            ],
            OriginalEntries =
            [
                new CutLabOriginalEntry
                {
                    Name = "Focused Commander",
                    Quantity = 1,
                    Board = "commander",
                },
                new CutLabOriginalEntry
                {
                    Name = "Arcane Signet",
                    Quantity = 98,
                    Board = "mainboard",
                },
            ],
            QuantityAdjustments =
            [
                new CutLabQuantityAdjustment
                {
                    Name = "Island",
                    Delta = 1,
                    IsAddedBasic = true,
                },
            ],
        };
        IReadOnlyList<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Arcane Signet", "Artifact", manaCost: "{2}", cmc: 2),
        ];
        CutLabResolvedCardCache resolvedCardCache = new();
        var cardResolver = new FakeResolver(cards);
        var contextBuilder = new CutLabAnalysisContextBuilder(cardResolver, resolvedCardCache, new ScryfallReferenceResolver(cardResolver, new ScryfallCollectionCardCache()));
        var service = new CutLabExportService(
            contextBuilder,
            resolvedCardCache,
            new FakeBanListService([]));

        CutLabExportView result = await service.BuildExportAsync(state, "Focused", ["Focused Commander"], CancellationToken.None);

        Assert.True(result.HasExport);
        Assert.True(result.CountOk);
        Assert.Contains("1 Island", result.MoxfieldFullListText, StringComparison.Ordinal);
        Assert.Contains("1 Island", result.ArchidektFullListText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessAsync_FreshImport_SeedsDefaultGoals()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.Equal(3, result.State!.Goals.CommanderByTurn);
        Assert.Equal(2, result.State.Goals.EngineByTurn);
        Assert.Equal(4, result.State.Goals.RepresentativeLineByTurn);
    }

    [Fact]
    public async Task ProcessAsync_Archetype_Changed_ReplacesDefaultsAndPreservesFloors()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(BuildResolvedCards(entries)), new FakeBanListService([]));
        CutLabState priorState = new() { RoleFloors = [new CutLabRoleFloor { Role = "ramp", Floor = 10, IsUserSet = true }] };
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool", PlanArchetype = "stax", CutLabStateJson = CutLabStateSerializer.Serialize(priorState) };

        CutLabProcessResult result = await service.ProcessAsync(request);

        Assert.Equal("stax", result.State!.Intent.PlanProfile!.Archetype);
        Assert.True(CutLabArchetypeCatalog.TryGetBySlug("stax", out CutLabArchetypeEntry? archetype));
        Assert.Equal(archetype!.DefaultGoals, result.State.Goals);
        Assert.Equal(10, Assert.Single(result.State.RoleFloors).Floor);
    }

    [Theory]
    [InlineData(true, 5, 5)]
    [InlineData(false, 6, 7)]
    public async Task ProcessAsync_ArchetypeChanged_UsesAndPreservesExplicitGoalProvenance(bool customized, int priorTurn, int expectedTurn)
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(BuildResolvedCards(entries)), new FakeBanListService([]));
        CutLabState priorState = new()
        {
            Goals = new CutLabGoalSettings { CommanderByTurn = 2, EngineByTurn = 3, RepresentativeLineByTurn = priorTurn },
            GoalsCustomized = customized,
            Intent = new CutLabIntent { PlanProfile = new CutLabPlanProfile { Archetype = "stax" } },
        };
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            PlanArchetype = "control",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        };

        CutLabProcessResult result = await service.ProcessAsync(request);

        Assert.Equal(expectedTurn, result.State!.Goals.RepresentativeLineByTurn);
        Assert.Equal(customized, result.State.GoalsCustomized);
    }

    [Fact]
    public async Task ProcessAsync_Archetype_Absent_BehavesAsToday()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(BuildResolvedCards(entries)), new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            CutLabStateJson = CutLabStateSerializer.Serialize(new CutLabState
            {
                BracketScale = ManabaseBaselineScale.December2026,
                Intent = new CutLabIntent { PlanProfile = new CutLabPlanProfile { Archetype = null } },
            }),
        };

        CutLabProcessResult result = await service.ProcessAsync(request);
        CutLabProcessResult baseline = await new CutLabPageService(new FakeLoader(entries), new FakeResolver(BuildResolvedCards(entries)), new FakeBanListService([]))
            .ProcessAsync(new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.Null(result.State!.Intent.PlanProfile!.Archetype);
        Assert.Equal(new CutLabPlanProfile { CommanderThemesUnavailable = true }, result.State.Intent.PlanProfile);
        Assert.Equal(new CutLabGoalSettings(), result.State.Goals);
        Assert.Equal(Array.Empty<CutLabRoleFloor>(), result.State.RoleFloors);
        Assert.Equal(baseline.State!.RoleFloors, result.State.RoleFloors);
        Assert.Equal(baseline.State.Goals, result.State.Goals);
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(baseline.State.Intent.PlanProfile),
            System.Text.Json.JsonSerializer.Serialize(result.State.Intent.PlanProfile));
        Assert.Equal(baseline.ResolvedFloors, result.ResolvedFloors);
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(baseline.RoundPlan),
            System.Text.Json.JsonSerializer.Serialize(result.RoundPlan));
        Assert.Equal(baseline.SerializedStateJson, result.SerializedStateJson);
    }

    [Fact]
    public async Task ProcessAsync_Archetype_SuggestionUsesRecoveredAnalysis()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        for (var index = 1; index <= 30; index++)
        {
            cards[index] = Spell($"Card {index:000}", "Instant");
        }
        var resolver = new FakeResolver(cards) { TransientCollectionFailures = 1 };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" };

        CutLabProcessResult result = await service.ProcessAsync(request);

        Assert.Equal("spellslinger-storm", result.ArchetypeSuggestion?.Slug);
    }

    [Theory]
    [InlineData(101)]
    [InlineData(147)] // Four other entries bring the pool to MaxPoolCards + 1.
    public async Task ProcessAsync_AmbiguousCommanderInference_ReturnsSelectionRequired(int basicCount)
    {
        var entries = new List<DeckEntry>
        {
            Entry("Academy Rector", "mainboard"),
            Entry("Arcane Signet", "mainboard"),
            Entry("Ancient Tomb", "mainboard"),
            Entry("Winota, Joiner of Forces", "mainboard"),
        };
        entries.AddRange(BuildBasicMainboard(start: 1, count: basicCount));
        var cards = new List<ScryfallCard>
        {
            Spell("Academy Rector", "Creature — Human Cleric"),
            Spell("Arcane Signet", "Artifact"),
            Spell("Ancient Tomb", "Land"),
            Spell("Winota, Joiner of Forces", "Legendary Creature — Human Warrior"),
        };
        cards.AddRange(BuildBasicResolvedCards(start: 1, count: basicCount));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.True(result.CommanderSelectionRequired);
        Assert.Contains("Winota, Joiner of Forces", result.CommanderChoices);
        Assert.DoesNotContain(result.State!.Pool, card => card.IsCommander);
    }

    [Fact]
    public async Task ProcessAsync_NonEmptyPoolWithoutResolvedCommander_ReturnsFallbackSelectionRequired()
    {
        var entries = new List<DeckEntry>
        {
            Entry("Forest", "mainboard") with { Quantity = 10 },
            Entry("Atraxa, Praetors' Voice", "mainboard"),
        };
        entries.AddRange(BuildBasicMainboard(start: 1, count: 100));
        var cards = new List<ScryfallCard>
        {
            Spell("Forest", "Basic Land — Forest"),
            Spell("Atraxa, Praetors' Voice", "Legendary Creature — Phyrexian Angel Horror"),
        };
        cards.AddRange(BuildBasicResolvedCards(start: 1, count: 100));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.Null(result.ErrorMessage);
        Assert.True(result.HasResult);
        Assert.True(result.CommanderSelectionRequired);
        Assert.NotEmpty(result.CommanderChoices);
        Assert.Contains("Atraxa, Praetors' Voice", result.CommanderChoices);
    }

    [Theory]
    [InlineData(100, "This pool already has 100 cards or fewer — Cut Lab is for trimming an oversized pool down to 100. Try Deck Sync or Deck Analysis instead.")]
    [InlineData(151, "This pool has 151 non-commander cards — over Cut Lab's 150 max. Main 151 · Sideboard 0 · Considering/Maybe 0.")]
    public async Task ProcessAsync_InvalidPoolCount_ReturnsValidatorMessage(int nonCommanderCount, string expectedMessage)
    {
        var entries = BuildPoolEntries(nonCommanderCount, "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.Equal(expectedMessage, result.ErrorMessage);
        Assert.False(result.HasResult);
    }

    [Fact]
    public async Task ProcessAsync_DeckParseFailure_ReturnsErrorMessage()
    {
        var service = new CutLabPageService(
            new ThrowingLoader(new DeckParseException("Bad deck input.")),
            new FakeResolver([]),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.Equal("Bad deck input.", result.ErrorMessage);
        Assert.False(result.HasResult);
    }

    [Fact]
    public async Task ProcessAsync_MaxSizePoolWithUnmarkedCommander_RequiresSelectionThenImports()
    {
        const string commander = "Atraxa, Praetors' Voice";
        var entries = BuildBasicMainboard(start: 1, count: 150);
        entries.Add(Entry(commander, "mainboard"));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(BuildResolvedCards(entries)),
            new FakeBanListService([]));
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" };

        var unresolved = await service.ProcessAsync(request);

        Assert.Null(unresolved.ErrorMessage);
        Assert.True(unresolved.HasResult);
        Assert.True(unresolved.CommanderSelectionRequired);
        Assert.Contains(commander, unresolved.CommanderChoices);
        Assert.DoesNotContain(unresolved.State!.Pool, card => card.IsCommander);

        request.SelectedCommander = commander;
        var resolved = await service.ProcessAsync(request);

        Assert.Null(resolved.ErrorMessage);
        Assert.True(resolved.HasResult);
        Assert.False(resolved.CommanderSelectionRequired);
        Assert.Equal(150, resolved.CardCount);
        Assert.Equal(commander, Assert.Single(resolved.State!.Pool, card => card.IsCommander).Name);
    }

    [Theory]
    [InlineData(false, false, "")]
    [InlineData(true, false, " Deselect the sideboard to fit.")]
    [InlineData(false, true, " Deselect the considering list to fit.")]
    [InlineData(true, true, " Deselect both the sideboard and considering list to fit.")]
    public async Task ProcessAsync_OversizedPoolWithUnmarkedCommander_ExplainsMissingCommander(
        bool includeSideboard,
        bool includeMaybeboard,
        string advice)
    {
        var entries = BuildBasicMainboard(start: 1, count: includeSideboard || includeMaybeboard ? 149 : 151);
        entries.Add(Entry("Atraxa, Praetors' Voice", "mainboard"));
        entries.Add(Entry("Sideboard Card", "sideboard") with { Quantity = 2 });
        entries.Add(Entry("Maybe Card", "maybeboard") with { Quantity = 2 });
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(BuildResolvedCards(entries)),
            new FakeBanListService([]));

        var result = await service.ProcessAsync(new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            IncludeSideboard = includeSideboard,
            IncludeMaybeboard = includeMaybeboard,
        });

        if (advice.Length > 0)
        {
            Assert.EndsWith(advice, result.ErrorMessage);
        }

        Assert.Equal(
            $"No commander was identified. Add a Commander section and retry. Cut Lab supports at most 150 non-commander cards.{advice}",
            result.ErrorMessage);
        Assert.False(result.HasResult);
    }

    [Theory]
    [InlineData(false, false, 151, 0, 0)]
    [InlineData(true, false, 152, 1, 0)]
    [InlineData(false, true, 152, 0, 1)]
    public async Task ProcessAsync_OversizedPoolWithSelectedCommander_ReportsOnlyCountedCardsAndBoards(
        bool includeSideboard,
        bool includeMaybeboard,
        int total,
        int sideboard,
        int maybeboard)
    {
        const string commander = "Atraxa, Praetors' Voice";
        var entries = BuildBasicMainboard(start: 1, count: 151);
        entries.Add(Entry(commander, "mainboard"));
        entries.Add(Entry("Sideboard Card", "sideboard"));
        entries.Add(Entry("Maybe Card", "maybeboard"));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(BuildResolvedCards(entries)),
            new FakeBanListService([]));

        var result = await service.ProcessAsync(new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            SelectedCommander = commander,
            IncludeSideboard = includeSideboard,
            IncludeMaybeboard = includeMaybeboard,
        });

        Assert.Equal(
            $"This pool has {total} non-commander cards — over Cut Lab's 150 max. Main 151 · Sideboard {sideboard} · Considering/Maybe {maybeboard}.",
            result.ErrorMessage);
        Assert.False(result.HasResult);
    }

    [Fact]
    public async Task ProcessAsync_OneHundredFiftyPoolPlusCommander_PassesWithPoolCount()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 150, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.Null(result.ErrorMessage);
        Assert.Equal(150, result.CardCount);
        Assert.True(result.HasResult);
    }

    [Fact]
    public async Task ProcessAsync_SelectedCommanderFromMainboard_IsExcludedFromPoolCountAndLocked()
    {
        var entries = new List<DeckEntry>
        {
            Entry("Forest", "mainboard") with { Quantity = 2 },
            Entry("Atraxa, Praetors' Voice", "mainboard"),
        };
        entries.AddRange(BuildBasicMainboard(start: 1, count: 148));
        var cards = new List<ScryfallCard>
        {
            Spell("Forest", "Basic Land — Forest"),
            Spell("Atraxa, Praetors' Voice", "Legendary Creature — Phyrexian Angel Horror"),
        };
        cards.AddRange(BuildBasicResolvedCards(start: 1, count: 148));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            SelectedCommander = "Atraxa, Praetors' Voice",
        };

        var result = await service.ProcessAsync(request);

        Assert.Null(result.ErrorMessage);
        Assert.True(result.HasResult);
        Assert.Equal(150, result.CardCount);
        var commander = Assert.Single(result.State!.Pool, card => card.IsCommander);
        Assert.Equal("Atraxa, Praetors' Voice", commander.Name);
        Assert.True(commander.IsLocked);
    }

    [Fact]
    public async Task ProcessAsync_PartnerCommanders_UseMaxCommanderManaValueForRampFloor()
    {
        var entries = new List<DeckEntry>
        {
            Entry("Kediss, Emberclaw Familiar", "commander"),
            Entry("Brinelin, the Moon Kraken", "commander"),
        };
        entries.AddRange(BuildBasicMainboard(start: 1, count: 120));
        var cards = new List<ScryfallCard>
        {
            Spell("Kediss, Emberclaw Familiar", "Legendary Creature — Elemental Lizard", manaCost: "{1}{R}", cmc: 2),
            Spell("Brinelin, the Moon Kraken", "Legendary Creature — Kraken", manaCost: "{4}{U}", cmc: 5),
        };
        cards.AddRange(BuildBasicResolvedCards(start: 1, count: 120));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            Bracket = 4,
            PlayExperience = "Focused",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.Equal(13, Assert.Single(result.ResolvedFloors, floor => floor.Role == "ramp").DefaultValue);
        Assert.Equal(10, Assert.Single(result.ResolvedFloors, floor => floor.Role == "draw").DefaultValue);
    }

    [Fact]
    public async Task ProcessAsync_BatchedCategoryLookupRunsOnceForWholePool()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var categoryStore = new FakeCategoryKnowledgeStore();
        var spellbook = new FakeSpellbookService();
        var sharedCardResolver = new FakeResolver(cards);
        var analysisBuilder = new CutLabAnalysisContextBuilder(
            sharedCardResolver,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver, new ScryfallCollectionCardCache()),
            spellbook,
            categoryStore);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.True(result.CategoryDataAvailable);
        Assert.True(result.ComboDataAvailable);
        Assert.Equal(1, categoryStore.GetCategoriesForNamesCalls);
    }

    [Fact]
    public async Task ProcessAsync_DelegatesStructuralAnalysisToSharedBuilder()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var analysisBuilder = new FakeAnalysisContextBuilder((workingList, _, commanderNames) => BuildAnalysisContext(workingList, commanderNames, comboDataAvailable: true));
        var simulationService = new FakeSimulationService();
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.Equal(1, analysisBuilder.BuildCalls);
        Assert.Equal(1, analysisBuilder.PrimeResolvedCardsCacheCalls);
        Assert.Equal(121, analysisBuilder.LastWorkingListCount);
        Assert.Equal(["draw", "engines"], result.RoleAssignmentsByCardName["Card 001"]);
        Assert.True(result.ComboDataAvailable);
        Assert.False(result.CategoryDataAvailable);
    }

    [Fact]
    public async Task ProcessAsync_PopulatesResolvedCardCacheThroughBuilder()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var cache = new CutLabResolvedCardCache();
        var analysisBuilder = new CutLabAnalysisContextBuilder(new FakeResolver(cards), cache, new ScryfallReferenceResolver(new FakeResolver(cards), new ScryfallCollectionCardCache()));
        var simulationService = new FakeSimulationService();
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);
        string poolKey = CutLabResolvedCardCache.ComputePoolKey(
            result.State!.Pool.Select(card => (card.Name, card.Quantity)).ToArray());

        Assert.True(result.HasResult);
        Assert.True(cache.TryGet(poolKey, out IReadOnlyList<ScryfallCardData>? cachedCards));
        Assert.NotNull(cachedCards);
        Assert.Equal(result.State.Pool.Count, Assert.IsAssignableFrom<IReadOnlyList<ScryfallCardData>>(cachedCards).Count);
    }

    [Fact]
    public async Task ProcessAsync_DfcFrontFaceInput_AssignsRolesBuildsBaselineAndComputesDeltasWithoutWarnings()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        entries[1] = Entry("Malakir Rebirth", "mainboard");
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => string.Equals(card.Name, "Malakir Rebirth", StringComparison.OrdinalIgnoreCase));
        cards.Add(Spell(
            "Malakir Rebirth // Malakir Mire",
            "Instant",
            manaCost: "{B}",
            oracleText: "Choose target creature. You lose 2 life. Until end of turn, that creature gains \"When this creature dies, return it to the battlefield tapped under its owner's control.\"",
            cmc: 1));
        var resolver = new CountingNormalizerResolver(cards);
        var cache = new CutLabResolvedCardCache();
        var simulationService = new CutLabSimulationService(
            cache,
            new CutLabDeltaCache(),
            resolver,
            NullLogger<CutLabSimulationService>.Instance);
        var analysisBuilder = new CutLabAnalysisContextBuilder(
            resolver,
            cache,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new FakeSpellbookService(),
            new FakeCategoryKnowledgeStore());
        var service = new CutLabPageService(
            new FakeLoader(entries),
            resolver,
            new FakeBanListService([]),
            new FakeManabaseBaselineProvider(),
            new FakeCedhLandBaselineProvider(),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            PlayExperience = "Focused",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.NotEmpty(result.RoleAssignmentsByCardName["Malakir Rebirth"]);
        Assert.NotNull(result.State!.BaselineSnapshot);
        Assert.NotEmpty(result.State.BaselineSnapshot!.Metrics);
        Assert.NotNull(result.CurrentSnapshot);
        Assert.NotNull(result.InitialProposalDeltas);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("unavailable", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ProcessAsync_ResolvesEachUniqueCardExactlyOnceAcrossAnalysisAndDeltas()
    {
        List<DeckEntry> entries =
        [
            Entry("Focused Commander", "commander"),
            Entry("Island", "mainboard") with { Quantity = 40 },
            Entry("Swamp", "mainboard") with { Quantity = 20 },
            Entry("Arcane Signet", "mainboard") with { Quantity = 10 },
            Entry("Sol Ring", "mainboard") with { Quantity = 10 },
            Entry("Value Engine", "mainboard") with { Quantity = 10 },
            Entry("Combo Tutor", "mainboard") with { Quantity = 10 },
            Entry("Fast Interaction", "mainboard") with { Quantity = 8 },
            Entry("Closing Threat", "mainboard") with { Quantity = 7 },
            Entry("Utility Land", "mainboard") with { Quantity = 5 },
        ];
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{U}{B}", oracleText: "Whenever you cast your second spell each turn, draw a card.", power: "3", cmc: 3),
            Spell("Island", "Basic Land — Island", oracleText: "{T}: Add {U}."),
            Spell("Swamp", "Basic Land — Swamp", oracleText: "{T}: Add {B}."),
            Spell("Arcane Signet", "Artifact", manaCost: "{2}", oracleText: "{T}: Add one mana of any color in your commander's color identity.", cmc: 2),
            Spell("Sol Ring", "Artifact", manaCost: "{1}", oracleText: "{T}: Add {C}{C}.", cmc: 1),
            Spell("Value Engine", "Enchantment", manaCost: "{1}{U}", oracleText: "At the beginning of your upkeep, draw a card.", cmc: 2),
            Spell("Combo Tutor", "Sorcery", manaCost: "{1}{B}", oracleText: "Search your library for a card, put that card into your hand, then shuffle.", cmc: 2),
            Spell("Fast Interaction", "Instant", manaCost: "{U}", oracleText: "Counter target spell.", cmc: 1),
            Spell("Closing Threat", "Creature — Leviathan", manaCost: "{5}{U}", oracleText: "Whenever this creature attacks, creatures you control get +6/+6 until end of turn.", power: "6", cmc: 6),
            Spell("Utility Land", "Land", oracleText: "{T}: Add {U} or {B}."),
        ];
        var resolver = new CountingNormalizerResolver(cards);
        var cache = new CutLabResolvedCardCache();
        var simulationService = new CutLabSimulationService(
            cache,
            new CutLabDeltaCache(),
            resolver,
            NullLogger<CutLabSimulationService>.Instance);
        var analysisBuilder = new CutLabAnalysisContextBuilder(
            resolver,
            cache,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new FakeSpellbookService(),
            new FakeCategoryKnowledgeStore());
        var service = new CutLabPageService(
            new FakeLoader(entries),
            resolver,
            new FakeBanListService([]),
            new FakeManabaseBaselineProvider(),
            new FakeCedhLandBaselineProvider(),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService);

        var result = await service.ProcessAsync(new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            PlayExperience = "cEDH",
        });

        Assert.True(result.HasResult);
        Assert.NotNull(result.InitialProposalDeltas);
        Assert.Equal(1, resolver.ExecuteCollectionCalls);
        Assert.Empty(resolver.ResolveSingleCallsByName);
    }

    [Fact]
    public async Task ProcessAsync_RoleOverride_AppliesEffectiveRolesToAssignments()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var priorState = new CutLabState
        {
            Pool = [new CutLabPoolCard { Name = "Card 001" }],
            RoleOverrides = [new CutLabRoleOverride { Name = "Card 001", Added = ["ramp"], Removed = ["draw"] }],
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: new FakeAnalysisContextBuilder((workingList, _, commanderNames) => BuildAnalysisContext(workingList, commanderNames)));

        var result = await service.ProcessAsync(new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        });

        IReadOnlyList<string> roles = result.RoleAssignmentsByCardName["Card 001"];
        Assert.Contains("ramp", roles);
        Assert.DoesNotContain("draw", roles);
        Assert.Contains("engines", roles);
    }

    [Fact]
    public async Task ProcessAsync_RoleOverride_PersistsSanitizedOverrideInState()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var priorState = new CutLabState
        {
            Pool = [new CutLabPoolCard { Name = "Card 001" }],
            RoleOverrides = [new CutLabRoleOverride { Name = "Card 001", Added = ["ramp"] }],
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: new FakeAnalysisContextBuilder((workingList, _, commanderNames) => BuildAnalysisContext(workingList, commanderNames)));

        var result = await service.ProcessAsync(new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        });

        CutLabRoleOverride stateOverride = Assert.Single(result.State!.RoleOverrides);
        CutLabRoleOverride serializedOverride = Assert.Single(CutLabStateSerializer.Deserialize(result.SerializedStateJson).RoleOverrides);
        Assert.Equal("Card 001", stateOverride.Name);
        Assert.Equal(["ramp"], stateOverride.Added);
        Assert.Equal(stateOverride.Name, serializedOverride.Name);
        Assert.Equal(stateOverride.Added, serializedOverride.Added);
    }

    [Fact]
    public async Task Process_FlagOn_PassesDisplayedRolesToCurrentAndDeltas()
    {
        var scenario = new BaselineScenario();
        var initial = await scenario.ProcessAsync();
        scenario.AssertCalls(true, true);
        scenario.AddCut(initial.State!);

        var result = await scenario.ProcessAsync();

        Assert.NotNull(result.CurrentSnapshot);
        Assert.NotNull(result.InitialProposalDeltas);
        scenario.AssertCalls(false, true);
    }

    [Fact]
    public async Task Process_FlagOff_PassesNullSimRoles()
    {
        var scenario = new BaselineScenario { FlagOn = false };
        var initial = await scenario.ProcessAsync();
        scenario.AssertCalls(true, true);
        scenario.AddCut(initial.State!);

        await scenario.ProcessAsync();

        scenario.AssertCalls(false, true);
        Assert.Empty(scenario.Provider.Calls);
    }

    [Fact]
    public async Task Process_FlagOn_StaleBaselineWithDecisions_RebuildsFromPoolRoles()
    {
        var scenario = new BaselineScenario { FlagOn = false };
        var initial = await scenario.ProcessAsync();
        scenario.AddCut(initial.State!, [new CutLabRoleOverride { Name = "Card 002", Added = ["draw"] }]);
        scenario.FlagOn = true;

        var result = await scenario.ProcessAsync();

        scenario.AssertCalls(true, false, true);
        var poolCall = Assert.Single(scenario.Provider.Calls);
        Assert.Equal(result.State!.Pool.Select(card => (card.Name, card.Quantity)),
            poolCall.Pool.Select(card => (card.Name, card.Quantity)));
        Assert.Equal("Card 002", Assert.Single(poolCall.Overrides).Name);
        Assert.Equal(scenario.Simulation.SnapshotCalls[0].Roles!.BaselineStampFor(
            poolCall.Pool, poolCall.Commanders, CutLabRoleAssigner.ResolveMode(poolCall.Experience), result.State.Goals),
            result.State.BaselineRoleSource);
        Assert.NotEqual(scenario.Simulation.SnapshotCalls[0].Roles!.Fingerprint,
            scenario.Simulation.SnapshotCalls[1].Roles!.Fingerprint);
    }

    [Fact]
    public async Task Process_FlagOn_NoDecisions_ReusesContextForBaseline()
    {
        var scenario = new BaselineScenario();

        var result = await scenario.ProcessAsync();

        scenario.AssertCalls(true, true);
        Assert.Empty(scenario.Provider.Calls);
        Assert.Same(result.State!.BaselineSnapshot, result.CurrentSnapshot);
        Assert.NotNull(result.State.BaselineRoleSource);
    }

    [Fact]
    public async Task Process_AfterLegacyRoleOverrideAddAndReset_RebuildsDisplayedRoleBaseline()
    {
        var scenario = new BaselineScenario();
        var initial = await scenario.ProcessAsync();
        Assert.NotNull(initial.State!.BaselineRoleSource);
        var edit = new CutLabRoleEditService(scenario.Simulation, NullLogger<CutLabRoleEditService>.Instance,
            scenario.Provider, new CutLabRoleEditServiceTests.SimMode(false));

        var added = await edit.ApplyAsync(initial.State, "Card 002", "draw", CutLabRoleOverrideOperation.Add);
        var reset = await edit.ApplyAsync(added.State, "Card 002", null, CutLabRoleOverrideOperation.Reset);
        Assert.True(reset.Changed);
        Assert.Empty(reset.State.RoleOverrides);
        scenario.Request.CutLabStateJson = CutLabStateSerializer.Serialize(reset.State);

        var reopened = await scenario.ProcessAsync();

        scenario.AssertCalls(true, true);
        Assert.Equal(initial.State.BaselineRoleSource, reopened.State!.BaselineRoleSource);
    }

    [Fact]
    public async Task ApplyAsync_FlagOn_DegradedRoles_NoBaselineSerialized()
    {
        var scenario = new BaselineScenario();
        var initial = await scenario.ProcessAsync();
        scenario.Degraded = true;
        var edit = new CutLabRoleEditService(scenario.Simulation, NullLogger<CutLabRoleEditService>.Instance,
            scenario.Provider, scenario);

        var edited = await edit.ApplyAsync(initial.State!, "Card 002", "draw", CutLabRoleOverrideOperation.Add);
        scenario.Request.CutLabStateJson = CutLabStateSerializer.Serialize(edited.State);
        var saved = CutLabStateSerializer.Deserialize(scenario.Request.CutLabStateJson);
        Assert.NotNull(saved);
        Assert.True(edited.Changed);
        Assert.Equal(["draw"], Assert.Single(saved.RoleOverrides).Added);
        Assert.Null(saved.BaselineSnapshot);
        Assert.Null(saved.BaselineActualLands);
        Assert.Null(saved.BaselineTargetLands);
        Assert.Null(saved.BaselineRoleSource);
        scenario.FlagOn = false;

        var reopened = await scenario.ProcessAsync();

        scenario.AssertCalls(true, true);
        Assert.NotNull(reopened.State!.BaselineSnapshot);
        Assert.Null(reopened.State.BaselineRoleSource);
    }

    [Fact]
    public async Task Process_FlagOffAfterOn_RebuildsBaselineAndClearsStamp()
    {
        var scenario = new BaselineScenario();
        var initial = await scenario.ProcessAsync();
        scenario.AssertCalls(true, true);
        scenario.Reopen(initial);
        scenario.FlagOn = false;

        var result = await scenario.ProcessAsync();

        scenario.AssertCalls(true, true);
        Assert.Null(result.State!.BaselineRoleSource);
        Assert.Same(result.State.BaselineSnapshot, result.CurrentSnapshot);
        Assert.Equal((await new BaselineScenario { FlagOn = false }.ProcessAsync()).SerializedStateJson,
            result.SerializedStateJson);
    }

    [Fact]
    public async Task Process_FlagOn_RolesChangedSamePool_RebuildsBaselineNotShortcut()
    {
        var scenario = new BaselineScenario();
        var initial = await scenario.ProcessAsync();
        scenario.AssertCalls(true, true);
        scenario.Reopen(initial);
        scenario.AddDrawRole = true;

        var result = await scenario.ProcessAsync();

        scenario.AssertCalls(true, true);
        Assert.NotEqual(initial.State!.BaselineRoleSource, result.State!.BaselineRoleSource);
        Assert.NotEqual(initial.CurrentSnapshot!.Metrics[0].Value, result.CurrentSnapshot!.Metrics[0].Value);
        Assert.Same(result.State.BaselineSnapshot, result.CurrentSnapshot);
    }

    [Fact]
    public async Task Process_FlagOn_DegradedRoles_BaselineNotReusedAfterRecovery()
    {
        var scenario = new BaselineScenario { Degraded = true };
        var initial = await scenario.ProcessAsync();
        scenario.AssertCalls(true, false, true);
        AssertClearedBaseline(initial);
        Assert.NotNull(initial.TransientBaseline);
        Assert.NotSame(initial.TransientBaseline.Snapshot, initial.CurrentSnapshot);
        Assert.Equal(37, initial.TransientBaseline.ActualLands);
        Assert.Equal(36.5, initial.TransientBaseline.TargetLands);
        var model = CutLabViewModel.From(scenario.Request, initial);
        Assert.NotEmpty(model.CompareRows);
        Assert.NotEmpty(Assert.Single(model.GoalRows, row => row.Kind == CutLabMetricKind.CommanderByTurn).BaselineProbability);
        scenario.Reopen(initial);
        scenario.Degraded = false;

        var result = await scenario.ProcessAsync();

        scenario.AssertCalls(true, true);
        Assert.NotNull(result.State!.BaselineRoleSource);
        Assert.Same(result.State.BaselineSnapshot, result.CurrentSnapshot);
    }

    [Fact]
    public async Task Process_FlagOnDegradedThenFlagOff_Reopen_RebuildsLegacyBaseline()
    {
        var scenario = new BaselineScenario { Degraded = true };
        var initial = await scenario.ProcessAsync();
        scenario.AssertCalls(true, false, true);
        AssertClearedBaseline(initial);
        scenario.Reopen(initial);
        scenario.FlagOn = false;

        var result = await scenario.ProcessAsync();

        scenario.AssertCalls(true, true);
        Assert.NotNull(result.State!.BaselineSnapshot);
        Assert.Null(result.State.BaselineRoleSource);
    }

    [Theory]
    [InlineData("commander")]
    [InlineData("engine")]
    [InlineData("plan")]
    [InlineData("mode")]
    public async Task Process_FlagOn_GoalOrModeChangedSameRoles_RebuildsBaseline(string change)
    {
        var scenario = new BaselineScenario();
        var initial = await scenario.ProcessAsync();
        scenario.AssertCalls(true, true);
        scenario.Reopen(initial);
        CutLabGoalSettings goals = initial.State!.Goals;
        if (change == "mode")
        {
            scenario.Request.PlayExperience = "Focused";
        }
        else
        {
            CutLabGoalSettings updatedGoals = change switch
            {
                "commander" => goals with { CommanderByTurn = goals.CommanderByTurn + 1 },
                "engine" => goals with { EngineByTurn = goals.EngineByTurn + 1 },
                "plan" => goals with { RepresentativeLineByTurn = goals.RepresentativeLineByTurn + 1 },
                _ => throw new ArgumentOutOfRangeException(nameof(change)),
            };
            scenario.Request.CutLabStateJson = CutLabStateSerializer.Serialize(initial.State with
            {
                Goals = updatedGoals,
                GoalsCustomized = true,
            });
        }

        var result = await scenario.ProcessAsync();

        scenario.AssertCalls(true, true);
        Assert.NotEqual(initial.State.BaselineRoleSource, result.State!.BaselineRoleSource);
    }

    [Fact]
    public async Task Process_FlagOn_ConsecutiveDegraded_RebuildsEachTimeNoShortcut()
    {
        var scenario = new BaselineScenario { Degraded = true };
        var initial = await scenario.ProcessAsync();
        scenario.AssertCalls(true, false, true);
        AssertClearedBaseline(initial);
        scenario.Reopen(initial);

        var result = await scenario.ProcessAsync();

        scenario.AssertCalls(true, false, true);
        AssertClearedBaseline(result);
        Assert.NotNull(result.CurrentSnapshot);
    }

    [Fact]
    public async Task Process_FlagOn_CommanderChangedSameRoles_RebuildsBaseline()
    {
        var scenario = new BaselineScenario();
        var initial = await scenario.ProcessAsync();
        scenario.AssertCalls(true, true);
        CutLabState state = initial.State!;
        string priorStamp = scenario.Simulation.SnapshotCalls[0].Roles!.BaselineStampFor(
            state.Pool, ["Different Commander"], ManabaseMode.Casual, state.Goals);
        scenario.Request.CutLabStateJson = CutLabStateSerializer.Serialize(state with { BaselineRoleSource = priorStamp });

        var result = await scenario.ProcessAsync();

        scenario.AssertCalls(true, true);
        Assert.Equal(state.BaselineRoleSource, result.State!.BaselineRoleSource);
    }

    [Fact]
    public async Task Process_FlagOn_PoolRolesProviderThrows_BaselineClearedWarningShown()
    {
        var scenario = new BaselineScenario();
        var initial = await scenario.ProcessAsync();
        scenario.AssertCalls(true, true);
        scenario.AddCut(initial.State!);
        scenario.Provider.Exception = new InvalidOperationException("pool roles unavailable");

        var result = await scenario.ProcessAsync();

        Assert.Single(scenario.Provider.Calls);
        scenario.AssertCalls(false, true);
        AssertClearedBaseline(result);
        Assert.Contains(result.Warnings, warning => warning.Contains("Baseline snapshot unavailable", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Process_FlagOff_UnstampedNullSnapshotRebuildFails_StateBytesAsToday()
    {
        var scenario = new BaselineScenario { FlagOn = false };
        var initial = await scenario.ProcessAsync();
        CutLabState prior = initial.State! with { BaselineSnapshot = null };
        string legacyBytes = CutLabStateSerializer.Serialize(prior);
        scenario.Request.CutLabStateJson = legacyBytes;
        scenario.FailBaseline = true;

        var result = await scenario.ProcessAsync();

        scenario.AssertCalls(true, false, true);
        Assert.Equal(legacyBytes, result.SerializedStateJson);
        Assert.Equal(37, result.State!.BaselineActualLands);
        Assert.Equal(36.5, result.State.BaselineTargetLands);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Process_ModeSwitchRebuildFails_OldBaselineCleared(bool initiallyOn)
    {
        var scenario = new BaselineScenario { FlagOn = initiallyOn };
        var initial = await scenario.ProcessAsync();
        scenario.AssertCalls(true, true);
        scenario.Reopen(initial);
        scenario.FlagOn = !initiallyOn;
        scenario.FailBaseline = true;

        var result = await scenario.ProcessAsync();

        scenario.AssertCalls(true, false, true);
        AssertClearedBaseline(result);
        Assert.NotNull(result.CurrentSnapshot);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Process_SerializedPriorState_StampSurvivesReconstruction(bool staysOn)
    {
        var scenario = new BaselineScenario();
        var initial = await scenario.ProcessAsync();
        scenario.AssertCalls(true, true);
        scenario.Reopen(initial);
        scenario.FlagOn = staysOn;

        var result = await scenario.ProcessAsync();

        if (staysOn)
        {
            scenario.AssertCalls(true);
            Assert.Equal(initial.State!.BaselineRoleSource, result.State!.BaselineRoleSource);
        }
        else
        {
            scenario.AssertCalls(true, true);
            Assert.Null(result.State!.BaselineRoleSource);
        }

        Assert.NotNull(result.CurrentSnapshot);
    }

    private static void AssertClearedBaseline(CutLabProcessResult result)
    {
        CutLabState persisted = CutLabStateSerializer.Deserialize(result.SerializedStateJson);
        Assert.Null(persisted.BaselineSnapshot);
        Assert.Null(persisted.BaselineActualLands);
        Assert.Null(persisted.BaselineTargetLands);
        Assert.Null(persisted.BaselineRoleSource);
        Assert.Null(result.State!.BaselineSnapshot);
        Assert.Null(result.State.BaselineActualLands);
        Assert.Null(result.State.BaselineTargetLands);
        Assert.Null(result.State.BaselineRoleSource);
    }

    private sealed class BaselineScenario : ICutLabSimMode
    {
        private const string Commander = "Atraxa, Praetors' Voice";
        private readonly CutLabPageService _service;
        private int _snapshotNumber;

        public BaselineScenario()
        {
            var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: Commander);
            Provider = new PoolRolesProvider(BuildContext);
            Simulation.SnapshotResultFactory = (_, _, trials, goals) =>
            {
                if (trials is null && FailBaseline)
                {
                    throw new InvalidOperationException("baseline unavailable");
                }

                return new CutLabSimulationResult
                {
                    Snapshot = new CutLabMetricSnapshot
                    {
                        Metrics =
                        [
                            Metric(CutLabMetricKind.CommanderByTurn, CutLabMetricFamily.CategoryByTurn, FlagOn ? ++_snapshotNumber : 10)
                                with { Label = $"Commander by turn {goals!.CommanderByTurn}" },
                        ],
                    },
                    ActualLands = 37,
                    TargetLands = 36.5,
                };
            };
            _service = new CutLabPageService(
                new FakeLoader(entries),
                new FakeResolver(BuildResolvedCards(entries)),
                new FakeBanListService([]),
                analysisContextBuilder: new FakeAnalysisContextBuilder(BuildContext),
                simulationService: Simulation,
                simMode: this,
                simRolesProvider: Provider);
        }

        public bool FlagOn { get; set; } = true;
        public bool FinalRolesOn => FlagOn;
        public bool Degraded { get; set; }
        public bool AddDrawRole { get; set; }
        public bool FailBaseline { get; set; }
        public FakeSimulationService Simulation { get; } = new();
        public PoolRolesProvider Provider { get; }
        public CutLabRequest Request { get; } = new() { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" };

        public async Task<CutLabProcessResult> ProcessAsync()
        {
            Simulation.SnapshotCalls.Clear();
            Simulation.DeltaCalls.Clear();
            Provider.Calls.Clear();
            var result = await _service.ProcessAsync(Request);
            Assert.True(result.HasResult, result.ErrorMessage);
            return result;
        }

        public void Reopen(CutLabProcessResult result)
        {
            Assert.NotNull(result.SerializedStateJson);
            Request.CutLabStateJson = result.SerializedStateJson;
        }

        public void AddCut(CutLabState state, IReadOnlyList<CutLabRoleOverride>? overrides = null)
        {
            Request.CutLabStateJson = CutLabStateSerializer.Serialize(state with
            {
                Decisions = [new CutLabDecision { CardName = "Card 001", Kind = CutLabDecisionKind.Accepted, Round = CutLabCutRoundEngine.Round1Key, Ordinal = 1 }],
                RoleOverrides = overrides ?? state.RoleOverrides,
            });
        }

        public void AssertCalls(params bool[] baselineThenDeltas)
        {
            Assert.Equal(baselineThenDeltas[..^1], Simulation.SnapshotCalls.Select(call => call.Baseline));
            Assert.Equal(baselineThenDeltas[^1] ? 1 : 0, Simulation.DeltaCalls.Count);
            foreach (var call in Simulation.SnapshotCalls.Concat(Simulation.DeltaCalls))
            {
                if (!FlagOn)
                {
                    Assert.Null(call.Roles);
                    continue;
                }

                CutLabAnalysisContext context = BuildContext(call.Pool, Request.PlayExperience, [Commander]);
                var expected = CutLabSimRoles.From(CutLabRoleOverrideApplier.Apply(context, call.Overrides ?? []));
                Assert.NotNull(call.Roles);
                Assert.Equal(expected.Fingerprint, call.Roles.Fingerprint);
                Assert.Equal(expected.Degraded, call.Roles.Degraded);
            }
        }

        private CutLabAnalysisContext BuildContext(IReadOnlyList<CutLabPoolCard> pool, string experience, IReadOnlyList<string> commanders)
        {
            CutLabAnalysisContext context = BuildAnalysisContext(pool, commanders, !Degraded, true)
                with
            { Mode = CutLabRoleAssigner.ResolveMode(experience) };
            return AddDrawRole
                ? CutLabRoleOverrideApplier.Apply(context, [new CutLabRoleOverride { Name = "Card 002", Added = ["draw"] }])
                : context;
        }
    }

    private sealed class PoolRolesProvider(
        Func<IReadOnlyList<CutLabPoolCard>, string, IReadOnlyList<string>, CutLabAnalysisContext> buildContext) : ICutLabSimRolesProvider
    {
        public List<(IReadOnlyList<CutLabPoolCard> Pool, string Experience, IReadOnlyList<string> Commanders, IReadOnlyList<CutLabRoleOverride> Overrides)> Calls { get; } = [];
        public Exception? Exception { get; set; }

        public Task<CutLabSimRoles> BuildAsync(
            IReadOnlyList<CutLabPoolCard> list,
            string playExperience,
            IReadOnlyList<string> commanderNames,
            IReadOnlyList<CutLabRoleOverride> roleOverrides,
            IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
            string? poolKey = null,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((list, playExperience, commanderNames, roleOverrides));
            return Exception is { } exception
                ? Task.FromException<CutLabSimRoles>(exception)
                : Task.FromResult(CutLabSimRoles.From(CutLabRoleOverrideApplier.Apply(
                    buildContext(list, playExperience, commanderNames), roleOverrides)));
        }
    }

    [Fact]
    public async Task ProcessAsync_PersistsBaselineSnapshotAndReusesItAsCurrentSnapshotAtIntake()
    {
        const int expectedActualLands = 37;
        const double expectedTargetLands = 36.5;
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var analysisBuilder = new FakeAnalysisContextBuilder((workingList, _, commanderNames) => BuildAnalysisContext(workingList, commanderNames));
        var simulationService = new FakeSimulationService
        {
            SnapshotResultFactory = (_, _, trialsOverride, _) => new CutLabSimulationResult
            {
                Snapshot = BuildSevenMetricSnapshot(trialsOverride is null ? 10 : 20),
                ActualLands = expectedActualLands,
                TargetLands = expectedTargetLands,
            },
            DeltasFactory = (_, candidateCardName, _, _) => BuildDeltas(candidateCardName),
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);
        var roundTrippedState = CutLabStateSerializer.Deserialize(result.SerializedStateJson);

        Assert.True(result.HasResult);
        Assert.NotNull(result.State!.BaselineSnapshot);
        Assert.Equal(7, result.State.BaselineSnapshot!.Metrics.Count);
        Assert.Same(result.State.BaselineSnapshot, result.CurrentSnapshot);
        Assert.Equal(expectedActualLands, result.CurrentActualLands);
        Assert.Equal(expectedTargetLands, result.CurrentTargetLands);
        Assert.NotNull(roundTrippedState.BaselineSnapshot);
        Assert.Equal(7, roundTrippedState.BaselineSnapshot!.Metrics.Count);
        Assert.Equal(expectedActualLands, roundTrippedState.BaselineActualLands);
        Assert.Equal(expectedTargetLands, roundTrippedState.BaselineTargetLands);
        Assert.True(result.SerializedStateJson!.Length < 256_000);
    }

    [Fact]
    public async Task ProcessAsync_ReusesPersistedBaselineLandCountsAsCurrentLandsWhenNoDecisionsExist()
    {
        const int expectedActualLands = 37;
        const double expectedTargetLands = 36.5;
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var priorState = new CutLabState
        {
            BaselineSnapshot = BuildSevenMetricSnapshot(10),
            BaselineActualLands = expectedActualLands,
            BaselineTargetLands = expectedTargetLands,
        };
        var analysisBuilder = new FakeAnalysisContextBuilder((workingList, _, commanderNames) => BuildAnalysisContext(workingList, commanderNames));
        var simulationService = new FakeSimulationService
        {
            SnapshotResultFactory = (_, _, _, _) => throw new InvalidOperationException("current snapshot should not be rebuilt"),
            DeltasFactory = (_, candidateCardName, _, _) => BuildDeltas(candidateCardName),
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.NotNull(result.State!.BaselineSnapshot);
        Assert.Same(result.State.BaselineSnapshot, result.CurrentSnapshot);
        Assert.Equal(expectedActualLands, result.CurrentActualLands);
        Assert.Equal(expectedTargetLands, result.CurrentTargetLands);
    }

    [Theory]
    [InlineData(102)]
    [InlineData(101)]
    public async Task ProcessAsync_ChangedGoalWithoutDecisions_RecalculatesCurrentProbability(int nonCommanderCount)
    {
        var entries = BuildPoolEntries(nonCommanderCount, "Atraxa, Praetors' Voice");
        var simulationService = new FakeSimulationService
        {
            SnapshotFactory = (_, _, _, goals) => new CutLabMetricSnapshot
            {
                Metrics =
                [
                    Metric(CutLabMetricKind.CommanderByTurn, CutLabMetricFamily.CategoryByTurn, goals!.CommanderByTurn * 10)
                        with { Label = $"Commander by turn {goals.CommanderByTurn}" },
                ],
            },
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(BuildResolvedCards(entries)),
            new FakeBanListService([]),
            analysisContextBuilder: new FakeAnalysisContextBuilder((pool, _, commanders) => BuildAnalysisContext(pool, commanders)),
            simulationService: simulationService);
        var request = new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" };
        var initial = await service.ProcessAsync(request);
        Assert.True(initial.HasResult, initial.ErrorMessage);
        Assert.Equal(nonCommanderCount + 1, initial.State!.Pool.Sum(card => card.Quantity));
        var updated = initial.State with
        {
            Goals = initial.State!.Goals with { CommanderByTurn = 6 },
            GoalsCustomized = true,
        };
        request.CutLabStateJson = CutLabStateSerializer.Serialize(updated);

        var result = await service.ProcessAsync(request);
        var row = Assert.Single(CutLabViewModel.From(request, result).GoalRows, row => row.Kind == CutLabMetricKind.CommanderByTurn);

        Assert.Empty(result.State!.Decisions);
        Assert.Equal("Commander by turn 6", row.Label);
        Assert.Equal("60.0%", row.CurrentProbability);
        Assert.Empty(row.BaselineProbability);
        Assert.Empty(row.DeltaValueToken);
        Assert.Equal(initial.State.BaselineSnapshot!.Metrics, result.State.BaselineSnapshot!.Metrics);
    }

    [Fact]
    public async Task ProcessAsync_BaselineFailure_FailsOpenAndKeepsResult()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var analysisBuilder = new FakeAnalysisContextBuilder((workingList, _, commanderNames) => BuildAnalysisContext(workingList, commanderNames));
        var simulationService = new FakeSimulationService
        {
            BuildSnapshotException = new InvalidOperationException("baseline down"),
            ComputeProposalDeltasException = new InvalidOperationException("deltas down"),
        };
        var logger = new FakeLogger<CutLabPageService>();
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService,
            logger: logger);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.Null(result.State!.BaselineSnapshot);
        Assert.Contains(result.Warnings, warning => warning.Contains("Baseline snapshot unavailable", StringComparison.Ordinal));
        Assert.Contains(logger.Warnings, warning => warning.Contains("baseline snapshot failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessAsync_ProvidesRoundPlanInitialDeltasAndCurrentSnapshotServerSide()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var analysisBuilder = new FakeAnalysisContextBuilder((workingList, _, commanderNames) => BuildAnalysisContext(workingList, commanderNames));
        var simulationService = new FakeSimulationService
        {
            SnapshotFactory = (_, _, trialsOverride, _) => BuildSevenMetricSnapshot(trialsOverride is null ? 10 : 20),
            DeltasFactory = (_, candidateCardName, _, _) => BuildDeltas(candidateCardName),
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.NotNull(result.RoundPlan);
        Assert.NotNull(result.RoundPlan!.NextProposal);
        Assert.Equal(21, result.RoundPlan.CardsRemainingToTarget);
        Assert.NotNull(result.InitialProposalDeltas);
        Assert.Equal(result.RoundPlan.NextProposal!.CardName, result.InitialProposalDeltas!.CardName);
        Assert.NotNull(result.CurrentSnapshot);
    }

    [Fact]
    public async Task BuildFindingsAndRoundPlan_InteractionFloor_AcceptedCutHoldsRemainingInteraction()
    {
        IReadOnlyDictionary<string, int> floors = CutLabFloorDefaults.ResolveDefaults(
            3, "", 4, [], null, null, null, []).ToDictionary(floor => floor.Role, floor => floor.DefaultValue);
        int floor = floors["interaction-targeted"];
        Assert.True(floor > 0);
        CutLabPoolCard[] pool =
        [
            new() { Name = "Remaining", Quantity = floor, TypeLine = "Instant" },
            new() { Name = "Accepted", Quantity = 1, TypeLine = "Instant" },
            new() { Name = "Locked filler", Quantity = 100, TypeLine = "Land", IsLocked = true },
            new() { Name = "Anchor", Quantity = 1, TypeLine = "Artifact", IsLocked = true },
        ];
        var resolver = new FakeResolver([
            Spell("Remaining", "Instant", oracleText: "Exile target creature.", cmc: 1),
            Spell("Accepted", "Instant", oracleText: "Exile target creature.", cmc: 1),
            Spell("Locked filler", "Land"),
            Spell("Anchor", "Artifact"),
        ]);
        var builder = new CutLabAnalysisContextBuilder(resolver, new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()));
        CutLabDecision[] decisions =
        [
            new() { CardName = "Accepted", Kind = CutLabDecisionKind.Accepted,
                Round = CutLabCutRoundEngine.Round2Key, Ordinal = 1 },
        ];
        Dictionary<string, CutLabPlanAffinity> affinities = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Anchor"] = new([], 1),
        };
        CutLabAnalysisContext before = await builder.BuildAsync(pool, "", []);
        Assert.Equal(floor + 1, before.RoleCounts["interaction-targeted"]);
        var initial = CutLabCutRoundEngine.BuildFindingsAndRoundPlan(
            pool, before, floors, [], twinsEnabled: false, planAffinities: affinities, checkedCommanderThemesAvailable: false);
        Assert.All(initial.RoundPlan.Queue, item => Assert.Equal(CutLabCutRoundEngine.Round2Key, item.RoundKey));

        IReadOnlyList<CutLabPoolCard> working = CutLabWorkingList.Derive(pool, decisions);
        CutLabAnalysisContext after = await builder.BuildAsync(working, "", []);
        Assert.Equal(floor, after.RoleCounts["interaction-targeted"]);
        var result = CutLabCutRoundEngine.BuildFindingsAndRoundPlan(
            working, after, floors, decisions, twinsEnabled: false, planAffinities: affinities, checkedCommanderThemesAvailable: false);

        CutLabRoundQueueItem remaining = Assert.Single(result.RoundPlan.Queue);
        Assert.Equal("Remaining", remaining.CardName);
        Assert.Equal(CutLabCutRoundEngine.Round3Key, remaining.RoundKey);
    }

    [Fact]
    public async Task ProcessAsync_WithAcceptedCutsAtTarget_ReturnsNothingToCutPlan()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var priorState = new CutLabState
        {
            Decisions = Enumerable.Range(1, 21)
                .Select(index => new CutLabDecision
                {
                    CardName = $"Card {index:000}",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = index,
                })
                .ToArray(),
            BaselineSnapshot = BuildSevenMetricSnapshot(10),
        };
        var analysisBuilder = new FakeAnalysisContextBuilder((workingList, _, commanderNames) => BuildAnalysisContext(workingList, commanderNames));
        var simulationService = new FakeSimulationService
        {
            SnapshotFactory = (_, _, _, _) => BuildSevenMetricSnapshot(20),
            DeltasFactory = (_, candidateCardName, _, _) => BuildDeltas(candidateCardName),
        };
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.NotNull(result.RoundPlan);
        Assert.Null(result.RoundPlan!.NextProposal);
        Assert.Equal(0, result.RoundPlan.CardsRemainingToTarget);
        Assert.Null(result.InitialProposalDeltas);
    }

    [Fact]
    public async Task ProcessAsync_CurrentSnapshotAndDeltasFailure_FailsOpenOnDecisionRender()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var priorState = new CutLabState
        {
            Decisions =
            [
                new CutLabDecision
                {
                    CardName = "Card 001",
                    Kind = CutLabDecisionKind.Accepted,
                    Round = CutLabCutRoundEngine.Round1Key,
                    Ordinal = 1,
                },
            ],
            BaselineSnapshot = BuildSevenMetricSnapshot(10),
        };
        var analysisBuilder = new FakeAnalysisContextBuilder((workingList, _, commanderNames) => BuildAnalysisContext(workingList, commanderNames));
        var simulationService = new FakeSimulationService
        {
            BuildSnapshotException = new InvalidOperationException("snapshot down"),
            ComputeProposalDeltasException = new InvalidOperationException("deltas down"),
        };
        var logger = new FakeLogger<CutLabPageService>();
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService,
            logger: logger);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.Null(result.CurrentSnapshot);
        Assert.Null(result.InitialProposalDeltas);
        Assert.Contains(result.Warnings, warning => warning.Contains("Current working snapshot unavailable", StringComparison.Ordinal));
        Assert.Contains(result.Warnings, warning => warning.Contains("Proposal delta preview unavailable", StringComparison.Ordinal));
        Assert.Contains(logger.Warnings, warning => warning.Contains("current working snapshot failed", StringComparison.Ordinal));
        Assert.Contains(logger.Warnings, warning => warning.Contains("proposal deltas failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessAsync_DecisionRoundTripWithWarmCache_PerformsZeroAdditionalLiveResolves()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var resolver = new CountingNormalizerResolver(cards);
        var cache = new CutLabResolvedCardCache();
        var simulationService = new CutLabSimulationService(
            cache,
            new CutLabDeltaCache(),
            resolver,
            NullLogger<CutLabSimulationService>.Instance);
        var analysisBuilder = new CutLabAnalysisContextBuilder(
            resolver,
            cache,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new FakeSpellbookService(),
            new FakeCategoryKnowledgeStore());
        var service = new CutLabPageService(
            new FakeLoader(entries),
            resolver,
            new FakeBanListService([]),
            new FakeManabaseBaselineProvider(),
            new FakeCedhLandBaselineProvider(),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            PlayExperience = "Focused",
        };

        CutLabProcessResult intake = await service.ProcessAsync(request);
        int callsAfterIntake = resolver.ResolveSingleCallsByName.Values.Sum();
        CutLabState state = CutLabStateSerializer.Deserialize(intake.SerializedStateJson);
        state = CutLabDecisionApplier.Apply(state, "Card 001", CutLabDecideAction.Accept, CutLabCutRoundEngine.Round1Key);
        request.CutLabStateJson = CutLabStateSerializer.Serialize(state);

        CutLabProcessResult afterDecision = await service.ProcessAsync(request);

        Assert.True(afterDecision.HasResult);
        Assert.Equal(callsAfterIntake, resolver.ResolveSingleCallsByName.Values.Sum());
    }

    [Fact]
    public async Task ProcessAsync_ColdIntakeWithOneHundredTwentyDistinctCards_UsesTwoCollectionBatches()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 119, commanderName: "Focused Commander");
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{U}{B}", oracleText: "Whenever you cast your second spell each turn, draw a card.", power: "3", cmc: 3),
        ];
        cards.AddRange(Enumerable.Range(1, 119).Select(index => Spell($"Card {index:000}", "Artifact", manaCost: "{2}", cmc: 2)));
        var resolver = new CountingNormalizerResolver(cards);
        var cache = new CutLabResolvedCardCache();
        var simulationService = new CutLabSimulationService(
            cache,
            new CutLabDeltaCache(),
            resolver,
            NullLogger<CutLabSimulationService>.Instance);
        var analysisBuilder = new CutLabAnalysisContextBuilder(
            resolver,
            cache,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new FakeSpellbookService(),
            new FakeCategoryKnowledgeStore());
        var service = new CutLabPageService(
            new FakeLoader(entries),
            resolver,
            new FakeBanListService([]),
            new FakeManabaseBaselineProvider(),
            new FakeCedhLandBaselineProvider(),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService);

        var result = await service.ProcessAsync(new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            PlayExperience = "cEDH",
        });

        Assert.True(result.HasResult);
        Assert.Equal(2, resolver.ExecuteCollectionCalls);
        Assert.Empty(resolver.ResolveSingleCallsByName);
    }

    private const string FlavorName = "Dol Amroth";
    private const string OracleName = "Minamo, School at Water's Edge";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessAsync_ReturnedFlavorMapping_DeduplicatesOracleNameAcrossBoards(bool recoverDuringBuild)
    {
        var entries = BuildPoolEntries(nonCommanderCount: 100, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        cards.Add(Spell(OracleName, "Land"));
        entries.Add(Entry(FlavorName, "mainboard"));
        entries.Add(Entry(OracleName, "sideboard"));

        ScryfallCardData[] resolvedCards = cards.Select(ScryfallCardDataMapper.ToCardData).ToArray();
        var oracleNamesByRequest = new Dictionary<string, string>(CutLabCardNames.Comparer)
        {
            [CutLabCardNames.Normalize(FlavorName)] = OracleName,
        };
        var analysisBuilder = new FakeAnalysisContextBuilder((workingList, playExperience, commanderNames) =>
        {
            CutLabAnalysisContext context = BuildAnalysisContext(workingList, commanderNames) with
            {
                ResolvedCards = resolvedCards,
            };
            return recoverDuringBuild && playExperience.Length == 0
                ? context
                : context with { OracleNamesByRequest = oracleNamesByRequest };
        });
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder,
            simulationService: new FakeSimulationService());

        CutLabProcessResult result = await service.ProcessAsync(new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            IncludeSideboard = true,
            PlayExperience = "Focused",
        });

        Assert.True(result.HasResult, result.ErrorMessage);
        Assert.Equal(recoverDuringBuild ? 2 : 1, analysisBuilder.BuildCalls);
        Assert.Equal(101, result.CardCount);
        Assert.Equal(1, Assert.Single(result.State!.Pool, card => card.Name == OracleName).Quantity);
        Assert.DoesNotContain(result.State.Pool, card => card.Name == FlavorName);
        Assert.Equal("mainboard", Assert.Single(result.State.OriginalEntries, entry => entry.Name == OracleName).Board);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("could not be looked up", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessAsync_FlavorName_CanonicalizesIntakeAndBuildsCurrentSnapshot()
    {
        CutLabProcessResult result = await ProcessFlavorNamePoolAsync(Entry(FlavorName, "mainboard", "ltr", "357"));

        Assert.True(result.HasResult);
        Assert.Contains(result.State!.Pool, card => card.Name == OracleName);
        Assert.DoesNotContain(result.State.Pool, card => card.Name == FlavorName);
        Assert.DoesNotContain(result.State.OriginalEntries, entry => entry.Name == FlavorName);
        var original = Assert.Single(result.State.OriginalEntries, entry => entry.Name == OracleName);
        Assert.Equal("ltr", original.SetCode);
        Assert.Equal("357", original.CollectorNumber);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("could not be looked up", StringComparison.Ordinal)
            && (warning.Contains(FlavorName, StringComparison.Ordinal) || warning.Contains(OracleName, StringComparison.Ordinal)));
        Assert.NotNull(result.CurrentSnapshot);
        Assert.NotEmpty(result.CurrentSnapshot.Metrics);
        Assert.NotNull(result.InitialProposalDeltas);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("unavailable", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ProcessAsync_FlavorNameInMainboard_DeduplicatesOracleNameInSideboard()
    {
        CutLabProcessResult result = await ProcessFlavorNamePoolAsync(
            Entry(FlavorName, "mainboard"),
            Entry(OracleName, "sideboard"));

        Assert.True(result.HasResult, result.ErrorMessage);
        Assert.Equal(101, result.CardCount);
        Assert.Equal(0, result.BoardCounts.SideboardCount);
        Assert.Equal(1, Assert.Single(result.State!.Pool, card => card.Name == OracleName).Quantity);
        var original = Assert.Single(result.State.OriginalEntries, entry => entry.Name == OracleName);
        Assert.Equal("mainboard", original.Board);
    }

    [Fact]
    public async Task ProcessAsync_FlavorNameInSideboard_PreservesBoard()
    {
        CutLabProcessResult result = await ProcessFlavorNamePoolAsync(Entry(FlavorName, "sideboard"));

        Assert.True(result.HasResult);
        Assert.Contains(result.State!.Pool, card => card.Name == OracleName);
        var original = Assert.Single(result.State.OriginalEntries, entry => entry.Name == OracleName);
        Assert.Equal("sideboard", original.Board);
    }

    [Fact]
    public async Task ProcessAsync_FlavorAndOracleNames_MergePoolQuantities()
    {
        CutLabProcessResult result = await ProcessFlavorNamePoolAsync(
            Entry(FlavorName, "mainboard") with { Quantity = 2 },
            Entry(OracleName, "mainboard") with { Quantity = 3 });

        Assert.True(result.HasResult);
        Assert.DoesNotContain(result.State!.Pool, card => card.Name == FlavorName);
        Assert.Equal(5, Assert.Single(result.State.Pool, card => card.Name == OracleName).Quantity);
    }

    [Fact]
    public async Task ProcessAsync_DfcFrontFaceAndFlavorName_PreservesFrontFaceAndCanonicalizesFlavorName()
    {
        const string frontFaceName = "Malakir Rebirth";
        const string fullName = "Malakir Rebirth // Malakir Mire";
        CutLabProcessResult result = await ProcessFlavorNamePoolAsync(
            Spell(fullName, "Instant", manaCost: "{B}", cmc: 1),
            Entry(frontFaceName, "mainboard"),
            Entry(FlavorName, "mainboard"));

        Assert.True(result.HasResult);
        Assert.Contains(result.State!.Pool, card => card.Name == frontFaceName);
        Assert.DoesNotContain(result.State.Pool, card => card.Name == fullName);
        Assert.Contains(result.State.OriginalEntries, entry => entry.Name == frontFaceName);
        Assert.DoesNotContain(result.State.OriginalEntries, entry => entry.Name == fullName);
        Assert.Contains(result.State.Pool, card => card.Name == OracleName);
        Assert.DoesNotContain(result.State.Pool, card => card.Name == FlavorName);
        Assert.Contains(result.State.OriginalEntries, entry => entry.Name == OracleName);
        Assert.DoesNotContain(result.State.OriginalEntries, entry => entry.Name == FlavorName);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("could not be looked up", StringComparison.Ordinal)
            && warning.Contains(frontFaceName, StringComparison.Ordinal));
    }

    private static Task<CutLabProcessResult> ProcessFlavorNamePoolAsync(params DeckEntry[] additionalEntries)
        => ProcessFlavorNamePoolAsync(null, additionalEntries);

    private static async Task<CutLabProcessResult> ProcessFlavorNamePoolAsync(
        ScryfallCard? additionalCard,
        params DeckEntry[] additionalEntries)
    {
        var entries = BuildPoolEntries(nonCommanderCount: 100, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        cards.Add(Spell(OracleName, "Land", set: "ltr", collectorNumber: "357"));
        if (additionalCard is not null)
        {
            cards.Add(additionalCard);
        }

        entries.AddRange(additionalEntries);
        var resolver = new CountingNormalizerResolver(cards) { FallbackAlias = (FlavorName, OracleName) };
        var cache = new CutLabResolvedCardCache();
        var simulationService = new CutLabSimulationService(
            cache,
            new CutLabDeltaCache(),
            resolver,
            NullLogger<CutLabSimulationService>.Instance);
        var analysisBuilder = new CutLabAnalysisContextBuilder(
            resolver,
            cache,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new FakeSpellbookService(),
            new FakeCategoryKnowledgeStore());
        var service = new CutLabPageService(
            new FakeLoader(entries),
            resolver,
            new FakeBanListService([]),
            new FakeManabaseBaselineProvider(),
            new FakeCedhLandBaselineProvider(),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService);

        return await service.ProcessAsync(new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            IncludeSideboard = true,
            PlayExperience = "Focused",
        });
    }

    [Fact]
    public async Task ProcessAsync_IntakeWithOneUnresolvableCard_FallsBackOnceAndDoesNotRefetchKnownMissingOnRepeatBuild()
    {
        List<DeckEntry> entries =
        [
            Entry("Focused Commander", "commander"),
            Entry("Island", "mainboard") with { Quantity = 40 },
            Entry("Swamp", "mainboard") with { Quantity = 20 },
            Entry("Arcane Signet", "mainboard") with { Quantity = 10 },
            Entry("Sol Ring", "mainboard") with { Quantity = 10 },
            Entry("Value Engine", "mainboard") with { Quantity = 10 },
            Entry("Combo Tutor", "mainboard") with { Quantity = 10 },
            Entry("Fast Interaction", "mainboard") with { Quantity = 8 },
            Entry("Closing Threat", "mainboard") with { Quantity = 6 },
            Entry("Typo Card", "mainboard") with { Quantity = 7 },
        ];
        List<ScryfallCard> cards =
        [
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{U}{B}", oracleText: "Whenever you cast your second spell each turn, draw a card.", power: "3", cmc: 3),
            Spell("Island", "Basic Land — Island", oracleText: "{T}: Add {U}."),
            Spell("Swamp", "Basic Land — Swamp", oracleText: "{T}: Add {B}."),
            Spell("Arcane Signet", "Artifact", manaCost: "{2}", oracleText: "{T}: Add one mana of any color in your commander's color identity.", cmc: 2),
            Spell("Sol Ring", "Artifact", manaCost: "{1}", oracleText: "{T}: Add {C}{C}.", cmc: 1),
            Spell("Value Engine", "Enchantment", manaCost: "{1}{U}", oracleText: "At the beginning of your upkeep, draw a card.", cmc: 2),
            Spell("Combo Tutor", "Sorcery", manaCost: "{1}{B}", oracleText: "Search your library for a card, put that card into your hand, then shuffle.", cmc: 2),
            Spell("Fast Interaction", "Instant", manaCost: "{U}", oracleText: "Counter target spell.", cmc: 1),
            Spell("Closing Threat", "Creature — Leviathan", manaCost: "{5}{U}", oracleText: "Whenever this creature attacks, creatures you control get +6/+6 until end of turn.", power: "6", cmc: 6),
        ];
        var resolver = new CountingNormalizerResolver(cards);
        var cache = new CutLabResolvedCardCache();
        var simulationService = new CutLabSimulationService(
            cache,
            new CutLabDeltaCache(),
            resolver,
            NullLogger<CutLabSimulationService>.Instance);
        var analysisBuilder = new CutLabAnalysisContextBuilder(
            resolver,
            cache,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new FakeSpellbookService(),
            new FakeCategoryKnowledgeStore());
        var service = new CutLabPageService(
            new FakeLoader(entries),
            resolver,
            new FakeBanListService([]),
            new FakeManabaseBaselineProvider(),
            new FakeCedhLandBaselineProvider(),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService);

        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            PlayExperience = "cEDH",
        };

        var first = await service.ProcessAsync(request);
        var second = await service.ProcessAsync(request);

        Assert.True(first.HasResult);
        Assert.True(second.HasResult);
        Assert.Equal(1, resolver.ExecuteCollectionCalls);
        Assert.Single(resolver.ResolveSingleCallsByName);
        Assert.Equal(1, resolver.ResolveSingleCallsByName["typo card"]);
    }

    [Fact]
    public async Task ProcessAsync_ConfirmedMissingCardOnly_DoesNotIssueRecoveryRetry()
    {
        List<DeckEntry> entries =
        [
            Entry("Atraxa, Praetors' Voice", "commander"),
            Entry("Island", "mainboard") with { Quantity = 40 },
            Entry("Swamp", "mainboard") with { Quantity = 20 },
            Entry("Card 001", "mainboard") with { Quantity = 10 },
            Entry("Card 002", "mainboard") with { Quantity = 10 },
            Entry("Card 003", "mainboard") with { Quantity = 10 },
            Entry("Card 004", "mainboard") with { Quantity = 8 },
            Entry("Card 005", "mainboard") with { Quantity = 6 },
            Entry("Confirmed Missing Card", "mainboard") with { Quantity = 7 },
        ];
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => string.Equals(card.Name, "Confirmed Missing Card", StringComparison.OrdinalIgnoreCase));
        var resolver = new CountingNormalizerResolver(cards);
        var cache = new CutLabResolvedCardCache();
        var simulationService = new CutLabSimulationService(
            cache,
            new CutLabDeltaCache(),
            resolver,
            NullLogger<CutLabSimulationService>.Instance);
        var analysisBuilder = new CutLabAnalysisContextBuilder(
            resolver,
            cache,
            new ScryfallReferenceResolver(resolver, new ScryfallCollectionCardCache()),
            new FakeSpellbookService(),
            new FakeCategoryKnowledgeStore());
        var service = new CutLabPageService(
            new FakeLoader(entries),
            resolver,
            new FakeBanListService([]),
            new FakeManabaseBaselineProvider(),
            new FakeCedhLandBaselineProvider(),
            analysisContextBuilder: analysisBuilder,
            simulationService: simulationService);

        var result = await service.ProcessAsync(
            new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool", PlayExperience = "cEDH" });

        Assert.True(result.HasResult);
        Assert.Equal(1, resolver.ExecuteCollectionCalls);
        Assert.Contains(result.Warnings, warning => warning.Contains("could not be looked up", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessAsync_RateLimitSpanningBothEarlyPasses_StillResolvesCommanderAfterBuildRecovery()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var resolver = new FakeResolver(BuildResolvedCards(entries))
        {
            TransientCollectionFailures = 2,
        };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));

        var result = await service.ProcessAsync(
            new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.False(result.CommanderSelectionRequired);
        Assert.Equal("Atraxa, Praetors' Voice", Assert.Single(result.State!.Pool, card => card.IsCommander).Name);
        Assert.DoesNotContain("Card 001", result.CommanderChoices);
    }

    [Fact]
    public async Task ProcessAsync_MaxSizePoolWithRateLimitSpanningBothPasses_IsNotRejectedForCardCount()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 150, commanderName: "Atraxa, Praetors' Voice");
        var resolver = new FakeResolver(BuildResolvedCards(entries))
        {
            TransientCollectionFailures = 2,
        };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));

        var result = await service.ProcessAsync(
            new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.Null(result.ErrorMessage);
        Assert.True(result.HasResult);
        Assert.False(result.CommanderSelectionRequired);
    }

    [Fact]
    public async Task ProcessAsync_OversizedPoolWithRateLimitSpanningBothPasses_IsRejectedAfterRecovery()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 151, commanderName: "Atraxa, Praetors' Voice");
        var resolver = new FakeResolver(BuildResolvedCards(entries))
        {
            TransientCollectionFailures = 2,
        };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));

        var result = await service.ProcessAsync(
            new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.Equal(
            "This pool has 151 non-commander cards — over Cut Lab's 150 max. Main 151 · Sideboard 0 · Considering/Maybe 0.",
            result.ErrorMessage);
        Assert.False(result.HasResult);
    }

    [Fact]
    public async Task ProcessAsync_OversizedPoolWithFlaggedIneligibleCommander_IsRejected()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 151, commanderName: "Ineligible Commander");
        var cards = BuildResolvedCards(entries);
        cards.RemoveAll(card => string.Equals(card.Name, "Ineligible Commander", StringComparison.OrdinalIgnoreCase));
        cards.Add(Spell("Ineligible Commander", "Artifact"));
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(cards), new FakeBanListService([]));

        var result = await service.ProcessAsync(
            new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.Equal(
            "No commander was identified. Add a Commander section and retry. Cut Lab supports at most 150 non-commander cards.",
            result.ErrorMessage);
        Assert.False(result.HasResult);
    }

    [Fact]
    public async Task ProcessAsync_RateLimitWithQuantityAdjustmentsAndNoDecisions_StillRecoversCommander()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 101, commanderName: "Atraxa, Praetors' Voice");
        var resolver = new FakeResolver(BuildResolvedCards(entries))
        {
            TransientCollectionFailures = 2,
        };
        var service = new CutLabPageService(new FakeLoader(entries), resolver, new FakeBanListService([]));
        var priorState = new CutLabState
        {
            QuantityAdjustments =
            [
                new CutLabQuantityAdjustment
                {
                    Name = "Card 001",
                    Delta = -1,
                },
            ],
        };

        var result = await service.ProcessAsync(
            new CutLabRequest
            {
                DeckInputSource = DeckInputSource.PasteText,
                DeckText = "pool",
                CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
            });

        Assert.False(result.CommanderSelectionRequired);
        Assert.Equal("Atraxa, Praetors' Voice", Assert.Single(result.State!.Pool, card => card.IsCommander).Name);
    }

    [Theory]
    [InlineData("round-2", false, true, 0, "No structural finding flags this card, but it is off your plan.")]
    [InlineData("round-3", false, true, 0, "No structural finding flags this card — it's a preference call.")]
    [InlineData("round-2", false, false, 0, "No structural finding flags this card — it's a preference call.")]
    [InlineData("round-2", true, true, 0, "No structural finding flags this card — it's a preference call.")]
    [InlineData("infrastructure", false, true, 0, "Consider mana base and staples after other cut candidates.")]
    [InlineData("second-pass-deferred", false, true, 0, "No structural finding flags this card — it's a preference call.")]
    [InlineData("second-pass-rejected", false, true, 0, "No structural finding flags this card — it's a preference call.")]
    [InlineData("round-2", false, true, 1, "Flagged by 1 finding kind(s):")]
    public void From_ProposalEvidence_UsesOffPlanSentenceOnlyForEligibleRound2(string round, bool themes, bool signal, int count, string expected)
    {
        foreach (bool withDeltas in new[] { false, true })
        {
            var result = new CutLabProcessResult
            {
                HasResult = true,
                State = new CutLabState { Pool = [new CutLabPoolCard { Name = "Candidate", Quantity = 1 }] },
                Findings = new CutLabStructuralFindingsResult([], true, true),
                RoundPlan = new CutLabRoundPlan
                {
                    Queue = [],
                    NextProposal = new CutLabRoundQueueItem("Candidate", round, "Round", count, [], themes, signal),
                    CardsRemainingToTarget = 1,
                },
                InitialProposalDeltas = withDeltas ? BuildDeltas("Candidate") : null,
            };

            Assert.Equal(expected, CutLabViewModel.From(new CutLabRequest(), result).Proposal.FindingSummary);
        }
    }

    [Theory]
    [InlineData(true, "round-2", "No structural finding flags this card, but it is off your plan.")]
    [InlineData(false, "round-3", "No structural finding flags this card — it's a preference call.")]
    public async Task BuildPatch_ProposalEvidence_UsesServerSentence(bool signal, string expectedRound, string expected)
    {
        var state = new CutLabState
        {
            Pool = [new CutLabPoolCard { Name = "Candidate", Quantity = 1 }, new CutLabPoolCard { Name = "On Plan", Quantity = 101 }],
        };
        var builder = new CutLabUiPatchBuilder(
            new FakeAnalysisContextBuilder((workingList, _, commanderNames) => BuildAnalysisContext(workingList, commanderNames)),
            new FakeSimulationService(),
            new CutLabFloorResolver(null, null, null, null));
        var affinities = new Dictionary<string, CutLabPlanAffinity>
        {
            [CutLabCardNames.Normalize("On Plan")] = new CutLabPlanAffinity([], signal ? 1 : 0),
        };

        CutLabUiPatchDto patch = await builder.BuildAsync(state, "cEDH", [], false, planAffinities: affinities);

        Assert.NotNull(patch.NextProposal);
        Assert.Equal("Candidate", patch.NextProposal.CardName);
        Assert.Equal(expectedRound, patch.NextProposal.RoundKey);
        using var json = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(patch.NextProposal));
        Assert.True(json.RootElement.TryGetProperty("FindingSummary", out var summary), "Next-proposal payload must carry FindingSummary.");
        Assert.Equal(expected, summary.GetString());
    }

    [Theory]
    [InlineData(false, true, "Cards with one reason to cut: a stranded subtheme, or off your plan.")]
    [InlineData(true, true, "On-theme cards in a stranded subtheme.")]
    [InlineData(false, false, "Cards in a stranded subtheme.")]
    public void From_WhenProposalDeltasUnavailable_StillBuildsProposalCardWithFallbackMessage(bool themesAvailable, bool planSignalAvailable, string expectedBody)
    {
        var request = new CutLabRequest();
        var result = new CutLabProcessResult
        {
            HasResult = true,
            State = new CutLabState
            {
                Pool =
                [
                    new CutLabPoolCard
                    {
                        Name = "Arcane Signet",
                        Quantity = 1,
                    },
                ],
            },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
            Findings = new CutLabStructuralFindingsResult([], true, true),
            RoundPlan = new CutLabRoundPlan
            {
                Queue =
                [
                    new CutLabRoundQueueItem("Arcane Signet", CutLabCutRoundEngine.Round2Key, CutLabCutRoundEngine.Round2Label, 1, [], themesAvailable, planSignalAvailable),
                ],
                NextProposal = new CutLabRoundQueueItem("Arcane Signet", CutLabCutRoundEngine.Round2Key, CutLabCutRoundEngine.Round2Label, 1, [], themesAvailable, planSignalAvailable),
                CardsRemainingToTarget = 1,
                CheckedCommanderThemesAvailable = themesAvailable,
            },
            InitialProposalDeltas = null,
        };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        Assert.True(model.Proposal.HasProposal);
        Assert.Equal("Arcane Signet", model.Proposal.CardName);
        Assert.Equal("Couldn't recalculate this cut — nothing changed. Try again.", model.Proposal.DeltaUnavailableMessage);
        Assert.Equal(expectedBody, model.Proposal.RoundBannerBody);
    }

    [Fact]
    public void From_UsesAuthoritativeMetricUnitForProposalAndCompareDeltas()
    {
        var request = new CutLabRequest();
        var result = new CutLabProcessResult
        {
            HasResult = true,
            State = new CutLabState
            {
                Pool =
                [
                    new CutLabPoolCard
                    {
                        Name = "Arcane Signet",
                        Quantity = 1,
                    },
                ],
                BaselineSnapshot = new CutLabMetricSnapshot
                {
                    Metrics =
                    [
                        new CutLabMetricValue
                        {
                            Kind = CutLabMetricKind.Screw,
                            Family = CutLabMetricFamily.FloodScrewCurveRisk,
                            Label = "Screw",
                            Value = 10,
                            Unit = CutLabMetricUnit.Percent,
                        },
                    ],
                },
            },
            CurrentSnapshot = new CutLabMetricSnapshot
            {
                Metrics =
                [
                    new CutLabMetricValue
                    {
                        Kind = CutLabMetricKind.Screw,
                        Family = CutLabMetricFamily.FloodScrewCurveRisk,
                        Label = "Screw",
                        Value = 13,
                        Unit = CutLabMetricUnit.Percent,
                    },
                ],
            },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
            Findings = new CutLabStructuralFindingsResult([], true, true),
            RoundPlan = new CutLabRoundPlan
            {
                Queue =
                [
                    new CutLabRoundQueueItem("Arcane Signet", CutLabCutRoundEngine.Round2Key, CutLabCutRoundEngine.Round2Label, 0, []),
                ],
                NextProposal = new CutLabRoundQueueItem("Arcane Signet", CutLabCutRoundEngine.Round2Key, CutLabCutRoundEngine.Round2Label, 0, []),
                CardsRemainingToTarget = 1,
            },
            InitialProposalDeltas = new CutLabProposalDeltas
            {
                CardName = "Arcane Signet",
                ChangedFamilyCount = 1,
                Deltas =
                [
                    new CutLabMetricDelta
                    {
                        Kind = CutLabMetricKind.Screw,
                        Family = CutLabMetricFamily.FloodScrewCurveRisk,
                        Label = "Screw",
                        Before = 10,
                        After = 13,
                        Delta = 3,
                        Unit = CutLabMetricUnit.Percent,
                        Direction = CutLabMetricDirection.Up,
                        IsMeaningful = true,
                    },
                ],
            },
        };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        Assert.Equal("3.0%", Assert.Single(model.Proposal.ChangedDeltaLines).FormattedValueToken);
        Assert.Equal("3.0%", Assert.Single(model.CompareRows).DeltaValueToken);
    }

    [Fact]
    public async Task ProcessAsync_SpellbookFailure_FailsOpenAndLogsWarning()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var logger = new FakeLogger<CutLabAnalysisContextBuilder>();
        var sharedCardResolver2 = new FakeResolver(cards);
        var analysisBuilder = new CutLabAnalysisContextBuilder(
            sharedCardResolver2,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver2, new ScryfallCollectionCardCache()),
            new FakeSpellbookService { Exception = new InvalidOperationException("spellbook down") },
            new FakeCategoryKnowledgeStore(),
            logger);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.False(result.ComboDataAvailable);
        Assert.True(result.CategoryDataAvailable);
        Assert.Contains(logger.Warnings, warning => warning.Contains("Commander Spellbook fetch failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessAsync_CategoryLookupFailure_FailsOpenAndLogsWarning()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var logger = new FakeLogger<CutLabAnalysisContextBuilder>();
        var sharedCardResolver3 = new FakeResolver(cards);
        var analysisBuilder = new CutLabAnalysisContextBuilder(
            sharedCardResolver3,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver3, new ScryfallCollectionCardCache()),
            new FakeSpellbookService(),
            new ThrowingCategoryKnowledgeStore(new InvalidOperationException("db down")),
            logger);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.True(result.ComboDataAvailable);
        Assert.False(result.CategoryDataAvailable);
        Assert.Contains(logger.Warnings, warning => warning.Contains("batch category lookup failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessAsync_WithOptionalAnalysisDependenciesOmitted_BehavesAsUnavailable()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        var result = await service.ProcessAsync(request);

        Assert.True(result.HasResult);
        Assert.False(result.ComboDataAvailable);
        Assert.False(result.CategoryDataAvailable);
    }

    [Fact]
    public async Task ProcessAsync_SpellbookCancellation_Propagates()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var sharedCardResolver4 = new FakeResolver(cards);
        var analysisBuilder = new CutLabAnalysisContextBuilder(
            sharedCardResolver4,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver4, new ScryfallCollectionCardCache()),
            new FakeSpellbookService { Exception = new OperationCanceledException("cancel spellbook") },
            new FakeCategoryKnowledgeStore());
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        await Assert.ThrowsAsync<OperationCanceledException>(() => service.ProcessAsync(request));
    }

    [Fact]
    public async Task ProcessAsync_CategoryLookupCancellation_Propagates()
    {
        var entries = BuildPoolEntries(nonCommanderCount: 120, commanderName: "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries);
        var sharedCardResolver5 = new FakeResolver(cards);
        var analysisBuilder = new CutLabAnalysisContextBuilder(
            sharedCardResolver5,
            new CutLabResolvedCardCache(),
            new ScryfallReferenceResolver(sharedCardResolver5, new ScryfallCollectionCardCache()),
            new FakeSpellbookService(),
            new ThrowingCategoryKnowledgeStore(new OperationCanceledException("cancel categories")));
        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            analysisContextBuilder: analysisBuilder);
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
        };

        await Assert.ThrowsAsync<OperationCanceledException>(() => service.ProcessAsync(request));
    }

    [Fact]
    public void CutLabPageService_DiContainerMirrorsProgramRegistrationAndSuppliesOptionalAnalysisDependencies()
    {
        using ServiceProvider provider = BuildDiGuardProvider();
        using IServiceScope scope = provider.CreateScope();

        var service = Assert.IsType<CutLabPageService>(scope.ServiceProvider.GetRequiredService<ICutLabPageService>());
        var analyzer = Assert.IsType<CutLabAnalysisService>(scope.ServiceProvider.GetRequiredService<ICutLabAnalysisService>());

        Assert.Same(analyzer, service.AnalysisService);
        // Why: production tool composition must resolve the analyzer from Core.
        Assert.Same(typeof(CutLabAnalysisFacts).Assembly, analyzer.GetType().Assembly);
        Assert.Same(typeof(CutLabAnalysisFacts).Assembly, typeof(ICutLabAnalysisService).Assembly);
        Assert.True(Assert.IsType<CutLabFloorResolver>(analyzer.FloorResolver).HasBaselineProviders);
        Assert.Same(scope.ServiceProvider.GetRequiredService<ICutLabSimulationService>(), analyzer.SimulationService);
        // Scoped lifetime: one analyzer per scope, so request-scoped collaborators are not shared across requests.
        Assert.Same(analyzer, scope.ServiceProvider.GetRequiredService<ICutLabAnalysisService>());
        using IServiceScope otherScope = provider.CreateScope();
        Assert.NotSame(analyzer, otherScope.ServiceProvider.GetRequiredService<ICutLabAnalysisService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ICutLabAnalysisContextBuilder>());
    }

    [Fact]
    public void CutLabPageService_DiGuardFailsWhenOptionalAnalysisRegistrationDrops()
    {
        using ServiceProvider provider = BuildDiGuardProvider(omitManabaseBaseline: true);
        using IServiceScope scope = provider.CreateScope();

        var service = Assert.IsType<CutLabPageService>(scope.ServiceProvider.GetRequiredService<ICutLabPageService>());
        var analyzer = Assert.IsType<CutLabAnalysisService>(scope.ServiceProvider.GetRequiredService<ICutLabAnalysisService>());

        Assert.Same(analyzer, service.AnalysisService);
        Assert.False(Assert.IsType<CutLabFloorResolver>(analyzer.FloorResolver).HasBaselineProviders);
    }

    [Fact]
    public void CutLabPageService_DiGuardFailsWhenRoleFloorBaselineRegistrationDrops()
    {
        using ServiceProvider provider = BuildDiGuardProvider(omitRoleFloorBaseline: true);
        using IServiceScope scope = provider.CreateScope();

        var service = Assert.IsType<CutLabPageService>(scope.ServiceProvider.GetRequiredService<ICutLabPageService>());
        var analyzer = Assert.IsType<CutLabAnalysisService>(scope.ServiceProvider.GetRequiredService<ICutLabAnalysisService>());

        Assert.Same(analyzer, service.AnalysisService);
        Assert.False(Assert.IsType<CutLabFloorResolver>(analyzer.FloorResolver).HasBaselineProviders);
    }

    [Fact]
    public void CutLabPageService_DiGuardFailsWhenSimulationRegistrationDrops()
    {
        using ServiceProvider provider = BuildDiGuardProvider(omitSimulationService: true);
        using IServiceScope scope = provider.CreateScope();

        var service = Assert.IsType<CutLabPageService>(scope.ServiceProvider.GetRequiredService<ICutLabPageService>());
        var analyzer = Assert.IsType<CutLabAnalysisService>(scope.ServiceProvider.GetRequiredService<ICutLabAnalysisService>());

        Assert.Same(analyzer, service.AnalysisService);
        Assert.Same(CutLabAnalysisComposition.FallbackSimulationService, analyzer.SimulationService);
    }

    [Fact]
    public async Task ProcessAsync_StructuralAnalysis_WiresRolesFloorsFindingsAndUserFloorPersistence()
    {
        var entries = BuildStructuralAnalysisPoolEntries(includeUnresolvedCard: true);
        var cards = BuildStructuralAnalysisResolvedCards();
        var categoryStore = new FakeCategoryKnowledgeStore();
        categoryStore.CategoriesByName["Value Engine"] = ["value engine"];
        categoryStore.CategoriesByName["Closer Beast"] = ["finisher"];
        var spellbook = new FakeSpellbookService
        {
            Result = new CommanderSpellbookResult(
                [new SpellbookCombo(["Combo Piece A", "Combo Piece B"], ["Win the game"], "Assemble the pair.")],
                [new SpellbookAlmostCombo("Combo Piece C", ["Combo Piece A", "Combo Piece B"], ["Win the game"], "Missing the third piece.")]),
        };
        var priorState = new CutLabState
        {
            Commander = "Focused Commander",
            Pool =
            [
                new CutLabPoolCard
                {
                    Name = "Answer Charm",
                    Quantity = 1,
                    TypeLine = "Instant",
                    IsLocked = true,
                },
            ],
            RoleFloors =
            [
                new CutLabRoleFloor
                {
                    Role = "interaction",
                    Floor = 15,
                    IsUserSet = true,
                },
                new CutLabRoleFloor
                {
                    Role = "draw",
                    Floor = 99,
                    IsUserSet = false,
                },
            ],
        };
        var cardResolver = new FakeResolver(cards);
        var service = new CutLabPageService(
            new FakeLoader(entries),
            cardResolver,
            new FakeBanListService([]),
            new FakeManabaseBaselineProvider(new ManabaseBracketBaseline
            {
                Bracket = 4,
                AvgLands = 38.0,
                DeckCount = 100,
            }),
            new FakeCedhLandBaselineProvider(),
            analysisContextBuilder: new CutLabAnalysisContextBuilder(
                cardResolver,
                new CutLabResolvedCardCache(),
                new ScryfallReferenceResolver(cardResolver, new ScryfallCollectionCardCache()),
                spellbook,
                categoryStore));
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            Bracket = 4,
            PlayExperience = "Focused",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        };

        var result = await service.ProcessAsync(request);
        var model = CutLabViewModel.From(request, result);

        Assert.True(result.HasResult);
        Assert.Equal(CutLabFloorRules.RoleKeys, result.ResolvedFloors.Select(floor => floor.Role).ToArray());
        Assert.Equal(CutLabRoleKeys.Display.Where(key => key != "enablers"), model.RoleGroups.Select(group => group.RoleKey).ToArray());
        Assert.Empty(model.RoleGroups.Single(group => group.RoleKey == "recursion").Members);
        Assert.Empty(model.RoleGroups.Single(group => group.RoleKey == "stax").Members);
        Assert.Contains(model.RoleOverrideRoleOptions, option => option.Key == "stax" && option.Label == "Stax");
        Assert.Contains(model.RoleOverrideRoleOptions, option => option.Key == "recursion" && option.Label == "Recursion");
        Assert.DoesNotContain(model.RoleOverrideRoleOptions, option => option.Key is "lands" or "other");
        Assert.False(model.ComboDataUnavailable);
        Assert.False(model.CategoryDataUnavailable);
        Assert.NotEmpty(model.Findings);
        Assert.Equal(10, model.FloorRows.Count);
        Assert.Equal("Card draw · Engines", model.RoleListByCardName["Value Engine"]);
        Assert.Equal("draw engines", model.RoleKeysByCardName["Value Engine"]);
        Assert.Equal(string.Empty, model.RoleListByCardName["Unresolved Card"]);
        Assert.Empty(result.RoleAssignmentsByCardName["Unresolved Card"]);
        Assert.Contains(model.RoleGroups.Single(group => group.RoleKey == "draw").Members, member => member.Name == "Value Engine");
        Assert.Contains(model.RoleGroups.Single(group => group.RoleKey == "engines").Members, member => member.Name == "Value Engine");
        Assert.Equal(1, model.RoleGroups.Single(group => group.RoleKey == "interaction-targeted").LockedCount);

        CutLabFloorRowView targetedRow = Assert.Single(model.FloorRows, row => row.RoleKey == "interaction-targeted");
        Assert.Equal("Targeted removal", targetedRow.DisplayLabel);
        Assert.Equal(1, targetedRow.InPoolCount);
        Assert.Equal(11, targetedRow.Floor);
        Assert.Equal(7, targetedRow.DefaultValue);
        Assert.True(targetedRow.IsUserSet);
        Assert.True(targetedRow.AtFloor);
        Assert.Equal("Bracket", targetedRow.SourceLabel);
        Assert.Equal("Default for B4 (approximate, old B4 band): 7", targetedRow.SourceDetail);

        CutLabFloorRowView massRow = Assert.Single(model.FloorRows, row => row.RoleKey == "interaction-mass");
        Assert.Equal("Mass removal", massRow.DisplayLabel);
        Assert.Equal(0, massRow.InPoolCount);
        Assert.Equal(4, massRow.Floor);
        Assert.Equal(3, massRow.DefaultValue);
        Assert.True(massRow.IsUserSet);
        Assert.True(massRow.AtFloor);
        Assert.Equal("Bracket", massRow.SourceLabel);
        Assert.Equal("Default for B4 (approximate, old B4 band): 3", massRow.SourceDetail);

        Assert.Equal(2, result.State!.RoleFloors.Count);
        Assert.Contains(result.State.RoleFloors, floor => floor.Role == "interaction-targeted" && floor.Floor == 11 && floor.IsUserSet);
        Assert.Contains(result.State.RoleFloors, floor => floor.Role == "interaction-mass" && floor.Floor == 4 && floor.IsUserSet);
        Assert.DoesNotContain(result.State.RoleFloors, floor => floor.Role == "draw");
    }

    [Fact]
    public async Task ProcessAsync_StackedBasics_WeightLandsCountsAcrossFindingsAndFloorViews()
    {
        var entries = new List<DeckEntry>
        {
            Entry("Focused Commander", "commander"),
            Entry("Forest", "mainboard") with { Quantity = 38 },
        };
        entries.AddRange(BuildBasicMainboard(start: 1, count: 63));

        var cards = new List<ScryfallCard>
        {
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Forest", "Basic Land — Forest"),
        };
        cards.AddRange(BuildBasicResolvedCards(start: 1, count: 63));

        var priorState = new CutLabState
        {
            Commander = "Focused Commander",
            Pool =
            [
                new CutLabPoolCard
                {
                    Name = "Forest",
                    Quantity = 38,
                    TypeLine = "Basic Land — Forest",
                    IsLocked = true,
                },
            ],
        };

        var service = new CutLabPageService(
            new FakeLoader(entries),
            new FakeResolver(cards),
            new FakeBanListService([]),
            manabaseBaseline: new FakeManabaseBaselineProvider(new ManabaseBracketBaseline
            {
                Bracket = 4,
                AvgLands = 36.0,
                DeckCount = 100,
            }),
            cedhBaseline: new FakeCedhLandBaselineProvider());
        var request = new CutLabRequest
        {
            DeckInputSource = DeckInputSource.PasteText,
            DeckText = "pool",
            Bracket = 4,
            PlayExperience = "Focused",
            CutLabStateJson = CutLabStateSerializer.Serialize(priorState),
        };

        var result = await service.ProcessAsync(request);
        var model = CutLabViewModel.From(request, result);

        CutLabFloorRowView landsRow = Assert.Single(model.FloorRows, row => row.RoleKey == "lands");
        Assert.Equal(38, landsRow.InPoolCount);
        Assert.False(landsRow.AtFloor);
        Assert.Equal(38, model.RoleGroups.Single(group => group.RoleKey == "lands").LockedCount);
        Assert.Equal(38, model.RoleGroups.Single(group => group.RoleKey == "lands").CardCount);
        Assert.All(model.RoleGroups.Single(group => group.RoleKey == "lands").Members, member => Assert.True(member.Quantity > 0));
        Assert.DoesNotContain(
            result.Findings.Findings,
            finding => finding.Kind == CutLabFindingKind.WeakFloorCase
                && finding.Lead.StartsWith("Lands is at ", StringComparison.Ordinal));
    }

    [Fact]
    public void From_QuantityAdjustmentsDriveCurrentCountAndLandFloorDisplay()
    {
        var request = new CutLabRequest
        {
            Bracket = 4,
            PlayExperience = "Focused",
        };
        var result = new CutLabProcessResult
        {
            HasResult = true,
            State = new CutLabState
            {
                Commander = "Focused Commander",
                Pool =
                [
                    new CutLabPoolCard
                    {
                        Name = "Focused Commander",
                        Quantity = 1,
                        TypeLine = "Legendary Creature — Human Wizard",
                        IsCommander = true,
                        IsLocked = true,
                    },
                    new CutLabPoolCard
                    {
                        Name = "Island",
                        Quantity = 38,
                        TypeLine = "Basic Land — Island",
                    },
                ],
                QuantityAdjustments =
                [
                    new CutLabQuantityAdjustment
                    {
                        Name = "Island",
                        Delta = 2,
                    },
                ],
            },
            RoleAssignmentsByCardName = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Focused Commander"] = [],
                ["Island"] = ["lands"],
            },
            ResolvedFloors =
            [
                new CutLabResolvedFloor
                {
                    Role = "lands",
                    Floor = 36,
                    DefaultValue = 36,
                    ResolvedBracket = 4,
                },
            ],
        };

        CutLabViewModel model = CutLabViewModel.From(request, result);

        CutLabFloorRowView landsRow = Assert.Single(model.FloorRows, row => row.RoleKey == "lands");
        Assert.Equal(41, model.CurrentCount);
        Assert.Equal(40, landsRow.InPoolCount);
    }

    [Fact]
    public async Task ProcessAsync_FiveOffIdentityMountains_WarningCountsQuantity()
    {
        var entries = BuildPoolEntries(101, "Brinelin, the Moon Kraken");
        entries.Add(Entry("Mountain", "mainboard") with { Quantity = 5 });
        var cards = entries
            .Select(entry => Spell(entry.Name, entry.Name == "Brinelin, the Moon Kraken" ? "Legendary Creature" : entry.Name == "Mountain" ? "Basic Land — Mountain" : "Artifact"))
            .Select(card => card with { ColorIdentity = card.Name == "Mountain" ? ["R"] : ["U"] })
            .ToList();
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(cards), new FakeBanListService([]));

        var result = await service.ProcessAsync(new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.True(result.HasResult);
        var warning = Assert.Single(result.Warnings, warning => warning.Contains("outside your commanders' color identity", StringComparison.Ordinal));
        Assert.StartsWith("5 card(s)", warning, StringComparison.Ordinal);
        Assert.Equal("5 card(s) outside your commanders' color identity (U): Mountain.", warning);
    }

    [Fact]
    public async Task ProcessAsync_CardOutsideCommanderIdentity_AddsIdentityWarning()
    {
        var entries = BuildPoolEntries(101, "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries)
            .Select(card => card with { ColorIdentity = card.Name == "Card 001" ? ["U", "B"] : ["G", "W"] })
            .ToList();
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(cards), new FakeBanListService([]));

        var result = await service.ProcessAsync(new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.True(result.HasResult);
        var warning = Assert.Single(result.Warnings, warning => warning.Contains("outside your commanders' color identity", StringComparison.Ordinal));
        Assert.Equal("1 card(s) outside your commanders' color identity (WG): Card 001.", warning);
    }

    [Fact]
    public async Task ProcessAsync_MonoBlueCardInPartnerUnion_NoIdentityWarning()
    {
        var entries = BuildPoolEntries(101, "Kediss, Emberclaw Familiar");
        entries.Add(Entry("Brinelin, the Moon Kraken", "commander"));
        entries.Add(Entry("Seven of Nine, Unassimilated", "mainboard"));
        var cards = BuildBasicResolvedCards(1, 101).Select(card => card with { ColorIdentity = ["W"] }).ToList();
        cards.Add(Spell("Kediss, Emberclaw Familiar", "Legendary Creature") with { ColorIdentity = ["W"] });
        cards.Add(Spell("Brinelin, the Moon Kraken", "Legendary Creature") with { ColorIdentity = ["U"] });
        cards.Add(Spell("Seven of Nine, Unassimilated", "Creature") with { ColorIdentity = ["U"] });
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(cards), new FakeBanListService([]));

        var result = await service.ProcessAsync(new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.True(result.HasResult);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("outside your commanders' color identity", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessAsync_CommanderIdentityUnknown_SkipsIdentityWarning()
    {
        var entries = BuildPoolEntries(101, "Atraxa, Praetors' Voice");
        var cards = BuildResolvedCards(entries)
            .Select(card => card with { ColorIdentity = card.Name == "Card 001" ? ["U", "B"] : null })
            .ToList();
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(cards), new FakeBanListService([]));

        var result = await service.ProcessAsync(new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.True(result.HasResult);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("outside your commanders' color identity", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessAsync_CommaNamedOffIdentityCards_JoinsWithSemicolon()
    {
        var entries = BuildPoolEntries(101, "Atraxa, Praetors' Voice");
        entries.Add(Entry("Seven of Nine, Unassimilated", "mainboard"));
        var cards = BuildResolvedCards(entries)
            .Select(card => card with { ColorIdentity = card.Name is "Card 001" or "Seven of Nine, Unassimilated" ? ["U"] : ["G", "W"] })
            .ToList();
        var service = new CutLabPageService(new FakeLoader(entries), new FakeResolver(cards), new FakeBanListService([]));

        var result = await service.ProcessAsync(new CutLabRequest { DeckInputSource = DeckInputSource.PasteText, DeckText = "pool" });

        Assert.True(result.HasResult);
        var warning = Assert.Single(result.Warnings, warning => warning.Contains("outside your commanders' color identity", StringComparison.Ordinal));
        Assert.Equal("2 card(s) outside your commanders' color identity (WG): Card 001; Seven of Nine, Unassimilated.", warning);
    }

    private static List<DeckEntry> BuildPoolEntries(int nonCommanderCount, string commanderName)
    {
        var entries = new List<DeckEntry> { Entry(commanderName, "commander") };
        entries.AddRange(BuildBasicMainboard(start: 1, count: nonCommanderCount));
        return entries;
    }

    private static List<DeckEntry> BuildStructuralAnalysisPoolEntries(bool includeUnresolvedCard)
    {
        var entries = new List<DeckEntry>
        {
            Entry("Focused Commander", "commander"),
            Entry("Forest", "mainboard"),
            Entry("Rampant Growth", "mainboard"),
            Entry("Value Engine", "mainboard"),
            Entry("Answer Charm", "mainboard"),
            Entry("Protection Aura", "mainboard"),
            Entry("Closer Beast", "mainboard"),
            Entry("Combo Piece A", "mainboard"),
            Entry("Combo Piece B", "mainboard"),
        };

        if (includeUnresolvedCard)
        {
            entries.Add(Entry("Unresolved Card", "mainboard"));
        }

        entries.AddRange(BuildBasicMainboard(start: 1, count: 120 - entries.Count));
        return entries;
    }

    private static List<DeckEntry> BuildBasicMainboard(int start, int count)
        => Enumerable.Range(start, count)
            .Select(index => Entry($"Card {index:000}", "mainboard"))
            .ToList();

    private static List<ScryfallCard> BuildResolvedCards(IEnumerable<DeckEntry> entries)
        => entries.Select(entry => string.Equals(entry.Name, "Atraxa, Praetors' Voice", StringComparison.Ordinal)
            ? Spell(entry.Name, "Legendary Creature — Phyrexian Angel Horror")
            : Spell(entry.Name, entry.Name == "Ancient Tomb" ? "Land" : "Artifact", set: entry.SetCode, collectorNumber: entry.CollectorNumber))
            .ToList();

    private static List<ScryfallCard> BuildBasicResolvedCards(int start, int count)
        => Enumerable.Range(start, count)
            .Select(index => Spell($"Card {index:000}", "Artifact"))
            .ToList();

    private static List<ScryfallCard> BuildStructuralAnalysisResolvedCards()
    {
        var cards = new List<ScryfallCard>
        {
            Spell("Focused Commander", "Legendary Creature — Human Wizard", manaCost: "{1}{G}{U}", cmc: 3),
            Spell("Forest", "Basic Land — Forest"),
            Spell(
                "Rampant Growth",
                "Sorcery",
                manaCost: "{1}{G}",
                oracleText: "Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.",
                cmc: 2),
            Spell(
                "Value Engine",
                "Enchantment",
                manaCost: "{2}{U}",
                oracleText: "At the beginning of your upkeep, draw a card.",
                cmc: 3),
            Spell(
                "Answer Charm",
                "Instant",
                manaCost: "{1}{W}",
                oracleText: "Destroy target artifact.",
                cmc: 2),
            Spell(
                "Protection Aura",
                "Instant",
                manaCost: "{G}",
                oracleText: "Target creature gains hexproof until end of turn.",
                cmc: 1),
            Spell(
                "Closer Beast",
                "Creature — Beast",
                manaCost: "{5}{G}",
                oracleText: "Whenever this creature attacks, creatures you control get +X/+X until end of turn.",
                power: "6",
                cmc: 6),
            Spell("Combo Piece A", "Artifact", manaCost: "{2}", cmc: 2),
            Spell("Combo Piece B", "Artifact", manaCost: "{2}", cmc: 2),
        };
        cards.AddRange(BuildBasicResolvedCards(start: 1, count: 110));
        return cards;
    }

    private static DeckEntry Entry(string name, string board, string? set = null, string? collectorNumber = null)
        => new()
        {
            Name = name,
            NormalizedName = name.ToLowerInvariant(),
            Quantity = 1,
            Board = board,
            SetCode = set,
            CollectorNumber = collectorNumber,
        };

    private static ScryfallCard Spell(
        string name,
        string typeLine,
        string? set = null,
        string? collectorNumber = null,
        string? manaCost = null,
        string? oracleText = null,
        string? power = null,
        string? toughness = null,
        double cmc = 0)
        => new(
            name,
            manaCost,
            typeLine,
            oracleText,
            power,
            toughness,
            null,
            null,
            set,
            null,
            collectorNumber,
            Cmc: cmc);

    private static ServiceProvider BuildDiGuardProvider(
        bool omitManabaseBaseline = false,
        bool omitRoleFloorBaseline = false,
        bool omitSimulationService = false)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDeckEntryLoader>(new FakeLoader([]));
        services.AddSingleton<IScryfallCardResolver>(new FakeResolver([]));
        services.AddSingleton<ScryfallCollectionCardCache>();
        services.AddSingleton(provider => new ScryfallReferenceResolver(
            provider.GetRequiredService<IScryfallCardResolver>(),
            provider.GetRequiredService<ScryfallCollectionCardCache>()));
        services.AddSingleton<ICommanderBanListService>(new FakeBanListService([]));
        if (!omitManabaseBaseline)
        {
            services.AddSingleton<IManabaseBaselineProvider>(new FakeManabaseBaselineProvider());
        }

        services.AddSingleton<ICedhLandBaselineProvider>(new FakeCedhLandBaselineProvider());
        if (!omitRoleFloorBaseline)
        {
            services.AddSingleton<IRoleFloorBaselineProvider>(
                new RoleFloorBaselineProvider("missing-role-floor-baseline.json", new MemoryCache(new MemoryCacheOptions())));
        }

        services.AddLogging();
        services.AddSingleton<CutLabResolvedCardCache>();
        services.AddSingleton<CutLabDeltaCache>();
        services.AddScoped<ICutLabAnalysisContextBuilder, CutLabAnalysisContextBuilder>();
        services.AddSingleton<ICategoryKnowledgeStore>(new FakeCategoryKnowledgeStore());
        services.AddCategoryKnowledgeRoleForwarding();
        services.AddSingleton<ICommanderSpellbookService>(new FakeSpellbookService());
        if (!omitSimulationService)
        {
            services.AddScoped<ICutLabSimulationService, CutLabSimulationService>();
        }

        // Exercise the production composition factory with the scoped builder and each optional provider.
        services.AddScoped<ICutLabAnalysisService>(CutLabAnalysisComposition.Create);
        services.AddScoped<ICutLabPageService, CutLabPageService>();
        return services.BuildServiceProvider();
    }

    private static CutLabAnalysisContext BuildAnalysisContext(
        IReadOnlyList<CutLabPoolCard> workingList,
        IReadOnlyList<string> commanderNames,
        bool comboDataAvailable = false,
        bool categoryDataAvailable = false)
    {
        HashSet<string> commanderNameSet = commanderNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, IReadOnlyList<string>> rolesByCardName = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> roleCounts = new(StringComparer.OrdinalIgnoreCase);
        List<CutLabAnalyzedCard> analyzedCards = new(workingList.Count);
        double commanderManaValue = 0;

        foreach (CutLabPoolCard card in workingList)
        {
            bool isCommander = commanderNameSet.Contains(card.Name);
            IReadOnlyList<string> roles = card.Name switch
            {
                "Card 001" => ["draw", "engines"],
                "Card 002" => ["interaction-targeted"],
                _ when card.TypeLine.Contains("Land", StringComparison.OrdinalIgnoreCase) => ["lands"],
                _ => [],
            };
            foreach (string role in roles)
            {
                roleCounts[role] = roleCounts.TryGetValue(role, out int count)
                    ? count + card.Quantity
                    : card.Quantity;
            }

            double manaValue = isCommander ? 4 : roles.Contains("lands", StringComparer.Ordinal) ? 0 : 2;
            if (isCommander)
            {
                commanderManaValue = Math.Max(commanderManaValue, manaValue);
            }

            rolesByCardName[card.Name] = roles;
            analyzedCards.Add(new CutLabAnalyzedCard(
                card.Name,
                manaValue,
                roles.Contains("lands", StringComparer.Ordinal),
                roles,
                [])
            {
                Quantity = card.Quantity,
            });
        }

        return new CutLabAnalysisContext(
            analyzedCards,
            rolesByCardName,
            roleCounts,
            commanderManaValue,
            ManabaseMode.Casual,
            new CutLabClassificationContext(
                [],
                comboDataAvailable,
                categoryDataAvailable,
                new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase)),
            workingList
                .Select(card => new ScryfallCardData
                {
                    Name = card.Name,
                    TypeLine = card.TypeLine,
                    Cmc = card.Name == commanderNames.FirstOrDefault() ? 4 : 2,
                })
                .ToArray());
    }

    private static CutLabMetricSnapshot BuildSevenMetricSnapshot(double seed)
        => new()
        {
            Metrics =
            [
                Metric(CutLabMetricKind.CommanderOnTime, CutLabMetricFamily.CommanderOnTime, seed + 1),
                Metric(CutLabMetricKind.KeepableHand, CutLabMetricFamily.KeepableHand, seed + 2),
                Metric(CutLabMetricKind.ManaColorReliability, CutLabMetricFamily.ManaColorReliability, seed + 3),
                Metric(CutLabMetricKind.EarlyInteraction, CutLabMetricFamily.EarlyInteraction, seed + 4),
                Metric(CutLabMetricKind.PlanPresence, CutLabMetricFamily.PlanPresence, seed + 5),
                Metric(CutLabMetricKind.CommanderByTurn, CutLabMetricFamily.CategoryByTurn, seed + 6)
                    with { Label = $"Commander by turn {CutLabGoalDefaults.CommanderByTurn}" },
                Metric(CutLabMetricKind.Flood, CutLabMetricFamily.FloodScrewCurveRisk, seed + 7, CutLabMetricUnit.Cards),
            ],
        };

    private static CutLabMetricValue Metric(
        CutLabMetricKind kind,
        CutLabMetricFamily family,
        double value,
        CutLabMetricUnit unit = CutLabMetricUnit.Percent)
        => new()
        {
            Kind = kind,
            Family = family,
            Label = kind.ToString(),
            Value = value,
            Unit = unit,
        };

    private static CutLabProposalDeltas BuildDeltas(string candidateCardName)
        => new()
        {
            CardName = candidateCardName,
            ChangedFamilyCount = 1,
            Deltas =
            [
                new CutLabMetricDelta
                {
                    Kind = CutLabMetricKind.KeepableHand,
                    Family = CutLabMetricFamily.KeepableHand,
                    Label = "Keepable hand",
                    Before = 60,
                    After = 58,
                    Delta = -2,
                    Unit = CutLabMetricUnit.Percent,
                    Direction = CutLabMetricDirection.Down,
                    IsMeaningful = true,
                },
            ],
        };

    private sealed class FakeLoader(List<DeckEntry> entries, bool includedBoardsUnavailable = false, string? deckName = null) : IDeckEntryLoader
    {
        public Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<DeckSourceLoadResult> LoadFromSourceAsync(
            string deckSource,
            UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new DeckSourceLoadResult(entries, null, IncludedBoardsUnavailable: includedBoardsUnavailable) { DeckName = deckName });

        public void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100)
            => throw new NotSupportedException();
    }

    private sealed class ThrowingLoader(Exception exception) : IDeckEntryLoader
    {
        public Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<DeckSourceLoadResult> LoadFromSourceAsync(
            string deckSource,
            UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
            CancellationToken cancellationToken = default)
            => Task.FromException<DeckSourceLoadResult>(exception);

        public void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100)
            => throw new NotSupportedException();
    }

    private sealed class FakeResolver(IReadOnlyList<ScryfallCard> cards) : IScryfallCardResolver
    {
        /// <summary>
        /// Mutable card list backing collection/fallback lookups -- settable so a test can add a
        /// previously-missing card between two <c>ProcessAsync</c> calls on the same service
        /// instance (round-1 review B-1, end to end).
        /// </summary>
        public IReadOnlyList<ScryfallCard> Cards { get; set; } = cards;

        /// <summary>
        /// When set, thrown from <see cref="SearchFallbackCardAsync"/> (and therefore also
        /// <see cref="SearchPrintingFallbackCardAsync"/> and <see cref="ResolveSingleAsync"/>, which
        /// delegate to it) instead of returning a match -- models a per-card fallback failure such as
        /// a 429 or 503.
        /// </summary>
        public Exception? FallbackException { get; set; }

        /// <summary>
        /// When outside [200,300), <see cref="ExecuteCollectionAsync"/> returns this status with a
        /// null payload instead of the matched cards -- models a batch <c>cards/collection</c>
        /// failure.
        /// </summary>
        public HttpStatusCode CollectionStatusCode { get; set; } = HttpStatusCode.OK;

        /// <summary>
        /// When greater than zero, the first N <see cref="ExecuteCollectionAsync"/> calls return
        /// HTTP 429 with a null payload and the resolver then recovers -- models a transient
        /// upstream rate limit that clears BETWEEN the two resolution passes a single
        /// <c>ProcessAsync</c> makes (ResolveEntriesAsync, then BuildAsync). Distinct from
        /// <see cref="CollectionStatusCode"/>, which fails every call for the whole request.
        /// </summary>
        public int TransientCollectionFailures { get; set; }

        public Action? OnCollection { get; init; }

        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted = null)
        {
            OnCollection?.Invoke();
            if (TransientCollectionFailures > 0)
            {
                TransientCollectionFailures--;
                return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
                {
                    StatusCode = HttpStatusCode.TooManyRequests,
                    Data = null,
                });
            }

            if ((int)CollectionStatusCode < 200 || (int)CollectionStatusCode >= 300)
            {
                return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
                {
                    StatusCode = CollectionStatusCode,
                    Data = null,
                });
            }

            var matches = Cards.ToList();
            return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse(matches, []),
            });
        }

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
        {
            if (FallbackException is not null)
            {
                return Task.FromException<ScryfallCard?>(FallbackException);
            }

            return Task.FromResult(Cards.FirstOrDefault(card => string.Equals(card.Name, cardName, StringComparison.OrdinalIgnoreCase)));
        }

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => SearchFallbackCardAsync(cardName, cancellationToken);

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken)
            => SearchFallbackCardAsync(cardName, cancellationToken);
    }

    private sealed class CountingNormalizerResolver(IReadOnlyList<ScryfallCard> cards) : IScryfallCardResolver
    {
        public (string RequestName, string OracleName)? FallbackAlias { get; init; }

        public int ExecuteCollectionCalls { get; private set; }

        public Dictionary<string, int> ResolveSingleCallsByName { get; } = new(StringComparer.Ordinal);

        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted = null)
        {
            ExecuteCollectionCalls++;
            return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse(cards.ToList(), []),
            });
        }

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => ResolveSingleAsync(cardName, cancellationToken);

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken)
            => ResolveSingleAsync(cardName, cancellationToken);

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken)
        {
            string name = FallbackAlias is { } alias && string.Equals(cardName, alias.RequestName, StringComparison.OrdinalIgnoreCase)
                ? alias.OracleName
                : cardName;
            string normalizedName = DeckFlow.Core.Normalization.CardNormalizer.Normalize(name);
            ResolveSingleCallsByName[normalizedName] = ResolveSingleCallsByName.TryGetValue(normalizedName, out int count)
                ? count + 1
                : 1;
            return Task.FromResult(cards.FirstOrDefault(card =>
                string.Equals(
                    DeckFlow.Core.Normalization.CardNormalizer.Normalize(card.Name),
                    normalizedName,
                    StringComparison.Ordinal)));
        }
    }

    private sealed class FakeAnalysisContextBuilder(Func<IReadOnlyList<CutLabPoolCard>, string, IReadOnlyList<string>, CutLabAnalysisContext> factory) : ICutLabAnalysisContextBuilder
    {
        public int BuildCalls { get; private set; }

        public int PrimeResolvedCardsCacheCalls { get; private set; }

        public int LastWorkingListCount { get; private set; }

        public Task<CutLabAnalysisContext> BuildAsync(
            IReadOnlyList<CutLabPoolCard> workingList,
            string playExperience,
            IReadOnlyList<string> commanderNames,
            IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
            string? poolKey = null,
            CancellationToken cancellationToken = default)
        {
            BuildCalls++;
            LastWorkingListCount = workingList.Sum(card => card.Quantity);
            return Task.FromResult(factory(workingList, playExperience, commanderNames));
        }

        public bool TryGetCachedResolvedCards(IReadOnlyList<CutLabPoolCard> workingList, out IReadOnlyList<ScryfallCardData>? cards)
        {
            cards = null;
            return false;
        }

        public Task<CutLabPoolResolution> ResolvePoolCardsAsync(
            IReadOnlyList<CutLabPoolCard> workingList,
            IReadOnlyList<ScryfallCardData>? preResolvedCards = null,
            string? poolKey = null,
            bool failOpenOnLookupErrors = true,
            CancellationToken cancellationToken = default)
        {
            CutLabAnalysisContext context = factory(workingList, string.Empty, []);
            return Task.FromResult(new CutLabPoolResolution(context.ResolvedCards, context.OracleNamesByRequest));
        }

        public void PrimeResolvedCardsCache(
            IReadOnlyList<CutLabPoolCard> workingList,
            IReadOnlyList<ScryfallCardData> resolvedCards,
            IReadOnlyCollection<string>? unresolvedCardNames = null)
        {
            PrimeResolvedCardsCacheCalls++;
        }

        public bool TrySeedDerivedPool(
            IReadOnlyList<CutLabPoolCard> workingList,
            IReadOnlyList<ScryfallCardData> sourceCards,
            out IReadOnlyList<ScryfallCardData>? seededCards)
        {
            seededCards = workingList
                .Select(card => sourceCards.FirstOrDefault(source => string.Equals(source.Name, card.Name, StringComparison.OrdinalIgnoreCase)))
                .Where(card => card is not null)
                .Cast<ScryfallCardData>()
                .ToArray();
            return seededCards.Count == workingList.Count;
        }
    }

    private sealed class FakeSimulationService : ICutLabSimulationService
    {
        public IReadOnlyList<CutLabRoleOverride>? RoleOverrides { get; private set; }

        public Func<IReadOnlyList<CutLabPoolCard>, string?, int?, CutLabGoalSettings?, CutLabMetricSnapshot>? SnapshotFactory { get; set; }

        public Func<IReadOnlyList<CutLabPoolCard>, string?, int?, CutLabGoalSettings?, CutLabSimulationResult>? SnapshotResultFactory { get; set; }

        public Func<IReadOnlyList<CutLabPoolCard>, string, string?, CutLabGoalSettings?, CutLabProposalDeltas>? DeltasFactory { get; set; }

        public List<(bool Baseline, IReadOnlyList<CutLabPoolCard> Pool, IReadOnlyList<CutLabRoleOverride>? Overrides, CutLabSimRoles? Roles)> SnapshotCalls { get; } = [];
        public List<(bool Baseline, IReadOnlyList<CutLabPoolCard> Pool, IReadOnlyList<CutLabRoleOverride>? Overrides, CutLabSimRoles? Roles)> DeltaCalls { get; } = [];

        public Exception? BuildSnapshotException { get; set; }

        public Exception? ComputeProposalDeltasException { get; set; }

        public Task<CutLabSimulationResult> BuildSnapshotResult(
            IReadOnlyList<CutLabPoolCard> workingList,
            string? playExperience,
            int? trialsOverride = ICutLabSimulationService.InLoopTrials,
            string? poolKey = null,
            CutLabGoalSettings? goals = null,
            IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
            CutLabSimRoles? simRoles = null,
            CancellationToken cancellationToken = default)
        {
            RoleOverrides = roleOverrides;
            SnapshotCalls.Add((trialsOverride is null, workingList, roleOverrides, simRoles));
            if (BuildSnapshotException is not null)
            {
                return Task.FromException<CutLabSimulationResult>(BuildSnapshotException);
            }

            if (SnapshotResultFactory is not null)
            {
                return Task.FromResult(SnapshotResultFactory.Invoke(workingList, playExperience, trialsOverride, goals));
            }

            CutLabMetricSnapshot snapshot = SnapshotFactory?.Invoke(workingList, playExperience, trialsOverride, goals) ?? BuildSevenMetricSnapshot(10);
            return Task.FromResult(new CutLabSimulationResult { Snapshot = snapshot });
        }

        public Task<CutLabMetricSnapshot> BuildSnapshot(
            IReadOnlyList<CutLabPoolCard> workingList,
            string? playExperience,
            int? trialsOverride = ICutLabSimulationService.InLoopTrials,
            string? poolKey = null,
            CutLabGoalSettings? goals = null,
            IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
            CutLabSimRoles? simRoles = null,
            CancellationToken cancellationToken = default)
        {
            RoleOverrides = roleOverrides;
            if (BuildSnapshotException is not null)
            {
                return Task.FromException<CutLabMetricSnapshot>(BuildSnapshotException);
            }

            return Task.FromResult(SnapshotFactory?.Invoke(workingList, playExperience, trialsOverride, goals) ?? BuildSevenMetricSnapshot(10));
        }

        public Task<CutLabProposalDeltas> ComputeProposalDeltas(
            IReadOnlyList<CutLabPoolCard> currentWorkingList,
            string candidateCardName,
            string? playExperience,
            int? trialsOverride = ICutLabSimulationService.InLoopTrials,
            string? poolKey = null,
            CutLabGoalSettings? goals = null,
            IReadOnlyList<CutLabRoleOverride>? roleOverrides = null,
            CutLabSimRoles? simRoles = null,
            CancellationToken cancellationToken = default)
        {
            RoleOverrides = roleOverrides;
            DeltaCalls.Add((false, currentWorkingList, roleOverrides, simRoles));
            if (ComputeProposalDeltasException is not null)
            {
                return Task.FromException<CutLabProposalDeltas>(ComputeProposalDeltasException);
            }

            return Task.FromResult(DeltasFactory?.Invoke(currentWorkingList, candidateCardName, playExperience, goals) ?? BuildDeltas(candidateCardName));
        }
    }

    private sealed class FakeBanListService(IReadOnlyList<string> bannedCards) : ICommanderBanListService
    {
        public bool Called { get; private set; }

        public Task<IReadOnlyList<string>> GetBannedCardsAsync(CancellationToken cancellationToken = default)
        {
            Called = true;
            return Task.FromResult(bannedCards);
        }
    }

    private sealed class FakeSpellbookService : ICommanderSpellbookService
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
        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default)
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
            => GetCategoriesForNamesAsync(cardNames, cancellationToken);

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
            => Task.FromException<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>>(exception);

        public Task<CardDeckTotals> GetCardDeckTotalsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, int maxRows, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> GetCommanderDeckCountAsync(string commanderName, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeManabaseBaselineProvider(ManabaseBracketBaseline? baseline = null) : IManabaseBaselineProvider
    {
        public ManabaseBaselineScale BracketScale => ManabaseBaselineScale.Old;

        public void EnsureLoaded()
        {
        }

        public ManabaseBracketBaseline? TryGetBracketBaseline(int bracket)
            => baseline;

        public ManabaseCommanderBaseline? TryGetCommanderBaseline(IReadOnlyList<string> commanderNames)
            => null;
    }

    private sealed class FakeCedhLandBaselineProvider : ICedhLandBaselineProvider
    {
        public void EnsureLoaded()
        {
        }

        public bool TryGetBaseline(IReadOnlyList<string> commanderNames, out double mean, out int n, out double sd, out string? generated)
        {
            mean = default;
            n = default;
            sd = default;
            generated = default;
            return false;
        }
    }

    private sealed class FakeLogger<T> : ILogger<T>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel)
            => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }
}
