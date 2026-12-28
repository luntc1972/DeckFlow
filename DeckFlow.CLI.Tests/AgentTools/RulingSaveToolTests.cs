using System.Net.Http;
using System.Text.Json;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.CLI.Tests.AgentTools.Rulings;
using DeckFlow.Core.Integration;
using Xunit;
using static DeckFlow.Core.Tests.AgentTools.RulingToolTestFixture;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class RulingSaveToolTests : IDisposable
{
    private const string NoDeckWarning = "No deck name was given, so this ruling will not affect any deck until it is made live.";
    private const string ScryfallWarning = "Scryfall could not be reached, so the card name was not checked.";
    private const string LiveDiffersWarning = "Once live, Cut Lab can add this role back in decks where its whole-deck checks apply, so the live result can differ from what this deck shows now.";
    private readonly RulingToolTestFixture _fixture = new();

    /// <summary>Checks deck-only storage and the first-ruling flag across two saves.</summary>
    [Fact]
    public async Task Save_DeckScope_StoresOnlyInDeckAndReportsFirstRuling()
    {
        var resolver = new RulingSaveNameResolver(name => name);
        var first = await _fixture.InvokeAsync<ICanonicalCardNameResolver>("ruling-save --card \"Sol Ring\" --scope deck --deck-name X --add payoffs --add enablers --add payoffs --remove ramp --reason \" Test \"", resolver);
        var data = AssertSuccess(first);
        Assert.Equal("Sol Ring", data.GetProperty("name").GetString());
        Assert.Equal("deck", data.GetProperty("scope").GetString());
        Assert.Equal("x", data.GetProperty("deckName").GetString());
        Assert.Equal("Test", data.GetProperty("reason").GetString());
        Assert.Equal(_fixture.FolderPath, data.GetProperty("rulingsFolder").GetString());
        Assert.True(data.GetProperty("nameChecked").GetBoolean());
        Assert.True(data.GetProperty("firstRulingForDeck").GetBoolean());
        Assert.True(data.GetProperty("savedToDeck").GetBoolean());
        Assert.False(data.GetProperty("savedToWaitingList").GetBoolean());
        Assert.False(data.TryGetProperty("replacedWaitingEntry", out _));
        Assert.False(data.TryGetProperty("replacedDeckRuling", out _));
        Assert.Empty(data.GetProperty("decksWithEarlierCopy").EnumerateArray());

        var snapshot = ReadSnapshot();
        Assert.Empty(snapshot.Suggestions);
        var ruling = Assert.Single(snapshot.Decks["x"]);
        Assert.Equal("Sol Ring", ruling.Name);
        Assert.Equal(new[] { "payoffs", "enablers" }, ruling.Add);
        Assert.Equal("ramp", Assert.Single(ruling.Remove));
        Assert.False(ruling.FromEveryDeckRuling);

        var second = await _fixture.InvokeAsync<ICanonicalCardNameResolver>("ruling-save --card Island --scope deck --deck-name x --add payoffs --reason Test", resolver);
        Assert.False(AssertSuccess(second).GetProperty("firstRulingForDeck").GetBoolean());
        snapshot = ReadSnapshot();
        Assert.Equal(2, snapshot.Decks["x"].Count);
        Assert.Empty(snapshot.Suggestions);
    }

    /// <summary>Checks that both case and punctuation are taken from the canonical spelling.</summary>
    [Theory]
    [InlineData("sol ring", "Sol Ring")]
    [InlineData("Liliana Deaths Majesty", "Liliana, Death's Majesty")]
    public async Task Save_VariantSpelling_StoresOfficialName(string typedName, string officialName)
    {
        var resolver = new RulingSaveNameResolver(_ => officialName);
        AssertSuccess(await _fixture.InvokeAsync<ICanonicalCardNameResolver>($"ruling-save --card \"{typedName}\" --scope deck --deck-name x --add payoffs --reason Test", resolver));
        Assert.Equal(typedName, Assert.Single(resolver.RequestedNames));
        var ruling = Assert.Single(ReadSnapshot().Decks["x"]);
        Assert.Equal(officialName, ruling.Name);
        Assert.True(ruling.NameChecked);
    }

    /// <summary>Checks that a named deck receives a copy of the waiting ruling.</summary>
    [Fact]
    public async Task Save_AllScopeWithDeck_StoresWaitingAndDeckRulings()
    {
        var resolver = new RulingSaveNameResolver(name => name);
        var data = AssertSuccess(await _fixture.InvokeAsync<ICanonicalCardNameResolver>("ruling-save --card Island --scope all --deck-name x --add payoffs --reason Test", resolver));
        Assert.True(data.GetProperty("savedToWaitingList").GetBoolean());
        Assert.True(data.GetProperty("savedToDeck").GetBoolean());
        var snapshot = ReadSnapshot();
        var waiting = Assert.Single(snapshot.Suggestions);
        Assert.Equal("Island", waiting.Exception.Name);
        Assert.Equal("x", waiting.DeckName);
        var ruling = Assert.Single(snapshot.Decks["x"]);
        Assert.Equal("Island", ruling.Name);
        Assert.True(ruling.FromEveryDeckRuling);
    }

    /// <summary>Checks the waiting entry and fixed warning when no deck is specified.</summary>
    [Fact]
    public async Task Save_AllScopeWithoutDeck_StoresWaitingOnlyAndWarns()
    {
        var resolver = new RulingSaveNameResolver(name => name);
        var result = await _fixture.InvokeAsync<ICanonicalCardNameResolver>("ruling-save --card Island --scope all --add payoffs --reason Test", resolver);
        var data = AssertSuccess(result);
        Assert.True(data.GetProperty("savedToWaitingList").GetBoolean());
        Assert.False(data.GetProperty("savedToDeck").GetBoolean());
        Assert.False(data.GetProperty("firstRulingForDeck").GetBoolean());
        Assert.Equal(NoDeckWarning, Assert.Single(result.Envelope.GetProperty("warnings").EnumerateArray()).GetString());

        var snapshot = ReadSnapshot();
        var waiting = Assert.Single(snapshot.Suggestions);
        Assert.Equal("Island", waiting.Exception.Name);
        Assert.Null(waiting.DeckName);
        Assert.Empty(snapshot.Decks);
    }

    [Theory]
    [InlineData(null, "a, z", "draw")]
    [InlineData("z", "a", "draw")]
    [InlineData("z", "a", "ramp")]
    public async Task Save_ResavedEveryDeckRuling_WarnsAboutEarlierCopies(string? deckName, string expectedNames,
        string updatedRole)
    {
        var resolver = new RulingSaveNameResolver(name => name);
        const string seed = "--card Island --scope all --add ramp --reason Earlier";
        AssertSuccess(await _fixture.InvokeAsync<ICanonicalCardNameResolver>($"ruling-save {seed} --deck-name z", resolver));
        AssertSuccess(await _fixture.InvokeAsync<ICanonicalCardNameResolver>($"ruling-save {seed} --deck-name a", resolver));

        string deckOption = deckName is null ? string.Empty : $" --deck-name {deckName}";
        var result = await _fixture.InvokeAsync<ICanonicalCardNameResolver>($"ruling-save --card Island --scope all --add {updatedRole} --reason Updated{deckOption}", resolver);
        var data = AssertSuccess(result);

        Assert.Equal(expectedNames.Split(", "), data.GetProperty("decksWithEarlierCopy").EnumerateArray()
            .Select(deck => deck.GetString()));
        var warnings = result.Envelope.GetProperty("warnings").EnumerateArray().Select(warning => warning.GetString()).ToArray();
        Assert.Equal($"These decks still hold the earlier version of this ruling: {expectedNames}. Save it again with --deck-name to update a deck.",
            Assert.Single(warnings));
        Assert.DoesNotContain(NoDeckWarning, warnings);
    }

    [Theory]
    [InlineData("all --deck-name a --add ramp --add draw --remove wincons --remove payoffs --reason Earlier", false)]
    [InlineData("deck --deck-name c --add ramp --add draw --remove wincons --remove payoffs --reason Specific", false)]
    [InlineData("all --deck-name a --add draw --add ramp --remove payoffs --remove wincons --reason Earlier", false)]
    [InlineData("all --add ramp --add draw --remove wincons --remove payoffs --reason Earlier", true)]
    public async Task Save_IdenticalCopiesOrDeckOnly_DoesNotWarnAboutEarlierCopies(string saveOptions, bool expectNoDeckWarning)
    {
        var resolver = new RulingSaveNameResolver(name => name);
        const string seed = "--card Island --scope all --add ramp --add draw --remove wincons --remove payoffs --reason Earlier";
        AssertSuccess(await _fixture.InvokeAsync<ICanonicalCardNameResolver>($"ruling-save {seed} --deck-name a", resolver));
        AssertSuccess(await _fixture.InvokeAsync<ICanonicalCardNameResolver>($"ruling-save {seed} --deck-name b", resolver));

        var result = await _fixture.InvokeAsync<ICanonicalCardNameResolver>($"ruling-save --card Island --scope {saveOptions}", resolver);
        var data = AssertSuccess(result);

        Assert.Empty(data.GetProperty("decksWithEarlierCopy").EnumerateArray());
        var warnings = result.Envelope.GetProperty("warnings").EnumerateArray();
        Assert.Equal(expectNoDeckWarning, warnings.Any(warning => warning.GetString() == NoDeckWarning));
        Assert.DoesNotContain(warnings, warning =>
            warning.GetString()!.StartsWith("These decks still hold the earlier version of this ruling:", StringComparison.Ordinal));
    }

    /// <summary>Checks that an authoritative name miss returns the fixed refusal without writing files.</summary>
    [Fact]
    public async Task Save_UnknownCard_RefusesWithoutWritingFiles()
    {
        var resolver = new RulingSaveNameResolver(_ => null);
        var result = await _fixture.InvokeAsync<ICanonicalCardNameResolver>("ruling-save --card \"Unknown Card\" --scope deck --deck-name x --add payoffs --reason Test", resolver);
        Assert.Equal("No card named 'Unknown Card' was found on Scryfall. Nothing was saved.", AssertInputError(result));
        Assert.Equal("Unknown Card", Assert.Single(resolver.RequestedNames));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_fixture.FolderPath));
    }

    /// <summary>Checks that a failed name check preserves the trimmed typed name.</summary>
    [Fact]
    public async Task Save_ScryfallUnavailable_StoresUncheckedNameAndWarns()
    {
        var resolver = new RulingSaveNameResolver(_ => throw new HttpRequestException());
        var result = await _fixture.InvokeAsync<ICanonicalCardNameResolver>("ruling-save --card \" sol ring \" --scope deck --deck-name x --add payoffs --reason Test", resolver);
        var data = AssertSuccess(result);
        Assert.Equal("sol ring", data.GetProperty("name").GetString());
        Assert.False(data.GetProperty("nameChecked").GetBoolean());
        Assert.Equal(ScryfallWarning, Assert.Single(result.Envelope.GetProperty("warnings").EnumerateArray()).GetString());
        var ruling = Assert.Single(ReadSnapshot().Decks["x"]);
        Assert.Equal("sol ring", ruling.Name);
        Assert.False(ruling.NameChecked);
    }

    /// <summary>Checks that a successful retry replaces the unchecked ruling for the same card.</summary>
    [Fact]
    public async Task Save_PreviouslyUnchecked_ReplacesRulingWithOfficialName()
    {
        const string arguments = "--card \"sol ring\" --scope all --deck-name x --add payoffs --reason Test";
        var unavailable = new RulingSaveNameResolver(_ => throw new HttpRequestException());
        AssertSuccess(await _fixture.InvokeAsync<ICanonicalCardNameResolver>($"ruling-save {arguments}", unavailable));
        var available = new RulingSaveNameResolver(_ => "Sol Ring");
        var data = AssertSuccess(await _fixture.InvokeAsync<ICanonicalCardNameResolver>($"ruling-save {arguments}", available));

        var snapshot = ReadSnapshot();
        var waiting = Assert.Single(snapshot.Suggestions);
        var ruling = Assert.Single(snapshot.Decks["x"]);
        Assert.Equal("Sol Ring", waiting.Exception.Name);
        Assert.True(waiting.NameChecked);
        Assert.Equal("Sol Ring", ruling.Name);
        Assert.True(ruling.NameChecked);
        Assert.True(data.GetProperty("nameChecked").GetBoolean());
        var previousWaiting = data.GetProperty("replacedWaitingEntry");
        Assert.Equal("sol ring", previousWaiting.GetProperty("exception").GetProperty("name").GetString());
        Assert.False(previousWaiting.GetProperty("nameChecked").GetBoolean());
        var previousDeck = data.GetProperty("replacedDeckRuling");
        Assert.Equal("sol ring", previousDeck.GetProperty("name").GetString());
        Assert.False(previousDeck.GetProperty("nameChecked").GetBoolean());
    }

    /// <summary>Checks that the replaced deck-only ruling retains its original provenance in the response.</summary>
    [Fact]
    public async Task Save_AllScopeWithExistingDeckRuling_ReportsReplacedDeckOnlyRuling()
    {
        var resolver = new RulingSaveNameResolver(name => name);
        AssertSuccess(await _fixture.InvokeAsync<ICanonicalCardNameResolver>("ruling-save --card Island --scope deck --deck-name x --add payoffs --reason Original", resolver));
        var data = AssertSuccess(await _fixture.InvokeAsync<ICanonicalCardNameResolver>("ruling-save --card Island --scope all --deck-name x --remove payoffs --reason Replacement", resolver));

        var ruling = Assert.Single(ReadSnapshot().Decks["x"]);
        Assert.True(ruling.FromEveryDeckRuling);
        Assert.Equal("Replacement", ruling.Reason);
        var replaced = data.GetProperty("replacedDeckRuling");
        Assert.Equal("Original", replaced.GetProperty("reason").GetString());
        Assert.False(replaced.GetProperty("fromEveryDeckRuling").GetBoolean());
    }

    /// <summary>Checks that invalid input never reaches the name resolver or creates a store file.</summary>
    [Theory]
    [InlineData("--scope bogus --deck-name x --add payoffs --reason Test", "The scope must be deck or all.")]
    [InlineData("--scope deck --deck-name x --add invalid --reason Test", "The role 'invalid' is not editable.")]
    [InlineData("--scope deck --deck-name x --add payoffs --remove payoffs --reason Test", "The same role cannot appear in both add and remove.")]
    [InlineData("--scope deck --deck-name x --reason Test", "The ruling must add or remove at least one role.")]
    [InlineData("--scope deck --deck-name x --add payoffs --reason \" \"", "The ruling reason must not be empty.")]
    [InlineData("--scope deck --deck-name bad_name --add payoffs --reason Test", "The deck name must match")]
    [InlineData("--scope deck --add payoffs --reason Test", "A deck name is required for a deck ruling.")]
    [InlineData("--scope deck --deck-name x --add payoffs --reason Test", "Specify an existing rulings folder with --rulings-dir or DECKFLOW_RULINGS_DIR.", false)]
    public async Task Save_InvalidInput_RefusesBeforeCheckingName(string arguments, string expectedMessage, bool includeFolder = true)
    {
        var resolver = new RulingSaveNameResolver(name => name);
        var result = await _fixture.InvokeAsync<ICanonicalCardNameResolver>($"ruling-save --card Island {arguments}", resolver, includeFolder);
        Assert.StartsWith(expectedMessage, AssertInputError(result));
        Assert.Empty(resolver.RequestedNames);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_fixture.FolderPath));
    }

    /// <summary>Checks that the live-result warning depends on the scope and affected roles.</summary>
    [Theory]
    [InlineData("all", "--remove wincons", true)]
    [InlineData("all", "--add interaction-mass", true)]
    [InlineData("all", "--remove ramp", true)]
    [InlineData("all", "--remove enablers", true)]
    [InlineData("all", "--add interaction-targeted", true)]
    [InlineData("all", "--remove interaction-targeted", true)]
    [InlineData("all", "--add ramp", false)]
    [InlineData("all", "--add payoffs", false)]
    [InlineData("deck", "--remove wincons", false)]
    [InlineData("all", "--remove recursion", true)]
    [InlineData("all", "--remove protection", true)]
    [InlineData("all", "--remove draw", true)]
    [InlineData("all", "--add draw", false)]
    [InlineData("all", "--add recursion", false)]
    [InlineData("deck", "--remove draw", false)]
    public async Task Save_ScopeAndRoleCombination_WarnsOnlyWhenLiveResultCanDiffer(string scope, string roles, bool expected)
    {
        var resolver = new RulingSaveNameResolver(name => name);
        var result = await _fixture.InvokeAsync<ICanonicalCardNameResolver>($"ruling-save --card Island --scope {scope} --deck-name x {roles} --reason Test", resolver);
        AssertSuccess(result);
        var warnings = result.Envelope.GetProperty("warnings").EnumerateArray();
        Assert.Equal(expected, warnings.Any(warning => warning.GetString() == LiveDiffersWarning));
    }

    /// <summary>Checks that the real host reaches ruling validation without category knowledge.</summary>
    [Fact]
    public async Task Save_RealHostWithoutKnowledge_ReachesInputValidation()
    {
        using var dataFolder = new RulingsTestFolder();
        using var stdout = new StringWriter();
        var exitCode = await InvokeRealHostAsync(stdout, "ruling-save", dataFolder.Path, _fixture.FolderPath,
            ["--card", "Island", "--scope", "deck", "--deck-name", "x", "--add", "invalid", "--reason", "Test"]);

        using var json = JsonDocument.Parse(stdout.ToString());
        Assert.Equal("The role 'invalid' is not editable. Nothing was saved.", AssertInputError((exitCode, json.RootElement)));
    }

    /// <summary>Checks that the real host accepts an at-prefixed reason as text.</summary>
    [Fact]
    public async Task Save_RealHostWithAtPrefixedReason_ReachesRoleValidation()
    {
        using var dataFolder = new RulingsTestFolder();
        using var stdout = new StringWriter();
        var exitCode = await InvokeRealHostAsync(stdout, "ruling-save", dataFolder.Path, _fixture.FolderPath,
            ["--card", "Island", "--scope", "deck", "--deck-name", "x", "--add", "invalid", "--reason", "@gatherer says so"]);

        using var json = JsonDocument.Parse(stdout.ToString());
        Assert.Equal("The role 'invalid' is not editable. Nothing was saved.", AssertInputError((exitCode, json.RootElement)));
    }

    /// <summary>Checks that resolving a front face preserves the full two-faced name.</summary>
    [Fact]
    public async Task Save_FrontFaceName_StoresBothFaces()
    {
        var resolver = new RulingSaveNameResolver(_ => "Front // Back");
        AssertSuccess(await _fixture.InvokeAsync<ICanonicalCardNameResolver>("ruling-save --card Front --scope deck --deck-name x --add payoffs --reason Test", resolver));
        Assert.Equal("Front", Assert.Single(resolver.RequestedNames));
        Assert.Equal("Front // Back", Assert.Single(ReadSnapshot().Decks["x"]).Name);
    }

    /// <inheritdoc />
    public void Dispose() => _fixture.Dispose();

    private RulingsSnapshot ReadSnapshot() => new RulingsStore(_fixture.FolderPath, TimeProvider.System).Read();
}
