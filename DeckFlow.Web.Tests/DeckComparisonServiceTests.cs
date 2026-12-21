using System.Net;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Models;
using DeckFlow.Core.Parsing;
using DeckFlow.Web.Models;
using DeckFlow.Web.Services;
using RestSharp;
using Xunit;
using DeckFlow.Core.Analysis.Comparison;
using DeckFlow.Core.Analysis.Packets;

namespace DeckFlow.Web.Tests;

/// <summary>
/// End-to-end fixture for <see cref="DeckComparisonService.BuildAsync"/> covering two-deck
/// comparison prompt assembly, deck loading via Moxfield/Archidekt importers, Scryfall card
/// resolution, error handling for missing decks / commanders, and result determinism.
/// </summary>
public sealed class DeckComparisonServiceTests
{
    [Theory]
    [InlineData(3, 3, "Deck A", "Deck B", 2, true)]
    [InlineData(4, 3, "Deck A", "Deck B", 2, false)]
    [InlineData(3, 4, "Deck A", "Deck B", 2, false)]
    [InlineData(3, 3, "Renamed A", "Deck B", 2, false)]
    [InlineData(3, 3, "Deck A", "Renamed B", 2, false)]
    [InlineData(3, 3, "Deck A", "Deck B", 3, false)]
    [InlineData(3, 3, " Deck A ", " Deck B ", 2, true)]
    public async Task TryComputeCacheKeyAsync_UsesComparisonPromptInputs(
        int deckATier, int deckBTier, string deckAName, string deckBName, int workflowStep, bool expectSameKey)
    {
        var service = CreateService();

        Task<string?> ComputeKey(int tierA, int tierB, string nameA, string nameB, int step) =>
            service.TryComputeCacheKeyAsync(new DeckComparisonRequest
            {
                DeckASource = "Commander\n1 Atraxa, Praetors' Voice\n\nDeck\n1 Sol Ring",
                DeckBSource = "Commander\n1 Atraxa, Praetors' Voice\n\nDeck\n1 Arcane Signet",
                DeckABracket = "Clash",
                DeckBBracket = "Clash",
                DeckABracketTier = tierA,
                DeckBBracketTier = tierB,
                DeckAName = nameA,
                DeckBName = nameB,
                WorkflowStep = step
            }, CancellationToken.None);

        var originalKey = await ComputeKey(3, 3, "Deck A", "Deck B", 2);
        var candidateKey = await ComputeKey(deckATier, deckBTier, deckAName, deckBName, workflowStep);

        Assert.False(string.IsNullOrEmpty(originalKey));
        Assert.False(string.IsNullOrEmpty(candidateKey));
        if (expectSameKey)
        {
            Assert.Equal(originalKey, candidateKey);
        }
        else
        {
            Assert.NotEqual(originalKey, candidateKey);
        }
    }

    [Fact]
    public async Task BuildAsync_PromptUsesInstructionFirstEvidenceBasedFormat()
    {
        var service = CreateService();

        var result = await service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckAName = "Atraxa Blink",
            DeckABracket = "Clash",
            DeckASource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
1 Arcane Signet
""",
            DeckBName = "Partner Midrange",
            DeckBBracket = "High-Power",
            DeckBSource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
1 Counterspell
"""
        });

        var taskIndex = result.ComparisonPromptText.IndexOf("## TASK", StringComparison.Ordinal);
        var rulesIndex = result.ComparisonPromptText.IndexOf("## RULES", StringComparison.Ordinal);
        var deckAIndex = result.ComparisonPromptText.IndexOf("## DECK A", StringComparison.Ordinal);
        var deckBIndex = result.ComparisonPromptText.IndexOf("## DECK B", StringComparison.Ordinal);
        var contextIndex = result.ComparisonPromptText.IndexOf("## COMPARISON CONTEXT", StringComparison.Ordinal);

        Assert.True(taskIndex >= 0);
        Assert.True(rulesIndex > taskIndex);
        Assert.True(deckAIndex > rulesIndex);
        Assert.True(deckBIndex > deckAIndex);
        Assert.True(contextIndex > deckBIndex);
        Assert.Contains("Treat the supplied decklists, commander names, bracket selections, combo findings, and derived comparison context as the source of truth.", result.ComparisonPromptText);
        Assert.Contains("If a conclusion is not well-supported by the provided deck contents, say that explicitly instead of guessing.", result.ComparisonPromptText);
        Assert.Contains("When uncertain, mark the statement as low-confidence and add the reason to confidence_notes.", result.ComparisonPromptText);
        Assert.Contains("Return valid JSON only inside the fenced ```json code block.", result.ComparisonPromptText);
        Assert.Contains("Do not omit required fields.", result.ComparisonPromptText);
        Assert.Contains("Name: Atraxa Blink", result.ComparisonPromptText);
        Assert.Contains("Commander: Atraxa, Praetors' Voice", result.ComparisonPromptText);
        Assert.Contains("Bracket: Bracket 3: Clash", result.ComparisonPromptText);
        Assert.Contains("Normalized decklist:", result.ComparisonPromptText);
        Assert.Contains("Combo summary:", result.ComparisonPromptText);
        Assert.Contains("\"deck_a_gameplan\": \"\"", result.ComparisonPromptText);
        Assert.Contains("\"mana_consistency_comparison\": \"\"", result.ComparisonPromptText);
        Assert.Contains("commander_bracket_definitions:", result.ComparisonContextText);
        Assert.Contains("combo_gap:", result.ComparisonContextText);
        Assert.Contains("Preserve the original comparison structure: readable summary, side-by-side comparison, verdict, then JSON.", result.FollowUpPromptText);
    }

    [Fact]
    public async Task BuildAsync_InputSummaryHeading_FallsBackToCommanderWhenDeckNameBlank()
    {
        var service = CreateService();

        var result = await service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckAName = "   ",
            DeckABracket = "Clash",
            DeckASource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
1 Arcane Signet
""",
            DeckBName = "Deck B Label",
            DeckBBracket = "High-Power",
            DeckBSource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
1 Counterspell
"""
        });

        Assert.StartsWith("Atraxa, Praetors' Voice\nCommander: Atraxa, Praetors' Voice", result.InputSummary.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_ThrowsValidationError_WhenDeckAMissing()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckBSource = "Commander\n1 Tymna the Weaver"
        }));

        Assert.Equal("Deck A URL or deck text is required.", exception.Message);
    }

    [Fact]
    public async Task BuildAsync_ThrowsValidationError_WhenDeckBMissing()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckASource = "Commander\n1 Atraxa, Praetors' Voice"
        }));

        Assert.Equal("Deck B URL or deck text is required.", exception.Message);
    }

    [Fact]
    public async Task BuildAsync_ThrowsValidationError_WhenDeckABracketMissing()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckASource = "Commander\n1 Atraxa, Praetors' Voice",
            DeckBSource = "Commander\n1 Tymna the Weaver",
            DeckBBracket = "Battlecruiser"
        }));

        Assert.Equal("Choose a Commander bracket for Deck A before generating the comparison packet.", exception.Message);
    }

    [Fact]
    public async Task BuildAsync_SurfacesParseFailureForSingleSide()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckABracket = "Clash",
            DeckASource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
""",
            DeckBBracket = "Battlecruiser",
            DeckBSource = "this is not a deck list"
        }));

        Assert.StartsWith("Deck B parse failed:", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_PartnerCommandersListedInDifferentOrder_BuildsComparison()
    {
        var service = CreateService();

        var result = await service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckABracket = "Battlecruiser",
            DeckBBracket = "Battlecruiser",
            DeckASource = "Commander\n1 Tymna the Weaver\n1 Thrasios, Triton Hero\n\nDeck\n1 Sol Ring",
            DeckBSource = "Commander\n1 Thrasios, Triton Hero\n1 Tymna the Weaver\n\nDeck\n1 Arcane Signet"
        });

        Assert.Equal("Tymna the Weaver", result.ResolvedDeckACommander);
        Assert.Equal("Thrasios, Triton Hero", result.ResolvedDeckBCommander);
    }

    [Fact]
    public async Task BuildAsync_PartnerCommandersListedInDifferentOrder_UsesSameStatTableLabel()
    {
        var service = CreateService();

        var result = await service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckABracket = "Battlecruiser",
            DeckBBracket = "Battlecruiser",
            DeckASource = "Commander\n1 Tymna the Weaver\n1 Thrasios, Triton Hero\n\nDeck\n1 Sol Ring",
            DeckBSource = "Commander\n1 Thrasios, Triton Hero\n1 Tymna the Weaver\n\nDeck\n1 Arcane Signet"
        });

        var table = Assert.IsType<DeckComparisonStatTable>(result.StatTable);
        Assert.Equal(table.DeckALabel, table.DeckBLabel);
        Assert.Equal("Thrasios, Triton Hero + Tymna the Weaver", table.DeckALabel);
    }

    [Fact]
    public async Task BuildAsync_PartnerDeckVersusSingleCommander_ThrowsSameCommanderError()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckABracket = "Battlecruiser",
            DeckBBracket = "Battlecruiser",
            DeckASource = "Commander\n1 Tymna the Weaver\n1 Thrasios, Triton Hero\n\nDeck\n1 Sol Ring",
            DeckBSource = "Commander\n1 Tymna the Weaver\n\nDeck\n1 Arcane Signet"
        }));

        Assert.StartsWith("Both decks must share the same commander to be compared.", exception.Message);
        Assert.Contains("Deck A: \"Tymna the Weaver + Thrasios, Triton Hero\"", exception.Message);
    }

    [Fact]
    public async Task BuildAsync_DifferentSingleCommanders_ThrowsExactSameCommanderMessage()
    {
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckABracket = "Battlecruiser",
            DeckBBracket = "Battlecruiser",
            DeckASource = "Commander\n1 Atraxa, Praetors' Voice\n\nDeck\n1 Sol Ring",
            DeckBSource = "Commander\n1 Tymna the Weaver\n\nDeck\n1 Arcane Signet"
        }));

        Assert.Equal("Both decks must share the same commander to be compared. Deck A: \"Atraxa, Praetors' Voice\". Deck B: \"Tymna the Weaver\". To compare different commanders, use the Deck Analysis tool on each deck individually.", exception.Message);
    }

    [Fact]
    public async Task BuildAsync_AcceptsReturnedComparisonJson()
    {
        var service = CreateService();

        var result = await service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 3,
            DeckABracket = "Clash",
            DeckASource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
1 Arcane Signet
""",
            DeckBBracket = "High-Power",
            DeckBSource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
1 Counterspell
""",
            ComparisonResponseJson = """
```json
{
  "deck_comparison": {
    "deck_a_name": "Atraxa Blink",
    "deck_b_name": "Partner Midrange",
    "deck_a_commander": "Atraxa, Praetors' Voice",
    "deck_b_commander": "Tymna the Weaver",
    "deck_a_gameplan": "Build a value-oriented battlefield and snowball through permanent-based advantage.",
    "deck_b_gameplan": "Trade resources efficiently and win through compact value engines.",
    "deck_a_bracket": "Bracket 3: Clash",
    "deck_b_bracket": "Bracket 4: High-Power",
    "shared_themes": ["Value engines", "Cheap acceleration"],
    "major_differences": ["Deck A is more snowball-oriented", "Deck B is more reactive"],
    "deck_a_strengths": ["Board presence"],
    "deck_b_strengths": ["Interaction density"],
    "deck_a_weaknesses": ["Softer to stack interaction"],
    "deck_b_weaknesses": ["Less battlefield pressure"],
    "speed_comparison": "Deck B starts affecting the stack earlier.",
    "resilience_comparison": "Deck A rebuilds better from creature attrition.",
    "interaction_comparison": "Deck B has the cleaner answer suite.",
    "mana_consistency_comparison": "Deck B has the smoother early mana requirements.",
    "closing_power_comparison": "Deck A closes faster once established.",
    "combo_comparison": "Deck A has the clearer deterministic combo finish.",
    "overall_verdict": "Deck A is stronger in a vacuum; Deck B is better into unknown pods.",
    "key_gap_cards_or_packages": ["Smothering Tithe package", "Counterspell suite", "Board wipes", "Blink engine", "Partner card advantage"],
    "deck_a_key_combos": ["Atraxa, Praetors' Voice + Sol Ring -> mana snowball"],
    "deck_b_key_combos": ["Tymna the Weaver + Thrasios, Triton Hero -> partner value loop"],
    "recommended_for": {
      "deck_a": ["Battlecruiser tables"],
      "deck_b": ["Interactive mid-power pods"]
    },
    "confidence_notes": ["Based on partial role inference from the lists."]
  }
}
```
"""
        });

        Assert.NotNull(result.ComparisonResponse);
        Assert.Equal("Atraxa Blink", result.ComparisonResponse!.DeckAName);
        Assert.Equal("Partner Midrange", result.ComparisonResponse.DeckBName);
        Assert.Contains("value-oriented battlefield", result.ComparisonResponse.DeckAGameplan, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Bracket 3: Clash", result.ComparisonResponse.DeckABracket);
        Assert.Contains("Value engines", result.ComparisonResponse.SharedThemes);
        Assert.Contains("deterministic combo", result.ComparisonResponse.ComboComparison, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("smoother early mana", result.ComparisonResponse.ManaConsistencyComparison, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Battlecruiser tables", result.ComparisonResponse.RecommendedFor.DeckA);
    }

    [Fact]
    public void ParseComparisonResponse_TruncatedInput_ThrowsLockedMessage()
    {
        var truncated = """{"deck_comparison":{"deck_a_name":"Atraxa Blink","deck_b_name":"Partn""";
        var exception = Assert.Throws<InvalidOperationException>(() => DeckComparisonService.ParseComparisonResponse(truncated));
        Assert.Equal(ResponseParsers.TruncatedResponseMessage, exception.Message);
    }

    [Fact]
    public void ParseComparisonResponse_SemanticallyEmptyInput_ThrowsValidationError()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => DeckComparisonService.ParseComparisonResponse("{\"deck_comparison\":{}}"));

        Assert.Equal("The submitted AI response did not contain a valid deck_comparison payload.", exception.Message);
    }

    [Fact]
    public async Task BuildAsync_UsesPerCardFallbackForMultipleRenamedCards()
    {
        var service = CreateService(
            executeCollectionAsync: (request, _) => Task.FromResult(CreateCollectionResponseForRequestedCardsOnly(request)),
            executeSearchAsync: (request, _) => Task.FromResult(CreateFallbackSearchResponse(request)));

        var result = await service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckAName = "Renamed Cards",
            DeckABracket = "Clash",
            DeckASource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Ya viene el coco
1 El Senor Presidente
1 Sol Ring
""",
            DeckBName = "Partners",
            DeckBBracket = "High-Power",
            DeckBSource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
1 Counterspell
"""
        });

        Assert.Contains("1 Perfect Defense // Denting Blows [printed as: Ya viene el coco]", result.DeckAListText);
        Assert.Contains("1 Commander's Authority [printed as: El Senor Presidente]", result.DeckAListText);
        Assert.DoesNotContain("Perfect Defense // Denting Blows [printed as: El Senor Presidente]", result.DeckAListText);
    }

    [Fact]
    public async Task BuildAsync_Step2_SendsCanonicalOracleNamesToSpellbook()
    {
        var spellbook = new FakeCommanderSpellbookService();
        var service = CreateService(
            spellbook: spellbook,
            executeCollectionAsync: (request, _) => Task.FromResult(CreateCollectionResponseForRequestedCardsOnly(request)),
            executeSearchAsync: (request, _) => Task.FromResult(CreateFallbackSearchResponse(request)));

        var result = await service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckAName = "Renamed Cards",
            DeckABracket = "Clash",
            DeckASource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Ya viene el coco
1 El Senor Presidente
1 Sol Ring
""",
            DeckBName = "Partners",
            DeckBBracket = "High-Power",
            DeckBSource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
1 Counterspell
"""
        });

        Assert.Equal(2, spellbook.RecordedDecks.Count);
        var names = spellbook.RecordedDecks[0].Select(entry => entry.Name).ToArray();
        Assert.Contains("Perfect Defense // Denting Blows", names);
        Assert.Contains("Commander's Authority", names);
        Assert.DoesNotContain("Ya viene el coco", names);
        Assert.DoesNotContain("El Senor Presidente", names);
        Assert.Contains("1 Perfect Defense // Denting Blows [printed as: Ya viene el coco]", result.DeckAListText);
        Assert.Contains("1 Commander's Authority [printed as: El Senor Presidente]", result.DeckAListText);
        Assert.DoesNotContain("Perfect Defense // Denting Blows [printed as: El Senor Presidente]", result.DeckAListText);
    }

    [Fact]
    public async Task BuildAsync_FallbackResolvedCard_AnnotatesOnlyTheRenamedCard()
    {
        // Why: locks the post-83-04 ScryfallReferenceResolver migration — within the SAME batch, a
        // collection-hit name (Sol Ring) must NOT get a "[printed as: X]" annotation while a
        // SearchFallback-recovered name (Bolty Zap -> Lightning Bolt) DOES, proving the shared
        // collaborator's per-name match-back (not just batch-level success) still discriminates
        // correctly after the migration off the private inline batch-chunk-collect-fallback loop.
        var fallbackCard = new ScryfallCard(
            "Lightning Bolt", "{R}", "Instant", "Lightning Bolt deals 3 damage to any target.",
            null, null, [], ["R"], null, null, null);

        var service = CreateService(
            executeCollectionAsync: (request, _) => Task.FromResult(CreateCollectionResponse(request)),
            executeSearchAsync: (request, _) =>
            {
                var query = request.Parameters.FirstOrDefault(parameter => parameter.Name?.ToString() == "q")?.Value?.ToString() ?? string.Empty;
                var match = query.Contains("Bolty Zap", StringComparison.OrdinalIgnoreCase) ? fallbackCard : FindDefaultCard(query);
                return Task.FromResult(new RestResponse<ScryfallSearchResponse>(request)
                {
                    StatusCode = HttpStatusCode.OK,
                    Data = new ScryfallSearchResponse(match is null ? [] : [match])
                });
            });

        var result = await service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckAName = "Fallback Color",
            DeckABracket = "Clash",
            DeckASource = """
Commander
1 Tymna the Weaver

Deck
1 Bolty Zap
1 Sol Ring
""",
            DeckBName = "Partners",
            DeckBBracket = "High-Power",
            DeckBSource = """
Commander
1 Tymna the Weaver

Deck
1 Sol Ring
1 Counterspell
"""
        });

        Assert.Contains("1 Lightning Bolt [printed as: Bolty Zap]", result.DeckAListText);
        Assert.Contains("1 Sol Ring", result.DeckAListText);
        Assert.DoesNotContain("Sol Ring [printed as:", result.DeckAListText);
    }

    [Fact]
    public async Task BuildAsync_SpellFrontMdfc_CountsFrontFaceRolesAndStaysLand()
    {
        var seaGate = new ScryfallCard(
            "Sea Gate Restoration // Sea Gate, Reborn", null, "Sorcery // Land", null,
            null, null, [], ["U"], null, null, null,
            [
                new ScryfallCardFace("Sea Gate Restoration", "{4}{U}{U}{U}", "Sorcery", "Draw cards equal to the number of cards in your hand plus one. You have no maximum hand size for the rest of the game.", null, null),
                new ScryfallCardFace("Sea Gate, Reborn", "", "Land", "As this land enters, you may pay 3 life. If you don't, it enters tapped.\n{T}: Add {U}.", null, null)
            ],
            Layout: "modal_dfc");

        var service = CreateService(
            executeCollectionAsync: (request, _) => Task.FromResult(CreateCollectionResponse(request)),
            executeSearchAsync: (request, _) =>
            {
                var query = request.Parameters.FirstOrDefault(parameter => parameter.Name?.ToString() == "q")?.Value?.ToString() ?? string.Empty;
                // Why: resolve the MDFC through search fallback while leaving the default cards on the shared fixture path.
                var match = query.Contains("Sea Gate Restoration", StringComparison.OrdinalIgnoreCase) ? seaGate : FindDefaultCard(query);
                return Task.FromResult(new RestResponse<ScryfallSearchResponse>(request)
                {
                    StatusCode = HttpStatusCode.OK,
                    Data = new ScryfallSearchResponse(match is null ? [] : [match])
                });
            });

        var result = await service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckAName = "Sea Gate",
            DeckABracket = "Clash",
            DeckASource = """
Commander
1 Tymna the Weaver

Deck
1 Sea Gate Restoration // Sea Gate, Reborn
1 Sol Ring
""",
            DeckBName = "Partners",
            DeckBBracket = "High-Power",
            DeckBSource = """
Commander
1 Tymna the Weaver

Deck
1 Sol Ring
1 Counterspell
"""
        });

        Assert.Contains("Sea Gate Restoration", result.DeckAListText);
        Assert.Contains("Lands: 1  Ramp: 1  Draw: 1", result.InputSummary);
        Assert.Contains("Lands: 0  Ramp: 1  Draw: 0", result.InputSummary);
        Assert.Contains("  lands: 1", result.ComparisonContextText);
        Assert.Contains("  mana_curve: 0-1=2, 2=0, 3=0, 4=0, 5+=0", result.ComparisonContextText);
        Assert.Contains("  average_mana_value: 1.00", result.ComparisonContextText);
    }

    [Fact]
    public async Task BuildAsync_EmitsCommanderSection_WhenDeckHasNoExplicitCommanderHeader()
    {
        var service = CreateService();
        var deckText = """
1 Atraxa, Praetors' Voice
1 Sol Ring
1 Arcane Signet
1 Counterspell
""";

        var result = await service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckABracket = "Clash",
            DeckASource = deckText,
            DeckBBracket = "Clash",
            DeckBSource = deckText
        });

        var deckAListText = result.DeckAListText.Replace("\r\n", "\n");

        Assert.StartsWith("Commander\n1 Atraxa, Praetors' Voice", deckAListText, StringComparison.Ordinal);
        Assert.Contains("\nMainboard\n", deckAListText, StringComparison.Ordinal);
        Assert.Equal("Atraxa, Praetors' Voice", result.ResolvedDeckACommander);
    }

    [Fact]
    public async Task BuildAsync_RoundTripsExportedDeckText_WhenOriginalLackedCommanderHeader()
    {
        var service = CreateService();
        var original = """
1 Atraxa, Praetors' Voice
1 Sol Ring
1 Arcane Signet
1 Counterspell
""";

        var first = await service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckABracket = "Clash",
            DeckASource = original,
            DeckBBracket = "Clash",
            DeckBSource = original
        });

        // Feed the exported decklist text back in as the source — this is what
        // the zip round-trip does after a download + re-upload cycle.
        var second = await service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckABracket = "Clash",
            DeckASource = first.DeckAListText,
            DeckBBracket = "Clash",
            DeckBSource = first.DeckBListText
        });

        Assert.Equal("Atraxa, Praetors' Voice", second.ResolvedDeckACommander);
        Assert.Equal("Atraxa, Praetors' Voice", second.ResolvedDeckBCommander);
        Assert.Equal(first.DeckAListText, second.DeckAListText);
    }

    [Fact]
    public async Task BuildAsync_FallbackSearchHttpFailure_PropagatesOriginalMessage_NotDeckLabeledReWrap()
    {
        // Why (Phase 83 WR-01): a per-name fallback-SEARCH HTTP failure must keep its ORIGINAL message
        // (no "Deck A"/"comparison packet" text) so DeckPacketController routes it through the friendly
        // UpstreamErrorMessageBuilder copy instead of rendering an internal-sounding string raw. Only a
        // cards/collection-CALL failure gets the deck-labeled re-wrap (covered by the next test).
        var service = CreateService(
            executeCollectionAsync: (request, _) => Task.FromResult(CreateCollectionResponseForRequestedCardsOnly(request)),
            executeSearchAsync: (request, _) => Task.FromResult(new RestResponse<ScryfallSearchResponse>(request)
            {
                StatusCode = HttpStatusCode.ServiceUnavailable,
                Data = null
            }));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckAName = "Fallback Failure",
            DeckABracket = "Clash",
            DeckASource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Bolty Zap
1 Sol Ring
""",
            DeckBName = "Partners",
            DeckBBracket = "High-Power",
            DeckBSource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
1 Counterspell
"""
        }));

        Assert.Contains("Scryfall fallback lookup failed while resolving", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Deck A", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("comparison packet", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_CollectionCallHttpFailure_ReWrapsWithDeckLabeledMessage()
    {
        // The cards/collection-CALL failure (distinct from a fallback-search failure) keeps the
        // deck-labeled re-wrap the controller relies on to render it raw for the correct deck.
        var service = CreateService(
            executeCollectionAsync: (request, _) => Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.ServiceUnavailable,
                Data = null
            }));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckAName = "Collection Failure",
            DeckABracket = "Clash",
            DeckASource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
""",
            DeckBName = "Partners",
            DeckBBracket = "High-Power",
            DeckBSource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
1 Counterspell
"""
        }));

        Assert.Contains("Deck A", exception.Message, StringComparison.Ordinal);
        Assert.Contains("comparison packet", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BuildAsync_CollectionReturnsDuplicateCardName_DedupsInsteadOfCrashing()
    {
        // Why (Phase 83 WR-02): the migration deliberately dedups resolved cards by Name. This fixes a
        // latent ArgumentException in BuildDeckSummary's ToDictionary(card => card.Name) when
        // cards/collection returns two entries with the same Name, and drops orphan cards that never
        // matched a request name (which BuildDeckSummary never looked up, so the paste artifact is
        // unchanged). This is an intentional, tested divergence from the pre-refactor AddRange, not a
        // regression.
        var duplicated = new ScryfallCard("Sol Ring", "{1}", "Artifact", "{T}: Add {C}{C}.", null, null, [], [], null, null, null);
        var service = CreateService(
            executeCollectionAsync: (request, _) => Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse(new List<ScryfallCard> { duplicated, duplicated }, [])
            }));

        var result = await service.BuildAsync(new DeckComparisonRequest
        {
            WorkflowStep = 2,
            DeckAName = "Duplicate Names",
            DeckABracket = "Clash",
            DeckASource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
""",
            DeckBName = "Partners",
            DeckBBracket = "High-Power",
            DeckBSource = """
Commander
1 Atraxa, Praetors' Voice

Deck
1 Sol Ring
"""
        });

        Assert.NotNull(result);
    }

    [Fact]
    public async Task BuildAsync_TwoDecks_PopulatesStatTableWithCountersTutorsAndFastMana()
    {
        var service = StatTableServiceWithCards(
            new ScryfallCard("Mana Crypt", "{0}", "Artifact", "{T}: Add {C}{C}.", null, null, [], [], null, null, null));
        var result = await service.BuildAsync(StatTableRequest(
            "1 Mana Crypt\n1 Sol Ring\n1 Counterspell", "1 Sol Ring\n1 Arcane Signet\n1 Wrath of God"));

        var table = Assert.IsType<DeckComparisonStatTable>(result.StatTable);
        Assert.Equal(20, table.Rows.Count);
        Assert.Equal(new DeckComparisonStatRow("Counterspells", "1", "0", "-1"), table.Rows.Single(row => row.Label == "Counterspells"));
        Assert.Equal(new DeckComparisonStatRow("Fast mana", "1", "0", "-1"), table.Rows.Single(row => row.Label == "Fast mana"));
        Assert.Equal(new DeckComparisonStatRow("Tutors", "0", "0", "0"), table.Rows.Single(row => row.Label == "Tutors"));
        Assert.Equal(new DeckComparisonStatRow("Board wipes", "0", "1", "+1"), table.Rows.Single(row => row.Label == "Board wipes"));
    }

    [Fact]
    public async Task BuildAsync_StatTable_ClosingPowerIsRawNotComboInflated()
    {
        var result = await CreateService(spellbook: new FakeCommanderSpellbookService())
            .BuildAsync(StatTableRequest("1 Sol Ring", "1 Sol Ring"));

        var table = Assert.IsType<DeckComparisonStatTable>(result.StatTable);
        Assert.Equal("0", table.Rows.Single(row => row.Label == "Closing power").DeckAValue);
        Assert.Equal("1", table.Rows.Single(row => row.Label == "Combos").DeckAValue);
        Assert.Contains("closing_power=3", result.ComparisonContextText);
    }

    [Fact]
    public async Task BuildAsync_StatTable_CountsSpotRemovalAndProtection()
    {
        var service = StatTableServiceWithCards(
            new ScryfallCard("Swords to Plowshares", "{W}", "Instant", "Exile target creature.", null, null, [], ["W"], null, null, null),
            new ScryfallCard("Test Protection", "{W}", "Instant", "Target creature gains hexproof until end of turn.", null, null, [], ["W"], null, null, null),
            new ScryfallCard("Test Land", "", "Land", "Exile target creature. Target creature gains hexproof.", null, null, [], [], null, null, null));
        var result = await service.BuildAsync(StatTableRequest("3 Swords to Plowshares\n2 Test Protection\n1 Test Land", "1 Sol Ring"));

        var table = Assert.IsType<DeckComparisonStatTable>(result.StatTable);
        Assert.Equal("3", table.Rows.Single(row => row.Label == "Spot removal").DeckAValue);
        Assert.Equal("2", table.Rows.Single(row => row.Label == "Protection").DeckAValue);
    }

    [Fact]
    public async Task BuildAsync_StatTable_CurveZeroToOneExcludesLands()
    {
        var service = StatTableServiceWithCards(
            new ScryfallCard("Forest", "", "Basic Land — Forest", "", null, null, [], ["G"], null, null, null));
        var result = await service.BuildAsync(StatTableRequest("1 Forest\n1 Sol Ring", "1 Sol Ring"));

        var table = Assert.IsType<DeckComparisonStatTable>(result.StatTable);
        Assert.Equal("1", table.Rows.Single(row => row.Label == "Lands").DeckAValue);
        Assert.Equal("1", table.Rows.Single(row => row.Label == "MV 0-1 (nonland)").DeckAValue);
    }

    private static DeckComparisonRequest StatTableRequest(string deckA, string deckB) => new()
    {
        WorkflowStep = 2,
        DeckAName = "Baseline",
        DeckBName = "Comparison",
        DeckABracket = "Clash",
        DeckBBracket = "Clash",
        DeckASource = "Commander\n1 Atraxa, Praetors' Voice\n\nDeck\n" + deckA,
        DeckBSource = "Commander\n1 Atraxa, Praetors' Voice\n\nDeck\n" + deckB
    };

    private static DeckComparisonService StatTableServiceWithCards(params ScryfallCard[] cards) =>
        CreateService(executeCollectionAsync: (request, _) => Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
        {
            StatusCode = HttpStatusCode.OK,
            Data = new ScryfallCollectionResponse(GetDefaultCards().Concat(cards).ToList(), [])
        }));

    private static DeckComparisonService CreateService(
        Func<RestRequest, CancellationToken, Task<RestResponse<ScryfallCollectionResponse>>>? executeCollectionAsync = null,
        Func<RestRequest, CancellationToken, Task<RestResponse<ScryfallSearchResponse>>>? executeSearchAsync = null,
        ICommanderSpellbookService? spellbook = null)
    {
        return TestServiceFactory.CreateDeckComparisonService(
            new FakeMoxfieldDeckImporter(),
            new FakeArchidektDeckImporter(),
            new MoxfieldParser(),
            new ArchidektParser(),
            spellbook ?? new FakeCommanderSpellbookService(),
            executeCollectionAsync: executeCollectionAsync ?? ((request, _) => Task.FromResult(CreateCollectionResponse(request))),
            executeSearchAsync: executeSearchAsync ?? ((request, _) => Task.FromResult(CreateSearchResponse(request))));
    }

    private static RestResponse<ScryfallCollectionResponse> CreateCollectionResponse(RestRequest request)
    {
        return new RestResponse<ScryfallCollectionResponse>(request)
        {
            StatusCode = HttpStatusCode.OK,
            Data = new ScryfallCollectionResponse(GetDefaultCards().ToList(), [])
        };
    }

    private static RestResponse<ScryfallCollectionResponse> CreateCollectionResponseForRequestedCardsOnly(RestRequest request)
    {
        var body = request.Parameters
            .FirstOrDefault(parameter => string.Equals(parameter.Name?.ToString(), "application/json", StringComparison.OrdinalIgnoreCase))
            ?.Value?
            .ToString() ?? string.Empty;

        var exactMatches = GetDefaultCards()
            .Where(card => body.Contains($"\"{card.Name}\"", StringComparison.Ordinal))
            .ToList();

        return new RestResponse<ScryfallCollectionResponse>(request)
        {
            StatusCode = HttpStatusCode.OK,
            Data = new ScryfallCollectionResponse(exactMatches, [])
        };
    }

    private static RestResponse<ScryfallSearchResponse> CreateSearchResponse(RestRequest request)
    {
        var query = request.Parameters.FirstOrDefault(parameter => parameter.Name?.ToString() == "q")?.Value?.ToString() ?? string.Empty;
        var match = FindDefaultCard(query);
        return new RestResponse<ScryfallSearchResponse>(request)
        {
            StatusCode = HttpStatusCode.OK,
            Data = new ScryfallSearchResponse(match is null ? [] : [match])
        };
    }

    private static RestResponse<ScryfallSearchResponse> CreateFallbackSearchResponse(RestRequest request)
    {
        var query = request.Parameters.FirstOrDefault(parameter => parameter.Name?.ToString() == "q")?.Value?.ToString() ?? string.Empty;
        var match = query switch
        {
            var value when value.Contains("Ya viene el coco", StringComparison.OrdinalIgnoreCase)
                => new ScryfallCard("Perfect Defense // Denting Blows", "{2}{W}", "Instant", "Choose one.", null, null, [], ["W"], null, null, null,
                    [
                        new ScryfallCardFace("Perfect Defense", "{2}{W}", "Instant", "Prevent all combat damage that would be dealt this turn.", null, null),
                        new ScryfallCardFace("Denting Blows", "{2}{R}", "Instant", "Denting Blows deals 4 damage to target creature.", null, null)
                    ]),
            var value when value.Contains("El Senor Presidente", StringComparison.OrdinalIgnoreCase)
                => new ScryfallCard("Commander's Authority", "{3}{W}", "Enchantment — Aura", "Enchant creature\nEnchanted creature has vigilance.", null, null, [], ["W"], null, null, null),
            _ => FindDefaultCard(query)
        };

        return new RestResponse<ScryfallSearchResponse>(request)
        {
            StatusCode = HttpStatusCode.OK,
            Data = new ScryfallSearchResponse(match is null ? [] : [match])
        };
    }

    private static IReadOnlyList<ScryfallCard> GetDefaultCards() =>
    [
        new("Atraxa, Praetors' Voice", "{G}{W}{U}{B}", "Legendary Creature — Phyrexian Angel Horror", "Flying, vigilance, deathtouch, lifelink. At the beginning of your end step, proliferate.", "4", "4", ["Flying"], ["G", "W", "U", "B"], null, null, null),
        new("Tymna the Weaver", "{1}{W}{B}", "Legendary Creature — Human Cleric", "Lifelink\nAt the beginning of your postcombat main phase, you may pay X life. If you do, draw X cards.", "2", "2", ["Lifelink"], ["W", "B"], null, null, null),
        new("Thrasios, Triton Hero", "{G/U}", "Legendary Creature — Merfolk Wizard", "{4}: Scry 1, then reveal the top card of your library. If it's a land card, put it onto the battlefield tapped. Otherwise, draw a card.", "1", "3", [], ["G", "U"], null, null, null),
        new("Sol Ring", "{1}", "Artifact", "{T}: Add {C}{C}.", null, null, [], [], null, null, null),
        new("Arcane Signet", "{2}", "Artifact", "{T}: Add one mana of any color in your commander's color identity.", null, null, [], [], null, null, null),
        new("Smothering Tithe", "{3}{W}", "Enchantment", "Whenever an opponent draws a card, that player may pay {2}. If the player doesn't, you create a Treasure token.", null, null, ["Treasure"], ["W"], null, null, null),
        new("Cultivate", "{2}{G}", "Sorcery", "Search your library for up to two basic land cards, reveal those cards, put one onto the battlefield tapped and the other into your hand, then shuffle.", null, null, [], ["G"], null, null, null),
        new("Counterspell", "{U}{U}", "Instant", "Counter target spell.", null, null, [], ["U"], null, null, null),
        new("Wrath of God", "{2}{W}{W}", "Sorcery", "Destroy all creatures. They can't be regenerated.", null, null, [], ["W"], null, null, null)
    ];

    private static ScryfallCard? FindDefaultCard(string query)
    {
        var normalizedQuery = NormalizeLookup(query);
        return GetDefaultCards().FirstOrDefault(card =>
            normalizedQuery.Contains(NormalizeLookup(card.Name), StringComparison.Ordinal)
            || (card.CardFaces?.Any(face => normalizedQuery.Contains(NormalizeLookup(face.Name), StringComparison.Ordinal)) ?? false));
    }

    private static string NormalizeLookup(string value)
        => value
            .Trim()
            .Replace("\"", string.Empty, StringComparison.Ordinal)
            .Replace("'", string.Empty, StringComparison.Ordinal)
            .Replace("(", string.Empty, StringComparison.Ordinal)
            .Replace(")", string.Empty, StringComparison.Ordinal)
            .ToLowerInvariant();

    private sealed class FakeMoxfieldDeckImporter : IMoxfieldDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => Task.FromResult(new List<DeckEntry>());
    }

    private sealed class FakeArchidektDeckImporter : IArchidektDeckImporter
    {
        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => Task.FromResult(new List<DeckEntry>());
    }

    private sealed class FakeCommanderSpellbookService : ICommanderSpellbookService
    {
        public List<IReadOnlyList<DeckEntry>> RecordedDecks { get; } = new();

        public Task<CommanderSpellbookResult?> FindCombosAsync(IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
        {
            RecordedDecks.Add(entries.ToArray());
            var names = entries.Select(entry => entry.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (names.Contains("Atraxa, Praetors' Voice"))
            {
                return Task.FromResult<CommanderSpellbookResult?>(new CommanderSpellbookResult(
                    [
                        new SpellbookCombo(
                            ["Atraxa, Praetors' Voice", "Sol Ring"],
                            ["Infinite value setup"],
                            "Test combo instructions.")
                    ],
                    [
                        new SpellbookAlmostCombo(
                            "Doubling Season",
                            ["Atraxa, Praetors' Voice"],
                            ["Planeswalker burst"],
                            "Test almost-combo instructions.")
                    ]));
            }

            if (names.Contains("Tymna the Weaver"))
            {
                return Task.FromResult<CommanderSpellbookResult?>(new CommanderSpellbookResult(
                    [
                        new SpellbookCombo(
                            ["Tymna the Weaver", "Thrasios, Triton Hero"],
                            ["Value engine"],
                            "Partner test combo.")
                    ],
                    []));
            }

            return Task.FromResult<CommanderSpellbookResult?>(null);
        }
    }
}
