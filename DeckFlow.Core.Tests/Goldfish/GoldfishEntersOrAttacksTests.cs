using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishEntersOrAttacksTests
{
    private const string SpockText = "Strange new worlds — Whenever Commander Spock enters or attacks, reveal the top card of your library. "
        + "You may cast that card without paying its mana cost if that spell's mana value is equal to or less than the number of differently named lands you control. "
        + "If it's a land card, you may put it onto the battlefield tapped. If that card is still on top of your library, draw a card.";

    private const string KirkText = "Vigilance\nSpacecraft creatures you control get +3/+3.\n"
        + "Whenever Captain Kirk enters or attacks, search your library and/or graveyard for a basic land card or a card named Starship Enterprise, "
        + "reveal it, and put it into your hand. If you search your library this way, shuffle.";

    [Fact]
    public void OracleProfilesUseAbilityText()
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var reveal = Assert.Single(spock.Effects);
        Assert.Equal(EffectKind.RevealTop, reveal.Kind);
        Assert.Equal(Trigger.EntersOrAttacks, reveal.Trigger);

        var kirk = ProfileCreature("Captain Kirk, Boldly Going", KirkText);
        var tutor = Assert.IsType<Tutor>(kirk.Search);
        Assert.True(tutor.BasicLand);
        Assert.Equal("Starship Enterprise", tutor.CardName);
        Assert.Equal(Trigger.EntersOrAttacks, tutor.Trigger);
        Assert.True(kirk.HasVigilance);
        var pump = Assert.Single(kirk.Effects);
        Assert.Equal(3, pump.Amount);
        Assert.True(pump.SpacecraftOnly);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RevealedLandEntersTappedAndFiresLandfall(bool attack)
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var player = Player(spock, [Land]);
        var observer = Add(player, Blank with
        {
            Effects = [new Effect(EffectKind.Charge, Trigger.Landfall, 4)],
        });

        TriggerSpock(player, spock, attack);

        var land = Assert.Single(player.Board, permanent => permanent.Land);
        Assert.True(land.Tapped);
        Assert.Equal(4, observer.Charge);
        Assert.Empty(player.Hand);
    }

    [Fact]
    public void SpockRevealsOnEntryAndAgainOnAttack()
    {
        var spock = ProfileCreature("Commander Spock", SpockText) with { HasHaste = true };
        var player = Player(spock, [Land, Land]);

        Assert.True(player.Cast(0));
        Assert.Single(player.Board, permanent => permanent.Land);
        GoldfishCombat.Attack(player);

        Assert.Equal(2, player.Board.Count(permanent => permanent.Land && permanent.Tapped));
        Assert.Empty(player.Hand);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void FreeCastUsesLandNamesAndDoesNotAddAttacker(bool attack, bool distinct)
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var recruit = Spell("Recruit", 3) with { IsPermanent = true, IsCreature = true, HasHaste = true, Power = 10 };
        var player = Player(spock, [recruit]);
        AddLands(player, distinct ? ["Plains", "Island", "Mountain"] : ["Plains", "Plains", "Plains"]);

        TriggerSpock(player, spock, attack);

        Assert.Equal(distinct, player.Board.Any(permanent => permanent.Card.Name == recruit.Name));
        Assert.Equal(!distinct, player.Hand.Contains(8));
        Assert.Equal(attack ? (double)spock.Power : 0, ((GoldfishGame)player.Driver).Rivals.Sum(rival => 40 - rival.Life));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RivalCountersFreeSpellButCastTriggersStillFire(bool attack)
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var recruit = Spell("Recruit", 3) with { IsPermanent = true, IsCreature = true, Power = 10 };
        var player = Player(spock, [recruit], counter: true);
        AddLands(player, ["Plains", "Island", "Mountain"]);
        var observer = Add(player, Blank with
        {
            Effects = [new Effect(EffectKind.Charge, Trigger.SpellCast, 1)],
        });

        TriggerSpock(player, spock, attack);

        Assert.Equal(1, observer.Charge);
        Assert.Equal(1, ((GoldfishGame)player.Driver).Statistics!.Counters);
        Assert.DoesNotContain(player.Board, permanent => permanent.Card.Name == recruit.Name);
        Assert.Empty(player.Hand);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HeldAnswerIsDrawnAtEitherEvent(bool attack)
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var answer = Spell("Counterspell", 2) with { Answers = Answer.Counterspell };
        var player = Player(spock, [answer]);
        AddLands(player, ["Plains", "Island", "Mountain"]);

        TriggerSpock(player, spock, attack);

        Assert.Equal(8, Assert.Single(player.Hand));
    }

    [Fact]
    public void CounteredSpockRevealsNothing()
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var player = Player(spock, [Land], counter: true);

        Assert.False(player.Cast(0));

        Assert.Empty(player.Board);
        Assert.Empty(player.Hand);
        Assert.Equal(8, player.Library[^1]);
    }

    [Fact]
    public void FreeXSpellUsesZero()
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var spell = Assert.Single(Profile(Card("X draw", "Sorcery", "Draw X cards.", "{X}")).Library,
            card => card.Name == "X draw");
        var player = Player(spock, [spell, Land]);

        player.Resolve(0);

        Assert.Empty(player.Hand);
        Assert.Equal(9, player.Library[^1]);
    }

    [Fact]
    public void FreeCastAppliesDevotionBasedLifeLoss()
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var merchant = Assert.Single(Profile(Card("Gray Merchant of Asphodel", "Creature — Zombie",
            "When this creature enters, each opponent loses X life, where X is your devotion to black.",
            "{3}{B}{B}", 5) with
        { Power = "2" }).Library, card => card.Name == "Gray Merchant of Asphodel");
        var player = Player(spock, [merchant, Land]);
        AddLands(player, ["Plains", "Island", "Swamp", "Mountain", "Forest"]);

        player.Resolve(0);

        Assert.Single(player.Board, permanent => permanent.Card.Name == merchant.Name);
        Assert.All(((GoldfishGame)player.Driver).Rivals, rival => Assert.Equal(38d, rival.Life));
    }

    [Theory]
    [InlineData(3, false, false, 8)]
    [InlineData(5, false, false, 10)]
    [InlineData(5, true, false, 8)]
    [InlineData(5, false, true, 8)]
    public void KirkChoosesBasicOrExactName(int lands, bool inHand, bool inPlay, int expected)
    {
        var kirk = ProfileCreature("Captain Kirk, Boldly Going", KirkText);
        var enterprise = Spell("STARSHIP ENTERPRISE", 6);
        var player = Player(kirk, [Land, Spell("Starship Enterprise-A", 6), enterprise, enterprise]);
        AddLands(player, Enumerable.Repeat("Plains", lands));
        if (inHand)
        {
            player.Hand.Add(11);
        }

        if (inPlay)
        {
            Add(player, enterprise);
        }

        player.Resolve(0);

        Assert.Equal(expected, player.Hand[^1]);
    }

    [Fact]
    public void KirkSearchesOnOwnAttackOnly()
    {
        var kirk = ProfileCreature("Captain Kirk, Boldly Going", KirkText) with { HasHaste = true };
        var player = Player(kirk, [Land, Spell("Starship Enterprise", 6), Land]);
        AddLands(player, ["Plains", "Plains", "Plains"]);
        player.Resolve(0);
        Assert.Equal(8, Assert.Single(player.Hand));

        var captain = Assert.Single(player.Board, permanent => !permanent.Land);
        captain.Tapped = true;
        Add(player, kirk with { Name = "Crew", Search = null }, entered: -1);
        GoldfishCombat.Attack(player);
        Assert.Equal(8, Assert.Single(player.Hand));

        captain.Tapped = false;
        GoldfishCombat.Attack(player);
        Assert.Equal(new[] { 8, 9 }, player.Hand);
    }

    [Fact]
    public void OtherEntersOrAttacksEffectsFireTwice()
    {
        var observer = ProfileCreature("Observer", "Whenever Observer enters or attacks, draw a card.");
        var player = Player(observer, [Land, Land]);

        player.Resolve(0);
        Add(player, observer, entered: -1);
        GoldfishCombat.Attack(player);

        Assert.Equal(new[] { 8, 9 }, player.Hand);
    }

    [Fact]
    public void FeatureFreeDeckKeepsItsEstablishedSoloReport()
    {
        var commander = Spell("Commander", 0) with { IsCreature = true, IsPermanent = true, Power = 21 };
        var neutral = Assert.Single(Profile(Card("Neutral fixture", "Enchantment", "Scry 1.")).Library,
            card => card.Name == "Neutral fixture");
        GoldfishDeck deck = Deck([commander], [neutral]);
        var expected = new GoldfishStatistics();
        for (int game = 0; game < 100; game++)
        {
            expected.Add(GoldfishStatistics.Outcome.CommanderDamage, 4);
        }

        var baseline = new GoldfishReport(new PodResult(null, expected, null), [], deck.UnmodelledCardNames, deck.Coverage);
        var result = GoldfishSimulator.Run(deck, new GoldfishOptions { Games = 100, Seed = 17, Brackets = [] });

        Assert.Equal(Snapshot(baseline), Snapshot(result));
        Assert.Equal(GoldfishReportText.Format(baseline, []), GoldfishReportText.Format(result, []));
    }

    private static GoldfishCard ProfileCreature(string name, string text) =>
        Assert.Single(Profile(Card(name, "Legendary Creature — Human Officer", text, "{2}{U}", 3)
            with
        { Power = "2" }).Library, card => card.Name == name);

    private static GoldfishPlayer Player(GoldfishCard commander, GoldfishCard[] top, bool counter = false)
    {
        var script = new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
            RivalAnswers = [[GoldfishRival.Answer.Counterspell], [], []],
            RivalRoll = _ => 0,
            CombatRoll = () => .99,
        };
        var deck = Deck([commander], Enumerable.Repeat(Blank, 7).Concat(top).ToArray());
        var player = new GoldfishGame(deck, counter ? PodProfile.ForBracket(3) : null,
            1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        player.Hand.Clear();
        return player;
    }

    private static void TriggerSpock(GoldfishPlayer player, GoldfishCard spock, bool attack)
    {
        if (attack)
        {
            Add(player, spock, entered: -1);
            GoldfishCombat.Attack(player);
        }
        else
        {
            player.Resolve(0);
        }
    }

    private static void AddLands(GoldfishPlayer player, IEnumerable<string> names)
    {
        foreach (string name in names)
        {
            player.Board.Add(new GoldfishPlayer.Permanent(Land with { Name = name }, -1, 0, true, false, 0));
        }
    }

    private static GoldfishPlayer.Permanent Add(GoldfishPlayer player, GoldfishCard card, int entered = 0)
    {
        var permanent = new GoldfishPlayer.Permanent(card, -1, entered, false, false, card.Power);
        player.Board.Add(permanent);
        return permanent;
    }
}
