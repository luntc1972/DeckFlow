using System.Collections;
using System.CommandLine;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Commands;
using DeckFlow.CLI.CategoryKnowledgeApi;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Parsing;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Core.Integration;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using RestSharp;

namespace DeckFlow.Core.Tests.AgentTools;

/// <summary>Exercises the draft command with a fake deck loader and offline Scryfall transport.</summary>
public sealed class DraftRunSpecToolTests
{
    private const string Archidekt = "https://archidekt.com/decks/42";
    private const string Moxfield = "https://moxfield.com/decks/example";
    private const string Commander = "Fixture Commander";
    private const string Unknown = "Unknown Card";
    private const string SearchUnavailableWarning = "Card search was unavailable, so some names could not be checked.";

    /// <summary>Checks that drafting through the real host works without creating category knowledge.</summary>
    [Fact]
    public async Task DraftRunSpec_EmptyLocalDataDirectory_WritesDraftWithoutCreatingKnowledgeFile()
    {
        using var fixture = new Fixture(Deck());
        var knowledgePath = Path.Combine(fixture.Root, "category-knowledge.db");

        var exit = await fixture.InvokeDraftViaRealHostAsync();

        Assert.True(exit == 0, $"Expected exit code 0, got {exit}. {fixture.Output}");
        Assert.True(File.Exists(fixture.DraftPath));
        Assert.False(File.Exists(knowledgePath));
    }

    /// <summary>Checks that the real host still drafts with an existing category knowledge database.</summary>
    [Fact]
    public async Task DraftRunSpec_ExistingLocalKnowledgeFile_WritesDraft()
    {
        using var fixture = new Fixture(Deck());
        var knowledgePath = Path.Combine(fixture.Root, "category-knowledge.db");
        try
        {
            await new CategoryKnowledgeRepository(knowledgePath).EnsureSchemaAsync();

            var exit = await fixture.InvokeDraftViaRealHostAsync();

            Assert.True(exit == 0, $"Expected exit code 0, got {exit}. {fixture.Output}");
            Assert.True(File.Exists(fixture.DraftPath));
            Assert.True(File.Exists(knowledgePath));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
        }
    }

    /// <summary>Checks the Archidekt draft's deck, catalog, and board order.</summary>
    [Fact]
    public async Task Draft_ArchidektMaybeboard_WritesDeckCatalogAndBoardInOrder()
    {
        using var fixture = new Fixture(Deck(Entry("Zulu", "maybeboard"), Entry("Alpha", "maybeboard")));
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var spec = fixture.Read();
        var commander = Assert.Single(spec.Commanders);
        Assert.Equal(1, commander.Slot);
        Assert.Equal(Commander, spec.CanonicalCards[commander.CardId].Name);
        Assert.Equal(commander.CardId, Assert.Single(spec.InitialDeck, card => card.Zone == AgentZone.CommandZone).CardId);
        Assert.Equal(100, spec.InitialDeck.Sum(card => card.Quantity));
        Assert.Equal(102, spec.CanonicalCards.Count);
        Assert.Equal(fixture.SourceNames.Order(), spec.CanonicalCards.Values.Select(card => card.Name).Order());
        AssertBoard(spec, 0, AgentCandidateBoardKind.Maybeboard, "Zulu", "Alpha");
        Assert.Single(spec.CandidateBoards!);
    }

    /// <summary>Checks Moxfield's board mapping and precedence.</summary>
    [Fact]
    public async Task Draft_MoxfieldBoards_WritesSideboardThenConsidering()
    {
        using var fixture = new Fixture(Deck(Entry("Maybe", "maybeboard"), Entry("Side", "sideboard")));
        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        var spec = fixture.Read();
        Assert.Equal(2, spec.CandidateBoards!.Count);
        AssertBoard(spec, 0, AgentCandidateBoardKind.Sideboard, "Side");
        AssertBoard(spec, 1, AgentCandidateBoardKind.Considering, "Maybe");
        Assert.Contains("Sideboard", fixture.Output);
        Assert.Contains("Considering", fixture.Output);
    }

    /// <summary>Checks file and stdin imports use the platform-independent mapping.</summary>
    [Fact]
    public async Task Draft_TextBoards_WritesSideboardThenMaybeboard()
    {
        const string text = "1 Island\n\nPossible Includes\n1 Maybe\n\nSideboard\n1 Side";
        var entries = Deck(Entry("Maybe", "maybeboard"), Entry("Side", "sideboard"));
        using var stdin = new Fixture(entries, text);
        using var file = new Fixture(entries);
        var sourcePath = Path.Combine(file.Root, "source.txt");
        File.WriteAllText(sourcePath, text);

        Assert.Equal(0, await stdin.InvokeAsync("-"));
        Assert.Equal(0, await file.InvokeAsync(sourcePath));
        foreach (var fixture in new[] { stdin, file })
        {
            Assert.Equal(text, fixture.Loader.Source);
            var spec = fixture.Read();
            Assert.Equal(2, spec.CandidateBoards!.Count);
            AssertBoard(spec, 0, AgentCandidateBoardKind.Sideboard, "Side");
            AssertBoard(spec, 1, AgentCandidateBoardKind.Maybeboard, "Maybe");
        }
    }

    /// <summary>Checks that board names supplied by the paste parser are omitted from the draft.</summary>
    [Fact]
    public async Task Draft_PastedUntaggedBoards_OmitsCategoriesFromCardsAndJson()
    {
        const string text = "Commander\n1 Fixture Commander\n\n99 Island\n\nSideboard\n1 Island\n1 Side\n\nMaybeboard\n1 Maybe";
        var entries = new MoxfieldParser().ParseText(text);
        Assert.Contains(entries, entry => entry.Name == "Island" && entry.Board == "mainboard");
        Assert.Contains(entries, entry => entry.Name == "Island" && entry.Board == "sideboard");
        Assert.Contains(entries, entry => entry.Name == "Side" && entry.Board == "sideboard");
        Assert.Contains(entries, entry => entry.Name == "Maybe" && entry.Board == "maybeboard");
        using var fixture = new Fixture(entries.ToArray(), text);

        Assert.Equal(0, await fixture.InvokeAsync("-"));

        Assert.All(fixture.Read().CanonicalCards.Values, card => Assert.Null(card.Categories));
        using var json = JsonDocument.Parse(File.ReadAllBytes(fixture.DraftPath));
        Assert.All(json.RootElement.GetProperty("canonicalCards").EnumerateObject(),
            card => Assert.False(card.Value.TryGetProperty("categories", out _)));
    }

    /// <summary>Checks that Sideboard is omitted only when it is the sole label on that board.</summary>
    [Fact]
    public async Task Draft_SideboardLabels_OmitsOnlySoleLabelOnOwnBoard()
    {
        using var fixture = new Fixture([
            Entry(Commander, "commander"),
            Entry("Island", "mainboard", 99) with { CategoryLabels = ["Sideboard"] },
            Entry("Side", "sideboard") with { CategoryLabels = ["Sideboard"] },
            Entry("Sol Ring", "sideboard") with { CategoryLabels = ["Sideboard", "Ramp"] }
        ]);

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));

        var cards = fixture.Read().CanonicalCards.Values.ToDictionary(card => card.Name);
        Assert.Null(cards["Side"].Categories);
        Assert.Equal(new[] { "Sideboard" }, cards["Island"].Categories);
        Assert.Equal(new[] { "Sideboard", "Ramp" }, cards["Sol Ring"].Categories);
    }

    /// <summary>Checks that explicit Maybeboard categories survive drafting.</summary>
    [Fact]
    public async Task Draft_ExplicitMaybeboardLabels_PreservesMainDeckAndMultiLabelCategories()
    {
        using var fixture = new Fixture([
            Entry(Commander, "commander"),
            Entry("Island", "mainboard", 99) with { CategoryLabels = ["Maybeboard"] },
            Entry("Sol Ring", "maybeboard") with { CategoryLabels = ["Maybeboard", "Ramp"] }
        ]);

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));

        var cards = fixture.Read().CanonicalCards.Values.ToDictionary(card => card.Name);
        Assert.Equal(new[] { "Maybeboard" }, cards["Island"].Categories);
        Assert.Equal(new[] { "Maybeboard", "Ramp" }, cards["Sol Ring"].Categories);
    }

    /// <summary>Checks that a sole label remains when it cannot be a fallback for the entry's board.</summary>
    [Theory]
    [InlineData("mainboard", "Mainboard", 98)]
    [InlineData("maybeboard", "Sideboard", 99)]
    public async Task Draft_SoleLabelIsNotOwnCandidateBoardName_PreservesCategory(string board, string label, int islandCount)
    {
        using var fixture = new Fixture([
            Entry(Commander, "commander"),
            Entry("Island", "mainboard", islandCount),
            Entry("Sol Ring", board) with { CategoryLabels = [label] }
        ]);

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));

        var card = Assert.Single(fixture.Read().CanonicalCards.Values, entry => entry.Name == "Sol Ring");
        Assert.Equal(new[] { label }, card.Categories);
    }

    /// <summary>Checks that the category length limit includes labels of exactly 100 characters.</summary>
    [Fact]
    public async Task Draft_CategoryAtLengthLimitAndAbove_KeepsOnlyLabelAtLimit()
    {
        var atLimit = new string('x', 100);
        using var fixture = new Fixture([
            Entry(Commander, "commander"),
            Entry("Island", "mainboard", 99) with { CategoryLabels = [atLimit, new string('x', 101)] }
        ]);

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));

        var island = Assert.Single(fixture.Read().CanonicalCards.Values, card => card.Name == "Island");
        Assert.Equal(new[] { atLimit }, island.Categories);
    }

    /// <summary>Checks the reason reported when an import fallback loses its boards.</summary>
    [Fact]
    public async Task Draft_BoardsUnavailable_OmitsBoardsAndReportsFallback()
    {
        using var fixture = new Fixture(Deck(), boardsUnavailable: true);
        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        Assert.Null(fixture.Read().CandidateBoards);
        Assert.Contains("No candidate boards: the fallback import did not provide boards.", fixture.Warnings.Split('\n'));
    }

    /// <summary>Checks the fallback when the source supplies no board entries.</summary>
    [Fact]
    public async Task Draft_NoBoardEntries_ReportsSourceSuppliedNone()
    {
        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 99)]);
        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        Assert.Null(fixture.Read().CandidateBoards);
        Assert.Contains("No candidate boards: the deck source supplied no candidate board entries.", fixture.Warnings.Split('\n'));
    }

    /// <summary>Checks the fallback when filtering removes every board card.</summary>
    [Fact]
    public async Task Draft_AllBoardCardsFiltered_ReportsNoneRemained()
    {
        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 99),
            Entry(Unknown, "maybeboard")]);
        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        Assert.Null(fixture.Read().CandidateBoards);
        Assert.Contains("No candidate boards: no board cards remained after filtering.", fixture.Warnings.Split('\n'));
    }

    /// <summary>Checks that an unresolved board card is warning-only.</summary>
    [Fact]
    public async Task Draft_UnresolvedBoardCard_WarnsAndOmitsCard()
    {
        using var fixture = new Fixture(Deck(Entry(Unknown, "maybeboard"), Entry("Known", "maybeboard")));
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var spec = fixture.Read();
        AssertBoard(spec, 0, AgentCandidateBoardKind.Maybeboard, "Known");
        Assert.DoesNotContain(spec.CanonicalCards.Values, card => card.Name == Unknown);
        Assert.Contains(Unknown, fixture.Warnings);
    }

    /// <summary>Checks unresolved cards in each initial-deck zone prevent writing a draft.</summary>
    /// <param name="zone">The zone containing the unresolved card.</param>
    [Theory]
    [InlineData("mainboard")]
    [InlineData("commander")]
    public async Task Draft_UnresolvedInitialDeckCard_ReportsNameWithoutWritingFile(string zone)
    {
        using var fixture = new Fixture(Deck(Entry(Unknown, zone)));
        Assert.NotEqual(0, await fixture.InvokeAsync(Archidekt));
        Assert.Contains(Unknown, fixture.Output);
        Assert.DoesNotContain("legalityWarnings", fixture.Output, StringComparison.Ordinal);
        Assert.False(File.Exists(fixture.DraftPath));
    }

    /// <summary>Checks the capped warning array, unchanged draft bytes, and successful exit.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Draft_LegalityWarningWithMoreThanTwentyCards_CapsNamesAndPreservesDraft(bool includeSpec)
    {
        var entries = Deck();
        using var legal = new Fixture(entries);
        using var banned = new Fixture(entries);
        legal.Transport.Cards = legal.Transport.Cards.Select(WithLegalFacts).ToArray();
        banned.Transport.Cards = banned.Transport.Cards.Select(WithLegalFacts)
            .Select((card, index) => index is >= 1 and <= 23
                ? card with { Legalities = new Dictionary<string, string> { ["commander"] = "banned" } }
                : card).ToArray();

        Assert.Equal(0, await legal.InvokeAsync(Archidekt, includeSpec: includeSpec));
        Assert.Equal(0, await banned.InvokeAsync(Archidekt, includeSpec: includeSpec));
        Assert.Equal(File.ReadAllBytes(legal.DraftPath), File.ReadAllBytes(banned.DraftPath));
        Assert.Equal(legal.Warnings, banned.Warnings);

        using var legalEnvelope = JsonDocument.Parse(legal.Output);
        Assert.Equal(0, legalEnvelope.RootElement.GetProperty("data").GetProperty("legalityWarnings").GetArrayLength());
        using var bannedEnvelope = JsonDocument.Parse(banned.Output);
        var warning = Assert.Single(bannedEnvelope.RootElement.GetProperty("data").GetProperty("legalityWarnings").EnumerateArray());
        Assert.Equal("banned-in-commander", warning.GetProperty("code").GetString());
        Assert.Equal(23, warning.GetProperty("count").GetInt32());
        Assert.Equal(entries.Skip(1).Take(20).Select(entry => entry.Name),
            warning.GetProperty("cards").EnumerateArray().Select(card => card.GetString()));
        Assert.False(warning.TryGetProperty("total", out _));
    }

    /// <summary>Checks that candidate board cards do not count toward deck size or singleton limits.</summary>
    [Fact]
    public async Task Draft_RepeatedCardsOnCandidateBoards_ExcludesBoardsFromSizeAndDuplicates()
    {
        using var fixture = new Fixture(Deck(Entry("Deck 1", "sideboard", 2), Entry("Deck 1", "maybeboard", 2)));
        fixture.Transport.Cards = fixture.Transport.Cards.Select(WithLegalFacts).ToArray();

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));

        using var envelope = JsonDocument.Parse(fixture.Output);
        var data = envelope.RootElement.GetProperty("data");
        Assert.Equal(2, data.GetProperty("candidateBoards").GetArrayLength());
        Assert.Equal(0, data.GetProperty("legalityWarnings").GetArrayLength());
    }

    [Theory]
    [InlineData(Archidekt, "maybeboard", AgentCandidateBoardKind.Maybeboard)]
    [InlineData(Moxfield, "sideboard", AgentCandidateBoardKind.Sideboard)]
    [InlineData(Moxfield, "maybeboard", AgentCandidateBoardKind.Considering)]
    public async Task Draft_BoardOnlyCardsWithIllegalOrMissingFacts_ReturnsNoLegalityWarnings(
        string source, string board, AgentCandidateBoardKind kind)
    {
        using var fixture = new Fixture(Deck(Entry("Lightning Bolt", board), Entry("Mana Crypt", board),
            Entry("Fixture Not Legal", board), Entry("Fixture Unchecked", board)));
        fixture.Transport.Cards = fixture.Transport.Cards.Select(WithLegalFacts).Select(card => card.Name switch
        {
            "Lightning Bolt" => card with { ColorIdentity = ["R"] },
            "Mana Crypt" => card with { Legalities = new Dictionary<string, string> { ["commander"] = "banned" } },
            "Fixture Not Legal" => card with { Legalities = new Dictionary<string, string> { ["commander"] = "not_legal" } },
            "Fixture Unchecked" => card with { ColorIdentity = null },
            _ => card
        }).ToArray();

        Assert.Equal(0, await fixture.InvokeAsync(source));
        var spec = fixture.Read();
        Assert.Single(spec.CandidateBoards!);
        AssertBoard(spec, 0, kind, "Lightning Bolt", "Mana Crypt", "Fixture Not Legal", "Fixture Unchecked");
        using var envelope = JsonDocument.Parse(fixture.Output);
        Assert.Equal(0, envelope.RootElement.GetProperty("data").GetProperty("legalityWarnings").GetArrayLength());
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public async Task Draft_TwoCommanderCopies_ReportsDuplicate(int commanderQuantity, int mainDeckQuantity)
    {
        var entries = Deck().Skip(1).Take(98).Prepend(Entry(Commander, "commander", commanderQuantity));
        if (mainDeckQuantity > 0)
        {
            entries = entries.Append(Entry(Commander, "mainboard", mainDeckQuantity));
        }
        using var fixture = new Fixture(entries.ToArray());
        fixture.Transport.Cards = fixture.Transport.Cards.Select(WithLegalFacts).ToArray();

        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        using var envelope = JsonDocument.Parse(fixture.Output);
        var warning = Assert.Single(envelope.RootElement.GetProperty("data").GetProperty("legalityWarnings").EnumerateArray());
        Assert.Equal("duplicate-cards", warning.GetProperty("code").GetString());
        Assert.Equal(Commander, Assert.Single(warning.GetProperty("cards").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task Draft_RepeatedMainDeckLines_ReportsOneCardName()
    {
        using var fixture = new Fixture([.. Deck().Take(99), Entry("Deck 1", "mainboard")]);
        fixture.Transport.Cards = fixture.Transport.Cards.Select(WithLegalFacts).ToArray();

        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        using var envelope = JsonDocument.Parse(fixture.Output);
        var warning = Assert.Single(envelope.RootElement.GetProperty("data").GetProperty("legalityWarnings").EnumerateArray());
        Assert.Equal("duplicate-cards", warning.GetProperty("code").GetString());
        Assert.Equal("Deck 1", Assert.Single(warning.GetProperty("cards").EnumerateArray()).GetString());
        Assert.Equal(1, warning.GetProperty("count").GetInt32());
    }

    /// <summary>Checks that the envelope reports the counted total and the draft exits successfully.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(105)]
    public async Task Draft_UnderOrOversizeDeck_ReturnsSizeWarningWithTotalAndExitZero(int total)
    {
        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Wastes", "mainboard", total - 1)]);
        fixture.Transport.Cards = fixture.Transport.Cards.Select(WithLegalFacts)
            .Select(card => card.Name == "Wastes" ? card with { TypeLine = "Basic Land" } : card).ToArray();

        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));

        using var envelope = JsonDocument.Parse(fixture.Output);
        var warning = Assert.Single(envelope.RootElement.GetProperty("data").GetProperty("legalityWarnings").EnumerateArray());
        Assert.Equal("deck-size", warning.GetProperty("code").GetString());
        Assert.Equal(total, warning.GetProperty("total").GetInt32());
        Assert.Equal(0, warning.GetProperty("count").GetInt32());
        Assert.Equal(0, warning.GetProperty("cards").GetArrayLength());
    }

    private static ScryfallCard WithLegalFacts(ScryfallCard card) => card with
    {
        TypeLine = card.Name == Commander ? "Legendary Creature — Human" : card.TypeLine,
        OracleText = "",
        Keywords = [],
        ColorIdentity = [],
        Legalities = new Dictionary<string, string> { ["commander"] = "legal" }
    };

    /// <summary>Checks the unchanged draft initializes with the default authorization and pool.</summary>
    [Fact]
    public async Task Draft_Defaults_AgentInitAcceptsUnchangedDraftAndSealsOriginalOnly()
    {
        using var fixture = new Fixture(Deck(Entry("Zulu", "maybeboard"), Entry("Alpha", "maybeboard")));
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var draft = File.ReadAllBytes(fixture.DraftPath);
        var spec = fixture.Read();
        Assert.Equal(AgentMode.Analyze, spec.Mode);
        Assert.Equal(AgentProvider.Local, spec.KnowledgeSource);
        Assert.Empty(spec.Providers);
        Assert.Null(spec.PoolMode);
        Assert.Contains("UnsupportedPool", fixture.Output);
        Assert.Contains("NotAuthorized", fixture.Output);

        Assert.Equal(AgentPoolMode.OriginalOnly, await fixture.RunInitAsync(spec));
        Assert.Equal(draft, File.ReadAllBytes(fixture.DraftPath));
    }

    [Theory]
    [InlineData(AgentMode.Analyze)]
    [InlineData(AgentMode.Tune)]
    [InlineData(AgentMode.Trim)]
    public async Task Draft_AnalysisFlagsMatchSeedDefaultsWithOverridesAndSurviveInit(AgentMode mode)
    {
        using var fixture = new Fixture(Deck());
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var draft = fixture.Read();
        var expected = FeatureFlagSeedDefaults.SeedDefaults
            .Where(flag => flag.Key.StartsWith("analysis.", StringComparison.Ordinal))
            .ToDictionary(flag => flag.Key, flag => flag.Value);
        Assert.Contains("analysis.multi-axis-score", expected.Keys);
        Assert.Contains("analysis.manabase.plan-presence", expected.Keys);
        Assert.Contains("analysis.manabase.cedh-interaction-lens", expected.Keys);

        expected["analysis.multi-axis-score"] = true;
        expected["analysis.manabase.plan-presence"] = false;
        expected["analysis.manabase.cedh-interaction-lens"] = false;

        Assert.Equal(expected.OrderBy(flag => flag.Key), draft.ToolSettings.FeatureFlags.OrderBy(flag => flag.Key));
        Assert.DoesNotContain(draft.ToolSettings.FeatureFlags.Keys,
            key => key.StartsWith("service.", StringComparison.Ordinal) || key.StartsWith("tool.", StringComparison.Ordinal));

        var spec = mode == AgentMode.Analyze ? draft : draft with
        {
            Mode = mode,
            ToolSettings = draft.ToolSettings with { Parameters = new Dictionary<string, string>() },
        };
        File.WriteAllBytes(fixture.DraftPath, AgentCommandJson.SerializeDraft(spec));

        var sealedSpec = await fixture.ReadSealedSpecAsync(spec);
        Assert.Equal(mode, sealedSpec.Mode);
        Assert.Equal(expected.OrderBy(flag => flag.Key), sealedSpec.ToolSettings.FeatureFlags.OrderBy(flag => flag.Key));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DraftFlagsIncludeFutureAnalysisDefault(bool enabled)
    {
        var seeds = new Dictionary<string, bool>(FeatureFlagSeedDefaults.SeedDefaults)
        {
            ["analysis.future-default"] = enabled,
        };

        var flags = DraftRunSpecTool.BuildDraftAnalysisFlags(seeds);

        Assert.Equal(enabled, flags["analysis.future-default"]);
    }

    [Fact]
    public async Task Init_SpecWithoutFeatureFlagsSealsNoFlags()
    {
        using var fixture = new Fixture(Deck());
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var json = JsonNode.Parse(File.ReadAllText(fixture.DraftPath))!.AsObject();
        Assert.True(json["toolSettings"]!.AsObject().Remove("featureFlags"));
        File.WriteAllText(fixture.DraftPath, json.ToJsonString());

        var sealedSpec = await fixture.ReadSealedSpecAsync(fixture.Read());

        Assert.Empty(sealedSpec.ToolSettings.FeatureFlags);
    }

    /// <summary>Checks multiple printings merge into one identity and one quantity per zone.</summary>
    [Fact]
    public async Task Draft_MultiplePrintings_MergesQuantitiesAndInitializes()
    {
        var island = Entry("Island", "mainboard", 41, "abc", "1");
        var secondPrinting = island with { Quantity = 58, SetCode = "def" };
        using var fixture = new Fixture([Entry(Commander, "commander"), island, secondPrinting]);
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var spec = fixture.Read();
        var canonical = Assert.Single(spec.CanonicalCards, pair => pair.Value.Name == "Island");
        var entry = Assert.Single(spec.InitialDeck, card => card.CardId == canonical.Key);
        Assert.Equal(AgentZone.MainDeck, entry.Zone);
        Assert.Equal(99, entry.Quantity);
        Assert.Equal(AgentPoolMode.OriginalOnly, await fixture.RunInitAsync(spec));
    }

    /// <summary>Checks owner categories survive canonical merging, strict init and the Workbench round trip.</summary>
    [Fact]
    public async Task Draft_OwnerCategories_PreservesCategoriesThroughInitAndWorkbench()
    {
        const string escaped = "引号 \"<Draw>\"";
        var commander = Entry(Commander, "commander") with { CategoryLabels = ["", " ", "\n", "Bad\tLabel", new string('x', 101)] };
        var island = Entry("Island", "mainboard", 41, "abc", "1") with
        {
            CategoryLabels = ["Ramp", "Artifacts", "Maybeboard", escaped],
            Category = "Ignored fallback"
        };
        var secondPrinting = island with { Quantity = 58, SetCode = "def", CategoryLabels = [], Category = "Ramp, Draw" };
        var sideboard = Entry("Island", "sideboard") with { CategoryLabels = ["ramp", "Lands"] };
        var maybeboard = Entry("Sol Ring", "maybeboard") with { CategoryLabels = ["Maybeboard"], Category = "Maybeboard" };
        using var fixture = new Fixture([commander, island, secondPrinting, sideboard, maybeboard]);

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        var spec = fixture.Read();
        var canonical = Assert.Single(spec.CanonicalCards, pair => pair.Value.Name == "Island");
        string[] expected = ["Ramp", "Artifacts", "Maybeboard", escaped, "Draw", "Lands"];
        Assert.Equal(expected, canonical.Value.Categories);
        Assert.Null(Assert.Single(spec.CanonicalCards.Values, card => card.Name == Commander).Categories);
        Assert.Null(Assert.Single(spec.CanonicalCards.Values, card => card.Name == "Sol Ring").Categories);
        Assert.Equal(AgentPoolMode.OriginalOnly, await fixture.RunInitAsync(spec));

        var draft = File.ReadAllBytes(fixture.DraftPath);
        using var json = JsonDocument.Parse(draft);
        Assert.All(json.RootElement.GetProperty("canonicalCards").EnumerateObject()
            .Where(card => card.Name != canonical.Key.ToString()),
            card => Assert.False(card.Value.TryGetProperty("categories", out _)));
        var workbench = JsonSerializer.Deserialize<AgentWorkbenchRunSpec>(draft, AgentCommandJson.Output)!;
        Assert.Equal(expected, workbench.CanonicalCards[canonical.Key].Categories);
        using var roundTrip = JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(workbench, AgentCommandJson.Output));
        var written = roundTrip.RootElement.GetProperty("canonicalCards").GetProperty(canonical.Key.ToString())
            .GetProperty("categories");
        Assert.Equal(expected, written.EnumerateArray().Select(category => category.GetString()));
    }

    /// <summary>Checks the draft omits the JSON field when the deck has no owner categories.</summary>
    [Fact]
    public async Task Draft_NoOwnerCategories_OmitsCategoriesFromJson()
    {
        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 99)]);

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        Assert.DoesNotContain("\"categories\"", File.ReadAllText(fixture.DraftPath), StringComparison.Ordinal);
    }

    /// <summary>Checks the real collection throttle holds its gate for all three offline requests.</summary>
    [Fact]
    public async Task Draft_160DistinctCards_BatchesThreeRequestsInsideCollectionThrottle()
    {
        var extras = Enumerable.Range(1, 60).Select(index => Entry($"Extra {index}", "maybeboard")).ToArray();
        using var fixture = new Fixture(Deck(extras), checkThrottle: true);
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        Assert.Equal(new[] { 75, 75, 10 }, fixture.Transport.BatchSizes);
        Assert.Equal(160, fixture.Read().CanonicalCards.Count);
    }

    /// <summary>Checks the draft drops commanders and repeats from an Archidekt board.</summary>
    [Fact]
    public async Task Draft_ArchidektCommanderAndRepeatedCard_RemovesAndReportsBoth()
    {
        using var fixture = new Fixture(Deck(Entry(Commander, "maybeboard"),
            Entry("Repeated", "maybeboard"), Entry("Repeated", "maybeboard")));
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var spec = fixture.Read();
        AssertBoard(spec, 0, AgentCandidateBoardKind.Maybeboard, "Repeated");
        Assert.Contains($"Commander omitted from Maybeboard: {Commander}", fixture.Warnings);
        Assert.Contains("Duplicate omitted from Maybeboard: Repeated", fixture.Warnings);
        Assert.Equal(AgentPoolMode.OriginalOnly, await fixture.RunInitAsync(spec));
    }

    /// <summary>Checks the shared cap retains Sideboard before Considering and preserves source order.</summary>
    [Fact]
    public async Task Draft_MoxfieldBoardsOverCap_KeepsSideboardAndTrimsConsideringInOrder()
    {
        var considering = Enumerable.Range(1, AgentCostTable.MaxCandidateBoardCards)
            .Select(index => $"Considering {index}").Reverse().ToArray();
        using var fixture = new Fixture(Deck([.. considering.Select(name => Entry(name, "maybeboard")),
            Entry("Side Z", "sideboard"), Entry("Side A", "sideboard")]));
        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        var spec = fixture.Read();
        AssertBoard(spec, 0, AgentCandidateBoardKind.Sideboard, "Side Z", "Side A");
        AssertBoard(spec, 1, AgentCandidateBoardKind.Considering, considering[..^2]);
        Assert.Contains("Dropped 2 candidate cards", fixture.Warnings);
        Assert.Equal(AgentPoolMode.OriginalOnly, await fixture.RunInitAsync(spec));
    }

    /// <summary>Checks that a Scryfall retry stays inside the throttle and produces a draft.</summary>
    [Fact]
    public async Task Draft_CollectionReturnsServiceUnavailable_RetriesInsideThrottleAndWritesDraft()
    {
        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 99)],
            checkThrottle: true, failFirstRequest: true);

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        Assert.Equal(new[] { 2, 2 }, fixture.Transport.BatchSizes);
        Assert.True(File.Exists(fixture.DraftPath));
    }

    /// <summary>Checks that a front-face name resolves to the full name and merges quantities.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Draft_FrontFaceEntry_UsesFullCanonicalNameAndMergesQuantities(bool includeFullName)
    {
        var commander = Entry(Commander, "commander");
        var fullName = Entry("Fire // Ice", "mainboard", 58);
        var frontFace = Entry("Fire", "mainboard", includeFullName ? 41 : 99);
        DeckEntry[] entries = includeFullName ? [commander, frontFace, fullName] : [commander, frontFace];
        using var fixture = new Fixture(entries, collectionEntries: [commander, fullName]);

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        var spec = fixture.Read();
        var canonical = Assert.Single(spec.CanonicalCards, pair => pair.Value.Name != Commander);
        Assert.Equal("Fire // Ice", canonical.Value.Name);
        var mainDeck = Assert.Single(spec.InitialDeck, card => card.Zone == AgentZone.MainDeck);
        Assert.Equal(canonical.Key, mainDeck.CardId);
        Assert.Equal(99, mainDeck.Quantity);
        Assert.DoesNotContain("unresolved", fixture.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Draft_CombinedNameWithoutPrinting_WritesDraftWithFullCanonicalName()
    {
        var commander = Entry(Commander, "commander");
        var combined = Entry("Malakir Rebirth // Malakir Mire", "mainboard", 99);
        using var fixture = new Fixture([commander, combined]);

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        Assert.DoesNotContain("Unresolved initial deck cards", fixture.Output, StringComparison.Ordinal);
        var spec = fixture.Read();
        var mainDeck = Assert.Single(spec.InitialDeck, card => card.Zone == AgentZone.MainDeck);
        Assert.Equal(combined.Name, spec.CanonicalCards[mainDeck.CardId].Name);
    }

    /// <summary>Writes the normalized deck name to both version 1 drafts.</summary>
    [Fact]
    public async Task Draft_DeckNameProvided_WritesNormalizedNameAsync()
    {
        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 99)]);

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield, includeSpec: true, deckName: "My-Deck"));
        using var draft = JsonDocument.Parse(File.ReadAllText(fixture.DraftPath));
        using var reply = JsonDocument.Parse(fixture.Output);
        var replySpec = reply.RootElement.GetProperty("data").GetProperty("spec");
        Assert.Equal(1, draft.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("my-deck", draft.RootElement.GetProperty("deckName").GetString());
        Assert.Equal(1, replySpec.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("my-deck", replySpec.GetProperty("deckName").GetString());
    }

    /// <summary>Refuses invalid deck names before checking the output directory or loading the deck.</summary>
    [Theory]
    [InlineData("bad name")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public async Task Draft_InvalidDeckName_ReportsDeckNameFormatErrorWithoutWritingAsync(string deckName)
    {
        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 99)]);
        var output = Path.Combine(fixture.Root, "missing", "draft.json");

        Assert.Equal(AgentToolExitCodes.ToolError, await fixture.InvokeAsync(Moxfield, output, deckName: deckName));
        using var reply = JsonDocument.Parse(fixture.Output);
        Assert.Equal("The deck name must match ^[a-z0-9]+(-[a-z0-9]+)*$ and be at most 64 characters. Nothing was saved.",
            reply.RootElement.GetProperty("error").GetProperty("message").GetString());
        Assert.False(File.Exists(output));
        Assert.Null(fixture.Loader.Source);
    }

    /// <summary>Omits the deck name from the written spec when the option is absent.</summary>
    [Fact]
    public async Task Draft_DeckNameOmitted_WritesSpecWithoutDeckNameAsync()
    {
        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 99)]);

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        Assert.DoesNotContain("\"deckName\"", File.ReadAllText(fixture.DraftPath));
        Assert.Equal(1, fixture.Read().SchemaVersion);
    }

    /// <summary>Checks the default lineage depth and all owner settings in order.</summary>
    [Fact]
    public async Task Draft_DefaultAnalyzeMode_ReportsOwnerSettingsInOrder()
    {
        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 99)]);

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        using var json = JsonDocument.Parse(fixture.Output);
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(new[] { "path", "legalityWarnings", "candidateBoards", "ownerSettings" },
            data.EnumerateObject().Select(property => property.Name));
        Assert.Equal(fixture.DraftPath, data.GetProperty("path").GetString());
        Assert.Empty(data.GetProperty("candidateBoards").EnumerateArray());
        var ownerSettings = data.GetProperty("ownerSettings");
        Assert.Equal("4", fixture.Read().ToolSettings.Parameters[AgentToolSettings.AnalyzeMaxLineageDepth]);
        Assert.Equal(new[]
        {
            "Review mode (Analyze) and knowledge source (Local).",
            "You may change analyze.maxLineageDepth (default 4), and must remove it when changing the mode from Analyze.",
            "Set goals, constraints, tool settings (including bracket), pool mode, and any provider permissions.",
            "An omitted pool mode seals OriginalOnly, so candidates is refused with UnsupportedPool.",
            "With a pool that allows additions, the EDHREC source reports NotAuthorized unless you grant Edhrec permission."
        }, ownerSettings.EnumerateArray().Select(setting => setting.GetString()));
    }

    /// <summary>Checks the opt-in reply against every value in the written spec.</summary>
    [Fact]
    public async Task Draft_IncludeSpec_ReturnsWrittenSpec()
    {
        var island = Entry("Island", "mainboard", 99) with { CategoryLabels = ["Lands"] };
        using var fixture = new Fixture([Entry(Commander, "commander"), island, Entry("Sol Ring", "maybeboard")]);
        var options = AgentCommandJson.Output;

        Assert.Equal(0, await fixture.InvokeAsync(Archidekt, includeSpec: true));

        using var reply = JsonDocument.Parse(fixture.Output);
        var replySpec = reply.RootElement.GetProperty("data").GetProperty("spec").Deserialize<AgentWorkbenchRunSpec>(options);
        var fileSpec = JsonSerializer.Deserialize<AgentWorkbenchRunSpec>(File.ReadAllBytes(fixture.DraftPath), options);
        Assert.NotNull(replySpec);
        Assert.NotNull(fileSpec);
        Assert.Equal(JsonSerializer.Serialize(fileSpec, options), JsonSerializer.Serialize(replySpec, options));
    }

    /// <summary>Checks the reply applies API key redaction to owner categories.</summary>
    [Fact]
    public async Task Draft_IncludeSpecWithApiKeyInCategory_RedactsReplyCategory()
    {
        const string apiKey = "made-up-draft-test-key";
        var island = Entry("Island", "mainboard", 99) with { CategoryLabels = [$"Owner {apiKey}"] };
        using var fixture = new Fixture([Entry(Commander, "commander"), island]);

        Assert.Equal(0, await fixture.InvokeAsync(Moxfield, includeSpec: true, apiKey: apiKey));

        Assert.DoesNotContain(apiKey, fixture.Output);
        using var reply = JsonDocument.Parse(fixture.Output);
        var spec = reply.RootElement.GetProperty("data").GetProperty("spec")
            .Deserialize<AgentWorkbenchRunSpec>(AgentCommandJson.Output)!;
        Assert.Equal("Owner [redacted]", Assert.Single(spec.CanonicalCards.Values.Single(card => card.Name == "Island").Categories!));
        Assert.Equal($"Owner {apiKey}", Assert.Single(fixture.Read().CanonicalCards.Values.Single(card => card.Name == "Island").Categories!));
    }

    /// <summary>Checks oversized drafts produce an error without returning or writing the spec.</summary>
    [Fact]
    public async Task Draft_IncludeSpecWithOversizedDraft_ReturnsSizeErrorWithoutSpecOrFile()
    {
        var island = Entry("Island", "mainboard", 99) with
        {
            CategoryLabels = Enumerable.Range(0, 3000).Select(index => new string('x', 90) + index).ToArray()
        };
        using var fixture = new Fixture([Entry(Commander, "commander"), island]);

        Assert.NotEqual(0, await fixture.InvokeAsync(Moxfield, includeSpec: true));

        AssertDraftErrorWithoutSpecOrFile(fixture, "The draft run-spec exceeds the 256 KiB limit for agent init.");
    }

    /// <summary>Checks the opt-in reply preserves the normal draft failure.</summary>
    [Fact]
    public async Task Draft_IncludeSpecWithUnresolvedCard_ReturnsToolErrorWithoutSpecOrFile()
    {
        using var fixture = new Fixture(Deck(Entry(Unknown, "mainboard")));

        Assert.NotEqual(0, await fixture.InvokeAsync(Archidekt, includeSpec: true));

        AssertDraftErrorWithoutSpecOrFile(fixture, Unknown, expectedCode: "unresolved-cards");
    }

    [Fact]
    public async Task Draft_UnresolvedCards_ReturnsCodeAndStructuredNames()
    {
        using var fixture = new Fixture(Deck(Entry(Unknown, "mainboard"), Entry("Sol Rign", "mainboard")),
            collectionEntries: Deck());
        Assert.NotEqual(0, await fixture.InvokeAsync(Archidekt, includeSpec: true));

        using var reply = JsonDocument.Parse(fixture.Output);
        var error = reply.RootElement.GetProperty("error");
        Assert.Equal("unresolved-cards", error.GetProperty("code").GetString());
        Assert.Equal(new[] { "Sol Rign", Unknown }, error.GetProperty("unresolvedCards").EnumerateArray()
            .Select(name => name.GetString()).OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Draft_CollectionMisses_CapsSearchAndReportsEveryUnresolvedName()
    {
        var names = Enumerable.Range(1, 25).Select(index => $"Missing card {index:D2}").ToArray();
        var entries = names.Select(name => Entry(name, "mainboard")).ToArray();
        using var fixture = new Fixture(Deck(entries), collectionEntries: Deck());

        Assert.Equal(AgentToolExitCodes.ToolError, await fixture.InvokeAsync(Archidekt));

        using var reply = JsonDocument.Parse(fixture.Output);
        var error = reply.RootElement.GetProperty("error");
        Assert.Equal("unresolved-cards", error.GetProperty("code").GetString());
        Assert.Equal(names, error.GetProperty("unresolvedCards").EnumerateArray()
            .Select(name => name.GetString()).OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal(names.Take(20), fixture.Transport.SearchNames);
        Assert.DoesNotContain(SearchUnavailableWarning, fixture.Warnings.Split('\n'));
    }

    [Fact]
    public async Task Draft_MainDeckSearchFailure_ReportsUnresolvedCard()
    {
        var names = new[] { "Sol Rign", "Arcane Signte", Unknown };
        using var fixture = new Fixture(Deck(names.Select(name => Entry(name, "mainboard")).ToArray()),
            collectionEntries: Deck());
        fixture.Transport.SearchFailureStatus = HttpStatusCode.UnprocessableEntity;

        Assert.Equal(AgentToolExitCodes.ToolError, await fixture.InvokeAsync(Archidekt));

        Assert.Equal("Sol Rign", Assert.Single(fixture.Transport.SearchNames));
        AssertDraftErrorWithoutSpecOrFile(fixture, "Sol Rign", expectedCode: "unresolved-cards");
        using var reply = JsonDocument.Parse(fixture.Output);
        var unresolved = reply.RootElement.GetProperty("error").GetProperty("unresolvedCards");
        Assert.Equal(names.OrderBy(name => name, StringComparer.Ordinal), unresolved.EnumerateArray()
            .Select(name => name.GetString()).OrderBy(name => name, StringComparer.Ordinal));
        Assert.Single(fixture.Warnings.Split('\n'), warning => warning == SearchUnavailableWarning);
    }

    [Fact]
    public async Task Draft_MainDeckSearchFailure_PreservesEarlierSearchResolution()
    {
        var commander = Entry(Commander, "commander");
        using var fixture = new Fixture(
            [commander, Entry("Jotun Grunt", "mainboard", 97), Entry("Sol Rign", "mainboard"), Entry(Unknown, "mainboard")],
            collectionEntries: [commander, Entry("Jötun Grunt", "mainboard")]);
        fixture.Transport.SearchResults.Add("Jotun Grunt", "Jötun Grunt");
        fixture.Transport.SearchFailureStatus = HttpStatusCode.UnprocessableEntity;
        fixture.Transport.SearchFailureName = "Sol Rign";

        Assert.Equal(AgentToolExitCodes.ToolError, await fixture.InvokeAsync(Archidekt));

        Assert.Equal(new[] { "Jotun Grunt", "Sol Rign" }, fixture.Transport.SearchNames);
        using var reply = JsonDocument.Parse(fixture.Output);
        var error = reply.RootElement.GetProperty("error");
        Assert.Equal("unresolved-cards", error.GetProperty("code").GetString());
        Assert.Equal(new[] { "Sol Rign", Unknown }, error.GetProperty("unresolvedCards").EnumerateArray()
            .Select(name => name.GetString()).OrderBy(name => name, StringComparer.Ordinal));
        Assert.Single(fixture.Warnings.Split('\n'), warning => warning == SearchUnavailableWarning);
    }

    [Fact]
    public async Task Draft_MaybeboardSearchFailure_WarnsAndOmitsCard()
    {
        var names = new[] { "Sol Rign", "Arcane Signte", Unknown };
        using var fixture = new Fixture(Deck(names.Select(name => Entry(name, "maybeboard")).ToArray()),
            collectionEntries: Deck());
        fixture.Transport.SearchFailureStatus = HttpStatusCode.UnprocessableEntity;

        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));

        Assert.Equal("Sol Rign", Assert.Single(fixture.Transport.SearchNames));
        var warnings = fixture.Warnings.Split('\n');
        var spec = fixture.Read();
        foreach (var name in names)
        {
            Assert.Contains($"Unresolved board card omitted: {name}", warnings);
            Assert.DoesNotContain(spec.CanonicalCards.Values, card => card.Name == name);
        }

        Assert.Single(warnings, warning => warning == SearchUnavailableWarning);
    }

    [Fact]
    public async Task Draft_SearchCancellation_Propagates()
    {
        using var fixture = new Fixture(Deck(Entry("Sol Rign", "mainboard")), collectionEntries: Deck());
        using var cancellation = new CancellationTokenSource();
        fixture.Transport.SearchCancellation = cancellation;
        using var services = new ServiceCollection().AddDeckFlowResiliencePipelines().BuildServiceProvider();
        var service = new AgentRunSpecDraftService(fixture.Loader, fixture.Transport,
            services.GetRequiredService<Polly.Registry.ResiliencePipelineProvider<string>>(), new DeckFlow.Web.Services.Scryfall.ScryfallCollectionCardCache());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.DraftAsync(Archidekt, isUrl: true, new Dictionary<string, bool>(), cancellation.Token));

        Assert.Equal("Sol Rign", Assert.Single(fixture.Transport.SearchNames));
    }

    [Fact]
    public async Task Draft_MissingCommander_ReturnsInvalidDeckCode()
    {
        using var fixture = new Fixture([Entry("Island", "mainboard", 100)]);
        Assert.NotEqual(0, await fixture.InvokeAsync(Archidekt));

        using var reply = JsonDocument.Parse(fixture.Output);
        Assert.Equal("invalid-deck", reply.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Draft_ValidCommanderWithZeroQuantity_ReturnsToolError()
    {
        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 0)]);

        Assert.Equal(AgentToolExitCodes.ToolError, await fixture.InvokeAsync(Archidekt));

        using var reply = JsonDocument.Parse(fixture.Output);
        Assert.Equal("tool-error", reply.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Draft_UnexpectedException_StillReturnsToolError()
    {
        using var fixture = new Fixture(Deck());
        fixture.Loader.Exception = new InvalidOperationException("Unexpected loader failure.");
        Assert.NotEqual(0, await fixture.InvokeAsync(Archidekt));

        using var reply = JsonDocument.Parse(fixture.Output);
        Assert.Equal("tool-error", reply.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Draft_AccentFoldedCollectionMatch_MergesQuantitiesUnderCanonicalName()
    {
        var commander = Entry(Commander, "commander");
        var accented = Entry("Lim-Dûl's Vault", "mainboard");
        using var fixture = new Fixture([commander, accented, Entry("Lim-Dul's Vault", "mainboard", 98)],
            collectionEntries: [commander, accented]);

        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var spec = fixture.Read();
        var card = Assert.Single(spec.InitialDeck, entry => entry.Zone == AgentZone.MainDeck);
        Assert.Equal(accented.Name, spec.CanonicalCards[card.CardId].Name);
        Assert.Equal(99, card.Quantity);
        Assert.Empty(fixture.Transport.SearchNames);
    }

    [Fact]
    public async Task Draft_RepeatedCollectionCard_MergesAccentFoldedSpellings()
    {
        var commander = Entry(Commander, "commander");
        var accented = Entry("Lim-Dûl's Vault", "mainboard");
        var unaccented = Entry("Lim-Dul's Vault", "mainboard", 98);
        using var fixture = new Fixture([commander, accented, unaccented], collectionEntries: [commander, accented]);
        fixture.Transport.CollectionAliases.Add(unaccented.Name, accented.Name);

        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));

        var spec = fixture.Read();
        var card = Assert.Single(spec.InitialDeck, entry => entry.Zone == AgentZone.MainDeck);
        Assert.Equal(accented.Name, spec.CanonicalCards[card.CardId].Name);
        Assert.Equal(99, card.Quantity);
        Assert.Empty(fixture.Transport.SearchNames);
    }

    [Theory]
    [InlineData("Fire/Ice", "Fire // Ice")]
    [InlineData("Fire//Ice", "Fire // Ice")]
    [InlineData("SP//dr, Piloted by Peni", "SP//dr, Piloted by Peni")]
    public async Task Draft_SlashInName_PrefersExactMatchThenRetriesFrontFace(string input, string canonical)
    {
        var commander = Entry(Commander, "commander");
        using var fixture = new Fixture([commander, Entry(input, "mainboard", 99)],
            collectionEntries: [commander, Entry(canonical, "mainboard"), Entry("SP", "mainboard")]);
        fixture.Transport.SearchResults.Add("Fire", "Fire // Ice");

        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var spec = fixture.Read();
        var card = Assert.Single(spec.InitialDeck, entry => entry.Zone == AgentZone.MainDeck);
        Assert.Equal(canonical, spec.CanonicalCards[card.CardId].Name);
        if (input == canonical)
        {
            Assert.Empty(fixture.Transport.SearchNames);
        }
    }

    [Theory]
    [InlineData("Fire/Ize", "Fire")]
    [InlineData("Fire // Ize", "Fire // Ize")]
    public async Task Draft_WrongBackFace_StaysUnresolved(string input, string expectedSearch)
    {
        var commander = Entry(Commander, "commander");
        using var fixture = new Fixture([commander, Entry(input, "mainboard", 99)],
            collectionEntries: [commander, Entry("Fire // Ice", "mainboard")]);
        fixture.Transport.SearchResults.Add("Fire", "Fire // Ice");

        Assert.Equal(AgentToolExitCodes.ToolError, await fixture.InvokeAsync(Archidekt));

        AssertDraftErrorWithoutSpecOrFile(fixture, input, expectedCode: "unresolved-cards");
        Assert.Equal(expectedSearch, Assert.Single(fixture.Transport.SearchNames));
    }

    [Fact]
    public async Task Draft_AccentFoldedCollectionMatchIsAmbiguous_LeavesNameUnresolved()
    {
        var collection = Deck(Entry("Jötun Grunt", "mainboard"), Entry("Jótun Grunt", "mainboard"));
        using var fixture = new Fixture([.. collection, Entry("Jotun Grunt", "mainboard")],
            collectionEntries: collection);

        Assert.NotEqual(0, await fixture.InvokeAsync(Archidekt));
        Assert.Contains("Unresolved initial deck cards: Jotun Grunt", fixture.Output);
        Assert.Empty(fixture.Transport.SearchNames);
        Assert.False(File.Exists(fixture.DraftPath));
    }

    [Theory]
    [InlineData("Jotun Grunt", "Jötun Grunt", true)]
    [InlineData("Sol Rign", "Sol Ring", false)]
    public async Task Draft_CollectionMiss_SearchFallbackRequiresAccentFoldedNameMatch(
        string input, string searchResult, bool resolves)
    {
        var commander = Entry(Commander, "commander");
        using var fixture = new Fixture([commander, Entry(input, "mainboard", 99)],
            collectionEntries: [commander, Entry(searchResult, "mainboard")]);
        fixture.Transport.SearchResults.Add(input, searchResult);

        var exit = await fixture.InvokeAsync(Archidekt);
        Assert.Equal(input, Assert.Single(fixture.Transport.SearchNames), ignoreCase: true);
        if (!resolves)
        {
            Assert.NotEqual(0, exit);
            Assert.Contains($"Unresolved initial deck cards: {input}", fixture.Output);
            Assert.False(File.Exists(fixture.DraftPath));
            return;
        }

        Assert.Equal(0, exit);
        var spec = fixture.Read();
        var card = Assert.Single(spec.InitialDeck, entry => entry.Zone == AgentZone.MainDeck);
        Assert.Equal(searchResult, spec.CanonicalCards[card.CardId].Name);
    }

    private static void AssertDraftErrorWithoutSpecOrFile(Fixture fixture, string message, string expectedCode = "tool-error")
    {
        using var reply = JsonDocument.Parse(fixture.Output);
        var root = reply.RootElement;
        Assert.False(root.GetProperty("ok").GetBoolean());
        var error = root.GetProperty("error");
        Assert.Equal(expectedCode, error.GetProperty("code").GetString());
        Assert.Contains(message, error.GetProperty("message").GetString());
        Assert.False(root.TryGetProperty("data", out var data) && data.ValueKind != JsonValueKind.Null);
        Assert.False(File.Exists(fixture.DraftPath));
    }

    /// <summary>Verifies that a WSL output path and its drive path both write to the same location.</summary>
    [Fact]
    public async Task Draft_WindowsWslOutputPath_WritesToSamePathAsDrivePath()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 99)]);
        var drivePath = fixture.DraftPath;
        var mountPath = $"/mnt/{char.ToLowerInvariant(drivePath[0])}/{drivePath[3..].Replace('\\', '/')}";
        Assert.Equal(0, await fixture.InvokeAsync(Moxfield, mountPath));
        Assert.True(File.Exists(drivePath));

        File.Delete(drivePath);
        using var driveFixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 99)]);
        Assert.Equal(0, await driveFixture.InvokeAsync(Moxfield, drivePath));
        Assert.True(File.Exists(drivePath));
    }

    /// <summary>Checks that invalid output paths are rejected before loading a deck or sending requests.</summary>
    [Theory]
    [InlineData("file", "Output file already exists")]
    [InlineData("directory", "Output path is an existing directory")]
    [InlineData("missing parent", "Output directory does not exist")]
    public async Task Draft_InvalidOutputPath_RejectsBeforeLoadingOrSending(string pathKind, string reason)
    {
        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 99)]);
        var output = pathKind == "missing parent" ? Path.Combine(fixture.Root, "missing", "draft.json") : fixture.DraftPath;
        byte[] original = [0, 255, 13, 10];
        if (pathKind == "file")
        {
            File.WriteAllBytes(output, original);
        }
        else if (pathKind == "directory")
        {
            Directory.CreateDirectory(output);
        }

        Assert.NotEqual(0, await fixture.InvokeAsync(Moxfield, output));
        if (pathKind == "file")
        {
            Assert.Equal(original, File.ReadAllBytes(output));
        }
        else if (pathKind == "directory")
        {
            Assert.True(Directory.Exists(output));
            Assert.Empty(Directory.EnumerateFileSystemEntries(output));
        }
        else
        {
            Assert.False(File.Exists(output));
            Assert.False(Directory.Exists(Path.GetDirectoryName(output)));
        }

        Assert.Empty(fixture.Transport.BatchSizes);
        Assert.Null(fixture.Loader.Source);
        using var json = JsonDocument.Parse(fixture.Output);
        var message = json.RootElement.GetProperty("error").GetProperty("message").GetString();
        Assert.Contains(reason, message);
        Assert.Contains(output, message);
    }

    /// <summary>Checks that the Archidekt sideboard is omitted and its total quantity is reported once.</summary>
    [Fact]
    public async Task Draft_ArchidektSideboard_OmitsCardsAndReportsQuantityOnce()
    {
        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 99),
            Entry("Side A", "sideboard", 2), Entry("Side B", "sideboard"), Entry("Maybe", "maybeboard")]);

        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var spec = fixture.Read();
        AssertBoard(spec, 0, AgentCandidateBoardKind.Maybeboard, "Maybe");
        Assert.Single(spec.CandidateBoards!);
        Assert.Equal("Omitted 3 Archidekt sideboard cards because only Maybeboard is supported.", fixture.Warnings);
    }

    /// <summary>Checks that text input omits the unsupported Considering board.</summary>
    [Fact]
    public async Task Draft_TextConsideringZone_OmitsUnsupportedBoard()
    {
        using var fixture = new Fixture([Entry(Commander, "commander"), Entry("Island", "mainboard", 99),
            Entry("Unsupported", "considering")], text: "deck text");

        Assert.Equal(0, await fixture.InvokeAsync("-"));
        Assert.Null(fixture.Read().CandidateBoards);
    }

    /// <summary>Checks drafting creates only the requested file and grants no permission.</summary>
    [Fact]
    public async Task Draft_DeckSource_WritesOnlyDraftAndGrantsNoProviderPermission()
    {
        using var fixture = new Fixture(Deck());
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        Assert.Empty(fixture.Read().Providers);
        Assert.Equal(fixture.DraftPath, Assert.Single(Directory.EnumerateFileSystemEntries(fixture.Root)));
    }

    private static void AssertBoard(AgentCommandRunSpec spec, int index, AgentCandidateBoardKind kind, params string[] names)
    {
        var board = spec.CandidateBoards![index];
        Assert.Equal(kind, board.Kind);
        Assert.Equal(names, board.CardIds.Select(id => spec.CanonicalCards[id].Name));
    }

    private static DeckEntry[] Deck(params DeckEntry[] extras) =>
        [Entry(Commander, "commander"), .. Enumerable.Range(1, 99).Select(index => Entry($"Deck {index}", "mainboard")), .. extras];

    private static DeckEntry Entry(string name, string board, int quantity = 1, string? set = null, string? collector = null) =>
        new()
        {
            Name = name,
            NormalizedName = CardNormalizer.Normalize(name),
            Board = board,
            Quantity = quantity,
            SetCode = set,
            CollectorNumber = collector
        };

    private sealed class Fixture : IDisposable
    {
        private readonly StringWriter _stdout = new();
        private readonly StringWriter _stderr = new();
        private readonly StringReader _stdin;

        internal Fixture(DeckEntry[] entries, string text = "", bool boardsUnavailable = false, bool checkThrottle = false,
            bool failFirstRequest = false, DeckEntry[]? collectionEntries = null)
        {
            _stdin = new StringReader(text);
            Loader = new FakeDeckLoader(new DeckSourceLoadResult(entries.ToList(),
                boardsUnavailable ? "Fallback import did not return boards." : null, IncludedBoardsUnavailable: boardsUnavailable));
            Transport = new CollectionTransport(collectionEntries ?? entries, checkThrottle, failFirstRequest);
        }

        internal string Root { get; } = Directory.CreateTempSubdirectory("draft-run-spec-").FullName;
        internal string DraftPath => Path.Combine(Root, "draft.json");
        internal string Output => _stdout.ToString();
        internal string Warnings
        {
            get
            {
                using var json = JsonDocument.Parse(Output);
                return string.Join("\n", json.RootElement.GetProperty("warnings").EnumerateArray().Select(value => value.GetString()));
            }
        }

        internal IEnumerable<string> SourceNames => Transport.Cards.Select(card => card.Name).Distinct();
        internal FakeDeckLoader Loader { get; }
        internal CollectionTransport Transport { get; }

        internal Task<int> InvokeAsync(string source, string? output = null, bool includeSpec = false, string? apiKey = null,
            string? deckName = null)
        {
            var root = new RootCommand
            {
                AgentToolCommands.Build(_ => new ServiceCollection()
                    .AddSingleton<IDeckEntryLoader>(Loader)
                    .AddSingleton<IScryfallRestClientFactory>(Transport)
                    .AddDeckFlowResiliencePipelines()
                    .BuildServiceProvider(), (_, _) => Task.CompletedTask,
                    name => name == CategoryKnowledgeApiClientOptions.KeyEnvVar ? apiKey : GetEnvironment(name),
                    _stdout, _stderr, _stdin)
            };
            string[] args = ["tool", "draft-run-spec", "--deck", source, "--output", output ?? DraftPath];
            if (deckName is not null)
            {
                args = [.. args, "--deck-name", deckName];
            }

            return AgentToolCommandLine.InvokeAsync(root, includeSpec ? [.. args, "--include-spec"] : args);
        }

        internal async Task<int> InvokeDraftViaRealHostAsync()
        {
            var root = new RootCommand
            {
                AgentToolCommands.Build(options => AgentToolHost.Build(options, requestBudget: null,
                    needsLocalKnowledge: options.NeedsLocalKnowledge, configureServices: services =>
                    {
                        services.AddSingleton<IDeckEntryLoader>(Loader);
                        services.AddSingleton<IScryfallRestClientFactory>(Transport);
                    }), (_, _) => Task.CompletedTask, GetEnvironment, _stdout, _stderr, _stdin)
            };
            var environment = new[] { "MTG_DATA_DIR", "DECKFLOW_DATABASE_PROVIDER", "DECKFLOW_DATABASE_CONNECTION_STRING" }
                .ToDictionary(name => name, Environment.GetEnvironmentVariable);
            try
            {
                return await AgentToolCommandLine.InvokeAsync(root,
                    ["tool", "draft-run-spec", "--deck", Archidekt, "--output", DraftPath]);
            }
            finally
            {
                foreach (var (name, value) in environment)
                {
                    Environment.SetEnvironmentVariable(name, value);
                }
            }
        }

        internal AgentCommandRunSpec Read() => AgentCommandJson.Parse<AgentCommandRunSpec>(AgentCommandJson.ReadFile(DraftPath));

        internal async Task<AgentPoolMode> RunInitAsync(AgentCommandRunSpec spec) =>
            (await ReadSealedSpecAsync(spec)).Authorization.Pool.Mode;

        internal async Task<AgentRunSpec> ReadSealedSpecAsync(AgentCommandRunSpec spec)
        {
            var facts = new FixtureFacts(spec.CanonicalCards);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var probe = new RunRootProbe();
            var root = new RootCommand
            {
                AgentCommands.Build(GetEnvironment, stdout, stderr, TextReader.Null, rootProbe: probe,
                    cardResolutionServices: () => new ServiceCollection().AddSingleton<IAgentCommanderFacts>(facts)
                        .AddSingleton<IAgentCardFacts>(facts).BuildServiceProvider())
            };
            var exit = await AgentToolCommandLine.InvokeAsync(root, ["agent", "init", DraftPath, WriteBudget()]);
            Assert.True(exit == 0, stdout.ToString());
            using var json = JsonDocument.Parse(stdout.ToString());
            var runId = json.RootElement.GetProperty("runId").GetString()!;
            var store = new AgentRunStore(Root, probe, TimeProvider.System);
            return store.Open(runId).Value!.RunSpec;
        }

        private string? GetEnvironment(string name) => name == "MTG_DATA_DIR" ? Root : null;

        private string WriteBudget()
        {
            var path = Path.Combine(Root, "budget.json");
            File.WriteAllText(path, """{"observations":10,"proposals":10,"acceptedRevisions":6,"durationMinutes":20}""");
            return path;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            _stdout.Dispose();
            _stderr.Dispose();
            _stdin.Dispose();
            Transport.Dispose();
            Directory.Delete(Root, recursive: true);
        }
    }

    private sealed class FakeDeckLoader(DeckSourceLoadResult result) : IDeckEntryLoader
    {
        internal Exception? Exception { get; set; }

        internal string? Source { get; private set; }

        /// <inheritdoc />
        public Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<DeckSourceLoadResult> LoadFromSourceAsync(string deckSource,
            UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
            CancellationToken cancellationToken = default)
        {
            Source = deckSource;
            if (Exception is { } exception)
            {
                return Task.FromException<DeckSourceLoadResult>(exception);
            }

            return Task.FromResult(result);
        }

        /// <inheritdoc />
        public void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100) =>
            throw new NotSupportedException();
    }

    private sealed class CollectionTransport(DeckEntry[] entries, bool checkThrottle, bool failFirstRequest)
        : HttpMessageHandler, IScryfallRestClientFactory
    {
        internal IReadOnlyList<ScryfallCard> Cards { get; set; } = entries.Where(entry => entry.Name != Unknown)
            .DistinctBy(entry => (entry.Name, entry.SetCode, entry.CollectorNumber))
            .Select((entry, index) => new ScryfallCard(entry.Name, null, "Creature", null, null, null, null, null,
                entry.SetCode, null, entry.CollectorNumber, Id: new Guid(index + 1, 0, 0, new byte[8]).ToString())).ToArray();

        internal List<int> BatchSizes { get; } = [];
        internal List<string> SearchNames { get; } = [];
        internal HttpStatusCode? SearchFailureStatus { get; set; }
        internal string? SearchFailureName { get; set; }
        internal CancellationTokenSource? SearchCancellation { get; set; }
        internal Dictionary<string, string> SearchResults { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, string> CollectionAliases { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <inheritdoc />
        public RestClient Create() => new(new RestClientOptions("https://api.scryfall.com")
        {
            ConfigureMessageHandler = _ => this
        });

        /// <inheritdoc />
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                Assert.Equal("/cards/search", request.RequestUri!.AbsolutePath);
                var query = request.RequestUri.Query.TrimStart('?').Split('&')
                    .Single(parameter => parameter.StartsWith("q=", StringComparison.Ordinal));
                var exactName = WebUtility.UrlDecode(query[2..]);
                Assert.StartsWith("!\"", exactName);
                Assert.EndsWith("\"", exactName);
                var name = exactName[2..^1];
                SearchNames.Add(name);
                if (SearchCancellation is { } cancellation)
                {
                    // Ensure the search observes cancellation through the throttled retry path.
                    var rateLimited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                    rateLimited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
                    cancellation.Cancel();
                    return rateLimited;
                }

                if (SearchFailureStatus is { } status
                    && (SearchFailureName is null || string.Equals(name, SearchFailureName, StringComparison.OrdinalIgnoreCase)))
                {
                    return new HttpResponseMessage(status);
                }

                if (!SearchResults.TryGetValue(name, out var result))
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new ScryfallSearchResponse([Cards.Single(card => card.Name == result)]))
                };
            }

            if (checkThrottle)
            {
                // The existing gate must be held while the HTTP transport runs. No timing assertion is needed.
                var gates = (IDictionary)typeof(ScryfallThrottle).GetField("Gates", BindingFlags.Static | BindingFlags.NonPublic)!
                    .GetValue(null)!;
                var gate = gates[ScryfallEndpoint.Collection];
                Assert.NotNull(gate);
                var semaphore = (SemaphoreSlim)gate.GetType().GetProperty("Semaphore")!.GetValue(gate)!;
                Assert.Equal(0, semaphore.CurrentCount);
            }

            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://api.scryfall.com/cards/collection", request.RequestUri!.AbsoluteUri);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var identifiers = json.RootElement.GetProperty("identifiers");
            BatchSizes.Add(identifiers.GetArrayLength());
            if (failFirstRequest && BatchSizes.Count == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            var cards = identifiers.EnumerateArray().Select(identifier => identifier.TryGetProperty("name", out var name)
                    ? Cards.FirstOrDefault(card => string.Equals(card.Name.Split(" // ", 2)[0],
                        CollectionAliases.GetValueOrDefault(name.GetString()!, name.GetString()!), StringComparison.OrdinalIgnoreCase))
                    : Cards.Single(card => card.SetCode == identifier.GetProperty("set").GetString()
                        && card.CollectorNumber == identifier.GetProperty("collector_number").GetString()))
                .OfType<ScryfallCard>().ToList();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new ScryfallCollectionResponse(cards, null))
            };
        }
    }

    private sealed class FixtureFacts(IReadOnlyDictionary<Guid, AgentCommandRunSpec.CardIdentity> cards)
        : IAgentCommanderFacts, IAgentCardFacts
    {
        /// <inheritdoc />
        public AgentCommanderFacts? GetFacts(Guid cardId) => null;

        /// <inheritdoc />
        public Task<IReadOnlyList<AgentCardFacts>?> ResolveAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AgentCardFacts>?>(ids.Select(id => new AgentCardFacts
            {
                CardId = id,
                Name = cards[id].Name
            }).ToArray());

        /// <inheritdoc />
        public Task<AgentCardRulings?> GetRulingsAsync(Guid canonicalId, CancellationToken cancellationToken) =>
            Task.FromResult<AgentCardRulings?>(null);
    }

    private sealed class RunRootProbe : IAgentRunRootProbe
    {
        /// <inheritdoc />
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }
}
