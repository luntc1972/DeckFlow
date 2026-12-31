using DeckFlow.Core.Knowledge.CardGrounding;
using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.Tests.Knowledge.CardGrounding;

/// <summary>
/// Tests for the pure card-grounding decision rules.
/// </summary>
public sealed class CardGroundingRulesTests
{
    /// <summary>
    /// Verifies Commander legality rejects null, missing, and non-legal statuses.
    /// </summary>
    /// <param name="commanderStatus">Commander legality status to evaluate.</param>
    /// <param name="expected">Expected legality verdict.</param>
    [Theory]
    [InlineData("legal", true)]
    [InlineData("LEGAL", true)]
    [InlineData("banned", false)]
    [InlineData("not_legal", false)]
    [InlineData("restricted", false)]
    public void IsLegalForCommander_ReturnsExpectedVerdictForCommanderStatus(string commanderStatus, bool expected)
    {
        IReadOnlyDictionary<string, string> legalities = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["commander"] = commanderStatus,
        };

        var result = CardGroundingRules.IsLegalForCommander("Mountain", legalities);

        Assert.Equal(expected, result);
    }

    /// <summary>
    /// Verifies Commander legality fails closed for missing commander data.
    /// </summary>
    [Fact]
    public void IsLegalForCommander_ReturnsFalseWhenLegalitiesAreNull()
    {
        var result = CardGroundingRules.IsLegalForCommander("Mountain", null);

        Assert.False(result);
    }

    /// <summary>
    /// Preserves the current answer for a Mountain with no Commander entry (plan test 4a).
    /// </summary>
    [Fact]
    public void IsLegalForCommander_MountainWithoutCommanderStatus_ReturnsFalse()
    {
        IReadOnlyDictionary<string, string> legalities = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["modern"] = "legal",
        };

        var result = CardGroundingRules.IsLegalForCommander("Mountain", legalities);

        Assert.False(result);
    }

    /// <summary>Preserves the current answer for a Mountain reported as not legal (plan test 4a).</summary>
    [Fact]
    public void IsLegalForCommander_MountainWithNotLegalCommanderStatus_ReturnsFalse()
    {
        IReadOnlyDictionary<string, string> legalities = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["commander"] = "not_legal",
        };

        Assert.False(CardGroundingRules.IsLegalForCommander("Mountain", legalities));
    }

    /// <summary>Distinguishes known legality from unknown data and honors ban ruleset overrides.</summary>
    [Theory]
    [InlineData("Mountain", "legal", false, true)]
    [InlineData("Mountain", "banned", false, false)]
    [InlineData("Mountain", "not_legal", false, false)]
    [InlineData("Mountain", "restricted", false, null)]
    [InlineData("Mountain", null, true, null)]
    [InlineData("Mountain", null, false, null)]
    [InlineData("Mana Crypt", null, false, false)]
    [InlineData("Griselbrand", "banned", false, true)]
    public void GetCommanderLegality_ReturnsExpectedResult(string cardName, string? status, bool missingKey, bool? expected)
    {
        var legalities = status is not null ? new Dictionary<string, string> { ["commander"] = status }
            : missingKey ? new Dictionary<string, string> { ["modern"] = "legal" }
            : null;

        Assert.Equal(expected, CardGroundingRules.GetCommanderLegality(cardName, legalities));
    }

    [Fact]
    public void IsLegalForCommander_GriselbrandWithUpstreamBan_ReturnsTrue()
    {
        Assert.True(CardGroundingRules.IsLegalForCommander("Griselbrand",
            new Dictionary<string, string> { ["commander"] = "banned" }));
    }

    [Theory]
    [InlineData("legal")]
    [InlineData(null)]
    public void IsLegalForCommander_ManaCryptWithLegalOrMissingStatus_ReturnsFalse(string? status)
    {
        var legalities = status is null ? null : new Dictionary<string, string> { ["commander"] = status };
        Assert.False(CardGroundingRules.IsLegalForCommander("Mana Crypt", legalities));
    }

    /// <summary>
    /// Verifies color identity acceptance is a subset check with a colorless exemption.
    /// </summary>
    /// <param name="cardIdentity">Card identity to evaluate.</param>
    /// <param name="expected">Expected subset result.</param>
    [Theory]
    [MemberData(nameof(ColorIdentityCases))]
    public void IsWithinColorIdentity_ReturnsExpectedVerdict(
        IReadOnlyList<string>? cardIdentity,
        bool expected)
    {
        IReadOnlySet<string> commanderIdentity = new HashSet<string>(["G", "U"]);

        var result = CardGroundingRules.IsWithinColorIdentity(cardIdentity, commanderIdentity);

        Assert.Equal(expected, result);
    }

    /// <summary>
    /// Verifies color identity comparison ignores casing supplied by callers.
    /// </summary>
    [Fact]
    public void IsWithinColorIdentity_ReturnsTrueForMixedCaseCommanderIdentity()
    {
        IReadOnlySet<string> commanderIdentity = new HashSet<string>(["g", "u"]);

        var result = CardGroundingRules.IsWithinColorIdentity(["G"], commanderIdentity);

        Assert.True(result);
    }

    /// <summary>
    /// Verifies basic lands are exempt from singleton duplicate checks.
    /// </summary>
    [Fact]
    public void IsSingletonViolation_ReturnsFalseForBasicLandEvenWhenPresent()
    {
        IReadOnlySet<string> deckCardNames = CreateNormalizedDeckCardNames("Forest");

        var result = CardGroundingRules.IsSingletonViolation("Forest", "Basic Land - Forest", deckCardNames);

        Assert.False(result);
    }

    /// <summary>
    /// Verifies snow basic lands are exempt from singleton duplicate checks.
    /// </summary>
    [Fact]
    public void IsSingletonViolation_ReturnsFalseForSnowBasicLandEvenWhenPresent()
    {
        IReadOnlySet<string> deckCardNames = CreateNormalizedDeckCardNames("Snow-Covered Forest");

        var result = CardGroundingRules.IsSingletonViolation("Snow-Covered Forest", "Basic Snow Land — Forest", deckCardNames);

        Assert.False(result);
    }

    /// <summary>
    /// Verifies non-basic lands remain subject to singleton duplicate checks.
    /// </summary>
    [Fact]
    public void IsSingletonViolation_ReturnsTrueForPresentLegendaryLand()
    {
        IReadOnlySet<string> deckCardNames = CreateNormalizedDeckCardNames("Gaea's Cradle");

        var result = CardGroundingRules.IsSingletonViolation("Gaea's Cradle", "Legendary Land", deckCardNames);

        Assert.True(result);
    }

    /// <summary>
    /// Verifies a present non-basic card is treated as a singleton violation.
    /// </summary>
    [Fact]
    public void IsSingletonViolation_ReturnsTrueForPresentNonBasicCard()
    {
        IReadOnlySet<string> deckCardNames = CreateNormalizedDeckCardNames("Sol Ring");

        var result = CardGroundingRules.IsSingletonViolation("Sol Ring", "Artifact", deckCardNames);

        Assert.True(result);
    }

    /// <summary>
    /// Verifies a missing non-basic card is not treated as a singleton violation.
    /// </summary>
    [Fact]
    public void IsSingletonViolation_ReturnsFalseForAbsentNonBasicCard()
    {
        IReadOnlySet<string> deckCardNames = CreateNormalizedDeckCardNames("Arcane Signet");

        var result = CardGroundingRules.IsSingletonViolation("Sol Ring", "Artifact", deckCardNames);

        Assert.False(result);
    }

    /// <summary>
    /// Verifies punctuation normalization catches duplicate names.
    /// </summary>
    [Fact]
    public void IsSingletonViolation_ReturnsTrueForPunctuationNormalizedDuplicate()
    {
        IReadOnlySet<string> deckCardNames = CreateNormalizedDeckCardNames("Commander's Sphere");

        var result = CardGroundingRules.IsSingletonViolation("Commander's Sphere", "Artifact", deckCardNames);

        Assert.True(result);
    }

    /// <summary>
    /// Verifies raw deck names are normalized before singleton duplicate checks.
    /// </summary>
    [Fact]
    public void IsSingletonViolation_ReturnsTrueForRawUnnormalizedDuplicate()
    {
        IReadOnlySet<string> deckCardNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "Commander's Sphere",
        };

        var result = CardGroundingRules.IsSingletonViolation("Commander's Sphere", "Artifact", deckCardNames);

        Assert.True(result);
    }

    /// <summary>
    /// Verifies DFC names compare on their normalized front face.
    /// </summary>
    [Fact]
    public void IsSingletonViolation_ReturnsTrueForDoubleFacedCardFrontFaceMatch()
    {
        IReadOnlySet<string> deckCardNames = CreateNormalizedDeckCardNames("Blex, Vexing Pest // Search for Blex");

        var result = CardGroundingRules.IsSingletonViolation("Blex, Vexing Pest // Search for Blex", "Legendary Creature - Pest", deckCardNames);

        Assert.True(result);
    }

    /// <summary>
    /// Verifies castability requires every colored pip to be present in the deck's produced colors.
    /// </summary>
    /// <param name="manaCost">Mana cost to evaluate.</param>
    /// <param name="producedColors">Produced colors available in the deck.</param>
    /// <param name="expected">Expected castability verdict.</param>
    [Theory]
    [MemberData(nameof(CastableCases))]
    public void IsCastable_ReturnsExpectedVerdict(string? manaCost, IReadOnlySet<char> producedColors, bool expected)
    {
        var result = CardGroundingRules.IsCastable(manaCost, producedColors);

        Assert.Equal(expected, result);
    }

    /// <summary>
    /// Supplies color identity scenarios for subset checking.
    /// </summary>
    /// <returns>Color identity test cases.</returns>
    public static IEnumerable<object?[]> ColorIdentityCases()
    {
        yield return [null, true];
        yield return [Array.Empty<string>(), true];
        yield return [new[] { "G" }, true];
        yield return [new[] { "G", "U" }, true];
        yield return [new[] { "W" }, false];
        yield return [new[] { "G", "W" }, false];
    }

    /// <summary>
    /// Supplies castability scenarios for pip-coverage checking.
    /// </summary>
    /// <returns>Castability test cases.</returns>
    public static IEnumerable<object?[]> CastableCases()
    {
        yield return [null, new HashSet<char>(), true];
        yield return [string.Empty, new HashSet<char>(), true];
        yield return ["{3}", new HashSet<char>(), true];
        yield return ["{1}{U}", new HashSet<char>(['U']), true];
        yield return ["{1}{U}", new HashSet<char>(), false];
        yield return ["{W/U}{G}", new HashSet<char>(['W', 'U', 'G']), true];
        yield return ["{W/U}{G}", new HashSet<char>(['U', 'G']), true];
        yield return ["{W/U}{G}", new HashSet<char>(['G']), false];
        yield return ["{X}{2}{R}", new HashSet<char>(['R']), true];
        yield return ["{W/P}", new HashSet<char>(), true];
        yield return ["{2/W}", new HashSet<char>(), true];
    }

    private static IReadOnlySet<string> CreateNormalizedDeckCardNames(string cardName)
        => new HashSet<string>(StringComparer.Ordinal) { CardNormalizer.Normalize(cardName) };

    /// <summary>Verifies basic and nonbasic land type lines are distinguished.</summary>
    [Theory]
    [InlineData("Basic Land", true)]
    [InlineData("Basic Land — Forest", true)]
    [InlineData("Basic Snow Land — Island", true)]
    [InlineData("Legendary Land", false)]
    [InlineData("Snow Land — Island", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsBasicLandTypeLine_ReturnsExpectedVerdict(string? typeLine, bool expected)
    {
        Assert.Equal(expected, CardGroundingRules.IsBasicLandTypeLine(typeLine));
    }
}
