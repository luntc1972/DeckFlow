using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration.Scryfall;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Covers Commander legality warnings generated for drafts.</summary>
public sealed class AgentDraftLegalityTests
{
    /// <summary>Checks that incompatible commanders are reported in input order.</summary>
    [Fact]
    public void Evaluate_NonPartnerCommanders_ReportsPairInInputOrder()
    {
        var warnings = AgentDraftLegality.Evaluate([(Commander("Second"), 0, true), (Commander("First"), 0, true)], 2);

        Assert.Equal(new[] { "Second", "First" }, Assert.Single(warnings, warning => warning.Code == "commander-pair-not-legal").Cards);
    }

    /// <summary>Checks that an instant is ineligible to be a commander.</summary>
    [Fact]
    public void Evaluate_InstantCommander_ReportsIneligibleCard()
    {
        var warnings = AgentDraftLegality.Evaluate([(Card("Fixture Instant", "Instant"), 0, true)], 1);

        Assert.Equal("Fixture Instant", Assert.Single(Assert.Single(warnings, warning => warning.Code == "commander-not-eligible").Cards));
    }

    /// <summary>Checks that banned and not-legal statuses produce different warnings.</summary>
    [Theory]
    [InlineData("banned", "banned-in-commander")]
    [InlineData("not_legal", "not-legal-in-commander")]
    public void Evaluate_NonLegalCommanderStatus_ReportsMatchingCode(string status, string code)
    {
        var warnings = AgentDraftLegality.Evaluate([(Commander(), 0, true), (Card("Fixture Land", status: status), 1, false)], 2);

        Assert.Equal("Fixture Land", Assert.Single(Assert.Single(warnings, warning => warning.Code == code).Cards));
        Assert.DoesNotContain(warnings, warning => warning.Code == (status == "banned" ? "not-legal-in-commander" : "banned-in-commander"));
    }

    /// <summary>Checks that cards outside the commander identity are reported.</summary>
    [Fact]
    public void Evaluate_OffIdentityCard_ReportsCard()
    {
        var warnings = AgentDraftLegality.Evaluate([(Commander(), 0, true), (Card("Fixture Island") with { ColorIdentity = ["U"] }, 1, false)], 2);

        Assert.Equal("Fixture Island", Assert.Single(Assert.Single(warnings, warning => warning.Code == "outside-colour-identity").Cards));
    }

    /// <summary>Checks the reported size for an undersize and an oversize deck.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(105)]
    public void Evaluate_UnderOrOversizeDeck_ReportsTotal(int total)
    {
        var warnings = AgentDraftLegality.Evaluate([(Commander(), 0, true), (Card("Wastes"), total - 1, false)], total);

        var warning = Assert.Single(warnings);
        Assert.Equal("deck-size", warning.Code);
        Assert.Equal((long)total, warning.Total);
        Assert.Empty(warning.Cards);
    }

    /// <summary>Checks enforcement of the singleton rule for Sol Ring.</summary>
    [Fact]
    public void Evaluate_TwoSolRings_ReportsDuplicate()
    {
        var warnings = AgentDraftLegality.Evaluate([(Commander(), 0, true), (Card("Sol Ring", "Artifact"), 2, false)], 3);

        Assert.Equal("Sol Ring", Assert.Single(Assert.Single(warnings, warning => warning.Code == "duplicate-cards").Cards));
    }

    /// <summary>Checks that missing card facts suppress unverified legality conclusions.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Evaluate_MissingColourIdentityOrLegalities_ReportsUncheckedWithoutGuessing(bool missingColour)
    {
        var card = Card("Fixture Unknown", status: "banned");
        card = missingColour
            ? card with { ColorIdentity = null }
            : card with { ColorIdentity = ["U"], Legalities = new Dictionary<string, string>() };
        var warnings = AgentDraftLegality.Evaluate([(Commander(), 0, true), (card, 1, false)], 2);

        Assert.Equal("Fixture Unknown", Assert.Single(Assert.Single(warnings, warning => warning.Code == "legality-unchecked").Cards));
        Assert.DoesNotContain(warnings, warning => warning.Code is "outside-colour-identity" or "banned-in-commander" or "not-legal-in-commander");
    }

    /// <summary>Checks that basic lands and unlimited-copy cards can fill a legal deck.</summary>
    [Fact]
    public void Evaluate_LegalFullDeckWithCopyExemptions_ReturnsEmptyList()
    {
        var rats = Card("Rat Colony", "Creature — Rat", "A deck can have any number of cards named Rat Colony.");
        var warnings = AgentDraftLegality.Evaluate([(Commander(), 0, true), (Card("Wastes"), 95, false), (rats, 4, false)], 100);

        Assert.Empty(warnings);
    }

    /// <summary>Checks that existing commander pairing rules apply at draft time.</summary>
    [Theory]
    [InlineData("Partner", "Legendary Creature — Human", "Partner")]
    [InlineData("Choose a Background", "Legendary Enchantment — Background", "")]
    [InlineData("Doctor's companion", "Legendary Creature — Time Lord Doctor", "")]
    public void Evaluate_SupportedCommanderPair_ReturnsEmptyList(string ability, string partnerType, string partnerAbility)
    {
        var warnings = AgentDraftLegality.Evaluate([
            (Commander("Fixture First", ability), 0, true),
            (Card("Fixture Second", partnerType, partnerAbility), 0, true),
            (Card("Wastes"), 98, false)], 100);

        Assert.Empty(warnings);
    }

    private static ScryfallCard Commander(string name = "Fixture Commander", string oracleText = "") =>
        Card(name, "Legendary Creature — Human", oracleText);

    private static ScryfallCard Card(string name, string type = "Basic Land", string oracleText = "", string status = "legal") =>
        new(name, null, type, oracleText, null, null, [], [], null, null, null,
            Legalities: new Dictionary<string, string> { ["commander"] = status });
}
