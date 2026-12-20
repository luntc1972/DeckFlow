using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Core.Modular;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Parsing;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Models;
using DeckFlow.Web.Models.DeckModules;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Modular;
using DeckFlow.Web.Services.Http;
using Polly.Registry;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.DataProtection;
using System.Text.Json;
using System.Text;
using DeckFlow.Web.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Covers baseline import, immutable command-zone preservation, manual alternative metadata
/// validation, and stateless no-persistence compilation in <see cref="DeckModulesPageService"/>.
/// </summary>
public sealed class DeckModulesPageServiceTests
{
    private static readonly IDataProtectionProvider DataProtectionProvider = Microsoft.AspNetCore.DataProtection.DataProtectionProvider.Create("DeckModulesPageServiceTests");
    private const string CommanderModxfieldText =
        "Commander\n1 Command Card\n\nDeck\n1 Sol Ring\n2 Forest\n\nMaybeboard\n1 Extra Card\n";

    [Fact]
    public async Task ImportAsync_RejectsEmptyPublicUrl()
    {
        var service = CreateService(CreateLoader());

        var result = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PublicUrl,
            Url = null,
        });

        Assert.False(result.Succeeded);
        Assert.Equal("A public deck URL is required.", result.ErrorMessage);
    }

    [Fact]
    public async Task ImportAsync_RejectsEmptyPasteText()
    {
        var service = CreateService(CreateLoader());

        var result = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PasteText,
            PasteText = "   ",
        });

        Assert.False(result.Succeeded);
        Assert.Equal("Pasted decklist text is required.", result.ErrorMessage);
    }

    [Fact]
    public async Task ImportAsync_RejectsOversizedPasteText()
    {
        var service = CreateService(CreateLoader());
        var oversizedText = new string('a', DeckModulesImportRequest.MaxPasteTextLength + 1);

        var result = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PasteText,
            PasteText = oversizedText,
        });

        Assert.False(result.Succeeded);
        Assert.Contains("maximum accepted length", result.ErrorMessage);
    }

    [Fact]
    public async Task ImportAsync_RejectsOversizedUrl()
    {
        var service = CreateService(CreateLoader());
        var oversizedUrl = "https://moxfield.com/decks/" + new string('a', DeckModulesImportRequest.MaxUrlLength);

        var result = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PublicUrl,
            Url = oversizedUrl,
        });

        Assert.False(result.Succeeded);
        Assert.Contains("maximum accepted length", result.ErrorMessage);
    }

    [Fact]
    public async Task ImportAsync_PasteWithoutCommanderHeader_ReturnsEmptyCommandZone()
    {
        var service = CreateService(CreateLoader());

        var result = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PasteText,
            PasteText = "1 Sol Ring\n1 Arcane Signet",
        });

        Assert.True(result.Succeeded);
        var viewModel = result.Value!;
        Assert.Empty(viewModel.CommandZone);
        Assert.Equal(2, viewModel.BaselineMainboardEntries.Count);
        Assert.Contains(viewModel.BaselineMainboardEntries, entry => entry.Name == "Sol Ring" && entry.Quantity == 1);
        Assert.Contains(viewModel.BaselineMainboardEntries, entry => entry.Name == "Arcane Signet" && entry.Quantity == 1);
    }

    [Fact]
    public async Task ImportAsync_PreservesCommandZoneAndReturnsMaybeboardOnlyInSwapPool()
    {
        var service = CreateService(CreateLoader());

        var result = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PasteText,
            PasteText = CommanderModxfieldText,
        });

        Assert.True(result.Succeeded);
        var viewModel = result.Value!;
        var commandZoneEntry = Assert.Single(viewModel.CommandZone);
        Assert.Equal("Command Card", commandZoneEntry.Name);
        Assert.Equal(1, commandZoneEntry.Quantity);
        Assert.Equal("commander", commandZoneEntry.Board, ignoreCase: true);

        Assert.Equal(2, viewModel.BaselineMainboardEntries.Count);
        Assert.Contains(viewModel.BaselineMainboardEntries, entry => entry.Name == "Sol Ring" && entry.Quantity == 1);
        Assert.Contains(viewModel.BaselineMainboardEntries, entry => entry.Name == "Forest" && entry.Quantity == 2);
        Assert.DoesNotContain(viewModel.BaselineMainboardEntries, entry => entry.Name == "Extra Card");
        var poolEntry = Assert.Single(viewModel.SwapPoolEntries);
        Assert.Equal(("Extra Card", 1, "maybeboard"), (poolEntry.Name, poolEntry.Quantity, poolEntry.Board));
        Assert.False(string.IsNullOrWhiteSpace(viewModel.BaselineToken));
        Assert.Null(viewModel.ImportNotice);
    }

    [Fact]
    public async Task ImportAsync_PasteWithSideboardAndMaybeboard_ReturnsBothInSwapPool()
    {
        var service = CreateService(CreateLoader());
        var result = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PasteText,
            PasteText = "Commander\n1 Command Card\n\nDeck\n1 Sol Ring\n2 Forest\n\n"
                + "Sideboard\n1 Zeta Side\n1 Able Side\n1 Mid Side\n\nMaybeboard\n2 Yak Maybe\n1 Bee Maybe\n",
        });

        Assert.True(result.Succeeded);
        var import = result.Value!;
        Assert.Equal(new[]
        {
            ("Zeta Side", 1, "sideboard"),
            ("Able Side", 1, "sideboard"),
            ("Mid Side", 1, "sideboard"),
            ("Yak Maybe", 2, "maybeboard"),
            ("Bee Maybe", 1, "maybeboard"),
        }, import.SwapPoolEntries.Select(entry => (entry.Name, entry.Quantity, entry.Board)));
        Assert.Equal(2, import.BaselineMainboardEntries.Count);
        Assert.Contains(import.BaselineMainboardEntries, entry => (entry.Name, entry.Quantity, entry.Board) == ("Sol Ring", 1, "mainboard"));
        Assert.Contains(import.BaselineMainboardEntries, entry => (entry.Name, entry.Quantity, entry.Board) == ("Forest", 2, "mainboard"));

        var protector = DataProtectionProvider.CreateProtector("DeckFlow.DeckModules.Baseline.v1").ToTimeLimitedDataProtector();
        var payload = protector.Unprotect(import.BaselineToken);
        using var document = JsonDocument.Parse(payload);
        Assert.Equal(new[] { "BaselineMainboardEntries", "CommandZone" },
            document.RootElement.EnumerateObject().Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal));
        Assert.All(import.SwapPoolEntries, entry => Assert.DoesNotContain(entry.Name, payload, StringComparison.Ordinal));

        var request = BuildMinimalTwoAlternativeRequest() with
        {
            BaselineToken = import.BaselineToken,
            CommandZone = import.CommandZone,
            BaselineMainboardEntries = import.BaselineMainboardEntries,
            CoreEntries = import.BaselineMainboardEntries,
        };
        var compiled = service.Compile(request);

        Assert.True(compiled.Succeeded);
        Assert.Equal(import.CommandZone.Select(entry => (entry.Name, entry.Quantity, entry.Board)),
            compiled.Value!.CommandZoneEntries.Select(entry => (entry.Name, entry.Quantity, entry.Board)));
        Assert.All(import.BaselineMainboardEntries, baseline => Assert.Contains(compiled.Value.MainboardEntries,
            entry => (entry.Name, entry.Quantity, entry.Board) == (baseline.Name, baseline.Quantity, baseline.Board)));
    }

    [Fact]
    public async Task ImportAsync_MoxfieldUrl_ReturnsSideboardAndMaybeboardInSwapPool()
    {
        var loader = CreateLoader(moxfieldImporter: new FakeMoxfieldDeckImporter(BuildUrlSwapPoolEntries()));

        await AssertUrlSwapPoolAsync(loader, "https://moxfield.com/decks/test");
    }

    [Fact]
    public async Task ImportAsync_ArchidektUrl_ReturnsSideboardAndMaybeboardInSwapPool()
    {
        var loader = CreateLoader(archidektImporter: new FakeArchidektDeckImporter(BuildUrlSwapPoolEntries()));

        await AssertUrlSwapPoolAsync(loader, "https://archidekt.com/decks/123/test");
    }

    [Fact]
    public async Task ImportAsync_FallbackNotice_IsForwardedWithEmptySwapPool()
    {
        const string spellbookResponse = """
            {
                "commanders": [{ "card": "Command Card", "quantity": 1 }],
                "main": [{ "card": "Sol Ring", "quantity": 1 }],
                "sideboard": [{ "card": "Arcane Signet", "quantity": 1 }],
                "maybeboard": [{ "card": "Lightning Bolt", "quantity": 1 }]
            }
            """;
        var services = new ServiceCollection();
        services.AddDeckFlowResiliencePipelines();
        using var serviceProvider = services.BuildServiceProvider();
        var importer = new MoxfieldApiDeckImporter(
            serviceProvider.GetRequiredService<ResiliencePipelineProvider<string>>(),
            executeAsync: (request, _) =>
            Task.FromResult(request.Resource.StartsWith("https://backend.commanderspellbook.com/", StringComparison.Ordinal)
                ? new RestResponse
                {
                    StatusCode = HttpStatusCode.OK,
                    ResponseStatus = ResponseStatus.Completed,
                    IsSuccessStatusCode = true,
                    Content = spellbookResponse,
                }
                : new RestResponse
                {
                    StatusCode = HttpStatusCode.Forbidden,
                    ResponseStatus = ResponseStatus.Completed,
                }));
        var loader = CreateLoader(moxfieldImporter: importer);

        var result = await CreateService(loader).ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PublicUrl,
            Url = "https://moxfield.com/decks/test",
        });

        Assert.True(result.Succeeded);
        Assert.Contains("Commander Spellbook fallback", result.Value!.ImportNotice);
        Assert.Equal("Command Card", Assert.Single(result.Value.CommandZone).Name);
        Assert.Equal("Sol Ring", Assert.Single(result.Value.BaselineMainboardEntries).Name);
        Assert.Empty(result.Value.SwapPoolEntries);
    }

    [Fact]
    public async Task ImportAsync_OtherBoards_AreInNeitherBaselineNorSwapPool()
    {
        var loader = new FakeDeckEntryLoader(_ => Task.FromResult(new DeckSourceLoadResult(
            new List<DeckEntry>
            {
                Entry("Command Card", 1, "commander"),
                Entry("Sol Ring", 1),
                Entry("Treasure", 1, "tokens"),
            },
            null)));

        var result = await CreateService(loader).ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PublicUrl,
            Url = "https://moxfield.com/decks/test",
        });

        Assert.True(result.Succeeded);
        Assert.Equal("Sol Ring", Assert.Single(result.Value!.BaselineMainboardEntries).Name);
        Assert.Empty(result.Value.SwapPoolEntries);
    }

    [Fact]
    public async Task Compile_PoolLargerThan100_CompilesEachAlternativeToExactly100()
    {
        var service = CreateService(CreateLoader());
        var import = await ImportPoolFixtureAsync(service);
        Assert.Single(import.CommandZone);
        Assert.Equal(99, import.BaselineMainboardEntries.Count);
        Assert.Equal(19, import.SwapPoolEntries.Count);
        var request = BuildPoolRequest(import);

        var alternativeA = service.Compile(request);
        var alternativeB = service.Compile(request with { SelectedAlternativeId = "alt-b" });

        foreach (var result in new[] { alternativeA, alternativeB })
        {
            Assert.True(result.Succeeded);
            var compiled = result.Value!;
            Assert.Equal(100, compiled.TotalCardCount);
            Assert.True(compiled.IsStructurallyValid);
            Assert.DoesNotContain(compiled.Diagnostics, diagnostic => diagnostic.Rule is
                ModularDeckDiagnosticRule.TotalCardCount or ModularDeckDiagnosticRule.Overlap or ModularDeckDiagnosticRule.UnequalStrategySize);
        }

        Assert.Empty(alternativeA.Value!.SwapPlan.ToAdd);
        Assert.Empty(alternativeA.Value.SwapPlan.ToRemove);
        Assert.Equal(import.SwapPoolEntries.Select(entry => entry.Name).OrderBy(name => name, StringComparer.Ordinal),
            alternativeB.Value!.SwapPlan.ToAdd.Select(entry => entry.Name).OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal(import.BaselineMainboardEntries.Where(entry => entry.Name.StartsWith("Alpha ", StringComparison.Ordinal))
                .Select(entry => entry.Name).OrderBy(name => name, StringComparer.Ordinal),
            alternativeB.Value.SwapPlan.ToRemove.Select(entry => entry.Name).OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Compile_SwapCardPlacedTwice_ReportsTotal101AndIsNotStructurallyValid()
    {
        var service = CreateService(CreateLoader());
        var import = await ImportPoolFixtureAsync(service, includeO6Duplicate: true);
        var request = BuildPoolRequest(import);
        var duplicate = Assert.Single(import.SwapPoolEntries, entry => entry.Name == "Core Card 01");
        Assert.Equal("sideboard", duplicate.Board);

        var result = service.Compile(request with { CoreEntries = request.CoreEntries.Append(duplicate).ToArray() });

        Assert.True(result.Succeeded);
        var compiled = result.Value!;
        Assert.Equal(101, compiled.TotalCardCount);
        Assert.Contains(compiled.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.TotalCardCount);
        Assert.False(compiled.IsStructurallyValid);
        Assert.Contains(compiled.SwapPlan.ToAdd, entry => entry.Name == "Core Card 01" && entry.Quantity == 1);
    }

    [Fact]
    public void ImportViewModel_SerializesSwapPoolEntriesAsCamelCaseWithBoard()
    {
        var import = new DeckModulesViewModel
        {
            BaselineToken = "baseline-token",
            CommandZone = new[] { Entry("Command Card", 1, "commander") },
            BaselineMainboardEntries = new[] { Entry("Sol Ring", 1) },
            SwapPoolEntries = new[] { Entry("Zeta Side", 1, "sideboard") },
        };

        var json = JsonSerializer.Serialize(import, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var poolEntry = Assert.Single(root.GetProperty("swapPoolEntries").EnumerateArray());
        Assert.Equal("sideboard", poolEntry.GetProperty("board").GetString());
        var baselineEntry = Assert.Single(root.GetProperty("baselineMainboardEntries").EnumerateArray());
        Assert.Equal("mainboard", baselineEntry.GetProperty("board").GetString());
    }

    [Fact]
    public async Task ImportAsync_BaselineTokenRoundTripsThroughCompile()
    {
        var service = CreateService(CreateLoader());
        var import = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PasteText,
            PasteText = CommanderModxfieldText,
        });
        var request = BuildMinimalTwoAlternativeRequest() with
        {
            BaselineToken = import.Value!.BaselineToken,
            CommandZone = import.Value.CommandZone,
            BaselineMainboardEntries = import.Value.BaselineMainboardEntries,
        };

        var result = service.Compile(request);

        Assert.True(import.Succeeded);
        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task ImportAsync_BaselineTokenRoundTripPreservesDisplayNames()
    {
        var service = CreateService(CreateLoader());
        var import = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PasteText,
            PasteText = "Commander\n1 Krenko's Command\n\nDeck\n1 Mystic Remora\n",
        });
        var request = BuildMinimalTwoAlternativeRequest() with
        {
            BaselineToken = import.Value!.BaselineToken,
            CommandZone = import.Value.CommandZone,
            BaselineMainboardEntries = import.Value.BaselineMainboardEntries,
            Alternatives = BuildMinimalTwoAlternativeRequest().Alternatives
                .Select(alternative => alternative with
                {
                    MainboardEntries = new[] { Entry("Mystic Remora", 1) },
                }).ToArray(),
        };

        var result = service.Compile(request);

        Assert.True(import.Succeeded);
        Assert.True(result.Succeeded);
        Assert.Equal("Krenko's Command", Assert.Single(result.Value!.CommandZoneEntries).Name);
        Assert.Contains(result.Value.MainboardEntries, entry => entry.Name == "Mystic Remora");
        Assert.Contains(result.Value.Entries, entry => entry.Name == "Mystic Remora");
    }

    [Fact]
    public async Task ImportAsync_LoadsBaselineFromPublicUrlThroughEstablishedLoader()
    {
        var entries = new List<DeckEntry>
        {
            Entry("Command Card", 1, "commander"),
            Entry("Sol Ring", 1),
        };
        var loader = new DeckEntryLoader(
            new FakeMoxfieldDeckImporter(entries),
            new FakeArchidektDeckImporter(new List<DeckEntry>()),
            new MoxfieldParser(),
            new ArchidektParser());
        var service = CreateService(loader);

        var result = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PublicUrl,
            Url = "https://moxfield.com/decks/test",
        });

        Assert.True(result.Succeeded);
        Assert.Single(result.Value!.CommandZone);
        Assert.Single(result.Value.BaselineMainboardEntries);
    }

    [Fact]
    public async Task ImportAsync_DoesNotRetainStateBetweenCalls()
    {
        var service = CreateService(CreateLoader());

        var first = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PasteText,
            PasteText = "Commander\n1 First Commander\n\nDeck\n1 Sol Ring\n",
        });
        var second = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PasteText,
            PasteText = "Commander\n1 Second Commander\n\nDeck\n1 Lotus Petal\n",
        });

        Assert.Equal("First Commander", first.Value!.CommandZone.Single().Name);
        Assert.Equal("Second Commander", second.Value!.CommandZone.Single().Name);
    }

    [Fact]
    public async Task ImportAsync_MapsUpstreamHttpFailureToFriendlyMessage()
    {
        var loader = new FakeDeckEntryLoader(_ => throw new HttpRequestException(
            "Moxfield API deck test returned 500 Internal Server Error: boom",
            null,
            HttpStatusCode.InternalServerError));
        var service = CreateService(loader);

        var result = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PublicUrl,
            Url = "https://moxfield.com/decks/test",
        });

        Assert.False(result.Succeeded);
        Assert.Equal("Moxfield returned HTTP 500. Try again shortly.", result.ErrorMessage);
    }

    [Fact]
    public async Task ImportAsync_MapsUnrecognizedInputToActionableValidationError()
    {
        var loader = new FakeDeckEntryLoader(_ => throw new InvalidOperationException(
            "The submitted deck was not recognized as a Moxfield URL, Archidekt URL, or a Moxfield, Archidekt, or MTG Arena deck export."));
        var service = CreateService(loader);

        var result = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PasteText,
            PasteText = "not a real deck export",
        });

        Assert.False(result.Succeeded);
        Assert.Contains("not recognized", result.ErrorMessage);
    }

    [Fact]
    public void Compile_ReturnsVerifiedLegalConfigurationWhenAllFactsAreResolved()
    {
        var commandZone = new[] { Entry("Command Card", 1, "commander") };
        var coreEntries = new[] { Entry("Sol Ring", 1), Entry("Basic Land", 97) };
        var alternativeA = new DeckModulesAlternativeInput
        {
            Id = "alt-a",
            Name = "Alt A",
            Profile = DeckModulesProfile.Casual,
            PlayPlan = "Ramp into big threats and win with combat damage.",
            MainboardEntries = new[] { Entry("Alt A Card", 1) },
        };
        var alternativeB = new DeckModulesAlternativeInput
        {
            Id = "alt-b",
            Name = "Alt B",
            Profile = DeckModulesProfile.Cedh,
            PlayPlan = "Assemble the combo as early as turn three.",
            MainboardEntries = new[] { Entry("Alt B Card", 1) },
        };

        var catalog = new FakeLegalityCatalog(new Dictionary<string, ModularCardLegalityFacts>(StringComparer.OrdinalIgnoreCase)
        {
            [CardNormalizer.Normalize("Command Card")] = ColorlessFacts(),
            [CardNormalizer.Normalize("Sol Ring")] = ColorlessFacts(),
            [CardNormalizer.Normalize("Basic Land")] = ColorlessFacts(isSingletonExempt: true),
            [CardNormalizer.Normalize("Alt A Card")] = ColorlessFacts(),
        });
        var service = CreateService(CreateLoader(), catalog);

        var request = new DeckModulesCompilationRequest
        {
            BaselineToken = CreateBaselineToken(commandZone, coreEntries),
            CommandZone = commandZone,
            BaselineMainboardEntries = coreEntries,
            CoreEntries = coreEntries,
            Alternatives = new[] { alternativeA, alternativeB },
            SelectedAlternativeId = "alt-a",
        };

        var result = service.Compile(request);

        Assert.True(result.Succeeded);
        var compiled = result.Value!;
        Assert.True(compiled.IsStructurallyValid);
        Assert.True(compiled.IsVerifiedLegal);
        Assert.Empty(compiled.Diagnostics);
        Assert.Equal(100, compiled.TotalCardCount);
        Assert.Equal("Alt A", compiled.SelectedStrategyName);
        Assert.Contains(compiled.Entries, entry => entry.Name == "Command Card" && entry.Board.Equals("commander", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(compiled.Entries, entry => entry.Name == "Basic Land" && entry.Quantity == 97);
    }

    [Fact]
    public async Task CompileAsync_IllegalCards_NamesEachUnderItsOwnDiagnostic()
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            AnswerEverything = true,
            Overrides = new Dictionary<string, ScryfallCard>
            {
                ["Red Commander"] = FakeScryfallLegalityResolver.CreateCard("Red Commander", "Legendary Creature", "legal", colorIdentity: ["R"]),
                ["Black Lotus"] = FakeScryfallLegalityResolver.CreateCard("Black Lotus", "Artifact", "banned"),
                ["Counterspell"] = FakeScryfallLegalityResolver.CreateCard("Counterspell", "Instant", "legal", colorIdentity: ["U"]),
                ["Lightning Bolt"] = FakeScryfallLegalityResolver.CreateCard("Lightning Bolt", "Instant", "legal", colorIdentity: ["R"]),
                ["Mountain"] = FakeScryfallLegalityResolver.CreateCard("Mountain", "Basic Land — Mountain", "legal", colorIdentity: ["R"]),
            },
        };
        var service = CreateLegalityService(upstream);
        var commandZone = new[] { Entry("Red Commander", 1, "commander") };
        var coreEntries = new[] { Entry("Black Lotus", 1), Entry("Counterspell", 1), Entry("Lightning Bolt", 2), Entry("Mountain", 20) };
        var request = new DeckModulesCompilationRequest
        {
            BaselineToken = CreateBaselineToken(commandZone, coreEntries),
            CommandZone = commandZone,
            BaselineMainboardEntries = coreEntries,
            CoreEntries = coreEntries,
            Alternatives = new[] { MinimalAlternative("alt-a", "Alt A"), MinimalAlternative("alt-b", "Alt B") },
            SelectedAlternativeId = "alt-a",
        };

        var result = await service.CompileAsync(request);

        Assert.True(result.Succeeded);
        var diagnostics = result.Value!.Diagnostics;
        Assert.Equal(new[] { "Black Lotus" }, Assert.Single(diagnostics, d => d.Rule == ModularDeckDiagnosticRule.BannedCard).AffectedIdentifiers);
        Assert.Equal(new[] { "Counterspell" }, Assert.Single(diagnostics, d => d.Rule == ModularDeckDiagnosticRule.ColorIdentity).AffectedIdentifiers);
        Assert.Equal(new[] { "Lightning Bolt" }, Assert.Single(diagnostics, d => d.Rule == ModularDeckDiagnosticRule.Singleton).AffectedIdentifiers);
        Assert.DoesNotContain(diagnostics, d => d.Rule == ModularDeckDiagnosticRule.UnverifiableCardFacts);
    }

    [Fact]
    public async Task CompileAsync_UpToNCardOverCap_NamesItUnderSingleton()
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            AnswerEverything = true,
            Overrides = new Dictionary<string, ScryfallCard>
            {
                ["Red Commander"] = FakeScryfallLegalityResolver.CreateCard("Red Commander", "Legendary Creature", "legal", colorIdentity: ["R"]),
                ["Seven Dwarves"] = FakeScryfallLegalityResolver.CreateCard("Seven Dwarves", "Creature — Dwarf", "legal",
                    "A deck can have up to seven cards named Seven Dwarves.", ["R"]),
            },
        };
        var service = CreateLegalityService(upstream);
        var commandZone = new[] { Entry("Red Commander", 1, "commander") };
        var coreEntries = new[] { Entry("Seven Dwarves", 8) };
        var request = new DeckModulesCompilationRequest
        {
            BaselineToken = CreateBaselineToken(commandZone, coreEntries),
            CommandZone = commandZone,
            BaselineMainboardEntries = coreEntries,
            CoreEntries = coreEntries,
            Alternatives = new[] { MinimalAlternative("alt-a", "Alt A"), MinimalAlternative("alt-b", "Alt B") },
            SelectedAlternativeId = "alt-a",
        };

        var result = await service.CompileAsync(request);

        Assert.True(result.Succeeded);
        Assert.Equal(new[] { "Seven Dwarves" }, Assert.Single(result.Value!.Diagnostics, d => d.Rule == ModularDeckDiagnosticRule.Singleton).AffectedIdentifiers);
    }

    [Fact]
    public async Task CompileAsync_UpToNCardAtCap_IsNotFlagged()
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            AnswerEverything = true,
            Overrides = new Dictionary<string, ScryfallCard>
            {
                ["Red Commander"] = FakeScryfallLegalityResolver.CreateCard("Red Commander", "Legendary Creature", "legal", colorIdentity: ["R"]),
                ["Seven Dwarves"] = FakeScryfallLegalityResolver.CreateCard("Seven Dwarves", "Creature — Dwarf", "legal",
                    "A deck can have up to seven cards named Seven Dwarves.", ["R"]),
            },
        };
        var service = CreateLegalityService(upstream);
        var commandZone = new[] { Entry("Red Commander", 1, "commander") };
        var coreEntries = new[] { Entry("Seven Dwarves", 7) };
        var request = new DeckModulesCompilationRequest
        {
            BaselineToken = CreateBaselineToken(commandZone, coreEntries),
            CommandZone = commandZone,
            BaselineMainboardEntries = coreEntries,
            CoreEntries = coreEntries,
            Alternatives = new[] { MinimalAlternative("alt-a", "Alt A"), MinimalAlternative("alt-b", "Alt B") },
            SelectedAlternativeId = "alt-a",
        };

        var result = await service.CompileAsync(request);

        Assert.True(result.Succeeded);
        Assert.DoesNotContain(result.Value!.Diagnostics, d => d.Rule == ModularDeckDiagnosticRule.Singleton);
    }

    [Fact]
    public async Task CompileAsync_LegalHundredCardConfigurationFromLargerPool_IsVerifiedLegal()
    {
        var upstream = new FakeScryfallLegalityResolver { AnswerEverything = true };
        var service = CreateLegalityService(upstream);
        var import = await ImportPoolFixtureAsync(service);

        var result = await service.CompileAsync(BuildPoolRequest(import));

        Assert.True(result.Succeeded);
        var compiled = result.Value!;
        Assert.True(compiled.IsVerifiedLegal);
        Assert.Empty(compiled.Diagnostics);
        Assert.Equal(100, compiled.TotalCardCount);
        Assert.Equal(2, upstream.Requests.Count);
        Assert.Equal(75, upstream.Requests[0].Length);
        Assert.Equal(25, upstream.Requests[1].Length);
    }

    [Fact]
    public async Task CompileAsync_UnverifiableCommander_ReportsColorIdentityUnchecked()
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            AnswerEverything = true,
            NotFound = ["Red Commander"],
            Overrides = new Dictionary<string, ScryfallCard>
            {
                ["Counterspell"] = FakeScryfallLegalityResolver.CreateCard("Counterspell", "Instant", "legal", colorIdentity: ["U"]),
            },
        };
        var service = CreateLegalityService(upstream);
        var commandZone = new[] { Entry("Red Commander", 1, "commander") };
        var coreEntries = new[] { Entry("Counterspell", 1) };
        var request = new DeckModulesCompilationRequest
        {
            BaselineToken = CreateBaselineToken(commandZone, coreEntries),
            CommandZone = commandZone,
            BaselineMainboardEntries = coreEntries,
            CoreEntries = coreEntries,
            Alternatives = new[] { MinimalAlternative("alt-a", "Alt A"), MinimalAlternative("alt-b", "Alt B") },
            SelectedAlternativeId = "alt-a",
        };

        var result = await service.CompileAsync(request);

        Assert.True(result.Succeeded);
        var diagnostics = result.Value!.Diagnostics;
        Assert.Equal(new[] { "Red Commander" }, Assert.Single(diagnostics, d => d.Rule == ModularDeckDiagnosticRule.UnverifiableCardFacts).AffectedIdentifiers);
        Assert.Equal(new[] { "Red Commander" }, Assert.Single(diagnostics, d => d.Rule == ModularDeckDiagnosticRule.ColorIdentityUnchecked).AffectedIdentifiers);
        Assert.DoesNotContain(diagnostics, d => d.Rule == ModularDeckDiagnosticRule.ColorIdentity);
    }

    [Fact]
    public void Compile_Sync_NeverCallsTheResolver()
    {
        var upstream = new FakeScryfallLegalityResolver { AnswerEverything = true };
        var resolver = new CountingModularCardLegalityResolver(new ModularCardLegalityResolver(upstream, NullLogger<ModularCardLegalityResolver>.Instance));
        var service = CreateService(CreateLoader(), legalityResolver: resolver);

        var result = service.Compile(BuildMinimalTwoAlternativeRequest());

        Assert.True(result.Succeeded);
        Assert.Equal(0, resolver.CallCount);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task CompileAsync_BannedCardFromScryfall_NamesItUnderBannedCard()
    {
        var upstream = new FakeScryfallLegalityResolver { AnswerEverything = false };
        var service = CreateLegalityService(upstream);

        var result = await service.CompileAsync(BuildMinimalTwoAlternativeRequest());

        Assert.True(result.Succeeded);
        var banned = Assert.Single(result.Value!.Diagnostics, d => d.Rule == ModularDeckDiagnosticRule.BannedCard);
        Assert.Equal(new[] { "Alt A Card" }, banned.AffectedIdentifiers);
        Assert.DoesNotContain(result.Value.Diagnostics, d => d.Rule == ModularDeckDiagnosticRule.UnverifiableCardFacts);
        Assert.Equal(new[] { "Command Card", "Alt A Card" }, Assert.Single(upstream.Requests));
    }

    [Fact]
    public async Task CompileAsync_ServiceBuiltFromDi_ResolvesThroughRegisteredResolver()
    {
        var upstream = new FakeScryfallLegalityResolver { AnswerEverything = false };
        using var provider = BuildLegalityServiceProvider(upstream, true);
        using var scope = provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IDeckModulesPageService>();

        var result = await service.CompileAsync(BuildMinimalTwoAlternativeRequest());

        Assert.True(result.Succeeded);
        Assert.Equal(new[] { "Command Card", "Alt A Card" }, Assert.Single(upstream.Requests));
        Assert.Contains(result.Value!.Diagnostics, d => d.Rule == ModularDeckDiagnosticRule.BannedCard);
        Assert.DoesNotContain(result.Value.Diagnostics, d => d.Rule == ModularDeckDiagnosticRule.UnverifiableCardFacts);
    }

    [Fact]
    public async Task CompileAsync_ServiceBuiltFromDiWithLookupDisabled_MakesNoUpstreamCall()
    {
        var upstream = new FakeScryfallLegalityResolver { AnswerEverything = false };
        using var provider = BuildLegalityServiceProvider(upstream, false);
        using var scope = provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IDeckModulesPageService>();

        var result = await service.CompileAsync(BuildMinimalTwoAlternativeRequest());

        Assert.True(result.Succeeded);
        Assert.Empty(upstream.Requests);
        var diagnostic = Assert.Single(result.Value!.Diagnostics, d => d.Rule == ModularDeckDiagnosticRule.UnverifiableCardFacts);
        Assert.Equal(new[] { "Alt A Card", "Command Card" }, diagnostic.AffectedIdentifiers.OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public async Task CompileAsync_ServiceBuiltFromDiWithLookupDisabled_SetsLegalityLookupDisabled()
    {
        var upstream = new FakeScryfallLegalityResolver { AnswerEverything = false };
        using var provider = BuildLegalityServiceProvider(upstream, false);
        using var scope = provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IDeckModulesPageService>();

        var result = await service.CompileAsync(BuildMinimalTwoAlternativeRequest());

        Assert.True(result.Succeeded);
        Assert.True(result.Value!.LegalityLookupDisabled);
        AssertUnverifiableNames(result.Value, result.Value.Entries.Select(entry => entry.Name));
    }

    [Fact]
    public async Task CompileAsync_ServiceBuiltFromDiWithLookupEnabled_LegalityLookupDisabledIsFalse()
    {
        var upstream = new FakeScryfallLegalityResolver { AnswerEverything = true };
        using var provider = BuildLegalityServiceProvider(upstream, true);
        using var scope = provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IDeckModulesPageService>();

        var result = await service.CompileAsync(BuildMinimalTwoAlternativeRequest());

        Assert.True(result.Succeeded);
        Assert.False(result.Value!.LegalityLookupDisabled);
    }

    [Fact]
    public void Compile_WithStaticCatalog_LegalityLookupDisabledIsFalse()
    {
        var catalog = new FakeLegalityCatalog(new Dictionary<string, ModularCardLegalityFacts>(StringComparer.OrdinalIgnoreCase)
        {
            [CardNormalizer.Normalize("Command Card")] = ColorlessFacts(),
            [CardNormalizer.Normalize("Alt A Card")] = ColorlessFacts(),
        });
        var service = CreateService(CreateLoader(), catalog);

        var result = service.Compile(BuildMinimalTwoAlternativeRequest());

        Assert.True(result.Succeeded);
        Assert.False(result.Value!.LegalityLookupDisabled);
    }

    [Fact]
    public void Compile_WithResolverRegistered_LegalityLookupDisabledIsFalse()
    {
        var upstream = new FakeScryfallLegalityResolver { AnswerEverything = true };
        using var provider = BuildLegalityServiceProvider(upstream, true);
        using var scope = provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IDeckModulesPageService>();

        var result = service.Compile(BuildMinimalTwoAlternativeRequest());

        Assert.True(result.Succeeded);
        Assert.False(result.Value!.LegalityLookupDisabled);
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task CompileAsync_ScryfallThrows_SucceedsAndNamesEveryCompiledCard()
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (_, _, _) => throw new HttpRequestException("Scryfall unavailable"),
        };
        var service = CreateLegalityService(upstream);
        var request = BuildMinimalTwoAlternativeRequest();

        var result = await service.CompileAsync(request);
        var synchronous = service.Compile(request);

        Assert.True(result.Succeeded);
        Assert.True(synchronous.Succeeded);
        Assert.Equal(synchronous.Value!.IsStructurallyValid, result.Value!.IsStructurallyValid);
        AssertUnverifiableNames(result.Value, result.Value.Entries.Select(entry => entry.Name));
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task Export_RealPageServiceWithFailingScryfall_DownloadNamesEveryCardUnverifiable()
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (_, _, _) => throw new HttpRequestException("Scryfall unavailable"),
        };
        var service = CreateLegalityService(upstream);
        var import = await ImportPoolFixtureAsync(service);
        var controller = new DeckModulesController(service, NullLogger<DeckModulesController>.Instance, new UnusedAnalysisService(), new PacketSessionCache(), new ConfigurationDeltaService())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var file = Assert.IsType<FileContentResult>(await controller.Export(BuildPoolRequest(import), CancellationToken.None));
        var text = Encoding.UTF8.GetString(file.FileContents).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains("== Legality ==", text, StringComparison.Ordinal);
        var line = Assert.Single(text.Split('\n'), line => line.StartsWith("Legality could not be verified for 100 cards", StringComparison.Ordinal));
        foreach (var entry in import.CommandZone.Concat(import.BaselineMainboardEntries))
        {
            Assert.Contains(entry.Name, line, StringComparison.Ordinal);
        }

        Assert.NotEmpty(upstream.Requests);
    }

    // Why: Export never analyzes.
    private sealed class UnusedAnalysisService : IConfigurationAnalysisService
    {
        public Task<DeckModulesServiceResult<ConfigurationAnalysisResult>> AnalyzeAsync(
            ConfigurationAnalysisRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task CompileAsync_ScryfallReturns500_SucceedsAndNamesEveryCompiledCard()
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (request, _, _) => Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.InternalServerError,
            }),
        };
        var service = CreateLegalityService(upstream);
        var request = BuildMinimalTwoAlternativeRequest();

        var result = await service.CompileAsync(request);

        Assert.True(result.Succeeded);
        AssertUnverifiableNames(result.Value!, result.Value!.Entries.Select(entry => entry.Name));
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task CompileAsync_PartialChunkFailure_NamesExactlyTheUnresolvedCards()
    {
        var upstream = new FakeScryfallLegalityResolver
        {
            Respond = (request, names, call) => Task.FromResult(call == 1
                ? FakeScryfallLegalityResolver.LegalResponse(request, names)
                : new RestResponse<ScryfallCollectionResponse>(request) { StatusCode = HttpStatusCode.InternalServerError }),
        };
        var service = CreateLegalityService(upstream);
        var import = await ImportPoolFixtureAsync(service);

        var result = await service.CompileAsync(BuildPoolRequest(import));

        Assert.True(result.Succeeded);
        Assert.Equal(100, result.Value!.TotalCardCount);
        Assert.Equal(2, upstream.Requests.Count);
        Assert.Equal(75, upstream.Requests[0].Length);
        Assert.Equal(25, upstream.Requests[1].Length);
        var names = result.Value.Entries.Select(entry => entry.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(names.Take(75), upstream.Requests[0]);
        Assert.Equal(names.Skip(75), upstream.Requests[1]);
        AssertUnverifiableNames(result.Value, upstream.Requests[1]);
    }

    [Fact]
    public async Task CompileAsync_BudgetExceeded_ReturnsWithinBudgetAndNamesUnresolved()
    {
        using var caller = new CancellationTokenSource();
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch, useManualTimers: true);
        var admitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var upstream = new FakeScryfallLegalityResolver { WaitForCancellation = true, OnRequestAdmitted = () => admitted.TrySetResult() };
        var resolver = new ModularCardLegalityResolver(upstream, NullLogger<ModularCardLegalityResolver>.Instance,
            timeProvider: clock, lookupBudget: TimeSpan.FromMilliseconds(100));
        var service = CreateService(CreateLoader(), legalityResolver: resolver);
        var compile = service.CompileAsync(BuildMinimalTwoAlternativeRequest(), caller.Token);
        try
        {
            // Why: advance the manual clock only once the lookup is admitted, so the budget timer is already armed.
            await admitted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            clock.Advance(TimeSpan.FromMilliseconds(100));
            var result = await compile.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(result.Succeeded);
            AssertUnverifiableNames(result.Value!, result.Value!.Entries.Select(entry => entry.Name));
            Assert.Single(upstream.Requests);
        }
        finally
        {
            caller.Cancel();
        }
    }

    [Fact]
    public async Task CompileAsync_ResolverThrows_FallsBackToUnverifiable()
    {
        var service = CreateService(CreateLoader(), legalityResolver: new ThrowingModularCardLegalityResolver());

        var result = await service.CompileAsync(BuildMinimalTwoAlternativeRequest());

        Assert.True(result.Succeeded);
        AssertUnverifiableNames(result.Value!, result.Value!.Entries.Select(entry => entry.Name));
    }

    [Fact]
    public async Task CompileAsync_SecondCompileOfSameConfiguration_MakesNoFurtherUpstreamCall()
    {
        var upstream = new FakeScryfallLegalityResolver { AnswerEverything = false };
        var service = CreateLegalityService(upstream);
        var request = BuildMinimalTwoAlternativeRequest();

        var first = await service.CompileAsync(request);
        Assert.True(first.Succeeded);
        Assert.Single(upstream.Requests);
        var second = await service.CompileAsync(request);

        Assert.True(second.Succeeded);
        Assert.Single(upstream.Requests);
        Assert.DoesNotContain(second.Value!.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.UnverifiableCardFacts);
        Assert.Equal(JsonSerializer.Serialize(first.Value), JsonSerializer.Serialize(second.Value));
    }

    private static void AssertUnverifiableNames(DeckModulesCompilationViewModel compiled, IEnumerable<string> names)
    {
        var expected = names.Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(name => name, StringComparer.Ordinal);
        var diagnostic = Assert.Single(compiled.Diagnostics, d => d.Rule == ModularDeckDiagnosticRule.UnverifiableCardFacts);
        Assert.Equal(expected, diagnostic.AffectedIdentifiers);
    }

    private static ServiceProvider BuildLegalityServiceProvider(FakeScryfallLegalityResolver upstream, bool lookupEnabled)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(DataProtectionProvider);
        services.AddSingleton<IDeckEntryLoader>(CreateLoader());
        services.AddSingleton<IScryfallCardResolver>(upstream);
        services.AddScoped<IDeckModulesPageService, DeckModulesPageService>();
        services.AddDeckFlowDeckModulesLegalityServices(lookupEnabled);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task CompileAsync_WithoutResolver_MatchesSynchronousCompile()
    {
        var service = CreateService(CreateLoader());
        var request = BuildMinimalTwoAlternativeRequest();

        var synchronous = service.Compile(request);
        var asynchronous = await service.CompileAsync(request);

        Assert.Equal(synchronous.Succeeded, asynchronous.Succeeded);
        Assert.Equal(JsonSerializer.Serialize(synchronous.Value), JsonSerializer.Serialize(asynchronous.Value));
    }

    [Fact]
    public void Compile_ReportsUnverifiableFactsWhenNoLegalityCatalogIsInjected()
    {
        var request = BuildMinimalTwoAlternativeRequest();
        var service = CreateService(CreateLoader());

        var result = service.Compile(request);

        Assert.True(result.Succeeded);
        Assert.False(result.Value!.IsVerifiedLegal);
        Assert.Contains(result.Value.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.UnverifiableCardFacts);
    }

    [Fact]
    public void Compile_RejectsWhenCommandZoneDivergesFromProtectedBaseline()
    {
        var request = BuildMinimalTwoAlternativeRequest();
        var tamperedCommandZone = new[] { Entry("Command Card", 2, "commander") };
        var tamperedRequest = request with { CommandZone = tamperedCommandZone };
        var service = CreateService(CreateLoader());

        var result = service.Compile(tamperedRequest);

        Assert.False(result.Succeeded);
        Assert.Contains("baseline no longer matches", result.ErrorMessage);
    }

    [Fact]
    public void Compile_RejectsTamperedTokenSignature()
    {
        var request = BuildMinimalTwoAlternativeRequest();
        var token = request.BaselineToken;
        var tamperedToken = token[..^1] + (token[^1] == 'A' ? "B" : "A");
        var service = CreateService(CreateLoader());

        var result = service.Compile(request with { BaselineToken = tamperedToken });

        Assert.False(result.Succeeded);
        Assert.Equal("Your Deck Modules session has expired or is invalid. Re-import the deck to continue.", result.ErrorMessage);
    }

    [Fact]
    public void Compile_RejectsTamperedTokenPayload()
    {
        var request = BuildMinimalTwoAlternativeRequest();
        var token = DataProtectionProvider.CreateProtector("DeckFlow.DeckModules.Baseline.v1")
            .ToTimeLimitedDataProtector()
            .Protect("{}", TimeProvider.System.GetUtcNow().AddMinutes(30));
        var service = CreateService(CreateLoader());

        var result = service.Compile(request with { BaselineToken = token });

        Assert.False(result.Succeeded);
        Assert.Equal("Your Deck Modules session has expired or is invalid. Re-import the deck to continue.", result.ErrorMessage);
    }

    [Fact]
    public async Task Compile_RejectsExpiredToken()
    {
        var service = CreateService(
            CreateLoader(),
            timeProvider: new FixedTimeProvider(TimeProvider.System.GetUtcNow().AddHours(-1)));
        var import = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PasteText,
            PasteText = CommanderModxfieldText,
        });
        var request = BuildMinimalTwoAlternativeRequest() with
        {
            BaselineToken = import.Value!.BaselineToken,
            CommandZone = import.Value.CommandZone,
            BaselineMainboardEntries = import.Value.BaselineMainboardEntries,
        };

        var result = service.Compile(request);

        Assert.False(result.Succeeded);
        Assert.Equal("Your Deck Modules session has expired or is invalid. Re-import the deck to continue.", result.ErrorMessage);
    }

    [Fact]
    public void Compile_RejectsMismatchedProtectedBaselineMainboard()
    {
        var request = BuildMinimalTwoAlternativeRequest() with
        {
            BaselineMainboardEntries = new[] { Entry("Sol Ring", 1) },
        };
        var service = CreateService(CreateLoader());

        var result = service.Compile(request);

        Assert.False(result.Succeeded);
        Assert.Contains("baseline no longer matches", result.ErrorMessage);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void Compile_RejectsAlternativeCountOutsideBounds(int alternativeCount)
    {
        var alternatives = Enumerable.Range(0, alternativeCount)
            .Select(index => MinimalAlternative($"alt-{index}", $"Alt {index}"))
            .ToArray();
        var request = BuildMinimalTwoAlternativeRequest() with { Alternatives = alternatives, SelectedAlternativeId = alternatives[0].Id };
        var service = CreateService(CreateLoader());

        var result = service.Compile(request);

        Assert.False(result.Succeeded);
        Assert.Contains("between 2 and 4 alternatives", result.ErrorMessage);
    }

    [Fact]
    public void Compile_RejectsBlankAlternativeName()
    {
        var request = BuildMinimalTwoAlternativeRequest();
        var blankNamedAlternatives = request.Alternatives
            .Select((alternative, index) => index == 0 ? alternative with { Name = "  " } : alternative)
            .ToArray();
        var tamperedRequest = request with { Alternatives = blankNamedAlternatives };
        var service = CreateService(CreateLoader());

        var result = service.Compile(tamperedRequest);

        Assert.False(result.Succeeded);
        Assert.Contains("user-entered name", result.ErrorMessage);
    }

    [Fact]
    public void Compile_RejectsBlankPlayPlan()
    {
        var request = BuildMinimalTwoAlternativeRequest();
        var blankPlayPlanAlternatives = request.Alternatives
            .Select((alternative, index) => index == 0 ? alternative with { PlayPlan = string.Empty } : alternative)
            .ToArray();
        var tamperedRequest = request with { Alternatives = blankPlayPlanAlternatives };
        var service = CreateService(CreateLoader());

        var result = service.Compile(tamperedRequest);

        Assert.False(result.Succeeded);
        Assert.Contains("play-plan disclosure", result.ErrorMessage);
    }

    [Fact]
    public void Compile_RejectsInvalidProfileEnumValue()
    {
        var request = BuildMinimalTwoAlternativeRequest();
        var invalidProfileAlternatives = request.Alternatives
            .Select((alternative, index) => index == 0 ? alternative with { Profile = (DeckModulesProfile)99 } : alternative)
            .ToArray();
        var tamperedRequest = request with { Alternatives = invalidProfileAlternatives };
        var service = CreateService(CreateLoader());

        var result = service.Compile(tamperedRequest);

        Assert.False(result.Succeeded);
        Assert.Contains("declared table profiles", result.ErrorMessage);
    }

    [Fact]
    public void Compile_RejectsDuplicateAlternativeIds()
    {
        var request = BuildMinimalTwoAlternativeRequest();
        var duplicateIdAlternatives = request.Alternatives
            .Select(alternative => alternative with { Id = "duplicate-id" })
            .ToArray();
        var tamperedRequest = request with { Alternatives = duplicateIdAlternatives };
        var service = CreateService(CreateLoader());

        var result = service.Compile(tamperedRequest);

        Assert.False(result.Succeeded);
        Assert.Contains("used more than once", result.ErrorMessage);
    }

    [Fact]
    public void Compile_RejectsOversizedMainboardEntryList()
    {
        var oversizedEntries = Enumerable.Range(0, DeckModulesAlternativeInput.MaxEntriesPerList + 1)
            .Select(index => Entry($"Card {index}", 1))
            .ToArray();
        var request = BuildMinimalTwoAlternativeRequest();
        var oversizedAlternatives = request.Alternatives
            .Select((alternative, index) => index == 0 ? alternative with { MainboardEntries = oversizedEntries } : alternative)
            .ToArray();
        var tamperedRequest = request with { Alternatives = oversizedAlternatives };
        var service = CreateService(CreateLoader());

        var result = service.Compile(tamperedRequest);

        Assert.False(result.Succeeded);
        Assert.Contains("maximum accepted count", result.ErrorMessage);
    }

    [Fact]
    public void Compile_LinksOptionalManaSupportWithoutSpuriousDiagnostics()
    {
        var commandZone = new[] { Entry("Command Card", 1, "commander") };
        var coreEntries = Array.Empty<DeckEntry>();
        var alternativeWithManaSupport = new DeckModulesAlternativeInput
        {
            Id = "alt-a",
            Name = "Alt A",
            Profile = DeckModulesProfile.Bracket4HighPower,
            PlayPlan = "Attack with evasive creatures.",
            MainboardEntries = new[] { Entry("Alt A Card", 1) },
            ManaSupportName = "Alt A Lands",
            ManaSupportEntries = new[] { Entry("Alt A Land", 1) },
        };
        var alternativeWithoutManaSupport = new DeckModulesAlternativeInput
        {
            Id = "alt-b",
            Name = "Alt B",
            Profile = DeckModulesProfile.Casual,
            PlayPlan = "Grind out value over a long game.",
            MainboardEntries = new[] { Entry("Alt B Card", 2) },
        };
        var request = new DeckModulesCompilationRequest
        {
            BaselineToken = CreateBaselineToken(commandZone, coreEntries),
            CommandZone = commandZone,
            BaselineMainboardEntries = coreEntries,
            CoreEntries = coreEntries,
            Alternatives = new[] { alternativeWithManaSupport, alternativeWithoutManaSupport },
            SelectedAlternativeId = "alt-a",
        };
        var service = CreateService(CreateLoader());

        var result = service.Compile(request);

        Assert.True(result.Succeeded);
        Assert.DoesNotContain(result.Value!.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.MissingLinkedManaSupport);
        Assert.Equal("Alt A Lands", result.Value.SelectedManaSupportModuleName);
    }

    [Fact]
    public void Compile_PreservesEntryQuantitiesAndBoardsExactly()
    {
        var request = BuildMinimalTwoAlternativeRequest();
        var service = CreateService(CreateLoader());

        var result = service.Compile(request);

        Assert.True(result.Succeeded);
        var commandZoneEntry = Assert.Single(result.Value!.CommandZoneEntries);
        Assert.Equal(request.CommandZone[0].Name, commandZoneEntry.Name);
        Assert.Equal(request.CommandZone[0].Quantity, commandZoneEntry.Quantity);
        Assert.Equal(request.CommandZone[0].Board, commandZoneEntry.Board);
    }

    private static DeckModulesCompilationRequest BuildMinimalTwoAlternativeRequest()
    {
        var commandZone = new[] { Entry("Command Card", 1, "commander") };
        var coreEntries = Array.Empty<DeckEntry>();
        var alternativeA = MinimalAlternative("alt-a", "Alt A");
        var alternativeB = MinimalAlternative("alt-b", "Alt B");

        return new DeckModulesCompilationRequest
        {
            BaselineToken = CreateBaselineToken(commandZone, coreEntries),
            CommandZone = commandZone,
            BaselineMainboardEntries = coreEntries,
            CoreEntries = coreEntries,
            Alternatives = new[] { alternativeA, alternativeB },
            SelectedAlternativeId = "alt-a",
        };
    }

    private static List<DeckEntry> BuildUrlSwapPoolEntries() => new()
    {
        Entry("Command Card", 1, "commander"),
        Entry("Sol Ring", 1),
        Entry("Zeta Side", 1, "sideboard"),
        Entry("Able Side", 1, "sideboard"),
        Entry("Yak Maybe", 2, "maybeboard"),
    };

    private static async Task AssertUrlSwapPoolAsync(DeckEntryLoader loader, string url)
    {
        var result = await CreateService(loader).ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PublicUrl,
            Url = url,
        });

        Assert.True(result.Succeeded);
        var import = result.Value!;
        Assert.Equal("Command Card", Assert.Single(import.CommandZone).Name);
        var baseline = Assert.Single(import.BaselineMainboardEntries);
        Assert.Equal(("Sol Ring", 1, "mainboard"), (baseline.Name, baseline.Quantity, baseline.Board));
        Assert.Equal(new[] { ("Zeta Side", 1, "sideboard"), ("Able Side", 1, "sideboard"), ("Yak Maybe", 2, "maybeboard") },
            import.SwapPoolEntries.Select(entry => (entry.Name, entry.Quantity, entry.Board)));
    }

    private static string BuildPoolFixtureText(bool includeO6Duplicate = false)
    {
        var mainboard = CardLines("Core Card", 80).Concat(CardLines("Alpha Card", 9)).Concat(CardLines("Alpha Land", 10));
        var sideboard = CardLines("Beta Card", 9).Concat(CardLines("Beta Land", 10));
        if (includeO6Duplicate)
        {
            sideboard = sideboard.Append("1 Core Card 01");
        }

        return $"Commander\n1 Pool Commander\n\nDeck\n{string.Join("\n", mainboard)}\n\nSideboard\n{string.Join("\n", sideboard)}\n";

        static IEnumerable<string> CardLines(string name, int count) => Enumerable.Range(1, count).Select(number => $"1 {name} {number:00}");
    }

    private static async Task<DeckModulesViewModel> ImportPoolFixtureAsync(DeckModulesPageService service, bool includeO6Duplicate = false)
    {
        var result = await service.ImportAsync(new DeckModulesImportRequest
        {
            ActiveSource = DeckInputSource.PasteText,
            PasteText = BuildPoolFixtureText(includeO6Duplicate),
        });

        Assert.True(result.Succeeded);
        return result.Value!;
    }

    private static DeckModulesCompilationRequest BuildPoolRequest(DeckModulesViewModel import) => new()
    {
        BaselineToken = import.BaselineToken,
        CommandZone = import.CommandZone,
        BaselineMainboardEntries = import.BaselineMainboardEntries,
        CoreEntries = import.BaselineMainboardEntries.Where(entry => entry.Name.StartsWith("Core Card ", StringComparison.Ordinal)).ToArray(),
        Alternatives = new[]
        {
            BuildPoolAlternative("Alternative A", "alt-a",
                import.BaselineMainboardEntries.Where(entry => entry.Name.StartsWith("Alpha Card ", StringComparison.Ordinal)).ToArray(),
                import.BaselineMainboardEntries.Where(entry => entry.Name.StartsWith("Alpha Land ", StringComparison.Ordinal)).ToArray()),
            BuildPoolAlternative("Alternative B", "alt-b",
                import.SwapPoolEntries.Where(entry => entry.Name.StartsWith("Beta Card ", StringComparison.Ordinal)).ToArray(),
                import.SwapPoolEntries.Where(entry => entry.Name.StartsWith("Beta Land ", StringComparison.Ordinal)).ToArray()),
        },
        SelectedAlternativeId = "alt-a",
    };

    private static DeckModulesAlternativeInput BuildPoolAlternative(
        string name,
        string id,
        IReadOnlyList<DeckEntry> strategyEntries,
        IReadOnlyList<DeckEntry> manaEntries) => new()
        {
            Id = id,
            Name = name,
            Profile = DeckModulesProfile.Casual,
            PlayPlan = "Build up mana and play the strategy cards.",
            MainboardEntries = strategyEntries,
            ManaSupportEntries = manaEntries,
        };

    private static DeckModulesAlternativeInput MinimalAlternative(string id, string name) => new()
    {
        Id = id,
        Name = name,
        Profile = DeckModulesProfile.Casual,
        PlayPlan = "Play a straightforward midrange game plan.",
        MainboardEntries = new[] { Entry($"{name} Card", 1) },
    };

    private static DeckEntry Entry(string name, int quantity, string board = "mainboard") => new()
    {
        Name = name,
        NormalizedName = CardNormalizer.Normalize(name),
        Quantity = quantity,
        Board = board,
    };

    private static ModularCardLegalityFacts ColorlessFacts(bool isSingletonExempt = false) => new()
    {
        ColorIdentity = Array.Empty<string>(),
        IsBanned = false,
        IsSingletonExempt = isSingletonExempt,
    };

    private static DeckEntryLoader CreateLoader(
        IMoxfieldDeckImporter? moxfieldImporter = null,
        IArchidektDeckImporter? archidektImporter = null)
        => new DeckEntryLoader(
            moxfieldImporter ?? new FakeMoxfieldDeckImporter(new List<DeckEntry>()),
            archidektImporter ?? new FakeArchidektDeckImporter(new List<DeckEntry>()),
            new MoxfieldParser(),
            new ArchidektParser());

    private static DeckModulesPageService CreateLegalityService(IScryfallCardResolver upstream)
        => CreateService(CreateLoader(), legalityResolver: new ModularCardLegalityResolver(upstream, NullLogger<ModularCardLegalityResolver>.Instance));

    private static DeckModulesPageService CreateService(
        IDeckEntryLoader loader,
        IModularCardLegalityCatalog? catalog = null,
        TimeProvider? timeProvider = null,
        IModularCardLegalityResolver? legalityResolver = null)
        => new(loader, DataProtectionProvider, catalog, timeProvider, legalityResolver);

    private static string CreateBaselineToken(
        IReadOnlyList<DeckEntry> commandZone,
        IReadOnlyList<DeckEntry> baselineMainboard,
        DateTimeOffset? expiresAt = null)
    {
        var payload = JsonSerializer.Serialize(new { CommandZone = commandZone, BaselineMainboardEntries = baselineMainboard });
        return DataProtectionProvider.CreateProtector("DeckFlow.DeckModules.Baseline.v1")
            .ToTimeLimitedDataProtector()
            .Protect(payload, expiresAt ?? TimeProvider.System.GetUtcNow().AddMinutes(30));
    }

    private sealed class ThrowingModularCardLegalityResolver : IModularCardLegalityResolver
    {
        public Task<IModularCardLegalityCatalog> ResolveAsync(IReadOnlyList<string> cardNames, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Legality resolution failed");
    }

    private sealed class CountingModularCardLegalityResolver(IModularCardLegalityResolver inner) : IModularCardLegalityResolver
    {
        public int CallCount { get; private set; }

        public Task<IModularCardLegalityCatalog> ResolveAsync(IReadOnlyList<string> cardNames, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return inner.ResolveAsync(cardNames, cancellationToken);
        }
    }

    private sealed class FakeLegalityCatalog : IModularCardLegalityCatalog
    {
        private readonly Dictionary<string, ModularCardLegalityFacts> _facts;

        public FakeLegalityCatalog(Dictionary<string, ModularCardLegalityFacts> facts) => _facts = facts;

        public ModularCardLegalityFacts? GetFacts(string normalizedCardName)
            => _facts.TryGetValue(normalizedCardName, out var facts) ? facts : null;
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class FakeDeckEntryLoader : IDeckEntryLoader
    {
        private readonly Func<string, Task<DeckSourceLoadResult>> _loadFromSourceAsync;

        public FakeDeckEntryLoader(Func<string, Task<DeckSourceLoadResult>> loadFromSourceAsync) => _loadFromSourceAsync = loadFromSourceAsync;

        public Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("Not exercised by DeckModulesPageService.");

        public Task<DeckSourceLoadResult> LoadFromSourceAsync(
            string deckSource,
            UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
            CancellationToken cancellationToken = default)
            => _loadFromSourceAsync(deckSource);

        public void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100)
        {
        }
    }

    private sealed class FakeMoxfieldDeckImporter : IMoxfieldDeckImporter
    {
        private readonly Func<string, List<DeckEntry>> _entriesFactory;

        public FakeMoxfieldDeckImporter(List<DeckEntry> entries)
            : this(_ => entries)
        {
        }

        public FakeMoxfieldDeckImporter(Func<string, List<DeckEntry>> entriesFactory) => _entriesFactory = entriesFactory;

        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => Task.FromResult(_entriesFactory(urlOrDeckId));
    }

    private sealed class FakeArchidektDeckImporter : IArchidektDeckImporter
    {
        private readonly Func<string, List<DeckEntry>> _entriesFactory;

        public FakeArchidektDeckImporter(List<DeckEntry> entries)
            : this(_ => entries)
        {
        }

        public FakeArchidektDeckImporter(Func<string, List<DeckEntry>> entriesFactory) => _entriesFactory = entriesFactory;

        public Task<List<DeckEntry>> ImportAsync(string urlOrDeckId, CancellationToken cancellationToken = default)
            => Task.FromResult(_entriesFactory(urlOrDeckId));
    }
}
