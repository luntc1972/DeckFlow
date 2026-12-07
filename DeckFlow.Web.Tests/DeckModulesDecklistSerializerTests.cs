using System;
using System.IO;
using System.Linq;
using DeckFlow.Core.Modular;
using DeckFlow.Web.Models.DeckModules;
using DeckFlow.Web.Services.Modular;
using Xunit;

namespace DeckFlow.Web.Tests;

public sealed class DeckModulesDecklistSerializerTests
{
    private const string NotChecked = "Legality was not checked: card lookup is turned off. This is not a finding about your deck.";
    private const string Verified = "Checked with Scryfall card data: no banned or not legal cards, no card over its Commander copy limit, and no card outside the command zone color identity.";
    private const string EmptyCommandZone = "The imported command zone is empty.";
    private const string BaseText = "== Command Zone ==\n\n== Mainboard ==\n\n";

    [Fact]
    public void BuildExportText_VerifiedLegal_EndsWithVerifiedSentence()
    {
        Assert.Equal(BaseText + Section(Verified), Export(CreateCompilation() with { IsVerifiedLegal = true }));
    }

    [Fact]
    public void BuildExportText_NoDiagnosticsNotVerifiedLookupOn_HasNoLegalitySection()
    {
        Assert.Equal(BaseText, Export(CreateCompilation()));
    }

    [Fact]
    public void BuildExportText_HundredUnverifiable_ListsEveryNameOnOneLine()
    {
        var names = Enumerable.Range(1, 100).Select(i => $"Card {i}").ToArray();
        var text = Export(CreateCompilation(Diagnostic(ModularDeckDiagnosticRule.UnverifiableCardFacts, names)));
        Assert.Equal(BaseText + Section("Legality could not be verified for 100 cards (this is not a finding about your deck): " + string.Join("; ", names) + "."), text);
    }

    [Fact]
    public void BuildExportText_OneUnverifiable_UsesSingularCard()
    {
        Assert.Equal(BaseText + Section("Legality could not be verified for 1 card (this is not a finding about your deck): Sol Ring."),
            Export(CreateCompilation(Diagnostic(ModularDeckDiagnosticRule.UnverifiableCardFacts, "Sol Ring"))));
    }

    [Fact]
    public void BuildExportText_BannedSingletonAndColorIdentity_OneLineEachInDiagnosticOrder()
    {
        Assert.Equal(BaseText + Section("Banned or not legal in Commander: A; B.", "More copies than Commander allows: C.", "Outside the command zone color identity: D.", "Color identity was not checked because the commander could not be verified: E."),
            Export(CreateCompilation(Diagnostic(ModularDeckDiagnosticRule.BannedCard, "A", "B"), Diagnostic(ModularDeckDiagnosticRule.Singleton, "C"),
                Diagnostic(ModularDeckDiagnosticRule.ColorIdentity, "D"), Diagnostic(ModularDeckDiagnosticRule.ColorIdentityUnchecked, "E"))));
    }

    [Fact]
    public void BuildExportText_LookupDisabledWithColorIdentityUnchecked_OmitsPerCardLines()
    {
        Assert.Equal(BaseText + Section("More copies than Commander allows: C.", NotChecked),
            Export(CreateCompilation(Diagnostic(ModularDeckDiagnosticRule.ColorIdentityUnchecked, "A"), Diagnostic(ModularDeckDiagnosticRule.UnverifiableCardFacts, "B"), Diagnostic(ModularDeckDiagnosticRule.Singleton, "C")) with { LegalityLookupDisabled = true }));
    }

    [Fact]
    public void BuildExportText_EmptyCommandZoneWithResolvedFacts_HasEmptyCommandZoneLine()
    {
        Assert.Equal(BaseText + Section(EmptyCommandZone), Export(CreateCompilation(Diagnostic(ModularDeckDiagnosticRule.EmptyCommandZone, "command zone"))));
    }

    [Fact]
    public void BuildExportText_LookupDisabledWithEmptyCommandZone_EmptyCommandZoneLineThenNotCheckedSentence()
    {
        Assert.Equal(BaseText + Section(EmptyCommandZone, NotChecked),
            Export(CreateCompilation(Diagnostic(ModularDeckDiagnosticRule.EmptyCommandZone, "command zone"), Diagnostic(ModularDeckDiagnosticRule.UnverifiableCardFacts, "Sol Ring")) with { LegalityLookupDisabled = true }));
    }

    [Fact]
    public void BuildExportText_NameWithNewline_IsNormalized()
    {
        Assert.Equal(BaseText + Section("Banned or not legal in Commander: A  B."), Export(CreateCompilation(Diagnostic(ModularDeckDiagnosticRule.BannedCard, "A\r\nB"))));
    }

    [Fact]
    public void BuildExportText_EmptySwapPlan_HasExactlyOneBlankLineBeforeLegality()
    {
        Assert.Equal(BaseText + Section(Verified), Export(CreateCompilation() with { IsVerifiedLegal = true }));
    }

    [Fact]
    public void BuildAnalysisDecklistText_AnyCompilation_HasNoLegalitySection()
    {
        var compilation = CreateCompilation(Diagnostic(ModularDeckDiagnosticRule.EmptyCommandZone, "command zone")) with { LegalityLookupDisabled = true };
        Assert.Equal(BaseText, DeckModulesDecklistSerializer.BuildAnalysisDecklistText(compilation).Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void ExportWording_MatchesBrowserWording()
    {
        var source = File.ReadAllText(Path.Combine(RepositoryRoot, "DeckFlow.Web", "wwwroot", "ts", "deck-modules.ts"));
        foreach (var wording in new[]
        {
            DeckModulesDecklistSerializer.LegalityNotCheckedSentence,
            DeckModulesDecklistSerializer.VerifiedLegalSentence,
            DeckModulesDecklistSerializer.EmptyCommandZoneSentence,
            DeckModulesDecklistSerializer.BannedPrefix,
            DeckModulesDecklistSerializer.SingletonPrefix,
            DeckModulesDecklistSerializer.ColorIdentityPrefix,
            DeckModulesDecklistSerializer.ColorIdentityUncheckedPrefix,
            DeckModulesDecklistSerializer.UnverifiablePrefix,
            DeckModulesDecklistSerializer.UnverifiableExplanation,
        })
        {
            Assert.Contains(wording, source, StringComparison.Ordinal);
        }
    }

    private static string Export(DeckModulesCompilationViewModel compilation) =>
        DeckModulesDecklistSerializer.BuildExportText(compilation).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Section(params string[] lines) => "== Legality ==\n" + string.Join("\n", lines) + "\n";

    private static ModularDeckDiagnostic Diagnostic(ModularDeckDiagnosticRule rule, params string[] names) =>
        new() { Rule = rule, AffectedIdentifiers = names };

    private static DeckModulesCompilationViewModel CreateCompilation(params ModularDeckDiagnostic[] diagnostics) => new()
    {
        IsStructurallyValid = true,
        IsVerifiedLegal = false,
        Diagnostics = diagnostics,
        SelectedStrategyId = "a",
        SelectedStrategyName = "Alternative A",
        SelectedManaSupportModuleName = string.Empty,
        CommandZoneEntries = [],
        MainboardEntries = [],
        Entries = [],
        TotalCardCount = 0,
        SwapPlan = new ModularDeckSwapPlan { ToAdd = [], ToRemove = [], ToReset = [] },
    };

    private static string RepositoryRoot
    {
        get
        {
            var directory = AppContext.BaseDirectory;
            while (!Directory.Exists(Path.Combine(directory, "DeckFlow.Web")))
            {
                directory = Directory.GetParent(directory)?.FullName
                    ?? throw new DirectoryNotFoundException("Could not locate DeckFlow.Web.");
            }

            return directory;
        }
    }
}
