using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;
using ScryfallFaceData = DeckFlow.Core.Manabase.ScryfallFaceData;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies Casal's combat transformation and the table's modeled trample assignments.</summary>
public sealed class TableCasalTrampleTests
{
    /// <summary>Checks the paid attack transformation preserves the permanent and reverses at upkeep.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Attack_CasalPaysForSamePermanentTransformationAndRestoresAtUpkeep(bool green)
    {
        GoldfishCard casal = Casal();
        GoldfishCard legendary = Body("Other legendary", 2, 2) with { IsLegendary = true };
        GoldfishCard ordinary = Body("Other creature", 2, 2);
        GoldfishCard source = green ? Land with { Name = "Forest", LandMana = new Mana(ManaColor.Green, 1), LandTypes = ManaColor.Green } : Island;
        var decks = TableTestDecks.Create();
        decks[2] = Deck([casal], [legendary, ordinary, source, Island]);
        TableGame game = Game(decks);
        Permanent? traveler = null;
        Permanent? ally = null;
        bool checkedReversion = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                var placed = Place(active, 0);
                var otherLegendary = Place(active, 1);
                var otherCreature = Place(active, 2);
                traveler = placed;
                ally = otherLegendary;
                GoldfishEffects.AddPowerCounters(active.Player, placed, 1);
                placed.Charge = 2;
                active.Player.EnterLand(3, forceTapped: false);
                active.Player.EnterLand(4, forceTapped: false);

                GoldfishCombat.Attack(active.Player);

                Assert.Same(placed, active.Player.Board[0]);
                Assert.Equal(green ? 7 : 4, placed.Power);
                Assert.Equal(green ? 7 : 4, GoldfishEffects.Toughness(active.Player, placed));
                Assert.Equal(1, placed.PowerCounters);
                Assert.Equal(2, placed.Charge);
                Assert.False(placed.Tapped);
                Assert.True(placed.Card.HasVigilance);
                Assert.Equal(green ? 2 : 0, otherLegendary.TemporaryPower);
                Assert.Equal(green ? 2 : 0, otherLegendary.TemporaryToughness);
                Assert.Equal(green, otherLegendary.HasTrample);
                Assert.Equal(0, otherCreature.TemporaryPower);
                Assert.False(otherCreature.HasTrample);
                Assert.Equal(green ? 2 : 0, active.Player.Board.Count(permanent => permanent.Land && permanent.Tapped));
            }
            else if (game.Turn == 2)
            {
                Assert.Equal(green ? 7 : 4, traveler!.Power);
                Assert.Equal(0, ally!.TemporaryPower);
                Assert.False(ally.HasTrample);
            }
            else if (active.Position == 2 && active.OwnTurns == 2)
            {
                checkedReversion = true;
                Assert.Same(casal, traveler!.Card);
                Assert.Equal(4, traveler.Power);
                Assert.Equal(4, GoldfishEffects.Toughness(active.Player, traveler));
                Assert.Equal(2, active.Player.Board.Count(permanent => permanent.Land));
            }
        });

        Assert.True(checkedReversion);
    }

    /// <summary>Verifies lethal damage is assigned to the blocker before excess damage and commander damage reach the player.</summary>
    [Theory]
    [InlineData("Trample", false)]
    [InlineData("Flying, trample", true)]
    public void Attack_TrampleSpillsPastALegalBlockAndCountsOnlyPlayerDamage(string keywords, bool includeReach)
    {
        GoldfishCard attacker = ReadCreature("Trampler", $"{keywords}, lifelink", 5, 5);
        GoldfishCard blocker = ReadCreature("Blocker", includeReach ? "Reach" : "", 2, 2);
        var decks = TableTestDecks.Create();
        decks[2] = Deck([attacker], []);
        decks[0] = Deck([Blank], [blocker]);
        TableGame game = Game(decks);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Place(active, 0);
            TableGame.Seat defender = game.Seats[0];
            defender.Life = 5;
            Permanent blocking = Place(defender, 1);

            GoldfishCombat.Attack(active.Player);

            Assert.True(blocking.Removed);
            Assert.Equal(2, defender.Life);
            Assert.Equal(45, active.Life);
            Assert.Equal(3, defender.CommanderDamage![(active.Position, 0)]);
        });
    }

    /// <summary>Checks that poison depends on damage that actually reaches the defending player.</summary>
    [Fact]
    public void Attack_InfectAndToxicUseOnlyTrampledPlayerDamage()
    {
        GoldfishCard attacker = ReadCreature("Poison trampler", "Trample, infect, toxic 2", 7, 7);
        GoldfishCard blocker = ReadCreature("Blocker", "", 3, 3);
        var decks = TableTestDecks.Create();
        decks[2] = Deck([attacker], []);
        decks[0] = Deck([Blank], [blocker]);
        TableGame game = Game(decks);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Place(active, 0);
            TableGame.Seat defender = game.Seats[0];
            defender.Poison = 3;
            Permanent blocking = Place(defender, 1);

            GoldfishCombat.Attack(active.Player);

            Assert.True(blocking.Removed);
            Assert.Equal(3, -blocking.PowerCounters);
            Assert.Equal(9, defender.Poison);
            Assert.Equal(40, defender.Life);
            Assert.Equal(4, defender.CommanderDamage![(active.Position, 0)]);
        });
    }

    /// <summary>Builds a creature profile from supplied Oracle text and printed stats.</summary>
    private static GoldfishCard ReadCreature(string name, string oracle, int power, int toughness) =>
        Profile(Card(name, "Creature", oracle, "{2}{G}", 3) with { Power = power.ToString(), Toughness = toughness.ToString() })
            .Library.First(card => card.Name == name);

    /// <summary>Constructs the two-faced Casal fixture with the supported attack and upkeep abilities.</summary>
    private static GoldfishCard Casal()
    {
        const string front = "Casal, Lurkwood Pathfinder";
        const string back = "Casal, Pathbreaker Owlbear";
        const string frontType = "Legendary Creature — Tiefling Druid";
        const string backType = "Legendary Creature — Bird Bear";
        const string frontText = "Vigilance\nWhen Casal enters, search your library for a Forest card, put it onto the battlefield tapped, then shuffle."
            + "\nWhenever Casal attacks, you may pay {1}{G}. If you do, transform her.";
        const string backText = "Vigilance, trample\nWhen this creature transforms into Casal, Pathbreaker Owlbear,"
            + " other legendary creatures you control get +2/+2 and gain trample until end of turn.\nAt the beginning of your upkeep, transform Casal.";
        string name = front + " // " + back;
        return Profile(Card(name, frontType + " // " + backType, "", "{3}{G}", 4) with
        {
            Layout = "transform",
            CardFaces =
            [
                new ScryfallFaceData { Name = front, TypeLine = frontType, OracleText = frontText, ManaCost = "{3}{G}", Power = "3", Toughness = "3" },
                new ScryfallFaceData { Name = back, TypeLine = backType, OracleText = backText, Power = "6", Toughness = "6" },
            ],
        }).Library.First(card => card.Name == name);
    }

    /// <summary>Places a profiled creature on the battlefield and returns its combat permanent.</summary>
    private static Permanent Place(TableGame.Seat owner, int id)
    {
        GoldfishCard card = owner.Player.Card(id);
        var permanent = new Permanent(card, id, 0, false, false, card.Power);
        owner.Player.Board.Add(permanent);
        if (owner.Player.IsCommander(id))
        {
            owner.Player.CommanderInPlay[id] = true;
        }

        return permanent;
    }
}
