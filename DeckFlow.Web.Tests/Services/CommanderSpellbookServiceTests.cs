using DeckFlow.Core.Models;
using DeckFlow.Core.Integration;
using DeckFlow.Web.Services;
using Microsoft.Extensions.Caching.Memory;
using System.Net;
using System.Net.Http;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Tests for <see cref="CommanderSpellbookService"/> covering combo lookup, Moxfield fallback parsing, and API failure handling.
/// </summary>
public sealed class CommanderSpellbookServiceTests
{
    // Helper to build a minimal DeckEntry for "mainboard"
    private static DeckEntry MainboardEntry(string name) => new DeckEntry
    {
        Name = name,
        NormalizedName = name.ToLowerInvariant(),
        Quantity = 1,
        Board = "mainboard"
    };

    private static DeckEntry CommanderEntry(string name) => new DeckEntry
    {
        Name = name,
        NormalizedName = name.ToLowerInvariant(),
        Quantity = 1,
        Board = "commander"
    };

    private static CommanderSpellbookService BuildService(StubHttpMessageHandler stub, IMemoryCache? cache = null)
    {
        var factory = new FakeHttpClientFactory(new Dictionary<string, HttpMessageHandler>
        {
            ["commander-spellbook"] = stub
        });
        return TestServiceFactory.CreateCommanderSpellbookService(
            factory,
            cache ?? new MemoryCache(new MemoryCacheOptions()));
    }

    [Fact]
    public async Task FindAllCombosAsync_SendsGivenNamesWithoutResolvingThem()
    {
        var bodies = new List<string>();
        var resolver = CanonicalResolver();
        var service = BuildRecordingService(bodies, EmptyResponse, resolver);
        DeckEntry[] entries = [MainboardEntry($" {DoubleFaced} "), CommanderEntry("Commander"), MainboardEntry(DoubleFaced)];

        Assert.NotNull(await service.FindAllCombosAsync(entries));

        Assert.Equal(0, resolver.CallCount);
        string body = Assert.Single(bodies);
        Assert.Equal(new[] { "Commander" }, SentNames(body, "commanders"));
        Assert.Equal(new[] { DoubleFaced }, SentNames(body, "main"));

        Assert.NotNull(await service.FindCombosAsync(entries));

        Assert.Equal(1, resolver.CallCount);
        Assert.Equal(2, bodies.Count);
    }

    [Fact]
    public async Task FindAllCombosAsync_DropsRepeatedFacesBeforeDeduplicationAndCaching()
    {
        var bodies = new List<string>();
        var service = BuildRecordingService(bodies, EmptyResponse);
        DeckEntry[] entries =
        [
            CommanderEntry("Commander // commander"),
            MainboardEntry("X // X"),
            MainboardEntry("X"),
            MainboardEntry("A // B // a"),
            MainboardEntry(DoubleFaced),
        ];

        Assert.NotNull(await service.FindAllCombosAsync(entries));
        Assert.NotNull(await service.FindAllCombosAsync(
            [CommanderEntry("Commander"), MainboardEntry("X"), MainboardEntry("A // B"), MainboardEntry(DoubleFaced)]));

        var body = Assert.Single(bodies);
        Assert.Equal(new[] { "Commander" }, SentNames(body, "commanders"));
        Assert.Equal(new[] { "A // B", DoubleFaced, "X" }, SentNames(body, "main"));

        bodies.Clear();
        Assert.NotNull(await service.FindCombosAsync([MainboardEntry("X // X")]));
        Assert.Equal(new[] { "X // X" }, SentNames(Assert.Single(bodies), "main"));
    }

    [Fact]
    public async Task FindAllCombosAsync_PreCancelled_ReturnsNullWithoutWarningOrPost()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var logger = new FakeLogger<CommanderSpellbookService>();
        var bodies = new List<string>();
        var service = BuildRecordingService(bodies, EmptyResponse, logger: logger);

        var result = await service.FindAllCombosAsync([MainboardEntry("X")], cancellation.Token);

        Assert.Null(result);
        Assert.Empty(bodies);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
    }

    [Fact]
    public async Task FindAllCombosAsync_ReturnsMoreThanTwenty()
    {
        var stub = new StubHttpMessageHandler();
        EnqueuePage(stub, Enumerable.Range(1, 25).Select(id => id.ToString()).ToArray());

        var result = await BuildService(stub).FindAllCombosAsync([MainboardEntry("A"), MainboardEntry("B")]);

        Assert.NotNull(result);
        Assert.Equal(25, result.IncludedCombos.Count);
    }

    [Fact]
    public async Task FindAllCombosAsync_ReadsLaterPages()
    {
        var stub = new StubHttpMessageHandler();
        EnqueuePage(stub, ["first", "repeated", null], "https://example.invalid/other?limit=1000&offset=1000");
        EnqueuePage(stub, ["repeated", "later", null]);
        var sut = BuildService(stub);
        DeckEntry[] deck = [MainboardEntry("A"), MainboardEntry("B")];

        var result = await sut.FindAllCombosAsync(deck);

        Assert.NotNull(result);
        Assert.Equal(new[] { "first", "repeated", "anonymous", "later", "anonymous" },
            result.IncludedCombos.Select(combo => combo.Instructions));
        Assert.Same(result, await sut.FindAllCombosAsync(deck));
        Assert.Equal(2, stub.CallCount);
        var page = stub.RecordedRequests[1];
        Assert.Equal("POST", page.Method);
        Assert.Equal("https://backend.commanderspellbook.com/find-my-combos?limit=1000&offset=1000",
            page.RequestUri?.AbsoluteUri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/find-my-combos?limit=1000&offset=1000")]
    [InlineData("/find-my-combos?limit=1000&offset=oops")]
    public async Task FindAllCombosAsync_ReturnsNullWhenALaterPageFails(string? invalidNext)
    {
        var stub = new StubHttpMessageHandler();
        EnqueuePage(stub, ["first"], "/find-my-combos?limit=1000&offset=1000");
        if (invalidNext is null)
        {
            stub.Enqueue(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("invalid JSON") });
        }
        else
        {
            EnqueuePage(stub, ["later"], invalidNext);
        }

        var sut = BuildService(stub);
        DeckEntry[] deck = [MainboardEntry("A"), MainboardEntry("B")];
        Assert.Null(await sut.FindAllCombosAsync(deck));
        Assert.Equal(2, stub.CallCount);

        EnqueuePage(stub, ["retry"]);
        Assert.NotNull(await sut.FindAllCombosAsync(deck));
        Assert.Equal(3, stub.CallCount);
    }

    [Fact]
    public async Task FindAllCombosAsync_ReturnsNullWhenMoreThanTwentyPagesAreNeeded()
    {
        var stub = new StubHttpMessageHandler();
        for (int page = 1; page <= 20; page++)
        {
            EnqueuePage(stub, ["repeated"], $"/find-my-combos?limit=1000&offset={page * 1000}");
        }

        Assert.Null(await BuildService(stub).FindAllCombosAsync([MainboardEntry("A"), MainboardEntry("B")]));
        Assert.Equal(20, stub.CallCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FindCombosAsync_StillStopsAtTwenty(bool unlimitedFirst)
    {
        var stub = new StubHttpMessageHandler();
        var ids = Enumerable.Range(1, 25).Select(id => id.ToString()).ToArray();
        EnqueuePage(stub, ids, unlimitedFirst ? null : "/find-my-combos?limit=1000&offset=1000");
        var sut = BuildService(stub);
        DeckEntry[] deck = [MainboardEntry("A"), MainboardEntry("B")];
        if (unlimitedFirst)
        {
            Assert.NotNull(await sut.FindAllCombosAsync(deck));
            EnqueuePage(stub, ids, "/find-my-combos?limit=1000&offset=1000");
        }

        var result = await sut.FindCombosAsync(deck);

        Assert.NotNull(result);
        Assert.Equal(20, result.IncludedCombos.Count);
        Assert.Equal(unlimitedFirst ? 2 : 1, stub.CallCount);
    }

    private static void EnqueuePage(StubHttpMessageHandler stub, string?[] ids, string? next = null)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            next,
            results = new
            {
                included = ids.Select(id => new
                {
                    id,
                    uses = new[] { "A", "B" }.Select(name => new { card = new { name } }),
                    produces = new[] { new { feature = new { name = "Infinite mana" } } },
                    description = id ?? "anonymous",
                }),
                almostIncluded = Array.Empty<object>(),
            },
        });
        stub.Enqueue(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        });
    }

    [Fact]
    public async Task FindCombosAsync_SingleCombo_ReturnsCombo()
    {
        const string json = """
{
  "results": {
    "included": [
      {
        "uses": [{"card": {"name": "Thrasios, Triton Hero"}}, {"card": {"name": "Tymna the Weaver"}}],
        "produces": [{"feature": {"name": "Infinite mana"}}],
        "description": "Step 1: tap Thrasios."
      }
    ],
    "almostIncluded": []
  }
}
""";
        var stub = new StubHttpMessageHandler();
        stub.Enqueue(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        });

        var sut = BuildService(stub);
        var deck = new List<DeckEntry> { MainboardEntry("Thrasios, Triton Hero"), MainboardEntry("Tymna the Weaver") };

        var result = await sut.FindCombosAsync(deck, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Single(result.IncludedCombos);
        Assert.Contains("Infinite mana", result.IncludedCombos[0].Results);
        Assert.Contains("Thrasios, Triton Hero", result.IncludedCombos[0].CardNames);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("[]", 0)]
    [InlineData("""[{"quantity":0}]""", 0)]
    [InlineData("""[{"quantity":1}]""", 1)]
    [InlineData("""[{"quantity":2}]""", 2)]
    [InlineData("[{}]", 1)]
    [InlineData("""[{"quantity":1.5}]""", 1)]
    [InlineData("""[{"quantity":"2"}]""", 1)]
    [InlineData("""[{"quantity":2},{},{"quantity":-1}]""", 3)]
    public void ParseResponse_RequiresQuantities_DerivesTemplateRequirementCount(
        string? requirementsJson, int expectedCount)
    {
        var requirementsProperty = requirementsJson is null ? "" : $", \"requires\": {requirementsJson}";
        var json = $$$"""
            {
              "results": {
                "included": [
                  {
                    "uses": [{"card": {"name": "Hullbreaker Horror"}}, {"card": {"name": "Sol Ring"}}],
                    "produces": [{"feature": {"name": "Infinite mana"}}]{{{requirementsProperty}}}
                  }
                ]
              }
            }
            """;

        var result = CommanderSpellbookService.ParseResponse(json, ["Sol Ring", "Island"]);

        Assert.NotNull(result);
        var combo = Assert.Single(result.IncludedCombos);
        Assert.Equal(new[] { "Hullbreaker Horror", "Sol Ring" }, combo.CardNames);
        Assert.Equal(expectedCount, combo.TemplateRequirementCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ParseResponse_TwoCardComboPastDisplayCap_OnlyIncludesVariantWithoutTemplate(bool requiresTemplate)
    {
        const string fillerVariant = """
            {
              "uses": [{"card": {"name": "Sol Ring"}}, {"card": {"name": "Island"}}, {"card": {"name": "Forest"}}],
              "produces": [{"feature": {"name": "Infinite untaps"}}]
            }
            """;
        var requirementsProperty = requiresTemplate
            ? """, "requires": [{"template": {"name": "Additional permanent"}, "quantity": 1}]"""
            : "";
        var json = $$$"""
            {
              "results": {
                "included": [
                  {{{string.Join(", ", Enumerable.Repeat(fillerVariant, 20))}}},
                  {
                    "uses": [{"card": {"name": "Isochron Scepter"}}, {"card": {"name": "Dramatic Reversal"}}],
                    "produces": [{"feature": {"name": "Infinite mana"}}]{{{requirementsProperty}}}
                  }
                ]
              }
            }
            """;

        var result = CommanderSpellbookService.ParseResponse(
            json, ["Sol Ring", "Island", "Forest", "Isochron Scepter", "Dramatic Reversal"], includeAgentDetail: true);

        Assert.NotNull(result);
        Assert.Equal(20, result.IncludedCombos.Count);
        Assert.NotNull(result.Truncation);
        Assert.Equal(21, result.Truncation.IncludedTotal);
        var twoCardCombos = result.TwoCardCombos;
        Assert.NotNull(twoCardCombos);
        if (requiresTemplate)
        {
            Assert.Empty(twoCardCombos);
        }
        else
        {
            Assert.Equal(["Isochron Scepter", "Dramatic Reversal"], Assert.Single(twoCardCombos).CardNames);
        }
    }

    [Fact]
    public void ParseResponse_DefaultDetail_TwoCardComboPastDisplayCap_StillCollected()
    {
        const string fillerVariant = """
            {
              "uses": [{"card": {"name": "Sol Ring"}}, {"card": {"name": "Island"}}, {"card": {"name": "Forest"}}],
              "produces": [{"feature": {"name": "Infinite untaps"}}]
            }
            """;
        var json = $$$"""
            {
              "results": {
                "included": [
                  {{{string.Join(", ", Enumerable.Repeat(fillerVariant, 20))}}},
                  {
                    "uses": [{"card": {"name": "Isochron Scepter"}}, {"card": {"name": "Dramatic Reversal"}}],
                    "produces": [{"feature": {"name": "Infinite mana"}}]
                  },
                  {
                    "uses": [{"card": {"name": "Basalt Monolith"}}, {"card": {"name": "Rings of Brighthearth"}}],
                    "produces": [{"feature": {"name": "Infinite mana"}}],
                    "requires": [{"template": {"name": "Additional permanent"}, "quantity": 1}]
                  },
                  {
                    "uses": [{"card": {"name": "Forest"}}, {"card": {"name": "Island"}}, {"card": {"name": "Basalt Monolith"}}],
                    "produces": [{"feature": {"name": "Infinite mana"}}]
                  }
                ]
              }
            }
            """;

        var result = CommanderSpellbookService.ParseResponse(
            json, ["Sol Ring", "Island", "Forest", "Isochron Scepter", "Dramatic Reversal", "Basalt Monolith", "Rings of Brighthearth"]);

        Assert.NotNull(result);
        Assert.Equal(20, result.IncludedCombos.Count);
        Assert.NotNull(result.Truncation);
        Assert.Null(result.Truncation.IncludedTotal);
        Assert.NotNull(result.TwoCardCombos);
        Assert.Equal(["Isochron Scepter", "Dramatic Reversal"], Assert.Single(result.TwoCardCombos).CardNames);
    }

    [Theory]
    [InlineData("""{"results":{"included":[]}}""", true)]
    [InlineData("""{"next":null,"results":{"included":[]}}""", true)]
    [InlineData("""{"next":"https://example.com/next","results":{"included":[]}}""", false)]
    [InlineData("""{"next":"https://example.com/next","results":{}}""", false)]
    public void ParseResponse_ReportsIncludedScanCompleteness(string json, bool expected)
    {
        var result = CommanderSpellbookService.ParseResponse(json, []);

        Assert.NotNull(result);
        Assert.Equal(expected, result.IncludedComboScanComplete);
    }

    [Fact]
    public void ParseResponse_DefaultDetail_OmitsTotalsAndInventoryDetails()
    {
        var result = CommanderSpellbookService.ParseResponse(BuildDetailResponse(), ["Sol Ring", "Island"]);

        Assert.NotNull(result);
        Assert.NotNull(result.Truncation);
        Assert.Null(Assert.Single(result.IncludedCombos).InventoryDetails);
        Assert.Equal(15, result.AlmostIncludedCombos.Count);
        Assert.All(result.AlmostIncludedCombos, combo => Assert.Null(combo.InventoryDetails));
        Assert.Equal(1, result.Truncation.IncludedReturned);
        Assert.Equal(15, result.Truncation.AlmostReturned);
        Assert.Null(result.Truncation.IncludedTotal);
        Assert.Null(result.Truncation.AlmostTotal);
        Assert.Null(result.Truncation.IncludedTruncated);
        Assert.Null(result.Truncation.AlmostTruncated);
    }

    [Fact]
    public void ParseResponse_DefaultDetail_IgnoresMalformedVariantPastCap()
    {
        var json = BuildDetailResponse(includeMalformedVariant: true);
        var result = CommanderSpellbookService.ParseResponse(json, ["Sol Ring", "Island"]);
        var agentResult = CommanderSpellbookService.ParseResponse(json, ["Sol Ring", "Island"], includeAgentDetail: true);

        Assert.NotNull(agentResult);
        Assert.NotNull(agentResult.Truncation);
        Assert.Equal(17, agentResult.Truncation.AlmostTotal);
        Assert.NotNull(result);
        Assert.NotNull(result.Truncation);
        Assert.Equal(15, result.AlmostIncludedCombos.Count);
        Assert.Null(result.Truncation.AlmostTotal);
    }

    [Fact]
    public void ParseResponse_AgentDetail_ReportsTotalsAndInventoryDetails()
    {
        var result = CommanderSpellbookService.ParseResponse(
            BuildDetailResponse(), ["Sol Ring", "Island"], includeAgentDetail: true);

        Assert.NotNull(result);
        Assert.NotNull(result.Truncation);
        Assert.Equal(1, result.Truncation.IncludedTotal);
        Assert.Equal(16, result.Truncation.AlmostTotal);
        Assert.NotNull(Assert.Single(result.IncludedCombos).InventoryDetails);
        Assert.Equal(15, result.AlmostIncludedCombos.Count);
        Assert.All(result.AlmostIncludedCombos, combo => Assert.NotNull(combo.InventoryDetails));
    }

    [Fact]
    public async Task FindCombosAsync_DefaultThenAgentDetailInstancesSharingCache_DoNotShareResults()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var factory = new FakeHttpClientFactory([]);
        var pipelines = new FakeResiliencePipelineProvider();
        var canonicalNames = new FakeCanonicalCardNameResolver();
        var json = BuildDetailResponse();
        var calls = 0;
        Task<string?> PostJsonAsync(string body, CancellationToken token)
        {
            calls++;
            return Task.FromResult<string?>(json);
        }

        var defaultService = CommanderSpellbookComposition.Create(factory, pipelines, cache, canonicalNames, postJsonAsync: PostJsonAsync);
        var agentService = CommanderSpellbookComposition.Create(
            factory, pipelines, cache, canonicalNames, postJsonAsync: PostJsonAsync, includeAgentDetail: true);
        DeckEntry[] entries = [MainboardEntry("Sol Ring"), MainboardEntry("Island")];

        var defaultResult = await defaultService.FindCombosAsync(entries);
        var agentResult = await agentService.FindCombosAsync(entries);

        Assert.Equal(2, calls);
        Assert.NotNull(defaultResult);
        Assert.NotNull(defaultResult.Truncation);
        Assert.Null(defaultResult.Truncation.AlmostTotal);
        Assert.Null(Assert.Single(defaultResult.IncludedCombos).InventoryDetails);
        Assert.NotNull(agentResult);
        Assert.NotNull(agentResult.Truncation);
        Assert.Equal(1, agentResult.Truncation.IncludedTotal);
        Assert.Equal(16, agentResult.Truncation.AlmostTotal);
        Assert.NotNull(Assert.Single(agentResult.IncludedCombos).InventoryDetails);
        Assert.All(agentResult.AlmostIncludedCombos, combo => Assert.NotNull(combo.InventoryDetails));
    }

    private static string BuildDetailResponse(bool includeMalformedVariant = false)
    {
        const string almostVariant = """
            {
              "uses": [{"card": {"name": "Sol Ring"}}, {"card": {"name": "Dramatic Reversal"}}],
              "produces": [{"feature": {"name": "Infinite mana"}}]
            }
            """;
        var lastVariants = includeMalformedVariant ? $"null, {almostVariant}" : almostVariant;
        return $$$"""
            {
              "results": {
                "included": [{
                  "uses": [{"card": {"name": "Sol Ring"}}, {"card": {"name": "Island"}}],
                  "produces": [{"feature": {"name": "Infinite mana"}}]
                }],
                "almostIncluded": [{{{string.Join(", ", Enumerable.Repeat(almostVariant, 15))}}}, {{{lastVariants}}}]
              }
            }
            """;
    }

    [Fact]
    public async Task ParseVariants_PopularityAndManaValueNeeded_Parsed()
    {
        const string json = """
{
  "results": {
    "included": [
      {
        "uses": [{"card": {"name": "Thrasios, Triton Hero"}}, {"card": {"name": "Tymna the Weaver"}}],
        "produces": [{"feature": {"name": "Infinite mana"}}],
        "description": "Step 1: tap Thrasios.",
        "popularity": 5000,
        "manaValueNeeded": 3
      }
    ],
    "almostIncluded": []
  }
}
""";
        var stub = new StubHttpMessageHandler();
        stub.Enqueue(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        });

        var sut = BuildService(stub);
        var deck = new List<DeckEntry> { MainboardEntry("Thrasios, Triton Hero"), MainboardEntry("Tymna the Weaver") };

        var result = await sut.FindCombosAsync(deck, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Single(result.IncludedCombos);
        Assert.Equal(5000, result.IncludedCombos[0].Popularity);
        Assert.Equal(3, result.IncludedCombos[0].ManaValueNeeded);
    }

    [Fact]
    public async Task ParseVariants_MissingRankingFields_DefaultsToNull()
    {
        const string json = """
{
  "results": {
    "included": [
      {
        "uses": [{"card": {"name": "Thrasios, Triton Hero"}}, {"card": {"name": "Tymna the Weaver"}}],
        "produces": [{"feature": {"name": "Infinite mana"}}],
        "description": "Step 1: tap Thrasios."
      }
    ],
    "almostIncluded": []
  }
}
""";
        var stub = new StubHttpMessageHandler();
        stub.Enqueue(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        });

        var sut = BuildService(stub);
        var deck = new List<DeckEntry> { MainboardEntry("Thrasios, Triton Hero"), MainboardEntry("Tymna the Weaver") };

        var result = await sut.FindCombosAsync(deck, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Single(result.IncludedCombos);
        Assert.Null(result.IncludedCombos[0].Popularity);
        Assert.Null(result.IncludedCombos[0].ManaValueNeeded);
    }

    [Fact]
    public async Task ParseVariants_MalformedRankingFields_DegradeToNull()
    {
        // popularity is a string, manaValueNeeded is a decimal, and a second combo carries
        // an out-of-Int32-range integer. All must degrade to null without throwing or
        // dropping the combos (GetInt32 would have thrown on the decimal/out-of-range cases).
        const string json = """
{
  "results": {
    "included": [
      {
        "uses": [{"card": {"name": "Thrasios, Triton Hero"}}],
        "produces": [{"feature": {"name": "Infinite mana"}}],
        "description": "",
        "popularity": "abc",
        "manaValueNeeded": 3.5
      },
      {
        "uses": [{"card": {"name": "Tymna the Weaver"}}],
        "produces": [{"feature": {"name": "Draw engine"}}],
        "description": "",
        "popularity": 99999999999,
        "manaValueNeeded": 99999999999
      }
    ],
    "almostIncluded": []
  }
}
""";
        var stub = new StubHttpMessageHandler();
        stub.Enqueue(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        });

        var sut = BuildService(stub);
        var deck = new List<DeckEntry> { MainboardEntry("Thrasios, Triton Hero"), MainboardEntry("Tymna the Weaver") };

        var result = await sut.FindCombosAsync(deck, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(2, result.IncludedCombos.Count);
        Assert.All(result.IncludedCombos, combo => Assert.Null(combo.Popularity));
        Assert.All(result.IncludedCombos, combo => Assert.Null(combo.ManaValueNeeded));
    }

    [Fact]
    public async Task FindCombosAsync_MultiCombo_ParsesNestedArrays()
    {
        const string json = """
{
  "results": {
    "included": [
      {
        "uses": [{"card": {"name": "Thrasios, Triton Hero"}}],
        "produces": [{"feature": {"name": "Infinite mana"}}],
        "description": ""
      },
      {
        "uses": [{"card": {"name": "Tymna the Weaver"}}],
        "produces": [{"feature": {"name": "Draw engine"}}],
        "description": ""
      }
    ],
    "almostIncluded": []
  }
}
""";
        var stub = new StubHttpMessageHandler();
        stub.Enqueue(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        });

        var sut = BuildService(stub);
        var deck = new List<DeckEntry> { MainboardEntry("Thrasios, Triton Hero"), MainboardEntry("Tymna the Weaver") };

        var result = await sut.FindCombosAsync(deck, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(2, result.IncludedCombos.Count);
        Assert.Contains("Infinite mana", result.IncludedCombos[0].Results);
        Assert.Contains("Draw engine", result.IncludedCombos[1].Results);
    }

    [Fact]
    public async Task FindCombosAsync_HitsCache_OnSecondCall()
    {
        const string json = """
{
  "results": {
    "included": [
      {
        "uses": [{"card": {"name": "Thrasios, Triton Hero"}}],
        "produces": [{"feature": {"name": "Infinite mana"}}],
        "description": ""
      }
    ],
    "almostIncluded": []
  }
}
""";
        var stub = new StubHttpMessageHandler();
        stub.Enqueue(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        });

        var cache = new MemoryCache(new MemoryCacheOptions());
        var sut = BuildService(stub, cache);
        var deck = new List<DeckEntry> { MainboardEntry("Thrasios, Triton Hero") };

        var first = await sut.FindCombosAsync(deck, CancellationToken.None);
        var second = await sut.FindCombosAsync(deck, CancellationToken.None);

        Assert.NotNull(first);
        Assert.NotNull(second);
        // Second call must be served from cache — handler invoked exactly once
        Assert.Single(stub.RecordedRequests);
        Assert.Single(first.IncludedCombos);
        Assert.Single(second.IncludedCombos);
    }

    [Fact]
    public async Task FindCombosAsync_RawAndFilteredManabaseEntries_ShareOneNetworkCall()
    {
        const string json = """
            {
              "results": {
                "included": [
                  {
                    "uses": [{"card": {"name": "Thrasios, Triton Hero"}}],
                    "produces": [{"feature": {"name": "Infinite mana"}}],
                    "description": ""
                  }
                ],
                "almostIncluded": []
              }
            }
            """;
        var stub = new StubHttpMessageHandler();
        stub.Enqueue(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        });

        var sut = BuildService(stub);
        var commander = CommanderEntry("Thrasios, Triton Hero");
        var mainboard = MainboardEntry("Sol Ring");
        var sideboard = MainboardEntry("Force of Will") with { Board = "sideboard" };
        var maybeboard = MainboardEntry("Mana Drain") with { Board = "maybeboard" };

        var first = await sut.FindCombosAsync([maybeboard, mainboard, sideboard, commander]);
        var second = await sut.FindCombosAsync([commander, mainboard]);

        Assert.Single(stub.RecordedRequests);
        Assert.NotNull(first);
        Assert.Single(first.IncludedCombos);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task FindCombosAsync_ApiFailure_ReturnsNull()
    {
        var stub = new StubHttpMessageHandler();
        stub.Enqueue(new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var sut = BuildService(stub);
        var deck = new List<DeckEntry> { MainboardEntry("Thrasios, Triton Hero") };

        var result = await sut.FindCombosAsync(deck, CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task FindCombosAsync_EmptyDeck_ReturnsNull()
    {
        // Service returns null early when main card list is empty (no mainboard entries)
        var stub = new StubHttpMessageHandler();
        var sut = BuildService(stub);
        var deck = new List<DeckEntry>();

        var result = await sut.FindCombosAsync(deck, CancellationToken.None);

        Assert.Null(result);
        // Handler should not be called — no HTTP request made
        Assert.Empty(stub.RecordedRequests);
    }

    [Fact]
    public async Task FindCombosAsync_CommanderEntry_IncludedInMainboard()
    {
        // Commander board entries are included in the main card list for combo lookup
        const string json = """
{
  "results": {
    "included": [
      {
        "uses": [{"card": {"name": "Thrasios, Triton Hero"}}],
        "produces": [{"feature": {"name": "Infinite mana"}}],
        "description": ""
      }
    ],
    "almostIncluded": []
  }
}
""";
        var stub = new StubHttpMessageHandler();
        stub.Enqueue(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        });

        var sut = BuildService(stub);
        var deck = new List<DeckEntry> { CommanderEntry("Thrasios, Triton Hero") };

        var result = await sut.FindCombosAsync(deck, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Single(result.IncludedCombos);
    }
    private const string FrontFace = "Valki, God of Lies";
    private const string DoubleFaced = "Valki, God of Lies // Tibalt, Cosmic Impostor";
    private const string EmptyResponse = "{\"results\":{\"included\":[],\"almostIncluded\":[]}}";

    [Fact]
    public async Task FindCombosAsync_FrontFaceOnlyName_SendsCanonicalName()
    {
        var resolver = CanonicalResolver();
        var bodies = new List<string>();
        var service = BuildRecordingService(bodies, EmptyResponse, resolver);

        await service.FindCombosAsync([MainboardEntry(FrontFace), MainboardEntry("Sol Ring")]);

        var names = SentNames(Assert.Single(bodies), "main");
        Assert.Contains(DoubleFaced, names);
        Assert.DoesNotContain(FrontFace, names);
    }

    [Fact]
    public async Task FindCombosAsync_CommanderFrontFaceName_SendsCanonicalCommanderAndDedupesMain()
    {
        var bodies = new List<string>();
        var service = BuildRecordingService(bodies, EmptyResponse, CanonicalResolver());

        await service.FindCombosAsync([CommanderEntry(FrontFace), MainboardEntry(DoubleFaced), MainboardEntry("Sol Ring")]);

        var body = Assert.Single(bodies);
        Assert.Equal([DoubleFaced], SentNames(body, "commanders"));
        Assert.DoesNotContain(DoubleFaced, SentNames(body, "main"));
    }

    [Fact]
    public async Task FindCombosAsync_RepeatCall_ResolvesNamesOnce()
    {
        var bodies = new List<string>();
        var resolver = CanonicalResolver();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = BuildRecordingService(bodies, EmptyResponse, resolver, cache);
        var entries = new[] { MainboardEntry(FrontFace), MainboardEntry("Sol Ring") };

        await service.FindCombosAsync(entries);
        await service.FindCombosAsync(entries);

        Assert.Equal(1, resolver.CallCount);
        Assert.Single(bodies);
    }

    [Fact]
    public async Task FindCombosAsync_RepeatCallWithUncachedResult_ResolvesNamesOnce()
    {
        var bodies = new List<string>();
        var resolver = CanonicalResolver();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = BuildRecordingService(bodies, " ", resolver, cache);
        var entries = new[] { MainboardEntry(FrontFace), MainboardEntry("Sol Ring") };

        await service.FindCombosAsync(entries);
        await service.FindCombosAsync(entries);

        Assert.Equal(2, bodies.Count);
        Assert.Equal(1, resolver.CallCount);
    }

    [Fact]
    public async Task FindCombosAsync_RepeatCallDifferentCase_ResolvesNamesOnce()
    {
        var bodies = new List<string>();
        var resolver = CanonicalResolver();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = BuildRecordingService(bodies, EmptyResponse, resolver, cache);

        await service.FindCombosAsync([MainboardEntry(FrontFace), MainboardEntry("Sol Ring")]);
        await service.FindCombosAsync([MainboardEntry(FrontFace), MainboardEntry("sol ring")]);

        Assert.Equal(1, resolver.CallCount);
    }

    [Fact]
    public async Task FindCombosAsync_OneCardChanged_ResolvesOnlyNewName()
    {
        var resolver = CanonicalResolver();
        var bodies = new List<string>();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = BuildRecordingService(bodies, EmptyResponse, resolver, cache);

        await service.FindCombosAsync([MainboardEntry(FrontFace), MainboardEntry("Sol Ring")]);
        await service.FindCombosAsync([MainboardEntry(FrontFace), MainboardEntry("Mana Crypt")]);

        Assert.Equal(2, resolver.CallCount);
        Assert.Equal(["Mana Crypt"], resolver.RequestedNames[1]);
    }

    [Fact]
    public async Task FindCombosAsync_SubsetDeck_DoesNotResolve()
    {
        var resolver = CanonicalResolver();
        var bodies = new List<string>();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = BuildRecordingService(bodies, EmptyResponse, resolver, cache);

        await service.FindCombosAsync([MainboardEntry(FrontFace), MainboardEntry("Sol Ring")]);
        await service.FindCombosAsync([MainboardEntry(FrontFace)]);

        Assert.Equal(1, resolver.CallCount);
        Assert.Contains(DoubleFaced, SentNames(bodies[1], "main"));
    }

    [Fact]
    public async Task FindCombosAsync_UnmappedName_NotResolvedAgain()
    {
        var resolver = CanonicalResolver();
        var bodies = new List<string>();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = BuildRecordingService(bodies, EmptyResponse, resolver, cache);

        await service.FindCombosAsync([MainboardEntry("Not A Real Card"), MainboardEntry("Sol Ring")]);
        await service.FindCombosAsync([MainboardEntry("Not A Real Card"), MainboardEntry("Mana Crypt")]);

        Assert.Equal(["Mana Crypt"], resolver.RequestedNames[1]);
        Assert.Contains("Not A Real Card", SentNames(bodies[1], "main"));
    }

    [Fact]
    public async Task FindCombosAsync_ResolverThrows_CachedNamesStillSentCanonical()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var bodies = new List<string>();
        var serviceA = BuildRecordingService(bodies, EmptyResponse, CanonicalResolver(), cache);
        await serviceA.FindCombosAsync([MainboardEntry(FrontFace)]);
        var serviceB = BuildRecordingService(bodies, EmptyResponse,
            new FakeCanonicalCardNameResolver { ThrowOnResolve = new HttpRequestException("Scryfall unavailable") }, cache);

        var result = await serviceB.FindCombosAsync([MainboardEntry(FrontFace), MainboardEntry("Mana Crypt")]);

        Assert.NotNull(result);
        Assert.Contains(DoubleFaced, SentNames(bodies[1], "main"));
        Assert.Contains("Mana Crypt", SentNames(bodies[1], "main"));
    }

    [Fact]
    public async Task FindCombosAsync_ResolverThrows_MissesNotCached()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var bodies = new List<string>();
        var serviceA = BuildRecordingService(bodies, EmptyResponse,
            new FakeCanonicalCardNameResolver { ThrowOnResolve = new HttpRequestException("Scryfall unavailable") }, cache);
        await serviceA.FindCombosAsync([MainboardEntry(FrontFace)]);
        var resolverB = CanonicalResolver();
        var serviceB = BuildRecordingService(bodies, EmptyResponse, resolverB, cache);

        await serviceB.FindCombosAsync([MainboardEntry(FrontFace)]);

        Assert.Contains(FrontFace, resolverB.RequestedNames[0]);
        Assert.Contains(DoubleFaced, SentNames(bodies[1], "main"));
    }

    [Fact]
    public async Task FindCombosAsync_DifferentDeck_ResolvesAgain()
    {
        var resolver = CanonicalResolver();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = BuildRecordingService([], EmptyResponse, resolver, cache);

        await service.FindCombosAsync([MainboardEntry(FrontFace)]);
        await service.FindCombosAsync([MainboardEntry("Sol Ring")]);

        Assert.Equal(2, resolver.CallCount);
    }

    [Fact]
    public async Task FindCombosAsync_ResolverThrowsTwice_ResolvesBothTimes()
    {
        var resolver = new FakeCanonicalCardNameResolver { ThrowOnResolve = new HttpRequestException("Scryfall unavailable") };
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = BuildRecordingService([], EmptyResponse, resolver, cache);
        var entries = new[] { MainboardEntry(FrontFace), MainboardEntry("Sol Ring") };

        await service.FindCombosAsync(entries);
        await service.FindCombosAsync(entries);

        Assert.Equal(2, resolver.CallCount);
    }

    [Fact]
    public async Task FindCombosAsync_SingleFacedAndUnresolvableNames_SentUnchanged()
    {
        var resolver = new FakeCanonicalCardNameResolver();
        resolver.Map["Sol Ring"] = "Sol Ring";
        var bodies = new List<string>();
        var service = BuildRecordingService(bodies, EmptyResponse, resolver);

        await service.FindCombosAsync([MainboardEntry("Sol Ring"), MainboardEntry("Notacard Xyzzy")]);

        var requested = Assert.Single(resolver.RequestedNames);
        Assert.Equal(["Notacard Xyzzy", "Sol Ring"], requested.OrderBy(name => name, StringComparer.Ordinal).ToArray());
        Assert.Equal(["Notacard Xyzzy", "Sol Ring"], SentNames(Assert.Single(bodies), "main"));
    }

    [Fact]
    public async Task FindCombosAsync_ResolverThrows_SendsUnresolvedNamesAndReturnsCombos()
    {
        var resolver = new FakeCanonicalCardNameResolver { ThrowOnResolve = new HttpRequestException("Scryfall unavailable") };
        var bodies = new List<string>();
        const string response = """
            {"results":{"included":[{"uses":[{"card":{"name":"Sol Ring"}},{"card":{"name":"Valki, God of Lies"}}],"produces":[{"feature":{"name":"Infinite mana"}}]}],"almostIncluded":[]}}
            """;
        var service = BuildRecordingService(bodies, response, resolver);

        var result = await service.FindCombosAsync([MainboardEntry(FrontFace), MainboardEntry("Sol Ring")]);

        Assert.Equal(1, resolver.CallCount);
        Assert.NotNull(result);
        Assert.Single(result.IncludedCombos);
        Assert.Contains(FrontFace, SentNames(Assert.Single(bodies), "main"));
    }

    [Fact]
    public async Task FindCombosAsync_FrontFaceAndFullSpellings_ShareOneCachedLookup()
    {
        var bodies = new List<string>();
        var service = BuildRecordingService(bodies, EmptyResponse, CanonicalResolver());

        await service.FindCombosAsync([MainboardEntry(FrontFace)]);
        await service.FindCombosAsync([MainboardEntry(DoubleFaced)]);

        Assert.Single(bodies);
    }

    [Fact]
    public async Task FindCombosAsync_FailOpenResult_NotServedToLaterResolvedCall()
    {
        var bodies = new List<string>();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var resolverA = new FakeCanonicalCardNameResolver { ThrowOnResolve = new HttpRequestException("Scryfall unavailable") };
        var serviceA = BuildRecordingService(bodies, EmptyResponse, resolverA, cache);
        var serviceB = BuildRecordingService(bodies, EmptyResponse, CanonicalResolver(), cache);
        var entries = new[] { MainboardEntry(FrontFace), MainboardEntry("Sol Ring") };

        await serviceA.FindCombosAsync(entries);
        await serviceB.FindCombosAsync(entries);

        Assert.Equal(2, bodies.Count);
        Assert.Equal(1, resolverA.CallCount);
        Assert.Contains(DoubleFaced, SentNames(bodies[1], "main"));
    }

    [Fact]
    public async Task FindCombosAsync_ResolverCallerCancellation_ReturnsNullWithoutWarningOrPost()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var resolver = new FakeCanonicalCardNameResolver { ThrowOnResolve = new OperationCanceledException(cancellation.Token) };
        var logger = new FakeLogger<CommanderSpellbookService>();
        var bodies = new List<string>();
        var service = BuildRecordingService(bodies, EmptyResponse, resolver, logger: logger);

        var result = await service.FindCombosAsync([MainboardEntry(FrontFace)], cancellation.Token);

        Assert.Equal(1, resolver.CallCount);
        Assert.Empty(bodies);
        Assert.DoesNotContain(logger.Entries, entry =>
            entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning
            && entry.Message.Contains("Card-name canonicalization failed", StringComparison.Ordinal));
        Assert.Null(result);
    }

    [Theory]
    [InlineData("main")]
    [InlineData("commanders")]
    public async Task FindCombosAsync_AliasNames_SendCanonicalNameExactlyOnce(string section)
    {
        var bodies = new List<string>();
        var service = BuildRecordingService(bodies, EmptyResponse, CanonicalResolver());
        DeckEntry[] entries = section == "main"
            ? [MainboardEntry(FrontFace), MainboardEntry(DoubleFaced)]
            : [CommanderEntry(FrontFace), CommanderEntry(DoubleFaced)];

        await service.FindCombosAsync(entries);

        var names = SentNames(Assert.Single(bodies), section);
        Assert.Single(names, name => string.Equals(name, DoubleFaced, StringComparison.OrdinalIgnoreCase));
    }

    private static FakeCanonicalCardNameResolver CanonicalResolver()
    {
        var resolver = new FakeCanonicalCardNameResolver();
        resolver.Map[FrontFace] = DoubleFaced;
        resolver.Map[DoubleFaced] = DoubleFaced;
        return resolver;
    }

    private static string[] SentNames(string body, string section)
    {
        using var document = System.Text.Json.JsonDocument.Parse(body);
        return document.RootElement.GetProperty(section).EnumerateArray()
            .Select(entry => entry.GetProperty("card").GetString()!).ToArray();
    }

    private static CommanderSpellbookService BuildRecordingService(
        List<string> bodies,
        string response,
        ICanonicalCardNameResolver? canonicalCardNameResolver = null,
        IMemoryCache? cache = null,
        Microsoft.Extensions.Logging.ILogger<CommanderSpellbookService>? logger = null)
    {
        return TestServiceFactory.CreateCommanderSpellbookService(
            new FakeHttpClientFactory(new Dictionary<string, HttpMessageHandler>()),
            cache ?? new MemoryCache(new MemoryCacheOptions()),
            logger: logger,
            postJsonAsync: (body, _) =>
            {
                bodies.Add(body);
                return Task.FromResult<string?>(response);
            },
            canonicalCardNameResolver: canonicalCardNameResolver);
    }

    [Theory]
    [InlineData("Valki, God of Lies / Tibalt, Cosmic Impostor")]
    [InlineData("Valki, God of Lies // Tibalt, Cosmic Impostor")]
    public async Task FindCombosAsync_SlashName_SendsDoubleSlashInRequestBody(string name)
    {
        var bodies = new List<string>();
        var service = BuildRecordingService(bodies, "{\"results\":{\"included\":[],\"almostIncluded\":[]}}");
        await service.FindCombosAsync(new[] { MainboardEntry(name), CommanderEntry("Kenrith, the Returned King") });
        using var body = System.Text.Json.JsonDocument.Parse(Assert.Single(bodies));
        var main = body.RootElement.GetProperty("main").EnumerateArray().Select(card => card.GetProperty("card").GetString()).ToArray();
        Assert.Equal(new[] { "Valki, God of Lies // Tibalt, Cosmic Impostor" }, main);
    }

    [Fact]
    public async Task FindCombosAsync_SingleSlashCommander_SentAsDoubleSlashAndNotDuplicatedInMain()
    {
        var bodies = new List<string>();
        var service = BuildRecordingService(bodies, "{\"results\":{\"included\":[],\"almostIncluded\":[]}}");
        await service.FindCombosAsync(new[] { CommanderEntry("Esika, God of the Tree / The Prismatic Bridge") });
        using var body = System.Text.Json.JsonDocument.Parse(Assert.Single(bodies));
        Assert.Equal("Esika, God of the Tree // The Prismatic Bridge", body.RootElement.GetProperty("commanders")[0].GetProperty("card").GetString());
        Assert.Equal(1, body.RootElement.GetProperty("commanders").GetArrayLength());
        Assert.Equal(0, body.RootElement.GetProperty("main").GetArrayLength());
    }

    [Fact]
    public async Task FindCombosAsync_SingleAndDoubleSlashSpellings_ShareOneCacheEntry()
    {
        var bodies = new List<string>();
        var service = BuildRecordingService(bodies, "{\"results\":{\"included\":[],\"almostIncluded\":[]}}");
        await service.FindCombosAsync(new[] { MainboardEntry("A / B") });
        await service.FindCombosAsync(new[] { MainboardEntry("A // B") });
        Assert.Single(bodies);
    }

    private const string NearComboResponse = """
        {"results":{"included":[],"almostIncluded":[{"uses":[{"card":{"name":"Valki, God of Lies // Tibalt, Cosmic Impostor"}},{"card":{"name":"Thassa's Oracle"}},{"card":{"name":"Demonic Consultation"}}],"produces":[{"feature":{"name":"Win the game"}}],"description":"Win."}]}}
        """;

    [Theory]
    [InlineData("Valki, God of Lies")]
    [InlineData("Valki, God of Lies / Tibalt, Cosmic Impostor")]
    [InlineData("Valki, God of Lies // Tibalt, Cosmic Impostor")]
    public async Task FindCombosAsync_AlmostIncluded_OwnedCardUnderAnotherSpelling_IsNotReportedMissing(string name)
    {
        var service = BuildRecordingService(new List<string>(), NearComboResponse);
        var result = await service.FindCombosAsync(new[] { MainboardEntry(name), MainboardEntry("Thassa's Oracle") });
        Assert.NotNull(result);
        var combo = Assert.Single(result.AlmostIncludedCombos);
        Assert.Equal("Demonic Consultation", combo.MissingCard);
        Assert.Equal(new[] { "Valki, God of Lies // Tibalt, Cosmic Impostor", "Thassa's Oracle" }, combo.CardsInDeck);
    }

    [Theory]
    [InlineData("Valki, God of Lies")]
    [InlineData("Valki, God of Lies / Tibalt, Cosmic Impostor")]
    [InlineData("Valki, God of Lies // Tibalt, Cosmic Impostor")]
    public async Task FindCombosAsync_AlmostIncluded_AllCardsOwnedUnderFrontFace_IsNotReportedAsMissingPiece(string name)
    {
        var service = BuildRecordingService(new List<string>(), NearComboResponse);
        var result = await service.FindCombosAsync(new[] { MainboardEntry(name), MainboardEntry("Thassa's Oracle"), MainboardEntry("Demonic Consultation") });
        Assert.NotNull(result);
        Assert.Empty(result.AlmostIncludedCombos);
    }

    [Fact]
    public async Task FindCombosAsync_AlmostIncluded_GenuinelyTwoMissing_StillDropped()
    {
        var service = BuildRecordingService(new List<string>(), NearComboResponse);
        var result = await service.FindCombosAsync(new[] { MainboardEntry("Thassa's Oracle") });
        Assert.NotNull(result);
        Assert.Empty(result.AlmostIncludedCombos);
    }
}
