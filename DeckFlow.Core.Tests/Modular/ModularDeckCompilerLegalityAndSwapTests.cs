using DeckFlow.Core.Modular;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;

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

    [Theory]
    [InlineData("Seven Dwarves", 7, 7, false)]
    [InlineData("Seven Dwarves", 8, 7, true)]
    [InlineData("Relentless Rats", 30, null, false)]
    public void Compile_SingletonExemptCard_ReportsExpectedCapViolation(string name, int quantity, int? cap, bool expected)
    {
        var facts = AllFacts();
        facts["core"] = Facts(singletonExempt: true);
        facts["strategy alpha"] = Facts(singletonExempt: true);
        facts[name.ToLowerInvariant()] = Facts(singletonExempt: true, maxCopies: cap);
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(
            CreateProject(new[] { Entry(name, quantity), Entry("Core", 94 - quantity) }),
            Selection("alpha"));

        Assert.Equal(expected, compilation.Diagnostics.Any(diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.Singleton && diagnostic.AffectedIdentifiers.Contains(name)));
    }

    [Theory]
    [InlineData("Mystery Card", ModularDeckDiagnosticRule.UnverifiableCardFacts)]
    [InlineData("Banned Card", ModularDeckDiagnosticRule.BannedCard)]
    [InlineData("Off Color Card", ModularDeckDiagnosticRule.ColorIdentity)]
    public void Compile_CaseOnlyDuplicateCard_IsNamedOnce(string name, ModularDeckDiagnosticRule rule)
    {
        var facts = AllFacts();
        if (rule == ModularDeckDiagnosticRule.BannedCard)
        {
            facts[name.ToLowerInvariant()] = Facts(banned: true);
        }
        else if (rule == ModularDeckDiagnosticRule.ColorIdentity)
        {
            facts[name.ToLowerInvariant()] = Facts("U");
        }
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(
            CreateProject(new[] { Entry(name, 1), Entry(name.ToLowerInvariant(), 1), Entry("Core", 92) }),
            Selection("alpha"));

        var diagnostic = Assert.Single(compilation.Diagnostics, diagnostic => diagnostic.Rule == rule);
        Assert.Equal(name, Assert.Single(diagnostic.AffectedIdentifiers));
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

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Rule == ModularDeckDiagnosticRule.ColorIdentityUnchecked && diagnostic.AffectedIdentifiers.SequenceEqual(new[] { "Commander" }));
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
        Assert.InRange(unverifiableIndex, 0, uncheckedIndex - 1);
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

    [Fact]
    public void Compile_PunctuationVariants_NamedOnceInUnverifiableCardFacts()
    {
        var project = VariantProject("Sol Ring", "Sol-Ring") with
        {
            CoreEntries = new[] { NormalizedEntry("Sol Ring"), NormalizedEntry("sol ring") },
        };
        var compilation = new ModularDeckCompiler().Compile(project, Selection("alpha"));
        AssertIdentifiers(compilation, ModularDeckDiagnosticRule.UnverifiableCardFacts, "Sol Ring");
    }

    [Fact]
    public void Compile_AccentVariants_NamedOnceInBannedCard()
    {
        var project = VariantProject("Lim-Dûl's Vault", "Lim-Dul's Vault");
        var compilation = CompileVariants(project, Facts(banned: true), Facts(banned: true));
        AssertIdentifiers(compilation, ModularDeckDiagnosticRule.BannedCard, "Lim-Dûl's Vault");
    }

    [Fact]
    public void Compile_AccentOnlyVariants_CountAsOneCardForSingleton()
    {
        var project = VariantProject("Lim-Dûl's Vault", "Lim-Dul's Vault");
        var compilation = CompileVariants(project, null, Facts(maxCopies: 1));
        AssertIdentifiers(compilation, ModularDeckDiagnosticRule.Singleton, "Lim-Dûl's Vault");
        AssertIdentifiers(compilation, ModularDeckDiagnosticRule.UnverifiableCardFacts, "Lim-Dûl's Vault");
    }

    [Fact]
    public void Compile_AccentVariantOutsideIdentity_NamedOnceInColorIdentity()
    {
        var project = VariantProject("Lim-Dûl's Vault", "Lim-Dul's Vault") with
        {
            CommandZone = new[] { NormalizedEntry("Commander", "commander") },
        };
        var compilation = CompileVariants(project, Facts("U"), Facts("U"));
        AssertIdentifiers(compilation, ModularDeckDiagnosticRule.ColorIdentity, "Lim-Dûl's Vault");
    }

    [Fact]
    public void Compile_AccentVariantCommanders_NamedOnceInColorIdentityUnchecked()
    {
        var project = VariantProject("Lim-Dûl's Vault", "Lim-Dul's Vault") with
        {
            CommandZone = new[] { NormalizedEntry("Lim-Dûl's Vault", "commander"), NormalizedEntry("Lim-Dul's Vault", "commander") },
        };
        var compilation = new ModularDeckCompiler().Compile(project, Selection("alpha"));
        AssertIdentifiers(compilation, ModularDeckDiagnosticRule.ColorIdentityUnchecked, "Lim-Dûl's Vault");
    }

    [Fact]
    public void Compile_DifferentCards_StaySeparate()
    {
        var compilation = new ModularDeckCompiler().Compile(VariantProject("Sol Ring", "Sol Talisman"), Selection("alpha"));
        AssertIdentifiers(compilation, ModularDeckDiagnosticRule.UnverifiableCardFacts, "Sol Ring", "Sol Talisman");
    }

    [Fact]
    public void Compile_DecomposedAndPrecomposedSpellings_NamedOnceInUnverifiableCardFacts()
    {
        const string precomposed = "Lim-D\u00FBl's Vault";
        const string decomposed = "Lim-Du\u0302l's Vault";
        Assert.False(string.Equals(precomposed, decomposed, StringComparison.Ordinal));
        Assert.Equal(precomposed, decomposed.Normalize(System.Text.NormalizationForm.FormC));
        var compilation = new ModularDeckCompiler().Compile(VariantProject(precomposed, decomposed), Selection("alpha"));
        AssertIdentifiers(compilation, ModularDeckDiagnosticRule.UnverifiableCardFacts, precomposed);
    }

    [Fact]
    public void Compile_DecomposedAndPrecomposedSpellings_CountAsOneCardForSingleton()
    {
        const string precomposed = "Lim-D\u00FBl's Vault";
        const string decomposed = "Lim-Du\u0302l's Vault";
        var compilation = CompileVariants(VariantProject(precomposed, decomposed), Facts(maxCopies: 1), null);
        AssertIdentifiers(compilation, ModularDeckDiagnosticRule.Singleton, precomposed);
        AssertIdentifiers(compilation, ModularDeckDiagnosticRule.UnverifiableCardFacts, decomposed);
    }

    [Fact]
    public void Compile_NoLegalityFindings_EmitsNoLegalityDiagnostic()
    {
        var project = CreateProject(new[] { Entry("Core", 94) });
        var facts = AllFacts();
        facts["core"] = Facts(singletonExempt: true);
        facts["strategy alpha"] = Facts(singletonExempt: true);
        var compilation = new ModularDeckCompiler(new TestCatalog(facts)).Compile(project, Selection("alpha"));
        Assert.Empty(compilation.Diagnostics);
    }

    [Fact]
    public void Compile_SingleUnverifiableEntry_NamedOnce()
    {
        var compilation = CompileVariants(VariantProject("Sol Ring", "Sol Talisman"), null, Facts());
        AssertIdentifiers(compilation, ModularDeckDiagnosticRule.UnverifiableCardFacts, "Sol Ring");
    }

    private static void AssertIdentifiers(ModularDeckCompilation compilation, ModularDeckDiagnosticRule rule, params string[] identifiers) =>
        Assert.Equal(identifiers, Assert.Single(compilation.Diagnostics, diagnostic => diagnostic.Rule == rule).AffectedIdentifiers);

    private static DeckEntry NormalizedEntry(string name, string board = "mainboard") => new()
    {
        Name = name,
        NormalizedName = CardNormalizer.Normalize(name),
        Quantity = 1,
        Board = board,
    };

    private static ModularDeckProject VariantProject(string first, string second) => new()
    {
        CommandZone = Array.Empty<DeckEntry>(),
        BaselineMainboardEntries = new[] { NormalizedEntry(first), NormalizedEntry(second) },
        CoreEntries = new[] { NormalizedEntry(first) },
        StrategyModules = new[] { new ModularStrategyModule { Id = "alpha", DisplayName = "Alpha", ManaSupportModuleId = "mana", MainboardEntries = new[] { NormalizedEntry(second) } } },
        ManaSupportModules = new[] { new ModularManaSupportModule { Id = "mana", DisplayName = "Mana", MainboardEntries = Array.Empty<DeckEntry>() } },
    };

    private static ModularDeckCompilation CompileVariants(ModularDeckProject project, ModularCardLegalityFacts? first, ModularCardLegalityFacts? second)
    {
        var facts = new Dictionary<string, ModularCardLegalityFacts>(StringComparer.Ordinal) { ["commander"] = Facts("W") };
        if (first is not null)
        {
            facts[project.CoreEntries[0].NormalizedName] = first;
        }

        if (second is not null)
        {
            facts[project.StrategyModules[0].MainboardEntries[0].NormalizedName] = second;
        }

        return new ModularDeckCompiler(new TestCatalog(facts)).Compile(project, Selection("alpha"));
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
