using System.Runtime.CompilerServices;
using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration.Scryfall;
using ScryfallCardDataMapper = DeckFlow.Core.Manabase.ScryfallCardDataMapper;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks the printed costs, grants and riders of bundled mana roles against Oracle snapshots.</summary>
public sealed class GoldfishManaCoverageTests
{
    private static readonly Dictionary<string, ScryfallCard> Sample = Load();

    private static Dictionary<string, ScryfallCard> Load([CallerFilePath] string source = "")
    {
        string path = Path.Combine(Path.GetDirectoryName(source)!, "Fixtures", "goldfish-mana-oracle-sample.json");
        return JsonSerializer.Deserialize<ScryfallCard[]>(File.ReadAllText(path), JsonSerializerOptions.Web)!
            .ToDictionary(card => card.Name);
    }

    private static GoldfishCard Read(ScryfallCard card, GoldfishCardRules? rules = null)
    {
        var entry = new DeckFlow.Core.Manabase.DeckCardEntry { Card = ScryfallCardDataMapper.ToCardData(card), Quantity = 1 };
        var (_, cards) = GoldfishCardProfiler.ProfileCards([entry], rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    /// <summary>Only a complete printed match with its active mana role covers the entire face.</summary>
    [Theory]
    [InlineData("Culling the Weak")]
    [InlineData("Rain of Filth")]
    [InlineData("Songs of the Damned")]
    [InlineData("Cabal Ritual")]
    [InlineData("Pentad Prism")]
    [InlineData("Talisman of Progress")]
    [InlineData("Talisman of Creativity")]
    [InlineData("Talisman of Hierarchy")]
    public void Profile_ExactActiveManaRole_CoversAllPrintedLines(string name)
    {
        var source = Sample[name];
        var card = Read(source);
        Assert.True(card.IsModelled);
        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
        Assert.Equal(source.OracleText!.Split('\n').Length, card.Lines.Count);
        Assert.All(card.Lines, line => Assert.Equal(GoldfishLineStatus.Read, line.Status));

        var off = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        var disabled = Read(source, off);
        Assert.NotEqual(GoldfishCardStatus.Full, disabled.ReadingStatus);
        Assert.Null(disabled.Ritual);
        Assert.False(disabled.ChargeMana);
        Assert.Equal(ManaColor.None, disabled.DamageManaColors);

        var changed = source with { OracleText = source.OracleText + " Draw a card." };
        Assert.NotEqual(GoldfishCardStatus.Full, Read(changed).ReadingStatus);
    }

    /// <summary>A changed detail remains unclaimed even if normalization hides the change.</summary>
    [Theory]
    [InlineData("Rain of Filth", "{B}", "{G}")]
    [InlineData("Pentad Prism", "each color", "each mana")]
    [InlineData("Cabal Ritual", "seven", "eight")]
    [InlineData("Talisman of Progress", "1 damage", "2 damage")]
    public void Profile_ChangedCostReminderOrQuotedGrant_DoesNotClaimTheFace(string name, string oldText, string replacement)
    {
        var card = Sample[name];
        var stale = card with { OracleText = card.OracleText!.Replace(oldText, replacement) };
        Assert.NotEqual(GoldfishCardStatus.Full, Read(stale).ReadingStatus);
    }

    /// <summary>A missing line cannot leave the remaining mana text attributed to a complete role.</summary>
    [Theory]
    [InlineData("Culling the Weak", 0)]
    [InlineData("Cabal Ritual", 1)]
    [InlineData("Pentad Prism", 0)]
    [InlineData("Talisman of Progress", 1)]
    public void Profile_OnlyPartOfPrintedRole_DoesNotClaimIt(string name, int index)
    {
        var source = Sample[name];
        var partial = source with { OracleText = source.OracleText!.Split('\n')[index] };
        Assert.NotEqual(GoldfishCardStatus.Full, Read(partial).ReadingStatus);
    }

    /// <summary>Local rules cannot inherit or declare trusted coverage for altered semantics.</summary>
    [Fact]
    public void Profile_LocalRuleCannotClaimPrintedCoverage()
    {
        const string rule = """
            {"card":"Songs of the Damned","note":"Changed rate.",
             "ritual":{"amount":3,"color":"black"}}
            """;
        var card = Read(Sample["Songs of the Damned"], LocalRules(rule));
        Assert.NotEqual(GoldfishCardStatus.Full, card.ReadingStatus);
        var invalid = rule.Replace("\"ritual\"", "\"manaOracle\":\"Draw a card.\",\"ritual\"");
        Assert.Throws<InvalidDataException>(() => LocalRules(invalid));
    }

    /// <summary>Every printed colored option costs one life while colorless costs none.</summary>
    [Theory]
    [InlineData("Talisman of Progress", ManaColor.White, ManaColor.Blue)]
    [InlineData("Talisman of Creativity", ManaColor.Blue, ManaColor.Red)]
    [InlineData("Talisman of Hierarchy", ManaColor.White, ManaColor.Black)]
    public void Pay_ExactMode_DamageOnlyForPrintedColors(string name, ManaColor first, ManaColor second)
    {
        var player = Player(Read(Sample[name]));
        Assert.True(player.Cast(1, free: true));
        foreach (var color in new[] { ManaColor.Colorless, first, second })
        {
            double before = player.Driver.Life;
            Assert.True(player.Mana.Pay(new Cost { Symbols = [new Symbol(color)] }));
            Assert.Equal(before - (color == ManaColor.Colorless ? 0 : 1), player.Driver.Life);
            Assert.Single(player.Board).Tapped = false;
        }
    }

    /// <summary>The charged artifact uses each color spent once and expends a charge per mana.</summary>
    [Fact]
    public void Cast_ExactChargeRole_ChargesOncePerDistinctColorAndSpendsOncePerMana()
    {
        var card = Read(Sample["Pentad Prism"]);
        var player = Player(card);
        player.Mana.Float(new Mana(ManaColor.Red, 1));
        player.Mana.Float(new Mana(ManaColor.Blue, 1));
        Assert.True(player.Mana.Pay(card.CastingCost));
        Assert.True(player.Cast(1));
        Assert.Equal(2, Assert.Single(player.Board).Charge);
        Assert.True(player.Mana.Pay(new Cost { Symbols = [new Symbol(ManaColor.Green), new Symbol(ManaColor.White)] }));
        Assert.Equal(0, Assert.Single(player.Board).Charge);
    }

    /// <summary>Only a full graveyard threshold gives the larger ritual output.</summary>
    [Theory]
    [InlineData(6, 3)]
    [InlineData(7, 5)]
    public void Cast_ExactThreshold_AwardsPrintedAmount(int count, int amount)
    {
        var card = Read(Sample["Cabal Ritual"]);
        var player = Player(card);
        player.MillFromTop(count);
        player.Mana.Float(new Mana(ManaColor.Black, 2));
        Assert.True(player.Mana.Pay(card.CastingCost));
        Assert.True(player.Cast(1));
        Assert.Equal(amount, player.Mana.Available);
    }

    private static GoldfishPlayer Player(GoldfishCard card)
    {
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        var player = new GoldfishGame(Deck([Blank], [card]), null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        return player;
    }
}
