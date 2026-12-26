using System.Net;
using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration.Scryfall;
using Polly.Timeout;
using RestSharp;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCatalogRoleTests
{
    [Fact]
    public async Task InitAsync_MissingPrinting_WarnsAndCreatesRun()
    {
        using var run = new Run();
        using var api = new RoleApi("http-no-key");

        var catalog = await run.InitAsync(api: api);

        var warning = Assert.Single(InitWarnings(api));
        Assert.StartsWith("Scryfall did not find 1 card (Fixture Missing). Legality is unknown.", warning);
        Assert.Contains("cardId must be the id of a Scryfall printing, not the Oracle ID.", warning);
        Assert.EndsWith("Correct the spec and run init again.", warning);
        Assert.Null(catalog.Cards[Unverified].Legality);
    }

    [Theory]
    [InlineData(false, "Sol Ring", "Fixture Ramp")]
    [InlineData(true, "Fixture Land", "Fixture Removal // Fixture Land")]
    public async Task InitAsync_DifferentName_UsesOnlySpecName(bool backFace, string specName, string returnedName)
    {
        using var run = new Run(confirmMissing: true);
        using var api = new RoleApi("http-no-key");
        var id = backFace ? DoubleFaced : Ramp;
        var names = new Dictionary<Guid, string>(RoleTransport.Names) { [id] = specName };

        var catalog = await run.InitAsync(api: api, canonicalNames: names);

        var warning = Assert.Single(InitWarnings(api));
        Assert.StartsWith($"For 1 card ({specName}), the name in the spec does not match the name Scryfall has for that ID.", warning);
        Assert.Contains("Legality is unknown. Check both the ID and the name, correct the spec, and run init again.", warning);
        Assert.DoesNotContain(returnedName, warning);
        Assert.DoesNotContain("belongs to another card", warning);
        Assert.Null(catalog.Cards[id].Legality);
    }

    [Fact]
    public async Task InitAsync_NullCatalogLookup_WarnsOfFailedLookup()
    {
        using var run = new Run();
        using var api = new RoleApi("http-no-key");
        var names = RoleTransport.Names;
        var scryfall = new ScriptedScryfall((call, _) => call == 0 ? [Printing(CommanderId, names)] : null);

        var catalog = await run.InitAsync(api: api, scryfall: scryfall);

        AssertLookupFailed("7 cards (Fixture Blank, Fixture Commander, Fixture Missing, Fixture Ramp, Fixture Ramp and Draw and 2 more)", Assert.Single(InitWarnings(api)));
        Assert.Equal(2, scryfall.Calls.Count);
        Assert.All(catalog.Cards.Values, card => Assert.Null(card.Legality));
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(TimeoutRejectedException))]
    [InlineData(typeof(OperationCanceledException))]
    public async Task InitAsync_CatalogLookupThrows_WarnsAndCreatesRun(Type exceptionType)
    {
        using var run = new Run();
        using var api = new RoleApi("http-no-key");
        var names = RoleTransport.Names;
        var scryfall = new ScriptedScryfall((call, _) => call == 0
            ? [Printing(CommanderId, names)]
            : throw (Exception)Activator.CreateInstance(exceptionType)!);

        var catalog = await run.InitAsync(api: api, scryfall: scryfall);

        AssertLookupFailed("7 cards (Fixture Blank, Fixture Commander, Fixture Missing, Fixture Ramp, Fixture Ramp and Draw and 2 more)", Assert.Single(InitWarnings(api)));
        Assert.Equal(2, scryfall.Calls.Count);
        Assert.All(catalog.Cards.Values, card => Assert.False(card.NameVerified));
    }

    [Theory]
    [InlineData("throws")]
    [InlineData("omitted")]
    [InlineData("confirmed")]
    public async Task InitAsync_CommanderLoad_RequiresCommanderFacts(string outcome)
    {
        using var run = new Run();
        using var api = new RoleApi("http-no-key");
        var names = RoleTransport.Names;
        var scryfall = new ScriptedScryfall((call, identifiers) => call == 0 ? outcome switch
        {
            "throws" => throw new HttpRequestException(),
            "omitted" => [],
            _ => [Printing(CommanderId, names)]
        } : Printings(identifiers, names));

        var catalog = await run.InitAsync(api: api, scryfall: scryfall);

        Assert.Equal(2, scryfall.Calls.Count);
        Assert.True(catalog.Cards[CommanderId].NameVerified);
        Assert.NotNull(catalog.Cards[CommanderId].Legality);
        var warnings = InitWarnings(api);
        if (outcome == "confirmed")
        {
            Assert.Empty(warnings);
            Assert.NotNull(catalog.Cards[CommanderId].CommanderFacts);
        }
        else
        {
            AssertLookupFailed("1 card (Fixture Commander)", Assert.Single(warnings));
            Assert.Null(catalog.Cards[CommanderId].CommanderFacts);
        }
    }

    [Fact]
    public async Task InitAsync_NullFirstBatch_ContinuesAndSeparatesMissingPrinting()
    {
        using var run = new Run();
        using var api = new RoleApi("http-no-key");
        var names = CatalogNames(77);
        var missing = names.Keys.Last();
        var scryfall = new ScriptedScryfall((call, identifiers) => call switch
        {
            0 => [Printing(CommanderId, names)],
            1 => null,
            _ => Printings(identifiers.Where(identifier => CardIdOf(identifier) != missing), names)
        });

        var catalog = await run.InitAsync(api: api, canonicalNames: names, scryfall: scryfall);

        Assert.Equal(3, scryfall.Calls.Count);
        AssertBatch(scryfall.Calls[1], names.Keys.Take(75));
        AssertBatch(scryfall.Calls[2], names.Keys.Skip(75));
        var warnings = InitWarnings(api);
        Assert.Equal(2, warnings.Length);
        Assert.StartsWith($"Scryfall did not find 1 card ({names[missing]}). Legality is unknown.", warnings[0]);
        AssertLookupFailed("75 cards (Fixture Blank, Fixture Commander, Fixture Extra 007, Fixture Extra 008, Fixture Extra 009 and 70 more)", warnings[1]);
        foreach (var (id, card) in catalog.Cards)
        {
            var confirmed = id == names.Keys.Skip(75).First();
            Assert.Equal(confirmed, card.NameVerified);
            Assert.Equal(confirmed, card.Legality is not null);
        }
    }

    [Fact]
    public async Task InitAsync_FirstIdBatchThrows_DoesNotSendSecondBatch()
    {
        using var run = new Run();
        using var api = new RoleApi("http-no-key");
        var names = CatalogNames(76);
        var scryfall = new ScriptedScryfall((call, _) => call == 0
            ? [Printing(CommanderId, names)] : throw new HttpRequestException());

        var catalog = await run.InitAsync(api: api, canonicalNames: names, scryfall: scryfall);

        Assert.Equal(2, scryfall.Calls.Count);
        AssertBatch(scryfall.Calls[1], names.Keys.Take(75));
        AssertLookupFailed("76 cards (Fixture Blank, Fixture Commander, Fixture Extra 007, Fixture Extra 008, Fixture Extra 009 and 71 more)", Assert.Single(InitWarnings(api)));
        Assert.All(catalog.Cards.Values, card => Assert.False(card.NameVerified));
    }

    [Fact]
    public async Task InitAsync_SecondIdBatchThrows_SkipsThirdAndKeepsExactNameFallback()
    {
        using var run = new Run();
        using var api = new RoleApi("http-no-key");
        var names = CatalogNames(151);
        var scryfall = new ScriptedScryfall((call, identifiers) => call switch
        {
            0 => [Printing(CommanderId, names)],
            1 => identifiers.Select(CardIdOf)
                .Select(id => Printing(id, names, hasLegality: id != CommanderId)).ToArray(),
            2 => throw new HttpRequestException(),
            _ => [Printing(CommanderId, names)]
        });

        var catalog = await run.InitAsync(api: api, canonicalNames: names, scryfall: scryfall);

        Assert.Equal(4, scryfall.Calls.Count);
        AssertBatch(scryfall.Calls[1], names.Keys.Take(75));
        AssertBatch(scryfall.Calls[2], names.Keys.Skip(75).Take(75));
        Assert.Equal("Fixture Commander", Assert.Single(scryfall.Calls[3]).GetProperty("name").GetString());
        AssertLookupFailed("76 cards (Fixture Extra 075, Fixture Extra 076, Fixture Extra 077, Fixture Extra 078, Fixture Extra 079 and 71 more)", Assert.Single(InitWarnings(api)));
        Assert.NotNull(catalog.Cards[CommanderId].CommanderFacts);
        foreach (var id in names.Keys.Take(75))
        {
            Assert.True(catalog.Cards[id].NameVerified);
            Assert.NotNull(catalog.Cards[id].Legality);
        }

        Assert.All(names.Keys.Skip(75), id => Assert.False(catalog.Cards[id].NameVerified));
    }

    [Fact]
    public async Task InitAsync_CallerCancelsDuringCommanderLoad_LeavesNoRun()
    {
        using var run = new Run();
        using var cancellation = new CancellationTokenSource();
        var scryfall = new ScriptedScryfall((_, _) =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.InitAsync(cancellation.Token, scryfall: scryfall));

        Assert.Single(scryfall.Calls);
        Assert.False(Directory.Exists(System.IO.Path.Combine(run.Folder, "agent-runs")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task InitAsync_UnexpectedLookupException_LeavesNoRun(int failingCall)
    {
        using var run = new Run();
        var scryfall = new ScriptedScryfall((call, _) => call == failingCall
            ? throw new InvalidOperationException("Unexpected lookup error.")
            : [Printing(CommanderId, RoleTransport.Names)]);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => run.InitAsync(scryfall: scryfall));

        Assert.Equal("Unexpected lookup error.", error.Message);
        Assert.Equal(failingCall + 1, scryfall.Calls.Count);
        Assert.False(Directory.Exists(System.IO.Path.Combine(run.Folder, "agent-runs")));
    }

    [Fact]
    public async Task InitAsync_SevenMissingPrintings_ShowsFirstFiveInOrdinalOrder()
    {
        using var run = new Run();
        using var api = new RoleApi("http-no-key");
        var names = new Dictionary<Guid, string>(RoleTransport.Names)
        {
            [Id(2000)] = "zulu",
            [Id(2001)] = "Echo",
            [Id(2002)] = "delta",
            [Id(2003)] = "Bravo",
            [Id(2004)] = "alpha",
            [Id(2005)] = "Charlie"
        };
        var scryfall = new ScriptedScryfall((_, identifiers) => Printings(identifiers.Where(identifier =>
        {
            var id = CardIdOf(identifier);
            return id != Unverified && RoleTransport.Names.ContainsKey(id);
        }), names));

        await run.InitAsync(api: api, canonicalNames: names, scryfall: scryfall);

        var warning = Assert.Single(InitWarnings(api));
        Assert.StartsWith("Scryfall did not find 7 cards (Bravo, Charlie, Echo, Fixture Missing, alpha and 2 more).", warning);
        Assert.DoesNotContain("delta", warning);
        Assert.DoesNotContain("zulu", warning);
    }

    [Fact]
    public async Task InitAsync_MissingPrintingAndDifferentName_WarnsInOrderWithoutOverlap()
    {
        using var run = new Run();
        using var api = new RoleApi("http-no-key");
        var names = new Dictionary<Guid, string>(RoleTransport.Names) { [Ramp] = "Different Card" };

        await run.InitAsync(api: api, canonicalNames: names);

        var warnings = InitWarnings(api);
        Assert.Equal(2, warnings.Length);
        Assert.StartsWith("Scryfall did not find 1 card (Fixture Missing).", warnings[0]);
        Assert.StartsWith("For 1 card (Different Card), the name in the spec does not match", warnings[1]);
        Assert.DoesNotContain("Different Card", warnings[0]);
        Assert.DoesNotContain("Fixture Missing", warnings[1]);
    }

    [Fact]
    public async Task InitAsync_AllCardsConfirmed_OmitsWarningsProperty()
    {
        using var run = new Run(confirmMissing: true);
        using var api = new RoleApi("http-no-key");

        var catalog = await run.InitAsync(api: api);

        using var reply = JsonDocument.Parse(api.Stdout.ToString());
        Assert.True(reply.RootElement.GetProperty("ok").GetBoolean());
        Assert.False(reply.RootElement.TryGetProperty("warnings", out _));
        Assert.All(catalog.Cards.Values, card => Assert.True(card.NameVerified));
    }

    [Fact]
    public async Task InitAsync_CardWarning_PrecedesFailedRoleAssignment()
    {
        using var run = new Run(onRoleAssignment: () => throw new InvalidOperationException("Role index failed."));
        using var api = new RoleApi("remote");

        await run.InitAsync(api: api);

        var warnings = InitWarnings(api);
        Assert.Equal(2, warnings.Length);
        Assert.StartsWith("Scryfall did not find 1 card (Fixture Missing).", warnings[0]);
        Assert.StartsWith("Initial catalog role assignment failed.", warnings[1]);
    }

    [Fact]
    public async Task InitAsync_NonThrowingHttpLookup_KeepsRequestCount()
    {
        using var run = new Run();
        using var api = new RoleApi("http-no-key");

        await run.InitAsync(api: api);

        Assert.Equal(2, run.HttpRequests);
    }

    private static IEnumerable<string> RoleWarnings(JsonElement reply) => WarningTexts(reply).Where(warning =>
        warning.StartsWith("Initial catalog ", StringComparison.Ordinal)
        || warning.StartsWith("Category Knowledge API was not used ", StringComparison.Ordinal));

    private static string[] InitWarnings(RoleApi api)
    {
        using var reply = JsonDocument.Parse(api.Stdout.ToString());
        Assert.True(reply.RootElement.GetProperty("ok").GetBoolean());
        return WarningTexts(reply.RootElement);
    }

    private static string[] WarningTexts(JsonElement reply) => reply.TryGetProperty("warnings", out var warnings)
        ? warnings.EnumerateArray().Select(warning => warning.GetString()!).ToArray() : [];

    private static void AssertLookupFailed(string countAndNames, string warning)
    {
        Assert.Equal($"Could not fully check {countAndNames} because the Scryfall lookup failed or returned no usable result. Legality or commander eligibility may be unknown. Run init again later.", warning);
    }

    private static Guid CardIdOf(JsonElement identifier) => identifier.GetProperty("id").GetGuid();

    private static Dictionary<Guid, string> CatalogNames(int count)
    {
        var names = new Dictionary<Guid, string>(RoleTransport.Names);
        for (var index = names.Count; index < count; index++)
        {
            names.Add(Id(2000 + index), $"Fixture Extra {index:D3}");
        }

        return names;
    }

    private static void AssertBatch(IEnumerable<JsonElement> identifiers, IEnumerable<Guid> expected) =>
        Assert.Equal(expected.Order(), identifiers.Select(CardIdOf).Order());

    private static ScryfallCard[] Printings(IEnumerable<JsonElement> identifiers, IReadOnlyDictionary<Guid, string> names) =>
        identifiers.Select(identifier => Printing(CardIdOf(identifier), names)).ToArray();

    private static ScryfallCard Printing(Guid id, IReadOnlyDictionary<Guid, string> names, bool hasLegality = true) =>
        new(names[id], ManaCost: null, TypeLine: id == CommanderId ? "Legendary Creature — Human" : "Artifact",
            OracleText: null, Power: null, Toughness: null, Keywords: null, ColorIdentity: ["U"],
            SetCode: null, SetName: null, CollectorNumber: null, Id: id.ToString("D"),
            Legalities: hasLegality ? new Dictionary<string, string> { ["commander"] = "legal" } : null);

    private sealed class ScriptedScryfall(Func<int, JsonElement[], ScryfallCard[]?> respond) : IScryfallCardResolver
    {
        internal List<JsonElement[]> Calls { get; } = [];

        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
            RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted)
        {
            Assert.Equal("cards/collection", request.Resource);
            var body = request.Parameters.Single(parameter => parameter.Type == ParameterType.RequestBody).Value;
            using var json = JsonDocument.Parse(body as string ?? JsonSerializer.Serialize(body));
            var identifiers = json.RootElement.GetProperty("identifiers").EnumerateArray()
                .Select(identifier => identifier.Clone()).ToArray();
            Calls.Add(identifiers);
            onRequestAdmitted?.Invoke();

            var cards = respond(Calls.Count - 1, identifiers);
            return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = cards is null ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK,
                Data = cards is null ? null : new ScryfallCollectionResponse([.. cards], [])
            });
        }

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
