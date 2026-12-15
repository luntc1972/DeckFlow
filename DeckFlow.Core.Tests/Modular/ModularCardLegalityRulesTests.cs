using DeckFlow.Core.Modular;

namespace DeckFlow.Core.Tests.Modular;

/// <summary>Tests Commander legality facts against resolved card data.</summary>
public sealed class ModularCardLegalityRulesTests
{
    /// <summary>Verifies commander legality statuses, including case-insensitive matching.</summary>
    [Theory]
    [InlineData("banned", true)]
    [InlineData("not_legal", true)]
    [InlineData("Banned", true)]
    [InlineData("legal", false)]
    public void CreateFacts_Status_ReportsBanned(string status, bool expected)
    {
        var facts = CreateFacts(status: status);

        Assert.NotNull(facts);
        Assert.Equal(expected, facts.IsBanned);
    }

    /// <summary>Verifies mapping rejects missing legalities.</summary>
    [Fact]
    public void CreateFacts_MissingLegalities_ReturnsNull()
    {
        Assert.Null(ModularCardLegalityRules.CreateFacts("Mountain", null, [], [], null));
    }

    /// <summary>Preserves the current answer for a Mountain with no Commander entry (plan test 4a).</summary>
    [Fact]
    public void CreateFacts_MountainWithoutCommanderStatus_ReturnsNull()
    {
        var facts = ModularCardLegalityRules.CreateFacts("Mountain", "Basic Land — Mountain", [], ["R"],
            new Dictionary<string, string> { ["modern"] = "legal" });

        Assert.Null(facts);
    }

    /// <summary>Preserves the ban fact for a Mountain reported as not legal (plan test 4a).</summary>
    [Fact]
    public void CreateFacts_MountainWithNotLegalCommanderStatus_ReportsBanned()
    {
        var facts = ModularCardLegalityRules.CreateFacts("Mountain", "Basic Land — Mountain", [], ["R"],
            new Dictionary<string, string> { ["commander"] = "not_legal" });

        Assert.NotNull(facts);
        Assert.True(facts.IsBanned);
    }

    /// <summary>Verifies mapping rejects unrecognized Commander status.</summary>
    [Fact]
    public void CreateFacts_GriselbrandWithUpstreamBan_ReportsLegal()
    {
        var facts = ModularCardLegalityRules.CreateFacts("Griselbrand", "Legendary Creature", [], ["B"],
            new Dictionary<string, string> { ["commander"] = "banned" });

        Assert.NotNull(facts);
        Assert.False(facts.IsBanned);
    }

    [Theory]
    [InlineData("legal")]
    [InlineData(null)]
    public void CreateFacts_ManaCryptWithLegalOrMissingStatus_ReportsBanned(string? status)
    {
        var legalities = status is null ? null : new Dictionary<string, string> { ["commander"] = status };
        var facts = ModularCardLegalityRules.CreateFacts("Mana Crypt", "Artifact", [], [], legalities);

        Assert.NotNull(facts);
        Assert.True(facts.IsBanned);
    }

    [Fact]
    public void CreateFacts_UnknownStatus_ReturnsNull()
    {
        Assert.Null(CreateFacts(status: "restricted"));
    }

    /// <summary>Verifies mapping rejects missing color identity.</summary>
    [Fact]
    public void CreateFacts_NullColorIdentity_ReturnsNull()
    {
        Assert.Null(ModularCardLegalityRules.CreateFacts("Mountain", null, [], null, new Dictionary<string, string> { ["commander"] = "legal" }));
    }

    /// <summary>Verifies Fire // Ice retains both colors.</summary>
    [Fact]
    public void CreateFacts_SplitCardIdentity_PassesThrough()
    {
        var facts = ModularCardLegalityRules.CreateFacts("Fire // Ice", "Instant // Instant", [], ["R", "U"],
            new Dictionary<string, string> { ["commander"] = "legal" });

        Assert.NotNull(facts);
        Assert.Equal(new[] { "R", "U" }, facts.ColorIdentity);
    }

    /// <summary>Verifies basic lands remain uncapped.</summary>
    [Theory]
    [InlineData("Basic Land")]
    [InlineData("Basic Land — Forest")]
    [InlineData("Basic Snow Land — Island")]
    public void CreateFacts_BasicTypeLines_AreExemptWithoutCap(string typeLine)
    {
        var facts = CreateFacts(typeLine: typeLine);

        Assert.NotNull(facts);
        Assert.True(facts.IsSingletonExempt);
        Assert.Null(facts.MaxCopies);
    }

    /// <summary>Verifies legendary lands are not exempt.</summary>
    [Fact]
    public void CreateFacts_LegendaryLand_IsNotExempt()
    {
        var facts = CreateFacts(typeLine: "Legendary Land");

        Assert.NotNull(facts);
        Assert.False(facts.IsSingletonExempt);
        Assert.Null(facts.MaxCopies);
    }

    /// <summary>Verifies ordinary cards are not exempt.</summary>
    [Fact]
    public void CreateFacts_OrdinaryCard_IsNotExempt()
    {
        var facts = CreateFacts(typeLine: "Creature");

        Assert.NotNull(facts);
        Assert.False(facts.IsSingletonExempt);
        Assert.Null(facts.MaxCopies);
    }

    /// <summary>Verifies Relentless Rats has no cap.</summary>
    [Fact]
    public void CreateFacts_AnyNumberOracle_IsExemptWithoutCap()
    {
        var facts = CreateFacts(oracleTexts: ["A deck can have any number of cards named Relentless Rats."]);

        Assert.NotNull(facts);
        Assert.True(facts.IsSingletonExempt);
        Assert.Null(facts.MaxCopies);
    }

    /// <summary>Verifies written and numeric copy caps are preserved.</summary>
    [Theory]
    [InlineData("A deck can have up to nine cards named Nazgûl.", 9)]
    [InlineData("A deck can have up to seven cards named Seven Dwarves.", 7)]
    [InlineData("A deck can have up to 12 cards named Test Card.", 12)]
    public void CreateFacts_UpToOracle_CapsAtExpectedNumber(string oracleText, int expected)
    {
        var facts = CreateFacts(oracleTexts: [oracleText]);

        Assert.NotNull(facts);
        Assert.True(facts.IsSingletonExempt);
        Assert.Equal(expected, facts.MaxCopies);
    }

    /// <summary>Verifies an unreadable copy cap is reported as unverifiable.</summary>
    [Fact]
    public void CreateFacts_UpToUnknownWord_ReturnsNull()
    {
        var facts = CreateFacts(oracleTexts: ["A deck can have up to umpteen cards named Test Card."]);

        Assert.Null(facts);
    }

    /// <summary>Verifies the second face can grant exemption.</summary>
    [Fact]
    public void CreateFacts_SentenceOnSecondFaceOnly_IsExempt()
    {
        var facts = CreateFacts(oracleTexts: [null, "A deck can have any number of cards named Relentless Rats."]);

        Assert.NotNull(facts);
        Assert.True(facts.IsSingletonExempt);
        Assert.Null(facts.MaxCopies);
    }

    private static ModularCardLegalityFacts? CreateFacts(string? typeLine = null,
        IReadOnlyList<string?>? oracleTexts = null, string status = "legal")
        => ModularCardLegalityRules.CreateFacts("Test Card", typeLine, oracleTexts ?? [], [],
            new Dictionary<string, string> { ["commander"] = status });
}
