using System.CommandLine;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using Microsoft.Extensions.DependencyInjection;
using RestSharp;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Verifies the Workbench JSON contract against the CLI draft and input readers.</summary>
public sealed class AgentWorkbenchSpecJsonTests
{
    private const string CardId = "15dd924a-599f-4258-b7b1-10210feb5722";
    private const string CardName = "Kenrith, the Returned King";

    /// <summary>Checks both absent and populated optional spec fields against the strict reader.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SerializeSpec_OptionalFields_ParsesWithEqualValues(bool withOptionalFields)
    {
        var optionalFields = withOptionalFields
            ? $$$"""
                "runId": "66e858b2-85ea-4a33-978f-2e2f5652ec99",
                "format": "brawl",
                "initialStrategy": "Ramp into threats.",
                "goals": [{ "kind": "DeckCount", "priority": 1, "floor": 100 }],
                "constraints": { "gameChangerCap": 2 },
                "cardIntents": [{ "cardId": "{{{CardId}}}", "intendedUse": "Commander" }],
                "candidateBoards": [{ "kind": "Maybeboard", "cardIds": ["{{{CardId}}}"] }],
                "toolSettings": { "bracket": 3, "seed": 42 },
                "poolMode": "ApprovedList",
                "approvedPool": [{ "cardId": "{{{CardId}}}", "quantity": 1, "zone": "MainDeck" }],
                "approveAllLegal": true,
                "providers": [{ "provider": "Local", "approvedLocalPaths": ["local.json"] }],
                "batchLimits": { "adds": 3, "removes": 2 },
                """
            : "";
        var categories = withOptionalFields ? """, "categories": ["Ramp"]""" : "";
        var json = $$$"""
            {
              {{{optionalFields}}}
              "schemaVersion": 1,
              "mode": "Analyze",
              "commanders": [{ "cardId": "{{{CardId}}}", "slot": 1 }],
              "initialDeck": [{ "cardId": "{{{CardId}}}", "quantity": 1, "zone": "CommandZone" }],
              "knowledgeSource": "Local",
              "canonicalCards": { "{{{CardId}}}": { "name": "{{{CardName}}}"{{{categories}}} } }
            }
            """;
        using var document = JsonDocument.Parse(json);
        var expected = AgentCommandJson.Parse<AgentCommandRunSpec>(Encoding.UTF8.GetBytes(json));

        AssertRoundTrip(expected, document.RootElement);
    }

    /// <summary>Checks that both whole and fractional minutes preserve every budget limit.</summary>
    [Theory]
    [InlineData(240)]
    [InlineData(7.5)]
    public void SerializeBudget_DurationInMinutes_ParsesWithEqualLimits(double minutes)
    {
        var expected = new AgentBudget
        {
            Observations = 30,
            Proposals = 10,
            AcceptedRevisions = 5,
            Duration = TimeSpan.FromMinutes(minutes)
        };
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, AgentWorkbenchSpecJson.SerializeBudget(expected));

            Assert.Equal(expected, new AgentCommandBudgetFiles().Read(path)?.Limits);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Checks that a draft from the CLI reply can be submitted to the strict reader.</summary>
    [Fact]
    public async Task SerializeSpec_CliDraftReply_ParsesWithEqualValues()
    {
        using var transport = new DraftCardTransport();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var stdin = new StringReader($"1 {CardName}");
        var folder = Directory.CreateTempSubdirectory("workbench-spec-json-");
        try
        {
            var path = Path.Combine(folder.FullName, "draft.json");
            var root = new RootCommand
            {
                AgentToolCommands.Build(_ => new ServiceCollection()
                    .AddSingleton<IDeckEntryLoader>(new DraftDeckLoader())
                    .AddSingleton<IScryfallRestClientFactory>(transport)
                    .AddDeckFlowResiliencePipelines()
                    .BuildServiceProvider(), (_, _) => Task.CompletedTask,
                    name => name == "MTG_DATA_DIR" ? folder.FullName : null, stdout, stderr, stdin)
            };

            var exitCode = await AgentToolCommandLine.InvokeAsync(root,
                ["tool", "draft-run-spec", "--deck", "-", "--output", path, "--include-spec"]);

            Assert.True(exitCode == 0, $"{stdout}{stderr}");
            using var reply = JsonDocument.Parse(stdout.ToString());
            var expected = AgentCommandJson.Parse<AgentCommandRunSpec>(AgentCommandJson.ReadFile(path));
            AssertRoundTrip(expected, reply.RootElement.GetProperty("data").GetProperty("spec"));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Round-trips a named or unnamed spec through the mirror and its strict reader.</summary>
    [Theory]
    [InlineData("my-deck", """, "deckName": "my-deck" """)]
    [InlineData(null, "")]
    public void SerializeSpec_OptionalDeckName_RoundTrips(string? deckName, string extraFields)
    {
        using var draft = ParseSpec("1", "\"Analyze\"", extraFields, "{}");
        var spec = Assert.IsType<AgentWorkbenchRunSpec>(AgentWorkbenchSpecJson.ReadSpec(draft.RootElement));
        Assert.Equal(deckName, spec.DeckName);

        using var serialized = JsonDocument.Parse(AgentWorkbenchSpecJson.SerializeSpec(spec));
        Assert.Equal(deckName is not null, serialized.RootElement.TryGetProperty("deckName", out _));
        var roundTrip = Assert.IsType<AgentWorkbenchRunSpec>(AgentWorkbenchSpecJson.ReadSpec(serialized.RootElement));
        Assert.Equal(deckName, roundTrip.DeckName);
    }

    /// <summary>Reads the normalized deck name from an actual CLI draft reply through the strict reader.</summary>
    [Fact]
    public async Task ReadSpec_NamedCliDraftReply_PreservesDeckNameAsync()
    {
        using var transport = new DraftCardTransport();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var stdin = new StringReader($"1 {CardName}");
        var folder = Directory.CreateTempSubdirectory("workbench-spec-json-");
        try
        {
            var path = Path.Combine(folder.FullName, "draft.json");
            var root = new RootCommand
            {
                AgentToolCommands.Build(_ => new ServiceCollection()
                    .AddSingleton<IDeckEntryLoader>(new DraftDeckLoader())
                    .AddSingleton<IScryfallRestClientFactory>(transport)
                    .AddDeckFlowResiliencePipelines()
                    .BuildServiceProvider(), (_, _) => Task.CompletedTask,
                    name => name == "MTG_DATA_DIR" ? folder.FullName : null, stdout, stderr, stdin)
            };

            var exitCode = await AgentToolCommandLine.InvokeAsync(root,
                ["tool", "draft-run-spec", "--deck", "-", "--output", path, "--deck-name", "My-Deck", "--include-spec"]);

            Assert.True(exitCode == 0, $"{stdout}{stderr}");
            using var reply = JsonDocument.Parse(stdout.ToString());
            var draft = reply.RootElement.GetProperty("data").GetProperty("spec");
            var spec = Assert.IsType<AgentWorkbenchRunSpec>(AgentWorkbenchSpecJson.ReadSpec(draft));
            Assert.Equal("my-deck", spec.DeckName);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Checks that an otherwise valid run spec cannot contain an unrecognized property.</summary>
    [Fact]
    public void ReadSpec_UnknownProperty_ThrowsJsonException() =>
        AssertInvalidSpec(extraFields: """, "unknownProperty": false""");

    /// <summary>Checks that a second occurrence of a known field is rejected.</summary>
    [Fact]
    public void ReadSpec_DuplicateProperty_ThrowsJsonException() =>
        AssertInvalidSpec(extraFields: """, "schemaVersion": 1""");

    /// <summary>Checks that an enum must be represented by its name.</summary>
    [Fact]
    public void ReadSpec_IntegerEnum_ThrowsJsonException() =>
        AssertInvalidSpec(mode: "0");

    /// <summary>Checks that a number must use a JSON number token.</summary>
    [Fact]
    public void ReadSpec_QuotedNumber_ThrowsJsonException() =>
        AssertInvalidSpec(version: "\"1\"");

    /// <summary>Checks that a non-nullable reference member cannot be null.</summary>
    [Fact]
    public void ReadSpec_NullNonNullableMember_ThrowsJsonException() =>
        AssertInvalidSpec(extraFields: """, "format": null""");

    /// <summary>Checks that the strict reader rejects JSON nested beyond its depth limit.</summary>
    [Fact]
    public void ReadSpec_ExcessiveNesting_ThrowsJsonException() =>
        AssertInvalidSpec(extraFields: ", \"goals\": " + new string('[', 33) + new string(']', 33));

    /// <summary>Checks null properties, collection entries, and dictionary values throughout a run spec.</summary>
    [Theory]
    [InlineData(""", "goals": null""", "{}")]
    [InlineData(""", "goals": [null]""", "{}")]
    [InlineData(""", "cardIntents": [null]""", "{}")]
    [InlineData(""", "cardIntents": [{ "roles": [null] }]""", "{}")]
    [InlineData(""", "providers": [null]""", "{}")]
    [InlineData(""", "providers": [{ "approvedLocalPaths": [null] }]""", "{}")]
    [InlineData(""", "candidateBoards": [null]""", "{}")]
    [InlineData(""", "candidateBoards": [{ "kind": "Maybeboard", "cardIds": [null] }]""", "{}")]
    [InlineData(""", "constraints": { "requiredPackages": null }""", "{}")]
    [InlineData(""", "constraints": { "requiredPackages": [null] }""", "{}")]
    [InlineData(""", "constraints": { "requiredPackages": [{ "cards": null }] }""", "{}")]
    [InlineData(""", "constraints": { "requiredPackages": [{ "cards": [null] }] }""", "{}")]
    [InlineData(""", "constraints": { "requiredPackages": [{ "requiredConditions": [null] }] }""", "{}")]
    [InlineData(""", "toolSettings": { "parameters": { "name": null } }""", "{}")]
    [InlineData("", "null")]
    [InlineData("", """{ "15dd924a-599f-4258-b7b1-10210feb5722": null }""")]
    [InlineData("", """{ "15dd924a-599f-4258-b7b1-10210feb5722": { "name": "Card", "categories": [null] } }""")]
    public void ReadSpec_NullCollectionMember_ThrowsJsonException(string extraFields, string canonicalCards) =>
        AssertInvalidSpec(extraFields: extraFields, canonicalCards: canonicalCards);

    /// <summary>Checks that optional candidate boards may be omitted or null.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(""", "candidateBoards": null""")]
    public void ReadSpec_NoCandidateBoards_ReturnsSpec(string extraFields)
    {
        using var document = ParseSpec("1", "\"Analyze\"", extraFields,
            """{ "15dd924a-599f-4258-b7b1-10210feb5722": { "name": "Card", "categories": null } }""");
        var spec = Assert.IsType<AgentWorkbenchRunSpec>(AgentWorkbenchSpecJson.ReadSpec(document.RootElement));

        Assert.Null(spec.CandidateBoards);
        Assert.Null(Assert.Single(spec.CanonicalCards).Value.Categories);
    }

    private static void AssertInvalidSpec(string version = "1", string mode = "\"Analyze\"",
        string extraFields = "", string canonicalCards = "{}")
    {
        using var document = ParseSpec(version, mode, extraFields, canonicalCards);
        Assert.Throws<JsonException>(() => AgentWorkbenchSpecJson.ReadSpec(document.RootElement));
    }

    private static JsonDocument ParseSpec(string version, string mode, string extraFields, string canonicalCards) =>
        JsonDocument.Parse($$"""
            {
              "schemaVersion": {{version}},
              "mode": {{mode}},
              "commanders": [],
              "initialDeck": [],
              "knowledgeSource": "Local",
              "canonicalCards": {{canonicalCards}}{{extraFields}}
            }
            """);

    private static void AssertRoundTrip(AgentCommandRunSpec expected, JsonElement draft)
    {
        var spec = Assert.IsType<AgentWorkbenchRunSpec>(AgentWorkbenchSpecJson.ReadSpec(draft));
        var actual = AgentCommandJson.Parse<AgentCommandRunSpec>(AgentWorkbenchSpecJson.SerializeSpec(spec));
        Assert.Equivalent(expected, actual, strict: true);
    }

    private sealed class DraftDeckLoader : IDeckEntryLoader
    {
        public Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DeckSourceLoadResult> LoadFromSourceAsync(string deckSource,
            UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new DeckSourceLoadResult(
                [new DeckEntry { Name = CardName, NormalizedName = CardNormalizer.Normalize(CardName), Quantity = 1, Board = "commander" }],
                null));

        public void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100) =>
            throw new NotSupportedException();
    }

    private sealed class DraftCardTransport : HttpMessageHandler, IScryfallRestClientFactory
    {
        public RestClient Create() => new(new RestClientOptions("https://api.scryfall.com")
        {
            ConfigureMessageHandler = _ => this
        });

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://api.scryfall.com/cards/collection", request.RequestUri!.AbsoluteUri);
            var card = new ScryfallCard(CardName, null, "Legendary Creature", null, null, null, null, null,
                null, null, null, Id: CardId);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new ScryfallCollectionResponse([card], null))
            });
        }
    }
}
