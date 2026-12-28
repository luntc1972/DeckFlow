using System.Collections.Concurrent;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Goldfish.Swaps;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    [Fact]
    public async Task Observe_SwapTestAgainstSavedRevision_StoresStandaloneEvidenceWithoutReuse()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = new Fixture(complete: true, requests: requests, fullDeck: FullDeckCards());
        await run.InitAsync();
        await WriteSwapInputAsync(run);
        var revision = Require(run.Store.ReadRevision(run.RunId, run.InitialId));
        var priorBlobs = run.State.BlobHashes.ToHashSet();
        Assert.Null(run.State.ObservationSource);
        requests.Clear();

        var firstResponse = await run.InvokeAsync("", "observe", run.RunId, run.InitialId.ToString("D"),
            "swap-test", "--input", "swaps.json", "--seed", "27");
        var first = AssertOk(firstResponse, "observe").GetProperty("data");
        var result = first.GetProperty("result");

        Assert.Equal(run.InitialId, first.GetProperty("deckRevisionId").GetGuid());
        Assert.Equal(revision.DeckHash, Text(first, "deckHash"));
        Assert.Equal(SwapTester.SimulatorVersion, Text(result, "simulatorVersion"));
        Assert.True(result.GetProperty("bracketDefaulted").GetBoolean());
        var comparison = result.GetProperty("comparison");
        Assert.Equal(27, comparison.GetProperty("seed").GetInt32());
        Assert.Equal(4, comparison.GetProperty("bracket").GetInt32());
        var variant = Assert.Single(comparison.GetProperty("variants").EnumerateArray());
        Assert.False(string.IsNullOrWhiteSpace(Text(variant, "verdictLabel")));
        Assert.NotEmpty(variant.GetProperty("reasons").EnumerateArray());
        var headline = variant.GetProperty("measurement").GetProperty("pairedHeadline");
        Assert.True(headline.GetProperty("games").GetInt32() > 0);
        Assert.True(headline.GetProperty("accessedEither").GetInt32() > 0);
        Assert.True(headline.TryGetProperty("lowerPercentagePoints", out _));
        Assert.Contains(requests, uri => DeckToolTransport.Provider(uri.Host) == AgentProvider.Scryfall);
        Assert.Contains(requests, uri => DeckToolTransport.Provider(uri.Host) == AgentProvider.Spellbook);
        Assert.InRange(requests.Count, 2, AgentCostTable.MaxDeckToolNestedRequests);

        var blobHash = Assert.Single(run.State.BlobHashes, hash => !priorBlobs.Contains(hash));
        var stored = run.Store.ReadBlob(run.RunId, blobHash);
        Assert.Null(stored.Error);
        Assert.True(JsonElement.DeepEquals(
            comparison, stored.Value.GetProperty("result").GetProperty("comparison")));

        var secondResponse = await run.InvokeAsync("", "observe", run.RunId, "swap-test", "--revision",
            run.InitialId.ToString("D"), "--input", "swaps.json", "--seed", "27");
        var second = AssertOk(secondResponse, "observe").GetProperty("data");
        Assert.NotEqual(first.GetProperty("evidenceId").GetGuid(), second.GetProperty("evidenceId").GetGuid());
        Assert.Equal(first.GetProperty("parameterHash").GetString(), second.GetProperty("parameterHash").GetString());
        Assert.True(JsonElement.DeepEquals(
            comparison, second.GetProperty("result").GetProperty("comparison")));
        Assert.Equal(2, run.State.GetChargedCost().Observations);
        Assert.Empty(run.State.ObservationCache);
        Assert.Equal(run.InitialId, run.State.CurrentRevisionId);
        Assert.Null(run.State.ObservationSource);
    }

    [Theory]
    [InlineData("swap-test", false, "Use --input with swap-test.")]
    [InlineData("manabase", true, "--input is supported only for swap-test.")]
    public async Task Observe_InputOptionOnWrongToolOrMissingForSwap_RejectsBeforeCharging(
        string tool, bool hasInput, string expected)
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = new Fixture(complete: true, requests: requests, fullDeck: FullDeckCards());
        await run.InitAsync();
        requests.Clear();

        string[] args = ["observe", run.RunId, run.InitialId.ToString("D"), tool];
        if (hasInput)
        {
            args = [.. args, "--input", "swaps.json"];
        }

        var response = await run.InvokeAsync("", args);

        AssertError(response, "observe", nameof(AgentErrorCode.InvalidRunInput), AgentCommandExitCodes.Rejected);
        Assert.Equal(expected, Text(response.Json.GetProperty("error"), "message"));
        Assert.Empty(run.State.Reservations);
        Assert.Empty(requests);
    }

    [Fact]
    public async Task Observe_SwapTestWithoutCardNamePermission_RejectsBeforeProviderUse()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = new Fixture(complete: true, requests: requests, fullDeck: FullDeckCards(), providers: []);
        await run.InitAsync();
        await WriteSwapInputAsync(run);
        requests.Clear();

        var response = await run.InvokeAsync("", "observe", run.RunId, run.InitialId.ToString("D"),
            "swap-test", "--input", "swaps.json");

        AssertError(response, "observe", nameof(AgentErrorCode.UnsupportedProvider), AgentCommandExitCodes.Rejected);
        Assert.Contains("Scryfall and Commander Spellbook", Text(response.Json.GetProperty("error"), "message"));
        Assert.Empty(run.State.Reservations);
        Assert.Empty(requests);
    }

    [Fact]
    public async Task Observe_SwapTestWithNullInput_RejectsBeforeCharging()
    {
        var requests = new ConcurrentQueue<Uri>();
        using var run = new Fixture(complete: true, requests: requests, fullDeck: FullDeckCards());
        await run.InitAsync();
        run.EnvironmentOverrides["DECKFLOW_AGENT_INPUT_DIR"] = run.Root;
        await File.WriteAllTextAsync(Path.Combine(run.Root, "swaps.json"), "null");
        requests.Clear();

        var response = await run.InvokeAsync("", "observe", run.RunId, run.InitialId.ToString("D"),
            "swap-test", "--input", "swaps.json");

        AssertError(response, "observe", "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.Empty(run.State.Reservations);
        Assert.Empty(requests);
    }

    private static async Task WriteSwapInputAsync(Fixture run)
    {
        run.EnvironmentOverrides["DECKFLOW_AGENT_INPUT_DIR"] = run.Root;
        await File.WriteAllTextAsync(Path.Combine(run.Root, "swaps.json"),
            """{"variants":[{"swaps":[{"out":"Moonlit Harbor","in":"Seabreeze Harbor"}]}]}""");
    }
}
