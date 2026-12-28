using System.Text;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Commands;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Web.Services.Goldfish;
using DeckFlow.Core.Integration.Scryfall;
using Xunit;
using Fixture = DeckFlow.Core.Tests.AgentTools.GoldfishToolTests.Fixture;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class SwapTestPipelineTests
{
    private static readonly ScryfallCard Candidate = new(
        "Candidate Rock", "{1}", "Artifact", "{T}: Add {C}.", null, null, [], [], null, null, null,
        ProducedMana: ["C"], Legalities: new Dictionary<string, string> { ["commander"] = "legal" });

    private static readonly SwapRequest Request = new("deck", null, [[new("Combo Piece", "Candidate Rock")]], []);

    [Fact]
    public async Task RunAsync_NoReadings_SkipsReadingFile()
    {
        using var fixture = new Fixture { Candidate = Candidate, IncludeComboPiece = true };
        await using var host = fixture.BuildHost(Options(fixture));
        var withoutFile = await SwapTestPipeline.RunAsync(Request, 3, 1, new(), useSavedReadings: false, host, null, default);
        await File.WriteAllTextAsync(fixture.SavedPath, "invalid readings JSON");

        var withFile = await SwapTestPipeline.RunAsync(Request, 3, 1, new(), useSavedReadings: false, host, null, default);

        Assert.DoesNotContain(withFile.Warnings, warning => warning.Contains("readings", StringComparison.OrdinalIgnoreCase));
        Assert.Null(withFile.ReadingsHash);
        Assert.Equal(JsonSerializer.Serialize(withoutFile.Data), JsonSerializer.Serialize(withFile.Data));
    }

    [Fact]
    public async Task RunAsync_CheckThrows_NoGamesRun()
    {
        var runner = new RecordingRunner();
        using var fixture = new Fixture { Candidate = Candidate, IncludeComboPiece = true, SwapRunner = runner };
        await using var host = fixture.BuildHost(Options(fixture));
        var expected = new AgentToolInputException("Rejected prepared swap.");

        var exception = await Assert.ThrowsAsync<AgentToolInputException>(() =>
            SwapTestPipeline.RunAsync(Request, 3, 1, new(), useSavedReadings: true, host, _ => throw expected, default));

        Assert.Same(expected, exception);
        Assert.Equal(0, runner.CallCount);
    }

    [Fact]
    public async Task RunAsync_ReadingsHash_MatchesReadHash()
    {
        using var fixture = new Fixture { Candidate = Candidate, IncludeComboPiece = true };
        await using var host = fixture.BuildHost(Options(fixture));

        string? missing = await RunAndCompareHashesAsync();
        await File.WriteAllTextAsync(fixture.SavedPath, "[]");
        string? valid = await RunAndCompareHashesAsync();
        await File.WriteAllTextAsync(fixture.SavedPath, "malformed JSON");
        string? malformed = await RunAndCompareHashesAsync();
        await File.WriteAllBytesAsync(fixture.SavedPath, [0xff]);

        Assert.NotNull(missing);
        Assert.NotNull(valid);
        Assert.NotNull(malformed);
        Assert.NotEqual(missing, valid);
        Assert.NotEqual(missing, malformed);
        Assert.Null(await RunAndCompareHashesAsync());

        async Task<string?> RunAndCompareHashesAsync()
        {
            var result = await SwapTestPipeline.RunAsync(Request, 3, 1, new(), useSavedReadings: true, host, null, default);
            Assert.Equal(await GoldfishReadingFiles.ReadHashAsync(fixture.DataDirectory, default), result.ReadingsHash);
            return result.ReadingsHash;
        }
    }

    [Fact]
    public async Task ReadHashAsync_MissingDirectoryMatchesMissingFile()
    {
        using var fixture = new Fixture();
        string? missingFile = await GoldfishReadingFiles.ReadHashAsync(fixture.DataDirectory, default);
        string? missingDirectory = await GoldfishReadingFiles.ReadHashAsync(
            Path.Combine(fixture.DataDirectory, "missing"), default);

        Assert.NotNull(missingFile);
        Assert.Equal(missingFile, missingDirectory);
    }

    [Fact]
    public async Task RunAsync_Utf16ReadingsFile_IsApplied()
    {
        const string line = "Mark the first signal.";
        using var fixture = new Fixture { Candidate = Candidate, IncludeComboPiece = true, ComboOracleText = line };
        await SaveApproximateReadingAsync(fixture, line);
        string savedReadings = await File.ReadAllTextAsync(fixture.SavedPath);
        await File.WriteAllTextAsync(fixture.SavedPath, savedReadings, Encoding.Unicode);

        await using var host = fixture.BuildHost(Options(fixture));
        var result = await SwapTestPipeline.RunAsync(Request, 3, 1, new(), useSavedReadings: true, host, null, default);

        Assert.Equal(1, result.Data.TrustCheck.Coverage.ApproximateCopies);
        Assert.DoesNotContain(result.Warnings, warning => warning.Contains("Saved AI card readings were ignored", StringComparison.Ordinal));
        Assert.NotNull(result.ReadingsHash);
        Assert.Equal(await GoldfishReadingFiles.ReadHashAsync(fixture.DataDirectory, default), result.ReadingsHash);
    }

    [Fact]
    public async Task RunAsync_CheckReceivesRequestedSwapBeforeReadingsAreApplied()
    {
        const string line = "Mark the first signal.";
        using var fixture = new Fixture { Candidate = Candidate, IncludeComboPiece = true, ComboOracleText = line };
        await SaveApproximateReadingAsync(fixture, line);
        await using var host = fixture.BuildHost(Options(fixture));

        PreparedSwapTest? captured = null;
        var result = await SwapTestPipeline.RunAsync(Request, 3, 1, new(), useSavedReadings: true, host,
            prepared => captured = prepared, default);

        var prepared = Assert.IsType<PreparedSwapTest>(captured);
        Assert.Equal(new CardSwap("Combo Piece", "Candidate Rock"), Assert.Single(Assert.Single(prepared.Variants).Swaps));
        var comboPiece = Assert.Single(prepared.Current.Deck.Library, card => card.Name == "Combo Piece");
        Assert.DoesNotContain(comboPiece.Lines, oracleLine => oracleLine.Status == GoldfishLineStatus.Approximate);
        Assert.Equal(1, result.Data.TrustCheck.Coverage.ApproximateCopies);
    }

    [Fact]
    public async Task RunAsync_PreparationWarningsPrecedeReadingApplicationWarnings()
    {
        const string line = "Mark the first signal.";
        const string unmatchedLine = "Mark the second signal.";
        using var fixture = new Fixture
        {
            Candidate = Candidate,
            IncludeComboPiece = true,
            ComboOracleText = line,
            IncludeUnknown = true,
        };
        await SaveApproximateReadingAsync(fixture, line);
        string savedReadings = await File.ReadAllTextAsync(fixture.SavedPath);
        // Keep the current oracle hash so selection passes the reading to the applicator.
        await File.WriteAllTextAsync(fixture.SavedPath, savedReadings.Replace(line, unmatchedLine, StringComparison.Ordinal));
        await using var host = fixture.BuildHost(Options(fixture));

        var result = await SwapTestPipeline.RunAsync(Request, 3, 1, new(), useSavedReadings: true, host, null, default);

        Assert.Equal<string>([
            "Could not resolve 'Unknown Card'. It counts as a blank draw.",
            $"Combo Piece: expected one partly read or unread line matching \"{unmatchedLine}\". Found 0.",
        ], result.Warnings);
    }

    private static async Task SaveApproximateReadingAsync(Fixture fixture, string line)
    {
        string importPath = Path.Combine(fixture.DataDirectory, "import.json");
        await File.WriteAllTextAsync(importPath, $"[{GoldfishToolTests.ApproximateReading(line)}]");
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --ai-cards \"{importPath}\""));
    }

    private static AgentToolHostOptions Options(Fixture fixture) =>
        new(AgentKnowledgeSource.Local, fixture.DataDirectory, AgentToolInvocation.DefaultContentRoot, null);

    private sealed class RecordingRunner : ISwapTestRunner
    {
        public int CallCount { get; private set; }

        public SwapTestReport Run(PreparedSwapTest prepared, int bracket, int seed,
            IReadOnlyDictionary<string, (InteractionJob Jobs, InteractionTarget Hits)>? ownerCorrections = null,
            IReadOnlyDictionary<string, IReadOnlyList<string>>? tutorTargets = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            throw new InvalidOperationException("The rejected swap must not run.");
        }
    }
}
