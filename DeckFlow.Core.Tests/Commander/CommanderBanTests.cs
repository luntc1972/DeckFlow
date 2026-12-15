using System.Text.Json;
using DeckFlow.Core.Commander;

namespace DeckFlow.Core.Tests.Commander;

/// <summary>Tests the embedded Commander ban snapshot and resolver precedence.</summary>
public sealed class CommanderBanTests
{
    /// <summary>Verifies that LoadEmbedded reuses the shared ruleset instance.</summary>
    [Fact]
    public void LoadEmbedded_ReusesSharedRuleset()
    {
        Assert.Same(CommanderBanRuleset.LoadEmbedded(), CommanderBanRuleset.LoadEmbedded());
    }

    /// <summary>Verifies all 40 named bans from Appendix B (plan test 1).</summary>
    [Fact]
    public void LoadEmbedded_AppendixBSnapshot_ContainsExactlyTheNamedBans()
    {
        string[] expected =
        [
            "Ancestral Recall", "Balance", "Black Lotus", "Channel", "Chaos Orb", "Dockside Extortionist",
            "Emrakul, the Aeons Torn", "Erayo, Soratami Ascendant", "Falling Star", "Fastbond", "Flash",
            "Golos, Tireless Pilgrim", "Hullbreacher", "Iona, Shield of Emeria", "Jeweled Lotus", "Karakas",
            "Leovold, Emissary of Trest", "Library of Alexandria", "Limited Resources", "Mana Crypt",
            "Mox Emerald", "Mox Jet", "Mox Pearl", "Mox Ruby", "Mox Sapphire", "Nadu, Winged Wisdom",
            "Paradox Engine", "Primeval Titan", "Prophet of Kruphix", "Recurring Nightmare",
            "Rofellos, Llanowar Emissary", "Shahrazad", "Sundering Titan", "Time Vault", "Time Walk", "Tinker",
            "Tolarian Academy", "Trade Secrets", "Upheaval", "Yawgmoth's Bargain",
        ];

        var ruleset = CommanderBanRuleset.LoadEmbedded();

        Assert.Equal(expected.Order(StringComparer.Ordinal), ruleset.NamedBans.Order(StringComparer.Ordinal));
    }

    /// <summary>Verifies the snapshot's date and the other Appendix B entries.</summary>
    [Fact]
    public void LoadEmbedded_AppendixBExceptions_ContainsLutriAndBothDatedOverrides()
    {
        var ruleset = CommanderBanRuleset.LoadEmbedded();
        var effectiveDate = new DateOnly(2026, 12, 14);

        Assert.Equal(effectiveDate, ruleset.EffectiveDate);
        Assert.Equal("Lutri, the Spellchaser", Assert.Single(ruleset.CompanionOnly));
        Assert.Equal(2, ruleset.UnbanOverrides.Count);
        Assert.Equal(effectiveDate, ruleset.UnbanOverrides["Griselbrand"]);
        Assert.Equal(effectiveDate, ruleset.UnbanOverrides["Sylvan Primordial"]);
    }

    /// <summary>Verifies new upstream bans still take effect (plan test 3).</summary>
    [Fact]
    public void Resolve_UnlistedCardWithBannedUpstream_ReturnsUpstreamBan()
    {
        var result = new CommanderBanResolver().Resolve("Sol Ring", upstreamCommanderStatus: "banned");

        Assert.Equal(CommanderBanStatus.Banned, result.Status);
        Assert.Equal<CommanderBanSource?>(CommanderBanSource.Upstream, result.Source);
    }

    /// <summary>Verifies Lutri's status for every placement and relevant upstream status (plan test 4).</summary>
    [Theory]
    [InlineData(CommanderCardPlacement.Companion, "banned", CommanderBanStatus.Banned)]
    [InlineData(CommanderCardPlacement.Companion, "legal", CommanderBanStatus.Banned)]
    [InlineData(CommanderCardPlacement.Companion, "not_legal", CommanderBanStatus.Banned)]
    [InlineData(CommanderCardPlacement.Companion, null, CommanderBanStatus.Banned)]
    [InlineData(CommanderCardPlacement.MainDeck, "banned", CommanderBanStatus.Legal)]
    [InlineData(CommanderCardPlacement.MainDeck, "legal", CommanderBanStatus.Defer)]
    [InlineData(CommanderCardPlacement.MainDeck, "not_legal", CommanderBanStatus.Defer)]
    [InlineData(CommanderCardPlacement.MainDeck, null, CommanderBanStatus.Defer)]
    [InlineData(CommanderCardPlacement.CommandZone, "banned", CommanderBanStatus.Legal)]
    [InlineData(CommanderCardPlacement.CommandZone, "legal", CommanderBanStatus.Defer)]
    [InlineData(CommanderCardPlacement.CommandZone, "not_legal", CommanderBanStatus.Defer)]
    [InlineData(CommanderCardPlacement.CommandZone, null, CommanderBanStatus.Defer)]
    [InlineData(null, "banned", CommanderBanStatus.Legal)]
    [InlineData(null, "legal", CommanderBanStatus.Defer)]
    [InlineData(null, "not_legal", CommanderBanStatus.Defer)]
    [InlineData(null, null, CommanderBanStatus.Defer)]
    public void Resolve_LutriByPlacementAndUpstreamStatus_AppliesCompanionRestriction(
        CommanderCardPlacement? placement, string? upstreamStatus, CommanderBanStatus expected)
    {
        var result = new CommanderBanResolver().Resolve("Lutri, the Spellchaser", placement, upstreamStatus);

        Assert.Equal(expected, result.Status);
        Assert.Equal<CommanderBanSource?>(
            expected == CommanderBanStatus.Banned ? CommanderBanSource.Official : null, result.Source);
    }

    /// <summary>Verifies the first unban override only supersedes banned (plan test 4).</summary>
    [Theory]
    [InlineData("banned", CommanderBanStatus.Legal)]
    [InlineData("legal", CommanderBanStatus.Defer)]
    [InlineData("not_legal", CommanderBanStatus.Defer)]
    [InlineData(null, CommanderBanStatus.Defer)]
    public void Resolve_GriselbrandByUpstreamStatus_OverridesOnlyBanned(string? upstreamStatus, CommanderBanStatus expected)
    {
        var result = new CommanderBanResolver().Resolve("Griselbrand", upstreamCommanderStatus: upstreamStatus);

        Assert.Equal(expected, result.Status);
        Assert.Null(result.Source);
    }

    /// <summary>Verifies named bans take precedence at the resolver (resolver coverage for plan test 2a).</summary>
    [Theory]
    [InlineData("legal")]
    [InlineData("not_legal")]
    [InlineData("banned")]
    public void Resolve_ManaCryptByUpstreamStatus_ReturnsOfficialBan(string upstreamStatus)
    {
        var result = new CommanderBanResolver().Resolve("Mana Crypt", upstreamCommanderStatus: upstreamStatus);

        Assert.Equal(CommanderBanStatus.Banned, result.Status);
        Assert.Equal<CommanderBanSource?>(CommanderBanSource.Official, result.Source);
    }

    [Fact]
    public void Resolve_ManaCryptWithoutUpstreamStatus_BansOnlyWhenNamed()
    {
        var named = CommanderBanResolver.Default.Resolve("Mana Crypt");
        var unnamed = new CommanderBanResolver(LoadRuleset([])).Resolve("Mana Crypt");

        Assert.Equal(CommanderBanStatus.Banned, named.Status);
        Assert.Equal<CommanderBanSource?>(CommanderBanSource.Official, named.Source);
        Assert.Equal(CommanderBanStatus.Defer, unnamed.Status);
        Assert.Null(unnamed.Source);
    }

    /// <summary>Verifies a complete re-ban ruleset edit (plan test 7b).</summary>
    [Theory]
    [InlineData("legal")]
    [InlineData("not_legal")]
    [InlineData("banned")]
    [InlineData(null)]
    public void Resolve_GriselbrandRebannedWithoutOverride_ReturnsOfficialBan(string? upstreamStatus)
    {
        var resolver = new CommanderBanResolver(LoadRuleset(["Griselbrand"]));

        var result = resolver.Resolve("Griselbrand", upstreamCommanderStatus: upstreamStatus);

        Assert.Equal(CommanderBanStatus.Banned, result.Status);
        Assert.Equal<CommanderBanSource?>(CommanderBanSource.Official, result.Source);
    }

    /// <summary>Verifies an incomplete re-ban ruleset edit identifies the conflicting card (plan test 7b).</summary>
    [Fact]
    public void Load_NamedBanAlsoHasUnbanOverride_RejectsGriselbrand()
    {
        var exception = Assert.Throws<InvalidDataException>(() =>
            LoadRuleset(["Griselbrand"], unbanOverrides: ["Griselbrand"]));

        Assert.Contains("Griselbrand", exception.Message);
        Assert.Contains("both a named ban and an unban override", exception.Message);
    }

    /// <summary>Verifies a normalized collision is rejected within and across ban sections (plan section 4.1).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_NamesCollideAfterNormalization_IdentifiesBothNames(bool acrossSections)
    {
        var exception = Assert.Throws<InvalidDataException>(() => acrossSections
            ? LoadRuleset(["Yawgmoth's Bargain"], companionOnly: ["yawgmoth s bargain"])
            : LoadRuleset(["Yawgmoth's Bargain", "yawgmoth s bargain"]));

        Assert.Contains("Yawgmoth's Bargain", exception.Message);
        Assert.Contains("yawgmoth s bargain", exception.Message);
        Assert.Contains("same normalized name", exception.Message);
    }

    /// <summary>Verifies raw names, ASCII case variants, and split names resolve to the same entry.</summary>
    [Theory]
    [InlineData("Fire")]
    [InlineData("fIRE")]
    [InlineData("Fire // Ice")]
    public void FindEntry_LooksUpRawAndNormalizedNames(string name)
    {
        var ruleset = LoadRuleset(["Fire"]);

        Assert.Equal(CommanderBanRuleset.BanEntry.NamedBan, ruleset.FindEntry(name));
    }

    /// <summary>Verifies raw Unicode case collisions preserve distinct normalized entries.</summary>
    [Fact]
    public void FindEntry_UsesNormalizedNamesForUnicodeCaseCollisions()
    {
        var ruleset = LoadRuleset(["Σ"], companionOnly: ["ς"]);

        Assert.Equal(CommanderBanRuleset.BanEntry.NamedBan, ruleset.FindEntry("Σ"));
        Assert.Equal(CommanderBanRuleset.BanEntry.NamedBan, ruleset.FindEntry("σ"));
        Assert.Equal(CommanderBanRuleset.BanEntry.CompanionOnly, ruleset.FindEntry("ς"));
    }

    private static CommanderBanRuleset LoadRuleset(
        string[] namedBans, string[]? companionOnly = null, string[]? unbanOverrides = null)
    {
        using var stream = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            rulesetId = "test-ruleset",
            effectiveDate = "2026-12-14",
            sourceLinks = new[] { "https://example.com/commander" },
            namedBans,
            companionOnly = companionOnly ?? [],
            unbanOverrides = (unbanOverrides ?? []).Select(name => new { name, effectiveDate = "2026-12-14" }),
        }));
        return CommanderBanRuleset.Load(stream);
    }
}
