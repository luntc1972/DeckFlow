using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.ChainedLifeLossTests;
using static DeckFlow.Core.Tests.Goldfish.ForecastGapTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class ForecastEntryGapTests
{
    private static readonly GoldfishCard Talisman = Read("Talisman of Hierarchy", "Artifact",
        "{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you.", "{2}", 2);
    private static readonly GoldfishCard Soul = Read("Soul of the Harvest", "Creature — Elemental",
        "Trample\nWhenever another nontoken creature you control enters, you may draw a card.", "{4}{G}{G}", 6, 6, 6);
    private static readonly GoldfishCard GraveTitan = Read("Grave Titan", "Creature — Giant",
        "Deathtouch\nWhenever Grave Titan enters or attacks, create two 2/2 black Zombie creature tokens.",
        "{4}{B}{B}", 6, 6, 6);

    /// <summary>Holds Spock when his entry draw would be lethal and puts a land into play safely without Aesi.</summary>
    [Theory]
    [InlineData(false, false, 2, false)]
    [InlineData(false, false, 3, true)]
    [InlineData(true, true, 2, false)]
    [InlineData(true, true, 3, true)]
    [InlineData(true, false, 3, true)]
    public void CastNext_SpockRevealsLandOrNonland_BudgetsEntryDraw(bool landOnTop, bool hasAesi, int life, bool shouldCast)
    {
        var spock = Read("Commander Spock", "Legendary Creature — Human Vulcan Officer",
            "Strange new worlds — Whenever Commander Spock enters or attacks, reveal the top card of your library. "
            + "You may cast that card without paying its mana cost if that spell's mana value is equal to or less than the number of differently named lands you control. "
            + "If it's a land card, you may put it onto the battlefield tapped. If that card is still on top of your library, draw a card.",
            "{2}{U}", 3, 2, 4);
        var aesi = Read("Aesi, Tyrant of Gyre Strait", "Legendary Creature — Serpent",
            "You may play an additional land on each of your turns.\n"
            + "Whenever a land you control enters, you may draw a card.", "{4}{G}{U}", 6, 5, 5);

        RunScenario([], [Island, Forest, Forest], hasAesi ? [aesi] : [], Sheoldred, (pilot, _) =>
        {
            var player = pilot.Player;
            int top = player.TopCard;
            int cards = player.Library.Length;
            pilot.Life = life;
            int forecast = GoldfishCastForecast.LifeLoss(player, 0);
            AssertCastBoundary(pilot, () => !player.Board.Exists(p => p.Id == 0), life, shouldCast, finalLife: landOnTop && !hasAesi ? 3 : 1);
            Assert.Equal(cards - (shouldCast ? hasAesi ? 2 : 1 : 0), player.Library.Length);
            Assert.Equal(shouldCast && landOnTop, player.Board.Exists(p => p.Id == top && p.Tapped));
            // The pilot cannot know the top card, so a land there still budgets one draw.
            Assert.Equal(2, forecast);
        }, commander: spock, libraryTop: landOnTop ? Forest : Blank);
    }

    /// <summary>Budgets the returned Locust God's entry, its draw token, and any reanimation life payment.</summary>
    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(false, 3, true)]
    [InlineData(true, 8, false)]
    [InlineData(true, 9, true)]
    public void CastNext_ReanimatesLocustGod_BudgetsCarnivalOnDrawToken(bool reanimate, int life, bool shouldCast)
    {
        var locust = Read("The Locust God", "Legendary Creature — God",
            "Flying\nWhenever you draw a card, create a 1/1 blue and red Insect creature token with flying and haste.\n"
            + "{2}{U}{R}: Draw a card, then discard a card.\n"
            + "When The Locust God dies, return it to its owner's hand at the beginning of the next end step.",
            "{4}{U}{R}", 6, 4, 4);
        var spell = reanimate
            ? Read("Reanimate", "Sorcery",
                "Put target creature card from a graveyard onto the battlefield under your control. You lose life equal to its mana value.",
                "{B}", 1)
            : Read("Animate Dead", "Enchantment — Aura",
                "Enchant creature card in a graveyard\n"
                + "When this Aura enters, if it's on the battlefield, it loses \"enchant creature card in a graveyard\" and gains "
                + "\"enchant creature put onto the battlefield with this Aura.\" Return enchanted creature card to the battlefield under your control "
                + "and attach this Aura to it. When this Aura leaves the battlefield, that creature's controller sacrifices it.\n"
                + "Enchanted creature gets -1/-0.", "{1}{B}", 2);

        RunScenario([spell, locust], [Swamp, Swamp], [Carnival, Soul], null, (pilot, _) =>
        {
            var player = pilot.Player;
            player.DiscardCard(2);
            Assert.Equal(2, player.ReanimationTarget());
            pilot.Life = life;
            int forecast = GoldfishCastForecast.LifeLoss(player, 1);
            AssertCastBoundary(pilot, () => player.Hand.Contains(1), life, shouldCast, finalLife: 1);
            Assert.Equal(shouldCast, player.Board.Exists(p => p.Id == 2));
            Assert.True(forecast >= (reanimate ? 8 : 2));
        });
    }

    /// <summary>Budgets Carnival for both the tutored Kraken and the Tentacle it makes from its entry draw.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void CastNext_FinaleFindsNadirKraken_BudgetsCarnivalOnDrawToken(int life, bool shouldCast)
    {
        var finale = Read("Finale of Devastation", "Sorcery",
            "Search your library and/or graveyard for a creature card with mana value X or less and put it onto the battlefield. "
            + "If you search your library this way, shuffle. If X is 10 or more, creatures you control get +X/+X and gain haste until end of turn.",
            "{X}{G}{G}", 2);
        var kraken = Read("Nadir Kraken", "Creature — Kraken",
            "Whenever you draw a card, you may pay {1}. If you do, put a +1/+1 counter on this creature "
            + "and create a 1/1 blue Tentacle creature token.", "{1}{U}{U}", 3, 2, 3);

        RunScenario([finale], [Forest, Forest, Forest, Forest, Forest, Forest], [Carnival, Soul], null, (pilot, _) =>
        {
            var player = pilot.Player;
            int target = player.TopCard;
            pilot.Life = life;
            int forecast = GoldfishCastForecast.LifeLoss(player, 1);
            AssertCastBoundary(pilot, () => player.Hand.Contains(1), life, shouldCast, finalLife: 1);
            Assert.Equal(shouldCast, player.Board.Exists(p => p.Id == target));
            Assert.True(forecast >= 2);
        }, libraryTop: kraken);
    }

    /// <summary>Survives the Cleric's entry and creates offspring when the remaining payment is painless.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CastNext_StarscapeClericOffspring_PreservesLethalPaymentMargin(bool painful)
    {
        var cleric = Read("Starscape Cleric", "Creature — Bat Cleric",
            "Offspring {2}{B} (You may pay an additional {2}{B} as you cast this spell. If you do, when this creature enters, "
            + "create a 1/1 token copy of it.)\nFlying\nThis creature can't block.\n"
            + "Whenever you gain life, each opponent loses 1 life.", "{1}{B}", 2, 2, 1);
        GoldfishCard[] lands = painful ? [Swamp, Forest, Forest, Forest] : [Swamp, Forest, Forest, Forest, Swamp];

        RunScenario([cleric], lands, painful ? [Carnival, Talisman] : [Carnival], null, (pilot, _) =>
        {
            var player = pilot.Player;
            pilot.Life = 3;
            bool cast = player.Policy.CastNext() == GoldfishCastResult.Progress;

            Assert.Null(pilot.Loss);
            Assert.True(pilot.Life > 0);
            int clerics = player.Board.Count(p => p.Card.Name == cleric.Name);
            if (painful)
            {
                Assert.Equal(cast ? 1 : 0, clerics);
            }
            else
            {
                Assert.True(cast);
                Assert.Equal(2, clerics);
                Assert.Equal(1d, pilot.Life);
            }
        });
    }

    /// <summary>Survives Night's Whisper with a Talisman as the only possible extort payment.</summary>
    [Fact]
    public void CastNext_NightsWhisperWithPainfulExtort_PilotSurvives()
    {
        var obedience = Read("Blind Obedience", "Enchantment",
            "Extort (Whenever you cast a spell, you may pay {W/B}. If you do, each opponent loses 1 life and you gain that much life.)\n"
            + "Artifacts and creatures your opponents control enter tapped.", "{1}{W}", 2);
        var whisper = Read("Night's Whisper", "Sorcery", "You draw two cards and you lose 2 life.", "{1}{B}", 2);

        RunScenario([whisper], [Swamp, Forest], [Talisman, obedience], null, (pilot, _) =>
        {
            var player = pilot.Player;
            pilot.Life = 3;
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
            Assert.DoesNotContain(1, player.Hand);
            Assert.Null(pilot.Loss);
            Assert.True(pilot.Life > 0);
        });
    }

    /// <summary>Uses Culling only when a surviving Artist or an untapped red land can pay the creature's red pip.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void CastNext_CullingTheWeakWithStormKilnArtist_RequiresRealRedMana(bool hasBears, bool extraLand, bool shouldCast)
    {
        var tower = Profile(Card("Command Tower", "Land", "{T}: Add one mana of any color in your commander's color identity.")
            with
        { ProducedMana = ["B", "R"] }).Library[0];
        var artist = Read("Storm-Kiln Artist", "Creature — Dwarf Shaman",
            "Storm-Kiln Artist gets +1/+0 for each artifact you control.\n"
            + "Magecraft — Whenever you cast or copy an instant or sorcery spell, create a Treasure token.",
            "{3}{R}", 4, 2, 2);
        var bears = Read("Grizzly Bears", "Creature — Bear", "", "{1}{G}", 2, 2, 2);
        var culling = Read("Culling the Weak", "Instant",
            "As an additional cost to cast this spell, sacrifice a creature.\nAdd {B}{B}{B}{B}.", "{B}", 1);
        var creature = Read("Hill Giant", "Creature — Giant", "", "{3}{R}", 4, 3, 3);

        RunScenario([culling, creature], extraLand ? [tower, tower, Mountain] : [tower, tower],
            hasBears ? [bears, artist] : [artist], null, (pilot, _) =>
        {
            var player = pilot.Player;
            // With both Towers untapped, the second Tower could supply red even after sacrificing the Artist.
            player.Tap(Assert.Single(player.Board, p => p.Id == 4));

            Assert.Equal(shouldCast, player.Policy.CastNext() == GoldfishCastResult.Progress);
            Assert.Equal(!shouldCast, player.Hand.Contains(1));
            Assert.Equal(!shouldCast, player.Hand.Contains(2));
            Assert.Equal(shouldCast, player.Board.Exists(p => p.Id == 2));
            if (shouldCast)
            {
                Assert.Equal(hasBears, player.Board.Exists(p => p.Card.Name == artist.Name));
            }
        });
    }

    /// <summary>Declines combo draw taxes that would spend either Island reserved for Counterspell.</summary>
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    public void ResolveComboPieces_HeldCounterspell_OnlySpareManaPaysDrawTax(bool extraLands, int rivalDraws)
    {
        var study = Read("Rhystic Study", "Enchantment",
            "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.", "{2}{U}", 3);
        var counterspell = Read("Counterspell", "Instant", "Counter target spell.", "{U}{U}", 2);
        var first = Read("First combo piece", "Enchantment", "", "{G}", 1);
        var second = Read("Second combo piece", "Artifact", "", "{1}", 1);

        RunScenario([first, second, counterspell],
            extraLands ? [Forest, Forest, Forest, Forest, Island, Island] : [Forest, Forest, Island, Island],
            [], study, (pilot, rival) =>
        {
            var player = pilot.Player;
            pilot.OwnTurns = 4;
            Assert.NotNull(player.Policy.TableReserve());
            int before = rival.Player.Library.Length;
            int casts = player.SpellsCastThisTurn;

            Assert.True(player.Driver.ResolveComboPieces([1, 2], null, []));
            Assert.Equal(casts + 2, player.SpellsCastThisTurn);
            Assert.Contains(3, player.Hand);
            Assert.Equal(2, player.Board.Count(p => p.Card.Name == Island.Name && !p.Tapped));
            Assert.Equal(before - rivalDraws, rival.Player.Library.Length);
        });
    }

    /// <summary>Counts the first Cabal Ritual as the seventh graveyard card when planning the second.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public void CastNext_TwoCabalRitualsWithSixGraveyardCards_UsesThresholdForSecond(int swampCount, bool shouldCast)
    {
        var cabal = Read("Cabal Ritual", "Instant",
            "Add {B}{B}{B}.\nThreshold — Add {B}{B}{B}{B}{B} instead if seven or more cards are in your graveyard.",
            "{1}{B}", 2);

        RunScenario([cabal, cabal, GraveTitan, Blank, Blank, Blank, Blank, Blank, Blank],
            Enumerable.Repeat(Swamp, swampCount).ToArray(), [], null, (pilot, _) =>
        {
            var player = pilot.Player;
            for (int id = 4; id <= 9; id++)
            {
                player.DiscardCard(id);
            }

            Assert.Equal(6, player.Graveyard.Count);
            int casts = player.SpellsCastThisTurn;
            Assert.Equal(shouldCast, player.Policy.CastNext() == GoldfishCastResult.Progress);
            Assert.Equal(casts + (shouldCast ? 3 : 0), player.SpellsCastThisTurn);
            Assert.Equal(shouldCast, player.Board.Exists(p => p.Id == 3));
            Assert.Equal(shouldCast ? Array.Empty<int>() : [1, 2, 3], player.Hand.ToArray());
        });
    }

    /// <summary>K'rrik can fund the Titan's black pips with life, so a committed Ritual must lead to the Titan.</summary>
    [Fact]
    public void CastNext_DarkRitualWithKrrik_CastsBothSpellsOrNeither()
    {
        var krrik = Read("K'rrik, Son of Yawgmoth", "Legendary Creature — Phyrexian Horror",
            "({B/P} can be paid with either {B} or 2 life.)\nLifelink\n"
            + "For each {B} in a cost, you may pay 2 life rather than pay that mana.\n"
            + "Whenever you cast a black spell, put a +1/+1 counter on K'rrik.",
            "{4}{B/P}{B/P}{B/P}", 7, 2, 2);

        RunScenario([DarkRitual, GraveTitan], [Swamp, Forest], [krrik], null, (pilot, _) =>
        {
            var player = pilot.Player;
            pilot.Life = 9;
            int casts = player.SpellsCastThisTurn;

            player.Policy.CastNext();

            bool castTitan = player.Board.Exists(p => p.Id == 2);
            Assert.Equal(casts + (castTitan ? 2 : 0), player.SpellsCastThisTurn);
            Assert.Equal(castTitan ? Array.Empty<int>() : [1, 2], player.Hand.ToArray());
            Assert.InRange(pilot.Life, castTitan ? 3d : 9d, castTitan ? 5d : 9d);
            Assert.Null(pilot.Loss);
        });
    }
}
