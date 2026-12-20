using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DeckFlow.Core.Bracket;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Core.Tests.Commander;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Bracket;
using DeckFlow.Web.Services.PromptBuilders.Bracket;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DeckFlow.Web.Tests.Bracket;

/// <summary>
/// Service-level tests for <see cref="BracketClassificationService"/> covering BRACKET-01 and
/// BRACKET-03: happy path, combo-null disclosure, two-card-only gating, empty-source guard,
/// and platform artifact build.
/// </summary>
public sealed class BracketClassificationServiceTests
{
    // ── Helpers ────────────────────────────────────────────────────────────

    private static IBracketClassificationService BuildService(
        FakeSpellbookService spellbook,
        List<DeckEntry>? entries = null,
        string? detectedCompanionName = null)
        => BuildService(
            new FakeDeckEntryLoader(entries ?? FixtureDeck(), detectedCompanionName), spellbook);

    private static IBracketClassificationService BuildService(IDeckEntryLoader loader, ICommanderSpellbookService spellbook)
    {
        var registry = new BracketPromptVariantRegistry(new IBracketPromptVariant[]
        {
            new ChatGptBracketPromptVariant(),
            new ClaudeBracketPromptVariant(),
            new GeminiBracketPromptVariant(),
        });

        return BracketClassificationComposition.Create(
            loader,
            spellbook,
            new EmbeddedCommanderRulesetProvider(),
            registry,
            NullLogger.Instance);
    }

    /// <summary>
    /// A small fixture deck with no Game Changer cards so the only B4 signal can be
    /// the combo returned by the fake spellbook service.
    /// </summary>
    private static List<DeckEntry> FixtureDeck() =>
    [
        Entry("Island"),
        Entry("Mountain"),
    ];

    private static DeckEntry Entry(string name) => new()
    {
        Name = name,
        NormalizedName = name.ToLowerInvariant(),
        Quantity = 1,
        Board = "mainboard",
    };

    // ── Tests ──────────────────────────────────────────────────────────────

    /// <summary>
    /// BRACKET-03 / Pitfall 1: a null result from <see cref="ICommanderSpellbookService"/> means
    /// the API was unavailable — ComboDetectionAvailable must be false and the paste artifact must
    /// disclose the unavailability. It must NOT claim "0 two-card combos" or assert zero as
    /// detection evidence.
    /// </summary>
    [Fact]
    public async Task ClassifyAsync_NullSpellbook_SetsUnavailableAndProvisional()
    {
        var service = BuildService(new FakeSpellbookService(comboResult: null));

        var result = await service.ClassifyAsync(
            "paste", targetBracketNumber: null, "ChatGPT", "Test Deck", declaredExtraTurnPlan: false);

        Assert.Equal(CommanderComboEvidenceStatus.Unavailable, result.Assessment.Facts.ComboEvidence.Status);
        Assert.True(result.Assessment.IsProvisional);

        // The artifact must disclose that combo detection was unavailable (BRACKET-03).
        Assert.Contains("combo detection", result.PromptArtifact, StringComparison.OrdinalIgnoreCase);

        // The artifact must NOT claim "0 two-card combos" or "no combos found" as if detection ran.
        Assert.DoesNotContain("0 two-card combo", result.PromptArtifact, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A deck with a two-card combo returned by the Spellbook service must be classified as B4.
    /// </summary>
    [Fact]
    public async Task ClassifyAsync_TwoCardCombo_GatesB4()
    {
        var twoCardComboResult = new CommanderSpellbookResult(
            IncludedCombos:
            [
                new SpellbookCombo(
                    ["Thassa's Oracle", "Demonic Consultation"],
                    ["Win the game"],
                    "Cast Demonic Consultation then Oracle."),
            ],
            AlmostIncludedCombos: []);

        var service = BuildService(new FakeSpellbookService(twoCardComboResult));

        var result = await service.ClassifyAsync(
            "paste", targetBracketNumber: null, "ChatGPT", null, declaredExtraTurnPlan: false);

        Assert.True(result.Assessment.Floor >= 4,
            $"A two-card combo must gate the deck to B4; got B{result.Assessment.Floor}.");
        Assert.Equal(CommanderComboEvidenceStatus.Found, result.Assessment.Facts.ComboEvidence.Status);
        Assert.Single(result.Assessment.Facts.ComboEvidence.Pairs);
    }

    [Fact]
    public async Task ClassifyAsync_TwoCardComboAtPosition21_GatesB4WithoutExpandingDisplay()
    {
        const string threeCardVariant = """
            {
              "uses": [{"card": {"name": "Isochron Scepter"}}, {"card": {"name": "Dramatic Reversal"}}, {"card": {"name": "Sol Ring"}}],
              "produces": [{"feature": {"name": "Infinite untaps"}}]
            }
            """;
        var json = $$$"""
            {
              "results": {
                "included": [
                  {{{string.Join(", ", Enumerable.Repeat(threeCardVariant, 20))}}},
                  {
                    "uses": [{"card": {"name": "Isochron Scepter"}}, {"card": {"name": "Dramatic Reversal"}}],
                    "produces": [{"feature": {"name": "Infinite mana"}}],
                    "requires": []
                  }
                ]
              }
            }
            """;
        var entries = new List<DeckEntry>
        {
            Entry("Isochron Scepter"), Entry("Dramatic Reversal"), Entry("Sol Ring"), Entry("Island")
        };
        var comboResult = CommanderSpellbookService.ParseResponse(json, entries.Select(entry => entry.Name).ToArray());
        Assert.NotNull(comboResult);
        Assert.Equal(20, comboResult.IncludedCombos.Count);
        Assert.All(comboResult.IncludedCombos, displayedCombo => Assert.Equal(3, displayedCombo.CardNames.Count));

        var service = BuildService(new FakeSpellbookService(comboResult), entries: entries);
        var result = await service.ClassifyAsync("paste", targetBracketNumber: null, "ChatGPT", null, declaredExtraTurnPlan: false);

        Assert.Equal(4, result.Assessment.Floor);
        Assert.Equal(CommanderComboEvidenceStatus.Found, result.Assessment.Facts.ComboEvidence.Status);
        var combo = Assert.Single(result.Assessment.Facts.ComboEvidence.Pairs);
        Assert.Equal(new CommanderTwoCardCombo("Isochron Scepter", "Dramatic Reversal"), combo);
    }

    [Fact]
    public async Task ClassifyAsync_TwoNamedCardsWithTemplateRequirement_DoesNotGateB4()
    {
        var comboResult = new CommanderSpellbookResult(
            IncludedCombos:
            [
                new SpellbookCombo(
                    ["Hullbreaker Horror", "Sol Ring"],
                    ["Infinite mana"],
                    "Cast an additional permanent to start the loop.")
                {
                    TemplateRequirements = [new SpellbookTemplateRequirement("Additional permanent", 1)]
                },
            ],
            AlmostIncludedCombos: []);

        var service = BuildService(new FakeSpellbookService(comboResult));

        var result = await service.ClassifyAsync(
            "paste", targetBracketNumber: null, "ChatGPT", null, declaredExtraTurnPlan: false);

        Assert.True(result.Assessment.Floor < 4);
        Assert.Equal(CommanderComboEvidenceStatus.CheckedNone, result.Assessment.Facts.ComboEvidence.Status);
        Assert.Empty(result.Assessment.Facts.ComboEvidence.Pairs);
    }

    /// <summary>
    /// A deck with ONLY a three-card combo (no GC, no MLD) must NOT be gated to B4 by the combo.
    /// Per the WotC rubric the two-card B4 gate applies to combos with exactly two cards; three-card
    /// combos are excluded from this check.
    /// </summary>
    [Fact]
    public async Task ClassifyAsync_ThreeCardCombo_NotCountedAsTwoCardGate()
    {
        var threeCardComboResult = new CommanderSpellbookResult(
            IncludedCombos:
            [
                new SpellbookCombo(
                    ["Hive Mind", "Pact of Negation", "Any Pact"],
                    ["Opponent loses"],
                    "Cast Hive Mind then a Pact."),
            ],
            AlmostIncludedCombos: []);

        var service = BuildService(new FakeSpellbookService(threeCardComboResult));

        var result = await service.ClassifyAsync(
            "paste", targetBracketNumber: null, "ChatGPT", null, declaredExtraTurnPlan: false);

        // Three-card combos do not trigger the two-card B4 gate.
        // With zero GC, no MLD, and no two-card combo, the result must be B2 or B3.
        Assert.True(result.Assessment.Floor < 4,
            $"A three-card-only combo must NOT gate the deck to B4; got B{result.Assessment.Floor}.");
        Assert.Equal(CommanderComboEvidenceStatus.CheckedNone, result.Assessment.Facts.ComboEvidence.Status);

        // The three-card combo should NOT appear in TwoCardCombos.
        Assert.Empty(result.Assessment.Facts.ComboEvidence.Pairs);
    }

    /// <summary>
    /// A blank or whitespace deck source must throw <see cref="InvalidOperationException"/>
    /// with a user-facing message (not a 500).
    /// </summary>
    [Fact]
    public async Task ClassifyAsync_EmptySource_Throws()
    {
        var service = BuildService(new FakeSpellbookService(comboResult: null));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ClassifyAsync("   ", null, "ChatGPT", null, declaredExtraTurnPlan: false));
    }

    /// <summary>
    /// The paste artifact must be non-empty and contain the canonical "WHY THIS BRACKET" marker
    /// for the Claude platform.
    /// </summary>
    [Fact]
    public async Task ClassifyAsync_BuildsArtifactForPlatform()
    {
        var service = BuildService(
            new FakeSpellbookService(comboResult: null));

        var result = await service.ClassifyAsync(
            "paste", targetBracketNumber: null, "Claude", "My Deck", declaredExtraTurnPlan: false);

        Assert.False(string.IsNullOrWhiteSpace(result.PromptArtifact),
            "PromptArtifact must not be empty after a successful classification.");
        Assert.Contains("WHY THIS BRACKET", result.PromptArtifact, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClassifyAsync_DeclaredExtraTurnPlanChangesFloor_WithoutDeclarationCardsAreForReview()
    {
        var service = BuildService(
            new FakeSpellbookService(new CommanderSpellbookResult([], [])),
            entries: [Entry("Time Warp"), Entry("Temporal Manipulation")]);

        var declared = await service.ClassifyAsync("paste", null, "ChatGPT", null, declaredExtraTurnPlan: true);
        var undeclared = await service.ClassifyAsync("paste", null, "ChatGPT", null, declaredExtraTurnPlan: false);

        Assert.Equal(4, declared.Assessment.Floor);
        Assert.Equal(CommanderConstraintCode.DeclaredExtraTurns, Assert.Single(declared.Assessment.FloorReasons).Code);
        Assert.Empty(declared.Assessment.ReviewExtraTurnCards);
        Assert.Equal(2, undeclared.Assessment.Floor);
        Assert.Empty(undeclared.Assessment.FloorReasons);
        Assert.Equal(2, undeclared.Assessment.ReviewExtraTurnCards.Count);
        Assert.Contains("Time Warp", undeclared.Assessment.ReviewExtraTurnCards);
        Assert.Contains("Temporal Manipulation", undeclared.Assessment.ReviewExtraTurnCards);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClassifyAsync_LutriBanDependsOnMoxfieldPlacement(bool isCompanion)
    {
        const string lutri = "Lutri, the Spellchaser";
        var service = BuildService(
            new FakeSpellbookService(comboResult: null),
            entries: isCompanion ? [Entry("Island")] : [Entry(lutri), Entry("Island")],
            detectedCompanionName: isCompanion ? lutri : null);

        var result = await service.ClassifyAsync(
            "https://www.moxfield.com/decks/example", null, "ChatGPT", null, declaredExtraTurnPlan: false);

        if (isCompanion)
        {
            var finding = Assert.Single(result.Assessment.BanFindings);
            Assert.Equal(lutri, finding.CardName);
            Assert.Equal(CommanderCardPlacement.Companion, finding.Placement);
        }
        else
        {
            Assert.Empty(result.Assessment.BanFindings);
        }
    }

    [Fact]
    public async Task ClassifyAsync_ArmageddonAndOrdinaryGameChanger_MassLandDenialIsOnlyFloorReason()
    {
        var service = BuildService(new FakeSpellbookService(comboResult: null),
            entries: [Entry("Armageddon"), Entry("Rhystic Study")]);

        var result = await service.ClassifyAsync("paste", 4, "ChatGPT", null, declaredExtraTurnPlan: false);

        Assert.Equal(5, result.Assessment.Floor);
        Assert.Equal("Rhystic Study", Assert.Single(result.Assessment.Facts.GameChangers).Name);
        Assert.Equal(CommanderConstraintCode.MassLandDenial, Assert.Single(result.Assessment.FloorReasons).Code);
        Assert.Contains("Mass land denial (Bracket 5 floor reason): Armageddon", result.PromptArtifact, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Armageddon", "maybeboard")]
    [InlineData("Rhystic Study", "sideboard")]
    public async Task ClassifyAsync_OffBoardCard_MatchesAssessmentWithoutCard(string cardName, string board)
    {
        var spellbook = new FakeSpellbookService(comboResult: null);
        var baselineService = BuildService(spellbook, entries: [Entry("Island")]);
        var service = BuildService(spellbook, entries: [Entry("Island"), Entry(cardName) with { Board = board }]);

        var baseline = await baselineService.ClassifyAsync("paste", 2, "ChatGPT", null, declaredExtraTurnPlan: false);
        var result = await service.ClassifyAsync("paste", 2, "ChatGPT", null, declaredExtraTurnPlan: false);

        Assert.Equal(baseline.Assessment.Floor, result.Assessment.Floor);
        Assert.Empty(result.Assessment.Facts.GameChangers);
        Assert.Empty(result.Assessment.Facts.MassLandDenialCards);
        Assert.Empty(result.Assessment.TargetReasons);
        Assert.Equal(baseline.PromptArtifact, result.PromptArtifact);
    }

    [Theory]
    [MemberData(nameof(SharedBracketFixture.Cases), MemberType = typeof(SharedBracketFixture))]
    public async Task ClassifyAsync_SharedBracketFixture_MatchesExpectedAssessment(string name)
    {
        var fixture = SharedBracketFixture.Decks[name];
        var service = BuildService(FakeSpellbookService.None, fixture.Cards.Select(Entry).ToList(), fixture.Companion);

        var result = await service.ClassifyAsync(
            "paste", null, "ChatGPT", null, declaredExtraTurnPlan: fixture.DeclaredExtraTurnPlan);
        var assessment = result.Assessment;

        Assert.Equal(SharedBracketFixture.RulesetId, assessment.RulesetId);
        Assert.Equal(fixture.Floor, assessment.Floor);
        Assert.Equal<CommanderConstraintCode>(fixture.FloorReasonCodes, assessment.FloorReasons.Select(reason => reason.Code));
        Assert.Equal<CommanderBanFinding>(fixture.BanFindings, assessment.BanFindings);
    }

    // ── Typed (already-loaded) intake ──────────────────────────────────────

    [Theory]
    [InlineData(null, "ChatGPT")]
    [InlineData(4, "Claude")]
    public async Task ClassifyLoadedDeckAsync_MatchesSourceRoute(int? target, string platform)
    {
        const string lutri = "Lutri, the Spellchaser";
        const string notice = "Imported through the fallback parser.";
        var combos = new CommanderSpellbookResult(
            IncludedCombos:
            [
                new SpellbookCombo(["Thassa's Oracle", "Demonic Consultation"], ["Win the game"], "Cast Consultation, then Oracle."),
            ],
            AlmostIncludedCombos: []);
        var entries = new List<DeckEntry> { Entry("Thassa's Oracle"), Entry("Demonic Consultation"), Entry("Time Warp"), Entry("Island") };
        var sourceService = BuildService(
            new FakeDeckEntryLoader(entries, lutri, notice), new FakeSpellbookService(combos));
        // Why: the typed service must never reach a loader, so its loader fails on any call.
        var typedService = BuildService(new ThrowingDeckEntryLoader(), new FakeSpellbookService(combos));

        var fromSource = await sourceService.ClassifyAsync("paste", target, platform, "My Deck", declaredExtraTurnPlan: true);
        var fromTyped = await typedService.ClassifyLoadedDeckAsync(
            new DeckSourceLoadResult(entries, notice, DetectedCompanionName: lutri), target, platform, "My Deck", declaredExtraTurnPlan: true);

        Assert.Equal(fromSource.Assessment.Floor, fromTyped.Assessment.Floor);
        Assert.Equal(fromSource.Assessment.IsProvisional, fromTyped.Assessment.IsProvisional);
        Assert.Equal<CommanderConstraintCode>(
            fromSource.Assessment.FloorReasons.Select(reason => reason.Code), fromTyped.Assessment.FloorReasons.Select(reason => reason.Code));
        Assert.Equal<CommanderBanFinding>(fromSource.Assessment.BanFindings, fromTyped.Assessment.BanFindings);
        Assert.Equal(fromSource.Assessment.Facts.ComboEvidence.Status, fromTyped.Assessment.Facts.ComboEvidence.Status);
        Assert.Equal(CommanderComboEvidenceStatus.Found, fromTyped.Assessment.Facts.ComboEvidence.Status);
        Assert.Equal(fromSource.Assessment.Facts.ComboEvidence.Pairs, fromTyped.Assessment.Facts.ComboEvidence.Pairs);
        Assert.Equal(fromSource.PromptArtifact, fromTyped.PromptArtifact);
        Assert.Equal(fromSource.TargetBracketNumber, fromTyped.TargetBracketNumber);
        Assert.Equal(fromSource.Tiers.Count, fromTyped.Tiers.Count);
        Assert.Equal(notice, fromTyped.ImportWarning);
        Assert.Equal(fromSource.ImportWarning, fromTyped.ImportWarning);
    }

    [Fact]
    public async Task ClassifyLoadedDeckAsync_PassesTheExactEntriesToComboLookup()
    {
        var entries = new List<DeckEntry> { Entry("Island"), Entry("Mountain") };
        var spellbook = new RecordingSpellbookService();
        var service = BuildService(new ThrowingDeckEntryLoader(), spellbook);

        await service.ClassifyLoadedDeckAsync(
            new DeckSourceLoadResult(entries, FallbackNotice: null), null, "ChatGPT", null, declaredExtraTurnPlan: false);

        Assert.Equal(1, spellbook.Calls);
        Assert.Same(entries, spellbook.Entries);
    }

    [Fact]
    public async Task ClassifyLoadedDeckAsync_NullPayloadOrEntries_ThrowsBeforeProviders()
    {
        var spellbook = new RecordingSpellbookService();
        var service = BuildService(new ThrowingDeckEntryLoader(), spellbook);

        await Assert.ThrowsAsync<ArgumentNullException>(() => service.ClassifyLoadedDeckAsync(
            null!, null, "ChatGPT", null, declaredExtraTurnPlan: false));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.ClassifyLoadedDeckAsync(
            new DeckSourceLoadResult(null!, FallbackNotice: null), null, "ChatGPT", null, declaredExtraTurnPlan: false));
        Assert.Equal(0, spellbook.Calls);
    }

    [Fact]
    public async Task ClassifyLoadedDeckAsync_AlreadyCancelled_ThrowsBeforeProviders()
    {
        var spellbook = new RecordingSpellbookService();
        var service = BuildService(new ThrowingDeckEntryLoader(), spellbook);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => service.ClassifyLoadedDeckAsync(
            new DeckSourceLoadResult([Entry("Island")], FallbackNotice: null), null, "ChatGPT", null,
            declaredExtraTurnPlan: false, cts.Token));
        Assert.Equal(0, spellbook.Calls);
    }

    [Fact]
    public async Task ClassifyLoadedDeckAsync_EmptyEntries_ThrowsBeforeProviders()
    {
        var spellbook = new RecordingSpellbookService();
        var service = BuildService(new ThrowingDeckEntryLoader(), spellbook);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ClassifyLoadedDeckAsync(
            new DeckSourceLoadResult([], FallbackNotice: null), null, "ChatGPT", null, declaredExtraTurnPlan: false));

        Assert.Equal("That deck looks empty.", failure.Message);
        Assert.Equal(0, spellbook.Calls);
    }

    // ── Test doubles ───────────────────────────────────────────────────────

    private sealed class RecordingSpellbookService : ICommanderSpellbookService
    {
        public int Calls { get; private set; }

        public IReadOnlyList<DeckEntry>? Entries { get; private set; }

        public Task<CommanderSpellbookResult?> FindCombosAsync(
            IReadOnlyList<DeckEntry> entries,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            Entries = entries;
            return Task.FromResult<CommanderSpellbookResult?>(new CommanderSpellbookResult([], []));
        }
    }

    private sealed class ThrowingDeckEntryLoader : IDeckEntryLoader
    {
        public Task<DeckSourceLoadResult> LoadFromSourceAsync(
            string deckSource,
            UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The typed path must not load a deck source.");

        public Task<List<DeckEntry>> LoadAsync(
            DeckLoadRequest request,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The typed path must not load a deck.");

        public void ValidateCommanderDeckSize(
            string systemName,
            IReadOnlyList<DeckEntry> entries,
            int requiredDeckSize = 100)
            => throw new InvalidOperationException("The typed path must not validate through the loader.");
    }

    private sealed class FakeDeckEntryLoader(List<DeckEntry> entries, string? detectedCompanionName, string? fallbackNotice = null) : IDeckEntryLoader
    {

        public Task<DeckSourceLoadResult> LoadFromSourceAsync(
            string deckSource,
            UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new DeckSourceLoadResult(entries, FallbackNotice: fallbackNotice, DetectedCompanionName: detectedCompanionName));

        public Task<List<DeckEntry>> LoadAsync(
            DeckLoadRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public void ValidateCommanderDeckSize(
            string systemName,
            IReadOnlyList<DeckEntry> entries,
            int requiredDeckSize = 100)
        {
        }
    }
}
