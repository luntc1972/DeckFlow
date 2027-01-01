using System.Globalization;
using System.Collections.Concurrent;
using System.CommandLine;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Models;
using DeckFlow.Core.Tests.AgentTools;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    [Fact]
    public async Task Candidates_TypedCard_IsListed()
    {
        var transport = new CandidateTransport(Page());
        using var run = new Fixture(candidateTransport: () => transport);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "added-card-spec.json"), run.SpecPath, overwrite: true);
        await run.InitAsync();

        var evidence = await ObserveCandidatesAsync(run);
        var source = Assert.Single(Sources(evidence), source => Text(source, "kind") == "Considering");
        var card = Assert.Single(Candidates(source));
        Assert.Equal("Sword of the Animist", Text(card, "cardName"));
        Assert.Equal(Guid.Parse("5f2cf485-f97b-4302-b384-1a603a8a86b7"), card.GetProperty("canonicalCardId").GetGuid());
        Assert.Empty(transport.Requests);
    }

    private const string SwapInputFile = "swaps.json";
    private const string SwapReadingsFile = "goldfish-card-readings.json";
    private const string SwapCut = "Moonlit Harbor";
    private const string SwapIncoming = "Seabreeze Harbor";
    private const string SwapApproximateReading = """
        [{"oracleHash":"687F5ED24BAAB2E1DF53525A43867305FA76E02696141303FCBC8B19D32EC4B5","reading":{"card":"Moonlit Navigator","line":"Choose a color.","outcome":"approximate","reason":"Estimate the value of the choice.","effects":[{"kind":"draw","trigger":"resolution","amount":1}]}}]
        """;

    /// <summary>Checks the refusal message and that preflight neither charges nor contacts a provider.</summary>
    [Theory]
    [InlineData("missing-input", "", "swap-test requires --input with a variants file.", AgentErrorCode.InvalidRunInput)]
    [InlineData("other-tool", "", "--input is supported only for swap-test.", AgentErrorCode.InvalidRunInput)]
    [InlineData("other-tool-seed", "", "--seed is supported only for swap-test.", AgentErrorCode.InvalidRunInput)]
    [InlineData("trim", "", "Swap tests are supported only in Tune and Analyze runs.", AgentErrorCode.ObservationUnsupported)]
    [InlineData("build", "", "Swap tests are supported only in Tune and Analyze runs.", AgentErrorCode.ObservationUnsupported)]
    [InlineData("original", "", "Swap tests are unsupported for original-pool-only runs.", AgentErrorCode.UnsupportedPool)]
    [InlineData("bracket-1", "", "Swap tests cover brackets 3 to 5. This run uses bracket 1.", AgentErrorCode.ObservationUnsupported)]
    [InlineData("bracket-2", "", "Swap tests cover brackets 3 to 5. This run uses bracket 2.", AgentErrorCode.ObservationUnsupported)]
    [InlineData("no-scryfall", "", "Swap tests need card-name permission for Scryfall.", AgentErrorCode.UnsupportedProvider)]
    [InlineData("no-spellbook", "", "Swap tests need card-name permission for Commander Spellbook.", AgentErrorCode.UnsupportedProvider)]
    [InlineData("no-providers", "", "Swap tests need card-name permission for Scryfall and Commander Spellbook.", AgentErrorCode.UnsupportedProvider)]
    [InlineData("input", """{}""", "Supply 1 to 20 variants, each with at least one swap.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":null}""", "Supply 1 to 20 variants, each with at least one swap.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":[]}""", "Supply 1 to 20 variants, each with at least one swap.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":[null]}""", "Supply 1 to 20 variants, each with at least one swap.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":[{}]}""", "Supply 1 to 20 variants, each with at least one swap.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":[{"swaps":null}]}""", "Supply 1 to 20 variants, each with at least one swap.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":[{"swaps":[]}]}""", "Supply 1 to 20 variants, each with at least one swap.", AgentErrorCode.InvalidRunInput)]
    [InlineData("too-many", "", "Supply at most 20 variants. This file has 21.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":[{"swaps":[null]}]}""", "Every swap needs a card out and a card in.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":[{"swaps":[{"in":"X"}]}]}""", "Every swap needs a card out and a card in.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":[{"swaps":[{"out":"Island","in":" "}]}]}""", "Every swap needs a card out and a card in.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":[{"swaps":[{"out":" Missing ","in":"X"}]}]}""", "'Missing' is not in the deck.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":[{"swaps":[{"out":"Aven Sky Marshal","in":"X"}]}]}""", "'Aven Sky Marshal' is a commander.", AgentErrorCode.InvalidRunInput)]
    [InlineData("locked", "", "'Moonlit Harbor' is on the keep list.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":[{"swaps":[{"out":"Island","in":"island"}]}]}""", "'Island' is swapped for itself.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":[{"swaps":[{"out":"Moonlit Harbor","in":"X"},{"out":"Moonlit Harbor","in":"Y"}]}]}""", "'Moonlit Harbor' is removed twice in one variant.", AgentErrorCode.InvalidRunInput)]
    [InlineData("input", """{"variants":[{"swaps":[{"out":"Island","in":"Moonlit Cove"}]}]}""", "'Moonlit Cove' is already in the deck.", AgentErrorCode.InvalidRunInput)]
    [InlineData("duplicate-in", "", "'Seabreeze Harbor' is added twice in one variant.", AgentErrorCode.InvalidRunInput)]
    [InlineData("approved", "", "'Seabreeze Harbor' is not in the run's allowed cards.", AgentErrorCode.InvalidRunInput)]
    [InlineData("duplicate", "", "The swap 'Moonlit Harbor > Seabreeze Harbor, Island > Snow-Covered Island' is listed twice.", AgentErrorCode.InvalidRunInput)]
    public async Task SwapTest_EachRefusal_LeavesObservationCount(
        string scenario, string input, string message, AgentErrorCode error)
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests, spec => scenario switch
        {
            "trim" => spec with { Mode = AgentMode.Trim, PoolMode = AgentPoolMode.OriginalOnly, ApproveAllLegal = false },
            "build" => spec with
            {
                Mode = AgentMode.Build,
                InitialDeck = [Card(Commander, zone: AgentZone.CommandZone)],
                PoolMode = AgentPoolMode.ApprovedList,
                ApprovedPool = [Card(Land, 99)],
                ApproveAllLegal = false,
            },
            "original" => spec with { PoolMode = AgentPoolMode.OriginalOnly, ApproveAllLegal = false },
            "bracket-1" => spec with { ToolSettings = spec.ToolSettings with { Bracket = 1 } },
            "bracket-2" => spec with { ToolSettings = spec.ToolSettings with { Bracket = 2 } },
            "no-scryfall" => spec with { Providers = spec.Providers.Where(permission => permission.Provider == AgentProvider.Spellbook).ToArray() },
            "no-spellbook" => spec with { Providers = spec.Providers.Where(permission => permission.Provider == AgentProvider.Scryfall).ToArray() },
            "no-providers" => spec with { Providers = [] },
            "locked" => spec with { Constraints = spec.Constraints with { LockedCards = [Card(Cut)] } },
            "approved" or "duplicate-in" => spec with
            {
                PoolMode = AgentPoolMode.ApprovedList,
                ApproveAllLegal = false,
                ApprovedPool = scenario == "duplicate-in" ? [Card(FullDeckReplacement)] : [Card(Land, 99)],
            },
            _ => spec,
        });
        await run.InitAsync();
        input = scenario switch
        {
            "too-many" => SwapInput(Enumerable.Repeat(new[] { (SwapCut, SwapIncoming) }, 21).ToArray()),
            "duplicate-in" => SwapInput([(SwapCut, SwapIncoming), ("Island", SwapIncoming)]),
            "duplicate" => SwapInput([(SwapCut, SwapIncoming), ("Island", "Snow-Covered Island")],
                [("Island", "Snow-Covered Island"), (SwapCut, SwapIncoming)]),
            "locked" or "approved" => SwapInput([(SwapCut, SwapIncoming)]),
            _ => input,
        };
        int before = run.State.GetChargedCost().Observations;
        var response = scenario == "other-tool-seed"
            ? await run.InvokeAsync("", "observe", run.RunId, run.InitialId.ToString("D"), "goldfish", "--seed", "27")
            : await ObserveSwapAsync(run, scenario == "missing-input" ? null : input,
                tool: scenario == "other-tool" ? "goldfish" : "swap-test");
        AssertSwapError(response, error, message);
        Assert.Equal(before, run.State.GetChargedCost().Observations);
        Assert.Empty(requests);
    }

    [Fact]
    public async Task SwapTest_NullInput_RejectsBeforeCharging()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests);
        await run.InitAsync();
        int before = run.State.GetChargedCost().Observations;

        var response = await ObserveSwapAsync(run, "null");

        AssertError(response, "observe", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.Equal(before, run.State.GetChargedCost().Observations);
        Assert.Empty(run.State.Reservations);
        Assert.Empty(requests);
    }

    /// <summary>Budget takes precedence over run-specific preflight and parsing.</summary>
    [Fact]
    public async Task SwapTest_ExhaustedRun_ReportsBudget()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests, observations: 1);
        await run.InitAsync();
        run.SpendObservation();

        AssertError(await ObserveSwapAsync(run, "{"), "observe", nameof(AgentErrorCode.BudgetExhausted),
            AgentCommandExitCodes.Exhausted);
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        Assert.Empty(requests);
    }

    /// <summary>An unsupported pool is checked after budget and revision eligibility.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SwapTest_UnsupportedPool_ReportsBudgetOrStaleRevisionFirst(bool exhausted)
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests,
            spec => spec with { PoolMode = AgentPoolMode.OriginalOnly, ApproveAllLegal = false }, observations: 1);
        await run.InitAsync();
        if (exhausted)
            run.SpendObservation();

        int before = run.State.GetChargedCost().Observations;
        string input = SwapInput([(SwapCut, SwapIncoming)]);
        if (exhausted)
        {
            AssertError(await ObserveSwapAsync(run, input), "observe", nameof(AgentErrorCode.BudgetExhausted),
                AgentCommandExitCodes.Exhausted);
        }
        else
        {
            AssertSwapError(await ObserveSwapAsync(run, input, Guid.NewGuid()), AgentErrorCode.StaleRevision,
                "The observation requires the current stored revision.");
        }

        Assert.Equal(before, run.State.GetChargedCost().Observations);
        Assert.Empty(requests);
    }

    /// <summary>Input only accepts the declared swap schema.</summary>
    [Fact]
    public async Task SwapTest_UnknownMember_Rejected()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests);
        await run.InitAsync();

        var response = await ObserveSwapAsync(run, """{"bracket":5,"variants":[]}""");
        AssertError(response, "observe", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.Contains("swap test", Text(response.Json.GetProperty("error"), "message"));
        Assert.Equal(0, run.State.GetChargedCost().Observations);
        Assert.Empty(requests);
    }

    /// <summary>Checks observed metrics and text against the standalone command over the same deck and settings.</summary>
    [Fact]
    public async Task SwapTest_MatchesCommandLine()
    {
        var requests = new ConcurrentQueue<Uri>();
        // Keep a nonland card so the second variant can remove two copies of Island.
        using var run = SwapFixture(requests, spec => spec with
        {
            Constraints = spec.Constraints with
            {
                LockedCards = [Card(spec.CanonicalCards.Single(card => card.Value.Name == "Moonlit Cove").Key)],
            },
        }, includeCombo: true);
        await run.InitAsync();
        run.WriteFile(SwapReadingsFile, SwapApproximateReading);
        var observed = SwapEvidence(await ObserveSwapAsync(run,
            SwapInput([(SwapCut, SwapIncoming)], [("Island", "Snow-Covered Island"), ("Island", "Snow-Covered Island")])))
            .GetProperty("result");
        var cli = await RunStandaloneSwapAsync(run, requests, "Moonlit Cove");
        var variantNumbers = cli.GetProperty("variants").EnumerateArray()
            .Select((variant, index) => (Id: Text(variant, "id"), Number: index + 1))
            .ToDictionary(variant => variant.Id, variant => variant.Number, StringComparer.Ordinal);
        foreach (string field in new[] { "bracket", "seed", "headlineTurn", "opponentDelay", "trustCheck", "interaction", "variants" })
            AssertSwapProjection(cli.GetProperty(field), observed.GetProperty(field), variantNumbers);

        Assert.True(observed.GetProperty("bracketDefaulted").GetBoolean());
        Assert.Contains(observed.GetProperty("warnings").EnumerateArray(),
            warning => Text(warning, "text") == "The run has no bracket, so bracket 4 was used.");
    }

    /// <summary>Checks that an explicit bracket is reported without the default warning.</summary>
    [Fact]
    public async Task SwapTest_ExplicitBracket_ReportsFiveWithoutDefaulting()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests, spec => spec with
        {
            ToolSettings = spec.ToolSettings with { Bracket = 5 },
        }, smallSimulation: true);
        await run.InitAsync();

        var result = SwapEvidence(await ObserveSwapAsync(run, SwapInput([(SwapCut, SwapIncoming)])))
            .GetProperty("result");

        Assert.Equal(5, result.GetProperty("bracket").GetInt32());
        Assert.False(result.GetProperty("bracketDefaulted").GetBoolean());
        Assert.DoesNotContain(result.GetProperty("warnings").EnumerateArray(),
            warning => Text(warning, "text") == "The run has no bracket, so bracket 4 was used.");
    }

    /// <summary>Identical inputs reuse the complete typed result outside the remote reuse window.</summary>
    [Fact]
    public async Task SwapTest_SecondIdentical_Reuses()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests, includeCombo: true);
        await run.InitAsync();
        run.WriteFile(SwapReadingsFile, SwapApproximateReading);
        var priorBlobs = run.State.BlobHashes.ToArray();
        var first = SwapEvidence(await ObserveSwapAsync(run, SwapInput([(SwapCut, SwapIncoming)])));
        var result = first.GetProperty("result");
        var revision = Require(run.Store.ReadRevision(run.RunId, run.InitialId));
        Assert.Equal(run.InitialId, first.GetProperty("deckRevisionId").GetGuid());
        Assert.Equal(revision.DeckHash, Text(first, "deckHash"));
        Assert.Equal(DeckFlow.Core.Goldfish.Swaps.SwapTester.SimulatorVersion, Text(result, "simulatorVersion"));
        Assert.True(result.GetProperty("bracketDefaulted").GetBoolean());
        Assert.Equal(4, result.GetProperty("bracket").GetInt32());
        var variant = Assert.Single(result.GetProperty("variants").EnumerateArray());
        Assert.False(string.IsNullOrWhiteSpace(Text(variant, "verdictLabel")));
        Assert.NotEmpty(variant.GetProperty("reasons").EnumerateArray());
        var headline = variant.GetProperty("measurement").GetProperty("pairedHeadline");
        Assert.True(headline.GetProperty("games").GetInt32() > 0);
        Assert.True(headline.GetProperty("accessedEither").GetInt32() > 0);
        Assert.True(headline.TryGetProperty("lowerPercentagePoints", out _));
        Assert.Contains(requests, uri => DeckToolTransport.Provider(uri.Host) == AgentProvider.Scryfall);
        Assert.Contains(requests, uri => DeckToolTransport.Provider(uri.Host) == AgentProvider.Spellbook);
        Assert.InRange(requests.Count, 2, AgentCostTable.MaxDeckToolNestedRequests);

        var blobHash = Assert.Single(run.State.BlobHashes.Except(priorBlobs));
        var stored = run.Store.ReadBlob(run.RunId, blobHash);
        Assert.Null(stored.Error);
        var storedResult = stored.Value.GetProperty("result").Deserialize<ObservedSwapTest>(AgentCommandJson.Output);
        Assert.NotNull(storedResult);
        Assert.True(JsonElement.DeepEquals(result,
            JsonSerializer.SerializeToElement(storedResult, AgentCommandJson.Output)));

        var trust = result.GetProperty("trustCheck");
        Assert.NotEmpty(trust.GetProperty("supportedCombos").EnumerateArray());
        Assert.NotEmpty(trust.GetProperty("coverage").GetProperty("partialCards").EnumerateArray());
        var approximation = trust.GetProperty("coverage").GetProperty("approximation");
        Assert.NotEqual(JsonValueKind.Null, approximation.ValueKind);
        Assert.NotEmpty(approximation.GetProperty("cards").EnumerateArray());

        run.Clock.Now = run.Clock.Now.AddMinutes(5);
        requests.Clear();
        var second = SwapEvidence(await ObserveSwapAsync(run, SwapInput([(SwapCut, SwapIncoming)])));
        Assert.Equal(Text(first, "evidenceId"), Text(second, "reusedEvidenceId"));
        Assert.True(JsonElement.DeepEquals(first.GetProperty("result"), second.GetProperty("result")));
        Assert.Empty(requests);
    }

    /// <summary>Every input that can change an answer participates in reuse.</summary>
    [Theory]
    [InlineData("deck")]
    [InlineData("variants")]
    [InlineData("keep")]
    [InlineData("bracket")]
    [InlineData("readings")]
    [InlineData("simulator")]
    [InlineData("seed")]
    public async Task SwapTest_ChangedInput_RunsAgain(string change)
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests, spec =>
        {
            var analyze = ConfigureSwapAnalyze(spec);
            return change == "bracket"
                ? analyze with { ToolSettings = analyze.ToolSettings with { Bracket = 4 } }
                : analyze;
        }, smallSimulation: true);
        await run.InitAsync();
        string input = SwapInput([(SwapCut, SwapIncoming)]);
        var first = SwapEvidence(await ObserveSwapAsync(run, input));
        Guid revision = run.InitialId;
        switch (change)
        {
            case "deck":
                var entries = run.Spec.InitialDeck.Select(entry => entry.CardId == Land ? Card(Land, entry.Quantity - 1) : entry)
                    .Append(Card(run.Spec.CanonicalCards.Single(card => card.Value.Name == "Moonlit Drake").Key)).ToArray();
                revision = Require(run.Store.ImportAnalyzeVersion(run.RunId, entries, run.Spec.CanonicalCards
                    .ToDictionary(card => card.Key, card => card.Value.Name))).RevisionId;
                break;
            case "variants":
                input = SwapInput([("Island", "Snow-Covered Island")]);
                break;
            case "keep":
                WritePackageFixtureState(run, run.State with
                {
                    RunSpec = run.State.RunSpec with { Constraints = run.State.RunSpec.Constraints with { LockedCards = [Card(Land)] } },
                });
                break;
            case "bracket":
                WritePackageFixtureState(run, run.State with
                {
                    RunSpec = run.State.RunSpec with { ToolSettings = run.State.RunSpec.ToolSettings with { Bracket = 5 } },
                });
                break;
            case "readings":
                run.WriteFile(SwapReadingsFile, "[]");
                break;
            case "simulator":
                run.SwapSimulatorVersion = "fixture-next";
                break;
        }

        requests.Clear();
        var second = SwapEvidence(await ObserveSwapAsync(run, input, revision, seed: change == "seed" ? 27 : null));
        AssertSwapFresh(second);
        Assert.NotEmpty(requests);
        if (change == "seed")
        {
            Assert.Equal(1, first.GetProperty("result").GetProperty("seed").GetInt32());
            Assert.Equal(27, second.GetProperty("result").GetProperty("seed").GetInt32());
        }
    }

    /// <summary>A file restored before completion cannot cache data produced from its temporary contents.</summary>
    [Fact]
    public async Task SwapTest_ReadingsChangeDuringRun_NotReused()
    {
        var requests = new ConcurrentQueue<Uri>();
        Fixture? current = null;
        using var run = SwapFixture(requests, beforeResponse: _ => current?.WriteFile(SwapReadingsFile, "[ ]"),
            smallSimulation: true);
        await run.InitAsync();
        current = run;
        run.WriteFile(SwapReadingsFile, "[]");
        run.AfterObservationTool = _ => run.WriteFile(SwapReadingsFile, "[]");
        string input = SwapInput([(SwapCut, SwapIncoming)]);

        _ = SwapEvidence(await ObserveSwapAsync(run, input));
        current = null;
        requests.Clear();

        AssertSwapFresh(SwapEvidence(await ObserveSwapAsync(run, input)));
        Assert.NotEmpty(requests);
    }

    /// <summary>Only the immediate error names the unresolved card, and the failure still charges.</summary>
    [Fact]
    public async Task SwapTest_UnknownCard_ChargedAndNamed()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests, misses: new HashSet<string> { "Xyzzy" }, smallSimulation: true);
        await run.InitAsync();
        const string message = "Could not resolve incoming card 'Xyzzy'.";
        string input = SwapInput([(SwapCut, "Xyzzy")]);

        AssertSwapError(await ObserveSwapAsync(run, input), AgentErrorCode.ObservationFailed, message);
        Assert.Equal(1, run.State.GetChargedCost().Observations);
        var status = AssertOk(await run.InvokeAsync("", "status", run.RunId), "status");
        Assert.DoesNotContain(message, status.GetRawText());
        Assert.DoesNotContain("Xyzzy", status.GetRawText());
        Assert.Single(run.State.ObservationHealth, entry => entry.Tool == "swap-test");
        Assert.DoesNotContain("Xyzzy", JsonSerializer.Serialize(run.State.ObservationHealth, AgentCommandJson.Stored));
        var success = await ObserveSwapAsync(run, SwapInput([(SwapCut, SwapIncoming)]));
        Assert.Equal(JsonValueKind.Object, SwapEvidence(success).GetProperty("result").ValueKind);
        Assert.DoesNotContain(message, success.Json.GetRawText());
        Assert.DoesNotContain("Xyzzy", success.Json.GetRawText());
    }

    /// <summary>Unknown names are tried in variant order without exhausting the budget.</summary>
    [Fact]
    public async Task SwapTest_TwentyUnknownNames_NamesTheFirst()
    {
        var requests = new ConcurrentQueue<Uri>();
        string[] missing = Enumerable.Range(1, 20).Select(i => $"Xyzzy {i}").ToArray();
        using var run = SwapFixture(requests, misses: missing.ToHashSet());
        await run.InitAsync();

        AssertSwapError(await ObserveSwapAsync(run, SwapInput(missing.Select(name => new[] { (SwapCut, name) }).ToArray())),
            AgentErrorCode.ObservationFailed, "Could not resolve incoming card 'Xyzzy 1'.");
        Assert.Single(requests, uri => uri.AbsolutePath == "/cards/search");
    }

    /// <summary>Color identity failures identify the incoming card after charging.</summary>
    [Fact]
    public async Task SwapTest_OffColorCard_ChargedAndNamed()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests);
        await run.InitAsync();

        var response = await ObserveSwapAsync(run, SwapInput([(SwapCut, "Forest")]));
        AssertError(response, "observe", nameof(AgentErrorCode.ObservationFailed), AgentCommandExitCodes.Rejected);
        Assert.Contains("is outside the commanders' color identity.", Text(response.Json.GetProperty("error"), "message"));
        Assert.Equal(1, run.State.GetChargedCost().Observations);
    }

    /// <summary>Tune and Analyze differ on legality for both card resolution paths.</summary>
    [Theory]
    [InlineData(false, false, "'Seabreeze Harbor' is not legal in Commander.")]
    [InlineData(true, false, "'Seabreeze Harbor' is not legal in Commander.")]
    [InlineData(false, true, "Commander legality for 'Seabreeze Harbor' is unknown.")]
    [InlineData(true, true, "Commander legality for 'Seabreeze Harbor' is unknown.")]
    public async Task SwapTest_BannedOrUnknownCard_TuneRefusesAnalyzeAnswers(bool fallback, bool unknown, string message)
    {
        var requests = new ConcurrentQueue<Uri>();
        var incoming = new HashSet<string> { SwapIncoming };
        var misses = fallback ? incoming : null;
        var banned = unknown ? null : incoming;
        var missingCommanderLegality = unknown ? incoming : null;
        using var tune = SwapFixture(requests, misses: misses, banned: banned, missingCommanderLegality: missingCommanderLegality);
        using var analyze = SwapFixture(requests, ConfigureSwapAnalyze,
            misses: misses, banned: banned, missingCommanderLegality: missingCommanderLegality);
        await tune.InitAsync();
        await analyze.InitAsync();
        string input = SwapInput([(SwapCut, SwapIncoming)]);

        AssertSwapError(await ObserveSwapAsync(tune, input), AgentErrorCode.ObservationFailed, message);
        Assert.Equal(1, tune.State.GetChargedCost().Observations);
        Assert.Equal(fallback, requests.Any(uri => uri.AbsolutePath == "/cards/search"));
        Assert.Single(SwapEvidence(await ObserveSwapAsync(analyze, input)).GetProperty("result")
            .GetProperty("variants").EnumerateArray());
    }

    /// <summary>Tune reports a later known-illegal card ahead of an earlier card with unknown legality.</summary>
    [Fact]
    public async Task SwapTest_BannedCardTakesPrecedenceOverUnknownCard()
    {
        using var tune = SwapFixture(new ConcurrentQueue<Uri>(),
            banned: new HashSet<string> { "Snow-Covered Island" },
            missingCommanderLegality: new HashSet<string> { SwapIncoming });
        await tune.InitAsync();

        string input = SwapInput([(SwapCut, SwapIncoming), ("Island", "Snow-Covered Island")]);

        AssertSwapError(await ObserveSwapAsync(tune, input), AgentErrorCode.ObservationFailed,
            "'Snow-Covered Island' is not legal in Commander.");
        Assert.Equal(1, tune.State.GetChargedCost().Observations);
    }

    /// <summary>Fallback searches, combo pages and executor exceptions share the charged cap failure.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task SwapTest_OverRequestLimit_SaysSo(bool fallback, bool throws)
    {
        var requests = new ConcurrentQueue<Uri>();
        var incoming = SwapAlternatives().Take(9).ToArray();
        using var run = SwapFixture(requests, misses: fallback ? incoming.ToHashSet() : null,
            comboPages: fallback ? 1 : 9, smallSimulation: true);
        run.AfterObservationTool = budget =>
        {
            if (throws && budget.Exceeded)
            {
                throw new InvalidOperationException("Fixture transport exceeded the cap.");
            }
        };
        await run.InitAsync();
        string input = SwapInput(incoming.Select(name => new[] { (SwapCut, name) }).ToArray());

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            requests.Clear();
            AssertSwapError(await ObserveSwapAsync(run, input), AgentErrorCode.NestedRequestCap,
                "This test needed more than 8 online requests. Use exact card names, or test fewer new cards.");
            Assert.Equal(attempt, run.State.GetChargedCost().Observations);
            Assert.Empty(run.State.ObservationCache);
            Assert.Equal(8, requests.Count);
            if (fallback)
                Assert.Contains(requests, uri => uri.AbsolutePath == "/cards/search");
            else
                Assert.Contains(requests, uri => uri.Query.Contains("offset=", StringComparison.Ordinal));
        }
    }

    /// <summary>Unreadable bytes prevent reuse even if the input file stays the same.</summary>
    [Fact]
    public async Task SwapTest_UnreadableReadingsFile_NotReused()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests, smallSimulation: true);
        await run.InitAsync();
        File.WriteAllBytes(Path.Combine(run.Root, SwapReadingsFile), [0xff]);
        string input = SwapInput([(SwapCut, SwapIncoming)]);
        _ = SwapEvidence(await ObserveSwapAsync(run, input));
        requests.Clear();

        AssertSwapFresh(SwapEvidence(await ObserveSwapAsync(run, input)));
        Assert.NotEmpty(requests);
    }

    /// <summary>The full supported input fits when batch resolution succeeds.</summary>
    [Fact]
    public async Task SwapTest_TwentyVariants_WithinCap()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests);
        await run.InitAsync();
        var variants = SwapAlternatives().Take(20).Select(name => new[] { (SwapCut, name) }).ToArray();

        var result = SwapEvidence(await ObserveSwapAsync(run, SwapInput(variants))).GetProperty("result");
        var observed = result.GetProperty("variants").EnumerateArray().ToArray();
        Assert.InRange(requests.Count, 1, AgentCostTable.MaxDeckToolNestedRequests);
        Assert.Equal(20, observed.Length);
        Assert.True(observed.Count(variant => Text(variant, "verdictLabel") == "Not confirmed") >= 15);
    }

    /// <summary>Names and free text in evidence carry the untrusted wrapper.</summary>
    [Fact]
    public async Task SwapTest_ProviderText_IsUntrusted()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests, includeCombo: true);
        await run.InitAsync();

        var result = SwapEvidence(await ObserveSwapAsync(run, SwapInput([(SwapCut, SwapIncoming)]))).GetProperty("result");
        var variant = Assert.Single(result.GetProperty("variants").EnumerateArray());
        var swap = Assert.Single(variant.GetProperty("swaps").EnumerateArray());
        Assert.Equal(SwapCut, Text(swap.GetProperty("out"), "text"));
        Assert.Equal(SwapIncoming, Text(swap.GetProperty("in"), "text"));
        Assert.All(new[] { swap.GetProperty("out"), swap.GetProperty("in") }, AssertSwapUntrusted);
        Assert.NotEmpty(result.GetProperty("warnings").EnumerateArray());
        AssertSwapTextFields(result);
    }

    /// <summary>Tools that have no safe-input opt-in keep the existing generic error.</summary>
    [Fact]
    public async Task Goldfish_InputError_StaysGeneric()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = SwapFixture(requests, spec => spec with
        {
            Constraints = spec.Constraints with
            {
                RequiredPackages = [new AgentRequiredPackage
                {
                    Id = "island",
                    Cards = [spec.InitialDeck.Single(card => card.CardId == Land)],
                }],
            },
            ToolSettings = new AgentToolSettings { Parameters = AgentGoldfishTests.GoldfishParameters(), Seed = 7 },
        });
        run.ReturnObservationInputError = true;
        await run.InitAsync();

        AssertSwapError(await ObserveSwapAsync(run, null, tool: "goldfish"), AgentErrorCode.ObservationFailed,
            "Observation tool failed.");
    }

    private static AgentCommandRunSpec ConfigureSwapAnalyze(AgentCommandRunSpec spec) => spec with
    {
        Mode = AgentMode.Analyze,
        ToolSettings = spec.ToolSettings with
        {
            Parameters = new Dictionary<string, string>(spec.ToolSettings.Parameters)
            {
                [AgentRunSpecDraftService.AnalyzeMaxLineageDepth] = AgentRunSpecDraftService.DefaultLineageDepth,
            },
        },
    };

    private static Fixture SwapFixture(ConcurrentQueue<Uri> requests,
        Func<AgentCommandRunSpec, AgentCommandRunSpec>? configure = null,
        IReadOnlySet<string>? misses = null, IReadOnlySet<string>? banned = null, Action<Uri>? beforeResponse = null,
        int comboPages = 1, bool includeCombo = false, int observations = 10,
        IReadOnlySet<string>? missingCommanderLegality = null, bool smallSimulation = false)
    {
        var cards = FullDeckCards().ToDictionary();
        cards.Add(Land, new AgentCommandRunSpec.CardIdentity { Name = "Island" });
        cards.Add(Guid.Parse("5cc676cb-9928-4701-89f9-f587709a776a"), new AgentCommandRunSpec.CardIdentity { Name = "Forest" });
        cards.Add(Guid.Parse("2efb2e30-3b6a-4089-af4c-1ffc59a18b3a"), new AgentCommandRunSpec.CardIdentity { Name = "Snow-Covered Island" });
        var deck = cards.Where(card => card.Value.Name is SwapCut or "Moonlit Cove" or "Moonlit Lookout" or "Moonlit Navigator")
            .Select(card => Card(card.Key)).Append(Card(Land, 95)).Prepend(Card(Commander, zone: AgentZone.CommandZone)).ToArray();
        return new Fixture(complete: true, requests: requests, fullDeck: cards, includeCardTypes: true,
            observations: observations, configureSpec: spec => configure?.Invoke(spec with { InitialDeck = deck })
                ?? spec with { InitialDeck = deck },
            candidateTransport: () => new DeckToolTransport(requests, cards,
                collectionMisses: misses, banned: banned, beforeResponse: beforeResponse, comboPages: comboPages,
                includeSwapCombo: includeCombo, missingCommanderLegality: missingCommanderLegality))
        {
            UseSmallSwapRunner = smallSimulation,
        };
    }

    private static IEnumerable<string> SwapAlternatives() =>
        FullDeckCards().Values.Select(card => card.Name).Where(name => !name.StartsWith("Moonlit", StringComparison.Ordinal)
            && name != "Aven Sky Marshal");

    private static string SwapInput(params (string Out, string In)[][] variants) =>
        JsonSerializer.Serialize(new
        {
            variants = variants.Select(variant => new { swaps = variant.Select(swap => new { @out = swap.Out, @in = swap.In }) }),
        });

    private static Task<CommandResult> ObserveSwapAsync(Fixture run, string? input, Guid? revision = null,
        string tool = "swap-test", int? seed = null)
    {
        string revisionId = (revision ?? run.InitialId).ToString("D");
        if (input is null)
            return run.InvokeAsync("", "observe", run.RunId, revisionId, tool);

        run.EnvironmentOverrides["DECKFLOW_AGENT_INPUT_DIR"] = run.Root;
        run.WriteFile(SwapInputFile, input);
        return seed is { } value
            ? run.InvokeAsync("", "observe", run.RunId, revisionId, tool, "--input", SwapInputFile, "--seed",
                value.ToString(CultureInfo.InvariantCulture))
            : run.InvokeAsync("", "observe", run.RunId, revisionId, tool, "--input", SwapInputFile);
    }

    private static void AssertSwapError(CommandResult response, AgentErrorCode error, string message)
    {
        AssertError(response, "observe", error.ToString(), AgentCommandExitCodes.Rejected);
        Assert.Equal(message, Text(response.Json.GetProperty("error"), "message"));
    }

    private static JsonElement SwapEvidence(CommandResult response) => AssertOk(response, "observe").GetProperty("data");

    private static void AssertSwapFresh(JsonElement evidence) =>
        Assert.True(!evidence.TryGetProperty("reusedEvidenceId", out var reused) || reused.ValueKind == JsonValueKind.Null);

    private static void AssertSwapUntrusted(JsonElement text) => Assert.Equal("untrusted", Text(text, "label"));

    private static void AssertSwapTextFields(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray())
                AssertSwapTextFields(item);
        }
        else if (node.ValueKind == JsonValueKind.Object)
        {
            foreach (var field in node.EnumerateObject())
            {
                if (field.Name is "name" or "reason" or "out" or "in" or "approximationReason"
                    && field.Value.ValueKind != JsonValueKind.Null)
                    AssertSwapUntrusted(field.Value);
                else if (field.Name is "reasons" or "notes" or "warnings" or "givesUp" or "fitsYourPlan" or "cardNames")
                    Assert.All(field.Value.EnumerateArray(), AssertSwapUntrusted);
                else
                    AssertSwapTextFields(field.Value);
            }
        }
    }

    private static async Task<JsonElement> RunStandaloneSwapAsync(Fixture run, ConcurrentQueue<Uri> requests, string keep)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        using var stdin = new StringReader("");
        var budget = new AgentObservationRequestBudget(() => new DeckToolTransport(requests, run.Spec.CanonicalCards,
            includeSwapCombo: true), AgentCostTable.MaxDeckToolNestedRequests);
        var decks = new Dictionary<string, DeckEntry[]>
        {
            ["https://example.com/deck"] = AgentCommandSession.ReadCatalog(run.Store, run.State)
                .EntriesFor(Require(run.Store.ReadRevision(run.RunId, run.InitialId))).ToArray(),
        };
        var root = new RootCommand
        {
            AgentToolCommands.Build(options => AgentToolHost.Build(options, budget, run.State.RunSpec.ToolSettings.FeatureFlags,
                needsLocalKnowledge: false, configureServices: services =>
                {
                    AgentObservationSession.ConfigureDeckToolServices(services, decks, _ => { });
                    services.UseIsolatedSpellbookPipeline();
                }), (_, _) => Task.CompletedTask, name => name == "MTG_DATA_DIR" ? run.Root : null, stdout, stderr, stdin),
        };
        var code = await root.InvokeAsync(["tool", "swap-test", "--knowledge-source", "local", "--deck", "https://example.com/deck",
            "--swap", $"{SwapCut} > {SwapIncoming}", "--swap", "Island > Snow-Covered Island; Island > Snow-Covered Island",
            "--keep", keep, "--bracket", "4", "--seed", "1"]);
        Assert.True(code == AgentToolExitCodes.Ok, stdout.ToString() + stderr.ToString());
        using var document = JsonDocument.Parse(stdout.ToString());
        return document.RootElement.GetProperty("data").Clone();
    }

    internal static void AssertSwapProjection(JsonElement cli, JsonElement observed,
        IReadOnlyDictionary<string, int> variantNumbers, string? fieldName = null)
    {
        if (cli.ValueKind == JsonValueKind.Array)
        {
            Assert.Equal(cli.GetArrayLength(), observed.GetArrayLength());
            foreach (var (expected, actual) in cli.EnumerateArray().Zip(observed.EnumerateArray()))
                AssertSwapProjection(expected, actual, variantNumbers, fieldName);
        }
        else if (cli.ValueKind == JsonValueKind.Object)
        {
            foreach (var field in cli.EnumerateObject())
            {
                if (field.Name == "id" || field.Name == "variant")
                {
                    Assert.Equal(variantNumbers[field.Value.GetString()!], observed.GetProperty("number").GetInt32());
                    continue;
                }

                AssertSwapProjection(field.Value, observed.GetProperty(field.Name), variantNumbers, field.Name);
            }
        }
        else if (cli.ValueKind == JsonValueKind.String
            && fieldName is not ("verdictLabel" or "verdict" or "status" or "readingStatus" or "results" or "jobs" or "hits"))
        {
            Assert.Equal(JsonValueKind.Object, observed.ValueKind);
            AssertSwapUntrusted(observed);
            Assert.Equal(AgentUntrustedText.FromProvider(cli.GetString()!).Text, Text(observed, "text"));
        }
        else
        {
            Assert.True(JsonElement.DeepEquals(cli, observed), $"{cli.GetRawText()} differs from {observed.GetRawText()}.");
        }
    }
}
