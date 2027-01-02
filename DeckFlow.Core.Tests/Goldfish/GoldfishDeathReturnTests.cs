using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using ScryfallCardData = DeckFlow.Core.Manabase.ScryfallCardData;
using ScryfallFaceData = DeckFlow.Core.Manabase.ScryfallFaceData;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishDeathReturnTests
{
    private const string Text = "Choose target creature. You lose 2 life. Until end of turn, that creature gains "
        + "\"When this creature dies, return it to the battlefield tapped under its owner's control.\"";
    private static readonly GoldfishCard Body = new()
    {
        Name = "Key",
        IsCreature = true,
        IsPermanent = true,
        Types = CardType.Creature,
        Power = 2,
        Toughness = 2,
    };

    private static GoldfishCard Read(int lifeLoss = 2)
    {
        var rule = $$$"""
            {"card":"Lifeline","note":"Test return","spellMode":{"type":"instant","lines":[{{{System.Text.Json.JsonSerializer.Serialize(Text)}}}],
            "action":"grantDeathReturn","target":"creature","lifeLoss":{{{lifeLoss}}},"tapped":true}}
            """;
        var rules = GoldfishMerchantTests.LocalRules(rule);
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Leader", "Legendary Creature", ""), IsCommander = true, Quantity = 1 },
            new DeckCardEntry { Card = Card("Lifeline", "Instant", Text, "{B}", 1), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return deck.Library.Single(card => card.Name == "Lifeline");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Bind_ModalCard_RejectDisabledAndStaleSpellButKeepLand(bool disabled, bool stale)
    {
        const string name = "Malakir Rebirth // Malakir Mire";
        var rules = disabled
            ? GoldfishMerchantTests.LocalRules($$"""{"card":"{{name}}","enabled":false}""")
            : GoldfishCardRules.Default;
        var printed = new ScryfallCardData
        {
            Name = name,
            TypeLine = "Instant // Land",
            Cmc = 1,
            Layout = "modal_dfc",
            ProducedMana = ["B"],
            CardFaces =
            [
                new ScryfallFaceData
                {
                    Name = "Malakir Rebirth", TypeLine = "Instant", ManaCost = "{B}",
                    OracleText = stale ? Text.Replace("2", "3") : Text,
                },
                new ScryfallFaceData
                {
                    Name = "Malakir Mire", TypeLine = "Land", ManaCost = "",
                    OracleText = "This land enters tapped.\n{T}: Add {B}.",
                },
            ],
        };
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Leader", "Legendary Creature", ""), IsCommander = true, Quantity = 1 },
            new DeckCardEntry { Card = printed, Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        var spell = deck.Library.Single(card => card.Name == name);
        Assert.Equal(!disabled && !stale, spell.SpellMode is not null);
        Assert.True(spell.HasLandFace);
        Assert.False(spell.EntersUntapped);
        Assert.Equal(new Mana(ManaColor.Black, 1), spell.LandMana);
    }

    [Fact]
    public void Read_MismatchedLifeLoss_RejectLocalTemplate()
    {
        Assert.Throws<InvalidDataException>(() => Read(1));
    }

    [Fact]
    public void Cast_NoCreatureTarget_RetainSpellAndLife()
    {
        var player = GoldfishStationTests.Player(Read());
        player.Open();
        double before = player.Driver.Life;
        Assert.False(player.Cast(1, free: true));
        Assert.Contains(1, player.Hand);
        Assert.Equal(before, player.Driver.Life);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Respond_CreatureWouldDie_PayOnResolutionAndReturnTappedOnce(bool pilot, bool changeZone)
    {
        var destroy = Assert.Single(Profile(Card("Destroy", "Instant", "Destroy target creature.", "{B}", 1)).Library,
            card => card.Name == "Destroy");
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [destroy]);
        decks[1] = Deck([Blank], [Read(), Body], new GoldfishCombo(["Key", "Other"]));
        TableGame game = null!;
        bool pending = false;
        bool death = false;
        GoldfishStackPilot? stack = pilot ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                var owner = game.Seats[1].Player;
                pending |= owner.Hand.Count == 0 && owner.Driver.Life == 40 && owner.Board.Count > 0;
                if (!death && owner.Graveyard.Contains(2) && owner.Board.Count == 0)
                {
                    death = true;
                    if (changeZone)
                    {
                        Assert.True(owner.TakeFromGraveyard(2));
                        owner.RecordGraveyardCard(2);
                    }
                }
            },
        } : null;
        stack?.UseTablePolicy();
        game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: stack);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var owner = game.Seats[1];
            var player = owner.Player;
            player.Hand.Clear();
            player.Hand.Add(1);
            player.Resolve(2);
            var original = Assert.Single(player.Board);
            player.Mana.Float(new Mana(ManaColor.Black, 1));
            active.Player.Cast(1, free: true, target: new TableRemoval.Target(owner, original, destroy.TableInteraction, active));

            Assert.Equal(pilot, pending);
            Assert.Equal(pilot, death);
            Assert.Equal(38, player.Driver.Life);
            if (changeZone)
            {
                Assert.Empty(player.Board);
                Assert.Contains(2, player.Graveyard);
                return;
            }
            var returned = Assert.Single(player.Board);
            Assert.NotSame(original, returned);
            Assert.True(returned.Tapped);
            player.Remove(returned);
            Assert.Empty(player.Board);
        });
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Cleanup_DeathGrantExpiresBeforeAnotherDeathInSameTurn(bool pilot, bool repeat, bool phased)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Read(), Body]);
        var stack = pilot ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: stack);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            player.Hand.Remove(2);
            player.Resolve(2);
            var creature = Assert.Single(player.Board);
            if (repeat)
            {
                player.EndTurnState();
            }
            Assert.True(player.Cast(1, free: true, modeTarget: creature));
            Assert.Equal(1, creature.ReturnTappedCount);
            if (phased)
            {
                player.PhaseOut(creature);
            }
            if (repeat)
            {
                player.ExpireCleanupGrants();
            }
            else
            {
                player.EndTurnState();
            }
            player.PhaseIn();
            void Kill() => player.Remove(Assert.Single(player.Board));
            if (stack is null)
            {
                Kill();
            }
            else
            {
                stack.AdvanceTurnAction(Kill, GoldfishStackPilot.TurnStep.Cleanup);
            }
            Assert.Empty(player.Board);
            Assert.Contains(2, player.Graveyard);
            Assert.Equal(-1, creature.ReturnTappedTurn);
            Assert.Equal(0, creature.ReturnTappedCount);
        });
    }

    [Fact]
    public void Cast_OriginalTargetLostAtPriority_NoLifeLossOrRetargeting()
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Read(), Body, Body]);
        GoldfishPlayer? caster = null;
        var stack = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (caster?.Board.Count == 2)
                {
                    caster.Remove(caster.Board[0]);
                }
            },
        };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: stack);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            player.Hand.Remove(2);
            player.Hand.Remove(3);
            player.Resolve(2);
            player.Resolve(3);
            caster = player;
            player.Cast(1, free: true, modeTarget: player.Board[0]);
            Assert.Equal(StackOutcome.AllTargetsIllegal, stack.RootOutcome);
            Assert.Equal(40, player.Driver.Life);
            player.Remove(Assert.Single(player.Board));
            Assert.Empty(player.Board);
        });
    }
}
