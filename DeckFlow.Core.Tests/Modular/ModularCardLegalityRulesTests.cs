using DeckFlow.Core.Modular;

namespace DeckFlow.Core.Tests.Modular;

/// <summary>Tests Commander legality facts against resolved card data.</summary>
public sealed class ModularCardLegalityRulesTests
{
    /// <summary>Verifies Black Lotus is banned.</summary>
    [Fact]
    public void CreateFacts_BannedStatus_IsBanned()
    {
        var facts = CreateFacts(status: "banned");

        Assert.NotNull(facts);
        Assert.True(facts.IsBanned);
    }

    /// <summary>Verifies Ambiguity is treated as banned.</summary>
    [Fact]
    public void CreateFacts_NotLegalStatus_IsBanned()
    {
        var facts = CreateFacts(status: "not_legal");

        Assert.NotNull(facts);
        Assert.True(facts.IsBanned);
    }

    /// <summary>Verifies Kenrith is not banned.</summary>
    [Fact]
    public void CreateFacts_LegalStatus_IsNotBanned()
    {
        var facts = CreateFacts(status: "legal");

        Assert.NotNull(facts);
        Assert.False(facts.IsBanned);
    }

    /// <summary>Verifies synthetic mixed-case status is recognized.</summary>
    [Fact]
    public void CreateFacts_StatusIgnoresCase()
    {
        var facts = CreateFacts(status: "Banned");

        Assert.NotNull(facts);
        Assert.True(facts.IsBanned);
    }

    /// <summary>Verifies mapping rejects missing legalities.</summary>
    [Fact]
    public void CreateFacts_MissingLegalities_ReturnsNull()
    {
        Assert.Null(ModularCardLegalityRules.CreateFacts(null, [], [], null));
    }

    /// <summary>Verifies mapping rejects absent Commander status.</summary>
    [Fact]
    public void CreateFacts_MissingCommanderKey_ReturnsNull()
    {
        Assert.Null(ModularCardLegalityRules.CreateFacts(null, [], [], new Dictionary<string, string> { ["modern"] = "legal" }));
    }

    /// <summary>Verifies mapping rejects unrecognized Commander status.</summary>
    [Fact]
    public void CreateFacts_UnknownStatus_ReturnsNull()
    {
        Assert.Null(CreateFacts(status: "restricted"));
    }

    /// <summary>Verifies mapping rejects missing color identity.</summary>
    [Fact]
    public void CreateFacts_NullColorIdentity_ReturnsNull()
    {
        Assert.Null(ModularCardLegalityRules.CreateFacts(null, [], null, new Dictionary<string, string> { ["commander"] = "legal" }));
    }

    /// <summary>Verifies Fire // Ice retains both colors.</summary>
    [Fact]
    public void CreateFacts_SplitCardIdentity_PassesThrough()
    {
        var facts = ModularCardLegalityRules.CreateFacts("Instant // Instant", [], ["R", "U"],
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

    /// <summary>Verifies Nazgûl is capped at nine.</summary>
    [Fact]
    public void CreateFacts_UpToNineOracle_CapsAtNine()
    {
        var facts = CreateFacts(oracleTexts: ["A deck can have up to nine cards named Nazgûl."]);

        Assert.NotNull(facts);
        Assert.True(facts.IsSingletonExempt);
        Assert.True(facts.MaxCopies == 9, "RED CreateFacts_UpToNineOracle_CapsAtNine");
    }

    /// <summary>Verifies Seven Dwarves is capped at seven.</summary>
    [Fact]
    public void CreateFacts_UpToSevenOracle_CapsAtSeven()
    {
        var facts = CreateFacts(oracleTexts: ["A deck can have up to seven cards named Seven Dwarves."]);

        Assert.NotNull(facts);
        Assert.True(facts.IsSingletonExempt);
        Assert.True(facts.MaxCopies == 7, "RED CreateFacts_UpToSevenOracle_CapsAtSeven");
    }

    /// <summary>Verifies synthetic numeric cap is preserved.</summary>
    [Fact]
    public void CreateFacts_UpToDigitsOracle_CapsAtThatNumber()
    {
        var facts = CreateFacts(oracleTexts: ["A deck can have up to 12 cards named Test Card."]);

        Assert.NotNull(facts);
        Assert.True(facts.IsSingletonExempt);
        Assert.True(facts.MaxCopies == 12, "RED CreateFacts_UpToDigitsOracle_CapsAtThatNumber");
    }

    /// <summary>Verifies synthetic unknown cap word remains uncapped.</summary>
    [Fact]
    public void CreateFacts_UpToUnknownWord_IsExemptWithoutCap()
    {
        var facts = CreateFacts(oracleTexts: ["A deck can have up to umpteen cards named Test Card."]);

        Assert.NotNull(facts);
        Assert.True(facts.IsSingletonExempt);
        Assert.Null(facts.MaxCopies);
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
        => ModularCardLegalityRules.CreateFacts(typeLine, oracleTexts ?? [], [],
            new Dictionary<string, string> { ["commander"] = status });
}
