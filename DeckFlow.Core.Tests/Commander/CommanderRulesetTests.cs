using System.Text;
using System.Text.Json.Nodes;
using DeckFlow.Core.Commander;

namespace DeckFlow.Core.Tests.Commander;

/// <summary>Tests the December Commander ruleset snapshot and load validation.</summary>
public sealed class CommanderRulesetTests
{
    [Fact]
    public void LoadEmbedded_DecemberSnapshot_ExposesMetadataAndBans()
    {
        var ruleset = CommanderRuleset.LoadEmbedded();

        Assert.Equal("commander-2026-12-14", ruleset.RulesetId);
        Assert.Equal(new DateOnly(2026, 12, 14), ruleset.EffectiveDate);
        Assert.Same(CommanderBanRuleset.LoadEmbedded(), ruleset.BanRuleset);
        Assert.Equal(59, ruleset.GameChangers.Count);
        Assert.Equal(12, ruleset.MassLandDenialCards.Count);
        Assert.Equal(9, ruleset.ExtraTurnCards.Count);
    }

    [Fact]
    public void Ruleset_MultipleProviders_ReturnSameEmbeddedSnapshot()
    {
        ICommanderRulesetProvider first = new EmbeddedCommanderRulesetProvider();
        ICommanderRulesetProvider second = new EmbeddedCommanderRulesetProvider();

        Assert.Same(CommanderRuleset.LoadEmbedded(), first.Ruleset);
        Assert.Same(first.Ruleset, second.Ruleset);
    }

    [Theory]
    [InlineData(CommanderGameChangerCategory.Disruption, 17,
        "Aura Shards;Braids, Cabal Minion;Cyclonic Rift;Drannith Magistrate;Farewell;Fierce Guardianship;Force of Will;"
        + "Glacial Chasm;Grand Arbiter Augustin IV;Humility;Narset, Parter of Veils;Notion Thief;Opposition Agent;"
        + "Orcish Bowmasters;Teferi's Protection;Tergrid, God of Fright;The Tabernacle at Pendrell Vale")]
    [InlineData(CommanderGameChangerCategory.Tutors, 15,
        "Crop Rotation;Demonic Consultation;Demonic Tutor;Enlightened Tutor;Entomb;Gamble;Gifts Ungiven;Imperial Seal;"
        + "Intuition;Mystical Tutor;Natural Order;Survival of the Fittest;Tainted Pact;Vampiric Tutor;Worldly Tutor")]
    [InlineData(CommanderGameChangerCategory.ResourceAdvantage, 11,
        "Bolas's Citadel;Field of the Dead;Griselbrand;Jeska's Will;Mana Drain;Necropotence;Rhystic Study;Seedborn Muse;"
        + "Smothering Tithe;Sylvan Primordial;The One Ring")]
    [InlineData(CommanderGameChangerCategory.PermanentFastMana, 12,
        "Ancient Tomb;Chrome Mox;Gaea's Cradle;Gemstone Caverns;Grim Monolith;Lion's Eye Diamond;Mana Vault;"
        + "Mishra's Workshop;Mox Amber;Mox Diamond;Mox Opal;Serra's Sanctum")]
    [InlineData(CommanderGameChangerCategory.ComboPieces, 4,
        "Ad Nauseam;Displacer Kitten;Thassa's Oracle;Underworld Breach")]
    public void LoadEmbedded_GameChangerCategory_MatchesAppendixA(
        CommanderGameChangerCategory category,
        int count,
        string expectedNames)
    {
        var actual = CommanderRuleset.LoadEmbedded().GameChangers
            .Where(card => card.Category == category)
            .Select(card => card.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(count, actual.Length);
        Assert.Equal(expectedNames.Split(';').Order(StringComparer.Ordinal), actual);
    }

    [Theory]
    [InlineData(1, "Exhibition", "Exhibition", "about 9", 0, 0, false, false, false)]
    [InlineData(2, "Battlecruiser", "Core", "about 8", 0, 0, false, false, false)]
    [InlineData(3, "Clash", "Upgraded", "about 7", 3, 0, false, false, false)]
    [InlineData(4, "High-Power", "Optimized", "about 5", 6, 3, true, true, false)]
    [InlineData(5, "Unlimited", "cEDH", "not stated", null, null, true, true, true)]
    public void LoadEmbedded_Tier_MatchesPublishedConstraints(
        int number,
        string name,
        string legacyName,
        string setupTurns,
        int? gameChangerCap,
        int? fastManaCap,
        bool combosAllowed,
        bool extraTurnPlanAllowed,
        bool massLandDenialAllowed)
    {
        var tier = CommanderRuleset.LoadEmbedded().Tiers[number - 1];

        Assert.Equal(number, tier.Number);
        Assert.Equal(name, tier.Name);
        Assert.Equal(legacyName, tier.LegacyName);
        Assert.Equal(setupTurns, tier.SetupTurns);
        Assert.Equal(gameChangerCap, tier.MaxGameChangers);
        Assert.Equal(fastManaCap, tier.MaxPermanentFastManaGameChangers);
        Assert.Equal(combosAllowed, tier.TwoCardCombosAllowed);
        Assert.Equal(extraTurnPlanAllowed, tier.DeclaredMultiExtraTurnPlanAllowed);
        Assert.Equal(massLandDenialAllowed, tier.MassLandDenialAllowed);
    }

    [Theory]
    [InlineData("Biorhythm")]
    [InlineData("Coalition Victory")]
    [InlineData("Consecrated Sphinx")]
    [InlineData("Panoptic Mirror")]
    public void TryGetGameChanger_RemovedCard_ReturnsFalse(string name)
    {
        Assert.False(CommanderRuleset.LoadEmbedded().TryGetGameChanger(name, out _));
    }

    [Fact]
    public void TryGetGameChanger_TergridSplitFaceAlias_ReturnsCanonicalEntry()
    {
        const string alias = "Tergrid, God of Fright // Tergrid's Lantern";
        var ruleset = CommanderRuleset.LoadEmbedded();

        Assert.True(ruleset.TryGetGameChanger("Tergrid, God of Fright", out var canonical));
        Assert.True(ruleset.TryGetGameChanger("  tergrid, GOD OF FRIGHT // Tergrid's Lantern  ", out var alternate));
        Assert.Same(canonical, alternate);
        Assert.Contains(alias, canonical!.Aliases);
        Assert.Equal(ruleset.NormalizeCardName(canonical.Name), ruleset.NormalizeCardName(alias));
    }

    [Fact]
    public void NormalizeCardName_DistinctAliasKey_ReturnsCanonicalKey()
    {
        var data = ReadEmbeddedJson();
        FindGameChanger(data, "Aura Shards")["aliases"] = new JsonArray("Alternate Aura Shards");
        var ruleset = LoadJson(data.ToJsonString());

        Assert.True(ruleset.TryGetGameChanger(" alternate aura shards ", out var card));
        Assert.Equal("Aura Shards", card!.Name);
        Assert.Equal(ruleset.NormalizeCardName(card.Name), ruleset.NormalizeCardName("Alternate Aura Shards"));
    }

    [Fact]
    public void IsMassLandDenial_NormalizedName_MatchesDetectionList()
    {
        var ruleset = CommanderRuleset.LoadEmbedded();

        Assert.True(ruleset.IsMassLandDenial("  aRmAgEdDoN  "));
        Assert.False(ruleset.IsMassLandDenial("Time Walk"));
    }

    [Fact]
    public void IsExtraTurnCard_NamedBanTimeWalk_MatchesDetectionList()
    {
        var ruleset = CommanderRuleset.LoadEmbedded();

        Assert.Contains("Time Walk", ruleset.BanRuleset.NamedBans);
        Assert.True(ruleset.IsExtraTurnCard("  time WALK  "));
        Assert.False(ruleset.IsExtraTurnCard("Armageddon"));
    }

    [Theory]
    [InlineData(4, "[1, 2, 3, 4, 4]")]
    [InlineData(6, "[1, 2, 3, 4, 6]")]
    [InlineData(null, "[1, 2, 3, 4]")]
    public void Load_InvalidTierNumbers_NamesDefect(int? tierNumber, string actualNumbers)
    {
        var data = ReadEmbeddedJson();
        var tiers = data["tiers"]!.AsArray();
        if (tierNumber is { } number)
        {
            tiers[4]!["number"] = number;
        }
        else
        {
            tiers.RemoveAt(4);
        }

        AssertInvalid(data, "tiers must be numbered exactly 1 through 5", actualNumbers);
    }

    [Fact]
    public void Load_CollidingCardNames_NamesBothCards()
    {
        var data = ReadEmbeddedJson();
        FindGameChanger(data, "Entomb")["name"] = "aura shards";

        AssertInvalid(data, "same normalized name or alias", "Aura Shards", "aura shards");
    }

    [Fact]
    public void Load_AliasCollidesWithAnotherCardName_NamesBothCards()
    {
        var data = ReadEmbeddedJson();
        FindGameChanger(data, "Aura Shards")["aliases"] = new JsonArray(" entomb ");

        AssertInvalid(data, "same normalized name or alias", "Aura Shards", "Entomb");
    }

    [Fact]
    public void Load_AliasesCollide_NamesBothCards()
    {
        var data = ReadEmbeddedJson();
        FindGameChanger(data, "Aura Shards")["aliases"] = new JsonArray("Shared Alias");
        FindGameChanger(data, "Entomb")["aliases"] = new JsonArray("shared alias");

        AssertInvalid(data, "same normalized name or alias", "Aura Shards", "Entomb", "shared alias");
    }

    [Fact]
    public void Load_RepeatedSplitFaceAlias_NamesCollision()
    {
        const string alias = "Tergrid, God of Fright // Tergrid's Lantern";
        var data = ReadEmbeddedJson();
        FindGameChanger(data, "Tergrid, God of Fright")["aliases"]!.AsArray().Add(alias);

        AssertInvalid(data, "same normalized name or alias", alias);
    }

    [Fact]
    public void Load_MissingCategory_NamesCardAndDefect()
    {
        var data = ReadEmbeddedJson();
        FindGameChanger(data, "Aura Shards").Remove("category");

        AssertInvalid(data, "missing a category", "Aura Shards");
    }

    [Theory]
    [InlineData("InvalidCategory")]
    [InlineData("5")]
    public void Load_UnknownCategory_NamesCardAndDefect(string category)
    {
        var data = ReadEmbeddedJson();
        FindGameChanger(data, "Aura Shards")["category"] = category;

        AssertInvalid(data, "invalid category", "Aura Shards", category);
    }

    [Fact]
    public void Load_CategoryArray_NamesCardAndDefect()
    {
        var data = ReadEmbeddedJson();
        FindGameChanger(data, "Aura Shards")["category"] = new JsonArray("Disruption", "Tutors");

        AssertInvalid(data, "Expected exactly one known category", "Aura Shards", "Disruption", "Tutors");
    }

    [Fact]
    public void Load_DuplicateCategoryProperty_NamesCardAndDefect()
    {
        var json = ReadEmbeddedJson().ToJsonString().Replace(
            "\"name\":\"Aura Shards\",\"category\":\"Disruption\"",
            "\"name\":\"Aura Shards\",\"category\":\"Disruption\",\"category\":\"Tutors\"",
            StringComparison.Ordinal);

        var exception = Assert.Throws<InvalidDataException>(() => LoadJson(json));

        Assert.Contains("more than one category", exception.Message);
        Assert.Contains("Aura Shards", exception.Message);
    }

    [Fact]
    public void Load_WrongCategoryCount_NamesCategoryAndCounts()
    {
        var data = ReadEmbeddedJson();
        FindGameChanger(data, "Aura Shards")["category"] = "Tutors";

        AssertInvalid(data, "category count for 'Disruption' is 16. Expected 17.");
    }

    [Fact]
    public void Load_GameChangerIsNamedBan_NamesCardAndDefect()
    {
        var data = ReadEmbeddedJson();
        data["namedBans"]!.AsArray().Add(" aura shards ");

        AssertInvalid(data, "both a named ban and a Game Changer", "Aura Shards");
    }

    [Fact]
    public void Load_GameChangerAliasIsNamedBan_NamesCardAndDefect()
    {
        var data = ReadEmbeddedJson();
        FindGameChanger(data, "Aura Shards")["aliases"] = new JsonArray("Time Walk");

        AssertInvalid(data, "both a named ban and a Game Changer", "Aura Shards", "Time Walk");
    }

    [Fact]
    public void Load_UnbanOverrideIsNamedBan_NamesCardAndDefect()
    {
        var data = ReadEmbeddedJson();
        data["namedBans"]!.AsArray().Add("Griselbrand");

        AssertInvalid(data, "both a named ban and an unban override", "Griselbrand");
    }

    [Theory]
    [InlineData("maxGameChangers", nameof(CommanderTier.MaxGameChangers))]
    [InlineData("maxPermanentFastManaGameChangers", nameof(CommanderTier.MaxPermanentFastManaGameChangers))]
    public void Load_NegativeTierCap_RejectsTierAndNamesField(string jsonField, string tierField)
    {
        var data = ReadEmbeddedJson();
        var tier = data["tiers"]!.AsArray().Single(entry => entry!["number"]!.GetValue<int>() == 4)!;
        tier[jsonField] = -1;

        AssertInvalid(data, "Tier 4", tierField, "must be nonnegative");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public void GetTier_ValidNumber_ReturnsMatchingTier(int number)
    {
        var ruleset = CommanderRuleset.LoadEmbedded();

        Assert.Equal(number, ruleset.GetTier(number).Number);
        Assert.True(ruleset.TryGetTier(number, out var tier));
        Assert.Same(ruleset.GetTier(number), tier);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void GetTier_InvalidNumber_ThrowsNamingValidRange(int number)
    {
        var ruleset = CommanderRuleset.LoadEmbedded();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => ruleset.GetTier(number));

        Assert.Equal("number", exception.ParamName);
        Assert.Equal(number, exception.ActualValue);
        Assert.Contains("1 through 5", exception.Message);
        Assert.False(ruleset.TryGetTier(number, out var tier));
        Assert.Null(tier);
    }

    private static JsonObject ReadEmbeddedJson()
    {
        using var stream = typeof(CommanderRuleset).Assembly.GetManifestResourceStream("DeckFlow.Core.Commander.Ruleset.json")!;
        return JsonNode.Parse(stream)!.AsObject();
    }

    private static JsonObject FindGameChanger(JsonObject data, string name) => data["gameChangers"]!.AsArray()
        .Single(card => card!["name"]!.GetValue<string>() == name)!.AsObject();

    private static CommanderRuleset LoadJson(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return CommanderRuleset.Load(stream);
    }

    private static void AssertInvalid(JsonObject data, params string[] messageParts)
    {
        var exception = Assert.Throws<InvalidDataException>(() => LoadJson(data.ToJsonString()));
        foreach (var part in messageParts)
        {
            Assert.Contains(part, exception.Message);
        }
    }
}
