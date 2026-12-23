using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Tests the Spellbook proof request and included-row scan against captured provider rows.</summary>
public sealed class CommanderSpellbookServiceProofTests
{
    private const string First = "Exquisite Blood";
    private const string Second = "Sanguine Bond";
    private const string Commander = "Marrow-Gnawer";
    private static readonly IReadOnlyList<IReadOnlyList<string>> Targets = [[First, Second]];
    private static readonly DeckEntry[] Deck =
    [
        Entry(First), Entry(Second), Entry("Bloodchief Ascension"), Entry("Mindcrank"),
    ];

    /// <summary>Aggregates duplicate entries and sends actual mainboard and commander quantities.</summary>
    [Fact]
    public async Task FindCombosAsync_ProofWithDuplicates_SendsQuantitiesAndZones()
    {
        var lookup = new Lookup(Response([]));
        var result = await lookup.Run([Entry(First, 2), Entry(First, 3), Entry(Commander, board: "commander")]);

        var body = Assert.Single(lookup.Bodies);
        Assert.Equal("""{"commanders":[{"card":"Marrow-Gnawer","quantity":1}],"main":[{"card":"Exquisite Blood","quantity":5}]}""", body);
        var proof = Assert.IsType<CommanderSpellbookProof>(result!.Proof);
        Assert.True(proof.HasFullCoverage);
        Assert.Collection(proof.Submission,
            commander => { Assert.Equal("commanders", commander.Zone); Assert.Equal(1, commander.Quantity); },
            main => { Assert.Equal("main", main.Zone); Assert.Equal(5, main.Quantity); });
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))).ToLowerInvariant(), proof.RequestHash);
    }

    /// <summary>Bypasses both result cache reads and writes for repeated proof requests.</summary>
    [Fact]
    public async Task FindCombosAsync_RepeatedProofLookups_BypassesResultCache()
    {
        var lookup = new Lookup(Response([Row(0)]));
        Assert.NotNull(await lookup.Run());
        Assert.NotNull(await lookup.Run());

        Assert.Equal(2, lookup.Bodies.Count);
        Assert.Empty(lookup.Cache.ResultReads);
        Assert.Empty(lookup.Cache.ResultWrites);
    }

    /// <summary>Keeps ordinary Web requests identical to the standard lookup after running proof.</summary>
    [Fact]
    public async Task FindCombosAsync_WebLookupAfterProof_UsesStandardBodyAndCache()
    {
        var response = Response([Row(0)]);
        var lookup = new Lookup(response);
        await lookup.Run([Entry(First, 3), Entry(Second, board: "commander")]);
        var web = await lookup.Run([Entry(First, 3), Entry(Second, board: "commander")], proof: false);

        Assert.Equal("""{"commanders":[{"card":"Sanguine Bond","quantity":1}],"main":[{"card":"Exquisite Blood","quantity":1}]}""",
            lookup.Bodies[1]);
        Assert.Null(web!.Proof);
        Assert.Null(Assert.Single(web.IncludedCombos).InventoryDetails);
        Assert.Null(web.Truncation!.IncludedTotal);
        Assert.Equal(JsonSerializer.Serialize(CommanderSpellbookService.ParseResponse(response, [First, Second])),
            JsonSerializer.Serialize(web));
        Assert.Equal("spellbook:False:Sanguine Bond::Exquisite Blood|Sanguine Bond", Assert.Single(lookup.Cache.ResultWrites));
        Assert.Same(web, await lookup.Run([Entry(First, 3), Entry(Second, board: "commander")], proof: false));
        Assert.Equal(2, lookup.Bodies.Count);
    }

    /// <summary>Preserves the agent-detail lookup when no target list is supplied.</summary>
    [Fact]
    public async Task FindCombosAsync_AgentDetailWithoutTargets_UsesStandardAgentResult()
    {
        var response = Response([Row(0)]);
        var lookup = new Lookup(response);
        var result = await lookup.Run([Entry(First, 3), Entry(Second)], proof: false, agentDetail: true);

        Assert.Equal("""{"commanders":[],"main":[{"card":"Exquisite Blood","quantity":1},{"card":"Sanguine Bond","quantity":1}]}""",
            Assert.Single(lookup.Bodies));
        Assert.Equal("spellbook:True:::Exquisite Blood|Sanguine Bond", Assert.Single(lookup.Cache.ResultWrites));
        Assert.Null(result!.Proof);
        Assert.NotNull(Assert.Single(result.IncludedCombos).InventoryDetails);
        Assert.Equal(1, result.Truncation!.IncludedTotal);
        Assert.Equal(JsonSerializer.Serialize(CommanderSpellbookService.ParseResponse(response, [First, Second], true)),
            JsonSerializer.Serialize(result));
    }

    /// <summary>Maps a returned canonical card name back to the alias in the target.</summary>
    [Fact]
    public async Task FindCombosAsync_CanonicalProviderName_MatchesOriginalEntryName()
    {
        const string alias = "Blood alias";
        var lookup = new Lookup(Response([Row(0)]));
        lookup.Resolver.Map[alias] = First;
        var result = await lookup.Run([Entry(alias), Entry(Second)], targets: [[alias, Second]]);

        var proof = result!.Proof!;
        Assert.Equal(alias, Assert.Single(Assert.Single(proof.Submission, card => card.Name == First).EntryNames));
        Assert.Equal(0, Assert.Single(proof.Candidates).TargetIndex);
        Assert.Equal(SpellbookScanState.Complete, proof.ScanState);
    }

    /// <summary>Returns a matching row beyond the display cap with the same inventory as a displayed match.</summary>
    [Theory]
    [InlineData(21)]
    [InlineData(600)]
    public async Task FindCombosAsync_SoleMatchPastCap_ReturnsCandidateWithDetails(int rowNumber)
    {
        var matching = Row(0);
        var lookup = new Lookup(Response(Repeat(Row(1), rowNumber - 1).Append(matching)));
        var result = await lookup.Run(agentDetail: true);
        var displayedMatch = await new Lookup(Response([matching])).Run(agentDetail: true);

        Assert.Equal(20, result!.IncludedCombos.Count);
        var candidate = Assert.Single(result.Proof!.Candidates);
        Assert.Equal(0, candidate.TargetIndex);
        Assert.NotNull(candidate.Combo.InventoryDetails);
        Assert.Equal(JsonSerializer.Serialize(Assert.Single(displayedMatch!.IncludedCombos)), JsonSerializer.Serialize(candidate.Combo));
    }

    /// <summary>Retains every match, including those inside and outside the display cap.</summary>
    [Fact]
    public async Task FindCombosAsync_SixHundredMatches_ReturnsAllCandidates()
    {
        var result = await new Lookup(Response(Repeat(Row(0), 600))).Run();

        Assert.Equal(20, result!.IncludedCombos.Count);
        Assert.Equal(600, result.Proof!.Candidates.Count);
        Assert.All(result.Proof.Candidates, candidate => Assert.Equal(0, candidate.TargetIndex));
    }

    /// <summary>Rejects each malformed candidate and still processes the next valid match.</summary>
    [Theory]
    [InlineData("piece-quantity-zero")]
    [InlineData("piece-quantity-fraction")]
    [InlineData("piece-quantity-string")]
    [InlineData("piece-quantity-missing")]
    [InlineData("piece-name")]
    [InlineData("commander-flag")]
    [InlineData("commander-flag-missing")]
    [InlineData("requirements-array")]
    [InlineData("requirement-object")]
    [InlineData("requirement-template")]
    [InlineData("requirement-name")]
    [InlineData("requirement-quantity")]
    public async Task FindCombosAsync_MalformedMatchingRow_RejectsRowAndKeepsLaterMatch(string field)
    {
        var malformed = Row(0);
        malformed["id"] = "malformed";
        Corrupt(malformed, field);
        var valid = Row(0);
        var result = await new Lookup(Response([malformed, valid])).Run();

        var proof = result!.Proof!;
        Assert.Equal(SpellbookScanState.Incomplete, proof.ScanState);
        Assert.Contains(SpellbookScanFailure.MalformedRow, proof.ScanFailures);
        Assert.Equal(valid["id"]!.GetValue<string>(), Assert.Single(proof.Candidates).Combo.InventoryDetails!.Id);
    }

    /// <summary>Validates rows after the display cap even if they do not match any target.</summary>
    [Fact]
    public async Task FindCombosAsync_MalformedNonMatchPastCap_MarksScanIncomplete()
    {
        var malformed = Row(1);
        Corrupt(malformed, "commander-flag");
        var result = await new Lookup(Response(Repeat(Row(1), 20).Append(malformed))).Run();

        Assert.Equal(20, result!.IncludedCombos.Count);
        AssertFailure(result, SpellbookScanFailure.MalformedRow);
        Assert.Empty(result.Proof!.Candidates);
    }

    /// <summary>Reports an unread page while retaining the validated match on the current page.</summary>
    [Fact]
    public async Task FindCombosAsync_PaginatedProof_KeepsCandidateAndMarksScanIncomplete()
    {
        var page = JsonNode.Parse(Response([Row(0)]))!;
        page["next"] = "https://example.invalid/spellbook?page=2";

        var result = await new Lookup(page.ToJsonString()).Run();

        AssertFailure(result!, SpellbookScanFailure.MoreResults);
        Assert.Single(result!.Proof!.Candidates);
    }

    /// <summary>Reports a missing included bucket as incomplete.</summary>
    [Fact]
    public async Task FindCombosAsync_MissingIncludedBucket_MarksScanIncomplete()
    {
        var result = await new Lookup(Response(null)).Run();

        AssertFailure(result!, SpellbookScanFailure.MissingBucket);
    }

    /// <summary>Keeps both reasons when dropping a nameless piece also makes a row malformed.</summary>
    [Fact]
    public async Task FindCombosAsync_NamelessPiece_ReportsEveryScanFailure()
    {
        var row = Row(0);
        Corrupt(row, "piece-name");
        var result = await new Lookup(Response([row, row])).Run();

        AssertFailure(result!, SpellbookScanFailure.DroppedPiece);
        Assert.Equal(2, result!.Proof!.ScanFailures.Count);
        Assert.Contains(SpellbookScanFailure.MalformedRow, result.Proof.ScanFailures);
        Assert.Empty(result.Proof.Candidates);
    }

    /// <summary>Reports resolver exceptions and still submits the original names.</summary>
    [Fact]
    public async Task FindCombosAsync_ResolverThrows_ReportsResolverFailure()
    {
        var lookup = new Lookup(Response([Row(0)]), new FakeCanonicalCardNameResolver
        {
            ThrowOnResolve = new InvalidOperationException("Resolver unavailable"),
        });
        var result = await lookup.Run();

        AssertFailure(result!, SpellbookScanFailure.ResolverFailure);
        Assert.Single(result!.Proof!.Candidates);
    }

    /// <summary>Retries cached misses and reports the lookup as incomplete until the name resolves.</summary>
    [Fact]
    public async Task FindCombosAsync_UnresolvedName_RetriesCachedEmptyMapping()
    {
        var lookup = new Lookup(Response([Row(0)]));
        lookup.Resolver.Map.Remove(First);
        AssertFailure((await lookup.Run())!, SpellbookScanFailure.UnresolvedName);
        Assert.Equal(string.Empty, lookup.Cache.Values["spellbook-canonical-name:EXQUISITE BLOOD"]);
        AssertFailure((await lookup.Run())!, SpellbookScanFailure.UnresolvedName);
        Assert.Equal(2, lookup.Resolver.CallCount);
        Assert.Equal(new[] { First }, lookup.Resolver.RequestedNames[1]);

        lookup.Resolver.Map[First] = First;
        var result = await lookup.Run();
        Assert.Equal(SpellbookScanState.Complete, result!.Proof!.ScanState);
        Assert.Single(result.Proof.Candidates);
    }

    /// <summary>Keeps proof complete when only the almost-included bucket is missing.</summary>
    [Fact]
    public async Task FindCombosAsync_MissingAlmostIncludedBucket_StillReturnsCompleteProof()
    {
        var result = await new Lookup(Response([Row(0)], includeAlmost: false)).Run();

        Assert.Empty(result!.AlmostIncludedCombos);
        Assert.Equal(SpellbookScanState.Complete, result.Proof!.ScanState);
        Assert.Single(result.Proof.Candidates);
    }

    /// <summary>Reports a provider name that has no corresponding submitted name past the cap.</summary>
    [Fact]
    public async Task FindCombosAsync_UnboundProviderNamePastCap_MarksScanIncomplete()
    {
        var row = Row(0);
        row["uses"]![1]!["card"]!["name"] = "Unsubmitted name";
        var result = await new Lookup(Response(Repeat(Row(1), 20).Append(row))).Run();

        AssertFailure(result!, SpellbookScanFailure.UnboundName);
        Assert.Empty(result!.Proof!.Candidates);
    }

    /// <summary>Reports why an entry could not be sent in its board and quantity.</summary>
    [Theory]
    [InlineData("sideboard", SpellbookSubmissionFailure.UnrepresentableBoard)]
    [InlineData("mainboard", SpellbookSubmissionFailure.EntryNotSent)]
    public async Task FindCombosAsync_EntryOutsideSubmission_ReportsCoverageFailure(
        string board, SpellbookSubmissionFailure expected)
    {
        var result = await new Lookup(Response([])).Run([Entry(First, board: "commander"), Entry(First, board: board)]);

        Assert.False(result!.Proof!.HasFullCoverage);
        Assert.Equal(expected, result.Proof.CoverageFailure);
        Assert.Equal(1, Assert.Single(result.Proof.Submission).Quantity);
    }

    /// <summary>Propagates caller cancellation before a proof request without caching results.</summary>
    [Fact]
    public async Task FindCombosAsync_ProofCancelledBeforeCall_ThrowsCancellation()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var lookup = new Lookup(Response([Row(0)]));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup.Run(token: source.Token));

        Assert.Empty(lookup.Bodies);
        Assert.Empty(lookup.Cache.Values);
    }

    /// <summary>Propagates cancellation that the caller requests while the resolver is running.</summary>
    [Fact]
    public async Task FindCombosAsync_ProofCallerCancelsDuringResolution_ThrowsCancellation()
    {
        using var source = new CancellationTokenSource();
        var cache = new RecordingCache();
        var service = new CommanderSpellbookService(cache, new CancellingResolver(source),
            (_, _) => throw new InvalidOperationException("Unexpected provider request."),
            proofTargets: Targets);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.FindCombosAsync(Deck, source.Token));

        Assert.True(source.IsCancellationRequested);
        Assert.Empty(cache.Values);
    }

    /// <summary>Propagates cancellation triggered while matching the first included row.</summary>
    [Fact]
    public async Task FindCombosAsync_ProofCancelledDuringScan_ThrowsCancellation()
    {
        using var source = new CancellationTokenSource();
        var lookup = new Lookup(Response([Row(0), Row(1)]));
        var targets = new CancellingTargets(source);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup.Run(targets: targets, token: source.Token));

        Assert.Single(lookup.Bodies);
        Assert.True(source.IsCancellationRequested);
        Assert.Empty(lookup.Cache.Values);
    }

    /// <summary>Uses the submitted names when the resolver cancels independently in standard mode.</summary>
    [Fact]
    public async Task FindCombosAsync_StandardResolverCancelsIndependently_UsesOriginalNames()
    {
        var lookup = new Lookup(Response([Row(0)]), new FakeCanonicalCardNameResolver
        {
            ThrowOnResolve = new OperationCanceledException("Resolver timed out."),
        });

        var result = await lookup.Run([Entry(First), Entry(Second)], proof: false, token: CancellationToken.None);

        Assert.NotNull(result);
        Assert.Null(result.Proof);
        Assert.Single(result.IncludedCombos);
        var body = Assert.IsType<JsonObject>(JsonNode.Parse(Assert.Single(lookup.Bodies)));
        var main = Assert.IsType<JsonArray>(body["main"]);
        Assert.Equal(new[] { First, Second }, main.Select(entry => entry?["card"]?.GetValue<string>()));
        Assert.Single(lookup.Cache.ResultWrites);
    }

    /// <summary>Requires standard name resolution to return null on caller cancellation.</summary>
    [Fact]
    public async Task FindCombosAsync_StandardCallerCancelsDuringResolution_ReturnsNull()
    {
        using var source = new CancellationTokenSource();
        var cache = new RecordingCache();
        var service = new CommanderSpellbookService(cache, new CancellingResolver(source),
            (_, _) => throw new InvalidOperationException("Unexpected provider request."));

        var result = await service.FindCombosAsync(Deck, source.Token);

        Assert.Null(result);
        Assert.True(source.IsCancellationRequested);
        Assert.Empty(cache.ResultWrites);
    }

    /// <summary>Preserves the standard lookup's null result when transport throws cancellation.</summary>
    [Fact]
    public async Task FindCombosAsync_StandardTransportCancellation_ReturnsNull()
    {
        using var source = new CancellationTokenSource();
        var lookup = new Lookup(Response([]))
        {
            Post = token =>
            {
                source.Cancel();
                token.ThrowIfCancellationRequested();
                return null;
            },
        };

        Assert.Null(await lookup.Run(proof: false, token: source.Token));
        Assert.Single(lookup.Bodies);
        Assert.Empty(lookup.Cache.ResultWrites);
    }

    /// <summary>Distinguishes a complete scan with no match from incomplete coverage or scanning.</summary>
    [Fact]
    public async Task FindCombosAsync_CompleteScanWithoutMatch_ReturnsNoCandidates()
    {
        var result = await new Lookup(Response(Repeat(Row(1), 21))).Run();

        Assert.Equal(20, result!.IncludedCombos.Count);
        Assert.True(result.Proof!.HasFullCoverage);
        Assert.Null(result.Proof.CoverageFailure);
        Assert.Equal(SpellbookScanState.Complete, result.Proof.ScanState);
        Assert.Empty(result.Proof.ScanFailures);
        Assert.Empty(result.Proof.Candidates);
    }

    /// <summary>Enables proof mode for a supplied empty list of targets.</summary>
    [Fact]
    public async Task FindCombosAsync_EmptyProofTargets_ReturnsProofWithoutCandidates()
    {
        var lookup = new Lookup(Response([Row(0)]));
        var result = await lookup.Run(targets: []);

        var proof = Assert.IsType<CommanderSpellbookProof>(result!.Proof);
        Assert.Equal(SpellbookScanState.Complete, proof.ScanState);
        Assert.Empty(proof.Candidates);
        Assert.Empty(lookup.Cache.ResultWrites);
    }

    [Fact]
    public async Task FindCombosAsync_EmptyDeckWithProofTargets_SkipsRequestAndCompleteScan()
    {
        const string response = """{"next":null,"results":{"included":[],"almostIncluded":[]}}""";
        var lookup = new Lookup(response);

        Assert.Null(await lookup.Run(entries: [], proof: false));
        Assert.Empty(lookup.Bodies);

        var result = await lookup.Run(entries: []);

        Assert.Empty(lookup.Bodies);
        Assert.False(result?.Proof?.ScanState == SpellbookScanState.Complete);
        Assert.Null(result);
    }

    /// <summary>Skips provider requests when the proof deck contains only sideboard entries.</summary>
    [Fact]
    public async Task FindCombosAsync_SideboardOnlyWithProofTargets_SkipsRequestAndProof()
    {
        var lookup = new Lookup(Response([]));

        var result = await lookup.Run(entries: [Entry(First, board: "sideboard")]);

        Assert.Empty(lookup.Bodies);
        Assert.Null(result);
    }

    [Fact]
    public async Task FindCombosAsync_NamelessAlmostIncludedPiece_SkipsRowOnlyInProofMode()
    {
        var page = JsonNode.Parse(Response([Row(0)]))!;
        page["next"] = null;
        page["results"]!["almostIncluded"] = JsonNode.Parse("""
            [{"uses":[{"card":{"name":"Exquisite Blood"}},{"card":{"name":"Sol Ring"}},{"card":{}}],
              "produces":[{"feature":{"name":"R"}}]}]
            """);
        var response = page.ToJsonString();

        var proofResult = await new Lookup(response).Run(agentDetail: true);
        var standard = await new Lookup(response).Run(proof: false, agentDetail: true);

        Assert.NotNull(proofResult);
        Assert.Empty(proofResult.AlmostIncludedCombos);
        Assert.Null(proofResult.Truncation!.AlmostTotal);
        var proof = Assert.IsType<CommanderSpellbookProof>(proofResult.Proof);
        Assert.Equal(SpellbookScanState.Complete, proof.ScanState);
        Assert.Empty(proof.ScanFailures);
        Assert.Single(proof.Candidates);
        Assert.NotNull(standard);
        Assert.Single(standard.AlmostIncludedCombos);
        Assert.Equal(1, standard.Truncation!.AlmostTotal);
    }

    [Fact]
    public async Task FindCombosAsync_MissingNextInProofMode_MarksScanIncompleteWithoutCaching()
    {
        var lookup = new Lookup("""{"results":{"included":[],"almostIncluded":[]}}""");

        var result = await lookup.Run();

        Assert.NotNull(result);
        var proof = Assert.IsType<CommanderSpellbookProof>(result.Proof);
        Assert.Equal(SpellbookScanState.Incomplete, proof.ScanState);
        Assert.Contains(proof.ScanFailures, reason => reason.ToString() == "PaginationUnknown");
        Assert.Empty(lookup.Cache.ResultWrites);
    }

    [Theory]
    [InlineData("false")]
    [InlineData("0")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("\"\"")]
    public async Task FindCombosAsync_NonNullNextInProofMode_RecordsMoreResults(string next)
    {
        var page = JsonNode.Parse(Response([Row(0)]))!.AsObject();
        page["next"] = JsonNode.Parse(next);

        var result = await new Lookup(page.ToJsonString()).Run();

        Assert.NotNull(result);
        var proof = Assert.IsType<CommanderSpellbookProof>(result.Proof);
        Assert.Equal(SpellbookScanState.Incomplete, proof.ScanState);
        Assert.Contains(SpellbookScanFailure.MoreResults, proof.ScanFailures);
        Assert.DoesNotContain(SpellbookScanFailure.PaginationUnknown, proof.ScanFailures);
    }

    [Fact]
    public async Task FindCombosAsync_NullNextInProofMode_CompletesScan()
    {
        var page = JsonNode.Parse(Response([Row(0)]))!.AsObject();
        page["next"] = null;

        var result = await new Lookup(page.ToJsonString()).Run();

        Assert.NotNull(result);
        var proof = Assert.IsType<CommanderSpellbookProof>(result.Proof);
        Assert.Equal(SpellbookScanState.Complete, proof.ScanState);
        Assert.Empty(proof.ScanFailures);
    }

    [Fact]
    public async Task FindCombosAsync_MissingNextInStandardMode_MatchesNullNextResult()
    {
        var baseline = await new Lookup("""{"next":null,"results":{"included":[],"almostIncluded":[]}}""")
            .Run(proof: false);

        var result = await new Lookup("""{"results":{"included":[],"almostIncluded":[]}}""")
            .Run(proof: false);

        Assert.NotNull(baseline);
        Assert.NotNull(result);
        Assert.Equal(JsonSerializer.Serialize(baseline), JsonSerializer.Serialize(result));
    }

    [Fact]
    public async Task FindCombosAsync_NonNullNextInStandardMode_PreservesResult()
    {
        var page = JsonNode.Parse(Response([Row(0)]))!.AsObject();
        page.Remove("next");
        var baseline = await new Lookup(page.ToJsonString()).Run(proof: false);
        page["next"] = "https://example.invalid/spellbook?page=2";

        var result = await new Lookup(page.ToJsonString()).Run(proof: false);

        Assert.NotNull(baseline);
        Assert.NotNull(result);
        Assert.Equal(JsonSerializer.Serialize(baseline), JsonSerializer.Serialize(result));
    }

    private static void AssertFailure(CommanderSpellbookResult result, SpellbookScanFailure failure)
    {
        Assert.Equal(SpellbookScanState.Incomplete, result.Proof!.ScanState);
        Assert.Contains(failure, result.Proof.ScanFailures);
    }

    private static DeckEntry Entry(string name, int quantity = 1, string board = "mainboard") => new()
    {
        Name = name,
        NormalizedName = name.ToLowerInvariant(),
        Quantity = quantity,
        Board = board,
    };

    private static JsonNode Fixture() => JsonNode.Parse(File.ReadAllText(Path.Combine(
        AppContext.BaseDirectory, "Fixtures", "Spellbook", "captured-included.json")))!;

    private static JsonNode Row(int index) => Fixture()["results"]!["included"]![index]!.DeepClone();

    private static IEnumerable<JsonNode> Repeat(JsonNode row, int count) => Enumerable.Repeat(row, count);

    private static string Response(IEnumerable<JsonNode>? included, bool includeAlmost = true)
    {
        var response = Fixture();
        response["next"] = null;
        var results = response["results"]!.AsObject();
        if (included is null)
        {
            results.Remove("included");
        }
        else
        {
            results["included"] = new JsonArray(included.Select(row => row.DeepClone()).ToArray());
        }

        if (!includeAlmost)
        {
            results.Remove("almostIncluded");
        }

        return response.ToJsonString();
    }

    private static void Corrupt(JsonNode row, string field)
    {
        var piece = row["uses"]![0]!.AsObject();
        switch (field)
        {
            case "piece-quantity-zero":
                piece["quantity"] = 0;
                break;
            case "piece-quantity-fraction":
                piece["quantity"] = 1.5;
                break;
            case "piece-quantity-string":
                piece["quantity"] = "1";
                break;
            case "piece-quantity-missing":
                piece.Remove("quantity");
                break;
            case "piece-name":
                piece["card"]!.AsObject().Remove("name");
                break;
            case "commander-flag":
                piece["mustBeCommander"] = "false";
                break;
            case "commander-flag-missing":
                piece.Remove("mustBeCommander");
                break;
            case "requirements-array":
                row["requires"] = new JsonObject();
                break;
            case "requirement-object":
                row["requires"] = new JsonArray(JsonValue.Create(false));
                break;
            case "requirement-template":
                row["requires"] = JsonNode.Parse("""[{"quantity":1,"template":false}]""");
                break;
            case "requirement-name":
                row["requires"] = JsonNode.Parse("""[{"quantity":1,"template":{"name":false}}]""");
                break;
            case "requirement-quantity":
                row["requires"] = JsonNode.Parse("""[{"quantity":0,"template":{"name":"Any creature"}}]""");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(field));
        }
    }

    private sealed class CancellingResolver(CancellationTokenSource source) : ICanonicalCardNameResolver
    {
        public Task<IReadOnlyDictionary<string, string>> ResolveCanonicalNamesAsync(
            IReadOnlyList<string> cardNames, CancellationToken cancellationToken = default)
        {
            source.Cancel();
            return Task.FromCanceled<IReadOnlyDictionary<string, string>>(cancellationToken);
        }
    }

    private sealed class Lookup
    {
        private readonly string _response;

        public Lookup(string response, FakeCanonicalCardNameResolver? resolver = null)
        {
            _response = response;
            Resolver = resolver ?? new FakeCanonicalCardNameResolver();
            foreach (var entry in Deck.Append(Entry(Commander)))
            {
                Resolver.Map[entry.Name] = entry.Name;
            }
        }

        public FakeCanonicalCardNameResolver Resolver { get; }
        public RecordingCache Cache { get; } = new();
        public List<string> Bodies { get; } = [];
        public Func<CancellationToken, string?>? Post { get; init; }

        public Task<CommanderSpellbookResult?> Run(IReadOnlyList<DeckEntry>? entries = null,
            bool proof = true, bool agentDetail = false, IReadOnlyList<IReadOnlyList<string>>? targets = null,
            CancellationToken token = default)
        {
            var service = new CommanderSpellbookService(Cache, Resolver, (body, ct) =>
            {
                Bodies.Add(body);
                return Task.FromResult(Post is null ? _response : Post(ct));
            }, includeAgentDetail: agentDetail, proofTargets: proof ? targets ?? Targets : null);

            return service.FindCombosAsync(entries ?? Deck, token);
        }
    }

    private sealed class RecordingCache : ICommanderSpellbookCache
    {
        public Dictionary<string, object?> Values { get; } = new(StringComparer.Ordinal);
        public List<string> ResultReads { get; } = [];
        public List<string> ResultWrites { get; } = [];

        public bool TryGetValue<T>(string key, out T? value)
        {
            if (typeof(T) == typeof(CommanderSpellbookResult))
            {
                ResultReads.Add(key);
            }

            value = default;
            if (Values.TryGetValue(key, out var cached) && cached is T typed)
            {
                value = typed;
                return true;
            }

            return false;
        }

        public void Set<T>(string key, T value, TimeSpan expiration)
        {
            if (value is CommanderSpellbookResult)
            {
                ResultWrites.Add(key);
            }

            Values[key] = value;
        }
    }

    private sealed class CancellingTargets(CancellationTokenSource source) : IReadOnlyList<IReadOnlyList<string>>
    {
        public int Count => Targets.Count;

        public IReadOnlyList<string> this[int index]
        {
            get
            {
                source.Cancel();
                return Targets[index];
            }
        }

        public IEnumerator<IReadOnlyList<string>> GetEnumerator() => Targets.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
