using DeckFlow.Core.Modular;
using DeckFlow.Core.Models;

namespace DeckFlow.Core.Tests.Modular;

public sealed class ModularDeckCompilerLegalityAndSwapTests
{
    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, -1)]
    [InlineData(false, 0)]
    [InlineData(false, -1)]
    public void Compile_NonPositiveQuantity_ReportsInvalidQuantityWithoutCrashing(bool baseline, int quantity)
    {
        var entry = Entry("Bad Quantity", quantity);
        var project = baseline
            ? CreateProject(new[] { Entry("Core", 94) }, new[] { entry })
            : CreateProject(new[] { entry, Entry("Core", 94) });

        var compilation = new ModularDeckCompiler(new TestCatalog(AllFacts())).Compile(project, Selection("alpha"));

        AssertDiagnostic(compilation, ModularDeckDiagnosticRule.InvalidQuantity, "Bad Quantity");
    }

    [Fact]
    public void Compile_EmptyCommandZone_ReportsExplicitDiagnosticWithoutColorIdentityFailure()
    {
        var project = CreateProject(new[] { Entry("Colored Card", 95) }) with { CommandZone = Array.Empty<DeckEntry>() };
        var facts = AllFacts();
        facts["colored card"] = Facts("U");
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(project, Selection("alpha"));

        AssertDiagnostic(compilation, ModularDeckDiagnosticRule.EmptyCommandZone, "command zone");
        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.ColorIdentity && diagnostic.AffectedIdentifiers.Contains("Colored Card"));
    }

    [Fact]
    public void Compile_SplitPrintingsOfOneCard_DoesNotReportOverlap()
    {
        var project = CreateProject(new[] { Entry("Forest", 1, setCode: "lea", collectorNumber: "1"), Entry("Forest", 1, setCode: "lea", collectorNumber: "2"), Entry("Core", 93) });
        var facts = AllFacts();
        facts["forest"] = Facts(singletonExempt: true);
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(project, Selection("alpha"));

        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.Overlap);
    }

    [Fact]
    public void Compile_CaseOnlyIdentityDifference_ReportsSingleton()
    {
        var project = CreateProject(new[] { Entry("Duplicate", 1), Entry("duplicate", 1), Entry("Core", 93) });
        var facts = AllFacts();
        facts["duplicate"] = Facts();
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(project, Selection("alpha"));

        AssertDiagnostic(compilation, ModularDeckDiagnosticRule.Singleton, "Duplicate");
    }

    [Fact]
    public void Compile_IllegalFacts_ReportsNamedColorBannedAndSingletonDiagnostics()
    {
        var compilation = new ModularDeckCompiler(new TestCatalog(new Dictionary<string, ModularCardLegalityFacts>(StringComparer.Ordinal)
        {
            ["commander"] = Facts("W"),
            ["off identity"] = Facts("U"),
            ["banned card"] = Facts(banned: true),
            ["duplicate card"] = Facts(),
            ["strategy alpha"] = Facts(singletonExempt: true),
            ["strategy beta"] = Facts(singletonExempt: true),
            ["alpha land"] = Facts(singletonExempt: true),
            ["beta land"] = Facts(singletonExempt: true),
        })).Compile(CreateProject(new[] { Entry("Off Identity", 1), Entry("Banned Card", 1), Entry("Duplicate Card", 2), Entry("Core", 90) }), Selection("alpha"));

        Assert.False(compilation.IsVerifiedLegal);
        AssertDiagnostic(compilation, ModularDeckDiagnosticRule.ColorIdentity, "Off Identity");
        AssertDiagnostic(compilation, ModularDeckDiagnosticRule.BannedCard, "Banned Card");
        AssertDiagnostic(compilation, ModularDeckDiagnosticRule.Singleton, "Duplicate Card");
    }

    [Fact]
    public void Compile_MissingFactsAndSingletonExemption_ReportsUnverifiableWithoutSingletonFailure()
    {
        var compilation = new ModularDeckCompiler(new TestCatalog(new Dictionary<string, ModularCardLegalityFacts>(StringComparer.Ordinal)
        {
            ["commander"] = Facts("W"),
            ["basic plains"] = Facts(singletonExempt: true),
            ["strategy alpha"] = Facts(singletonExempt: true),
            ["strategy beta"] = Facts(singletonExempt: true),
            ["alpha land"] = Facts(singletonExempt: true),
            ["beta land"] = Facts(singletonExempt: true),
        })).Compile(CreateProject(new[] { Entry("Basic Plains", 93), Entry("Unknown Card", 1) }), Selection("alpha"));

        Assert.False(compilation.IsVerifiedLegal);
        AssertDiagnostic(compilation, ModularDeckDiagnosticRule.UnverifiableCardFacts, "Unknown Card");
        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.Singleton);
    }

    [Fact]
    public void Compile_CompleteFactsForValidProject_ReportsVerifiedLegal()
    {
        var facts = AllFacts();
        facts["core"] = Facts(singletonExempt: true);
        facts["strategy alpha"] = Facts(singletonExempt: true);

        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(
            CreateProject(new[] { Entry("Core", 94) }),
            Selection("alpha"));

        Assert.True(compilation.IsStructurallyValid);
        Assert.True(compilation.IsVerifiedLegal);
        Assert.Empty(compilation.Diagnostics);
    }

    [Fact]
    public void Compile_BaselineDifferences_ProducesOrderedAddRemoveAndReverseResetQuantities()
    {
        var compilation = new ModularDeckCompiler(new TestCatalog(AllFacts())).Compile(CreateProject(
            new[] { Entry("Core", 94) },
            new[] { Entry("Core", 94), Entry("Strategy Beta", 3), Entry("Beta Land", 2) }),
            Selection("alpha"));

        Assert.Equal(new[] { ("Alpha Land", 2), ("Strategy Alpha", 3) }, compilation.SwapPlan.ToAdd.Select(entry => (entry.Name, entry.Quantity)));
        Assert.Equal(new[] { ("Beta Land", 2), ("Strategy Beta", 3) }, compilation.SwapPlan.ToRemove.Select(entry => (entry.Name, entry.Quantity)));
        Assert.Equal(new[] { ("Alpha Land", 2), ("Beta Land", 2), ("Strategy Alpha", 3), ("Strategy Beta", 3) }, compilation.SwapPlan.ToReset.Select(entry => (entry.Name, entry.Quantity)));
    }

    [Fact]
    public void Compile_UpToNCardAtCap_PassesSingleton()
    {
        var facts = AllFacts();
        facts["core"] = Facts(singletonExempt: true);
        facts["strategy alpha"] = Facts(singletonExempt: true);
        facts["seven dwarves"] = Facts(singletonExempt: true, maxCopies: 7);
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(
            CreateProject(new[] { Entry("Seven Dwarves", 7), Entry("Core", 87) }),
            Selection("alpha"));

        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.Singleton && diagnostic.AffectedIdentifiers.Contains("Seven Dwarves"));
    }

    [Fact]
    public void Compile_UpToNCardOneOverCap_ReportsSingleton()
    {
        var facts = AllFacts();
        facts["core"] = Facts(singletonExempt: true);
        facts["strategy alpha"] = Facts(singletonExempt: true);
        facts["seven dwarves"] = Facts(singletonExempt: true, maxCopies: 7);
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(
            CreateProject(new[] { Entry("Seven Dwarves", 8), Entry("Core", 86) }),
            Selection("alpha"));

        Assert.True(compilation.Diagnostics.Any(diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.Singleton && diagnostic.AffectedIdentifiers.Contains("Seven Dwarves")), "RED Compile_UpToNCardOneOverCap_ReportsSingleton");
    }

    [Fact]
    public void Compile_AnyNumberCardWithoutCap_PassesSingleton()
    {
        var facts = AllFacts();
        facts["core"] = Facts(singletonExempt: true);
        facts["strategy alpha"] = Facts(singletonExempt: true);
        facts["relentless rats"] = Facts(singletonExempt: true);
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(
            CreateProject(new[] { Entry("Relentless Rats", 30), Entry("Core", 64) }),
            Selection("alpha"));

        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.Singleton && diagnostic.AffectedIdentifiers.Contains("Relentless Rats"));
    }

    [Fact]
    public void Compile_CaseOnlyDuplicateUnverifiableCard_IsNamedOnce()
    {
        var facts = AllFacts();
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(
            CreateProject(new[] { Entry("Mystery Card", 1), Entry("mystery card", 1), Entry("Core", 92) }),
            Selection("alpha"));

        var diagnostic = Assert.Single(compilation.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.UnverifiableCardFacts);
        Assert.True(diagnostic.AffectedIdentifiers.SequenceEqual(new[] { "Mystery Card" }), "RED Compile_CaseOnlyDuplicateUnverifiableCard_IsNamedOnce");
    }

    [Fact]
    public void Compile_CaseOnlyDuplicateBannedCard_IsNamedOnce()
    {
        var facts = AllFacts();
        facts["banned card"] = Facts(banned: true);
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(
            CreateProject(new[] { Entry("Banned Card", 1), Entry("banned card", 1), Entry("Core", 92) }),
            Selection("alpha"));

        var diagnostic = Assert.Single(compilation.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.BannedCard);
        Assert.True(diagnostic.AffectedIdentifiers.SequenceEqual(new[] { "Banned Card" }), "RED Compile_CaseOnlyDuplicateBannedCard_IsNamedOnce");
    }

    [Fact]
    public void Compile_CaseOnlyDuplicateOffColorCard_IsNamedOnce()
    {
        var facts = AllFacts();
        facts["off color card"] = Facts("U");
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(
            CreateProject(new[] { Entry("Off Color Card", 1), Entry("off color card", 1), Entry("Core", 92) }),
            Selection("alpha"));

        var diagnostic = Assert.Single(compilation.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.ColorIdentity);
        Assert.True(diagnostic.AffectedIdentifiers.SequenceEqual(new[] { "Off Color Card" }), "RED Compile_CaseOnlyDuplicateOffColorCard_IsNamedOnce");
    }

    [Fact]
    public void Compile_UnverifiableCommander_ReportsColorIdentityUncheckedNamingTheCommander()
    {
        var facts = AllFacts();
        facts.Remove("commander");
        facts["off color card"] = Facts("U");
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(
            CreateProject(new[] { Entry("Off Color Card", 1), Entry("Core", 93) }),
            Selection("alpha"));

        Assert.True(compilation.Diagnostics.Any(diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.ColorIdentityUnchecked && diagnostic.AffectedIdentifiers.SequenceEqual(new[] { "Commander" })), "RED Compile_UnverifiableCommander_ReportsColorIdentityUncheckedNamingTheCommander");
        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.ColorIdentity);
    }

    [Fact]
    public void Compile_UnverifiableCommander_StaysStructurallyValid()
    {
        var facts = AllFacts();
        facts["core"] = Facts(singletonExempt: true);
        facts["strategy alpha"] = Facts(singletonExempt: true);
        facts.Remove("commander");

        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(
            CreateProject(new[] { Entry("Core", 94) }),
            Selection("alpha"));

        Assert.True(compilation.IsStructurallyValid);
        Assert.False(compilation.IsVerifiedLegal);
    }

    [Fact]
    public void Compile_ColorIdentityUnchecked_FollowsUnverifiableCardFacts()
    {
        var facts = AllFacts();
        facts.Remove("commander");
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(
            CreateProject(new[] { Entry("Core", 94) }),
            Selection("alpha"));

        var rules = compilation.Diagnostics.Select(diagnostic => diagnostic.Rule).ToList();
        var unverifiableIndex = rules.IndexOf(ModularDeckDiagnosticRule.UnverifiableCardFacts);
        var uncheckedIndex = rules.IndexOf(ModularDeckDiagnosticRule.ColorIdentityUnchecked);
        Assert.True(unverifiableIndex >= 0 && uncheckedIndex > unverifiableIndex, "RED Compile_ColorIdentityUnchecked_FollowsUnverifiableCardFacts");
    }

    [Fact]
    public void Compile_EmptyCommandZone_EmitsNoColorIdentityUnchecked()
    {
        var project = CreateProject(new[] { Entry("Colored Card", 95) }) with { CommandZone = Array.Empty<DeckEntry>() };
        var facts = AllFacts();
        facts["colored card"] = Facts("U");
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(project, Selection("alpha"));

        AssertDiagnostic(compilation, ModularDeckDiagnosticRule.EmptyCommandZone, "command zone");
        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.ColorIdentityUnchecked);
    }

    private static void AssertDiagnostic(ModularDeckCompilation compilation, ModularDeckDiagnosticRule rule, string identifier) =>
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Rule == rule && diagnostic.AffectedIdentifiers.Contains(identifier));

    private static Dictionary<string, ModularCardLegalityFacts> AllFacts() => new(StringComparer.Ordinal)
    {
        ["commander"] = Facts("W"),
        ["core"] = Facts(),
        ["strategy alpha"] = Facts(),
        ["strategy beta"] = Facts(),
        ["alpha land"] = Facts(singletonExempt: true),
        ["beta land"] = Facts(singletonExempt: true),
    };

    private static ModularCardLegalityFacts Facts(string? color = null, bool banned = false, bool singletonExempt = false, int? maxCopies = null) => new()
    {
        ColorIdentity = color is null ? Array.Empty<string>() : new[] { color },
        IsBanned = banned,
        IsSingletonExempt = singletonExempt,
        MaxCopies = maxCopies,
    };

    private static ModularDeckProject CreateProject(IReadOnlyList<DeckEntry> core, IReadOnlyList<DeckEntry>? baseline = null) => new()
    {
        CommandZone = new[] { Entry("Commander", 1, "commander") },
        BaselineMainboardEntries = baseline ?? core,
        CoreEntries = core,
        StrategyModules = new[] { Module("alpha", "Strategy Alpha", "alpha-mana"), Module("beta", "Strategy Beta", "beta-mana") },
        ManaSupportModules = new[] { Mana("alpha-mana", "Alpha Land"), Mana("beta-mana", "Beta Land") },
    };

    private static ModularDeckSelection Selection(string id) => new() { StrategyId = id };
    private static ModularStrategyModule Module(string id, string card, string manaId) => new() { Id = id, DisplayName = id, ManaSupportModuleId = manaId, MainboardEntries = new[] { Entry(card, 3) } };
    private static ModularManaSupportModule Mana(string id, string card) => new() { Id = id, DisplayName = id, MainboardEntries = new[] { Entry(card, 2) } };
    private static DeckEntry Entry(string name, int quantity, string board = "mainboard", string? setCode = null, string? collectorNumber = null) => new() { Name = name, NormalizedName = name.ToLowerInvariant(), Quantity = quantity, Board = board, SetCode = setCode, CollectorNumber = collectorNumber };

    private sealed class TestCatalog(IReadOnlyDictionary<string, ModularCardLegalityFacts> facts) : IModularCardLegalityCatalog
    {
        public ModularCardLegalityFacts? GetFacts(string normalizedCardName) => facts.TryGetValue(normalizedCardName, out var value) ? value : null;
    }
}
