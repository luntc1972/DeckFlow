using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishPermanentProtectionTests
{
    private const string Text = "Permanents you control gain hexproof and indestructible until end of turn.";
    private const string Local = """
        {
          "card": "Guard",
          "note": "Protect the board.",
          "rules": [{
            "line": "Permanents you control gain hexproof and indestructible until end of turn.",
            "when": "spellResolution",
            "do": [{ "action": "protectPermanents", "grants": ["hexproof", "indestructible"], "duration": "untilEndOfTurn" }]
          }]
        }
        """;

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Cast_ResolvesForPresentPermanentsOnly_ExpiresNextTurn(bool pilot, bool local)
    {
        var spell = local ? Read("Guard", Local) : Read("Heroic Intervention");
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Body], [spell]);
        var stack = pilot ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = Game(decks, stack);
        Permanent? recipient = null;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                var player = active.Player;
                player.Resolve(0);
                recipient = Assert.Single(player.Board);
                Assert.True(player.Cast(1, free: true));
                Assert.True(TableProtection.IsActive(player, recipient));
                Assert.True(TableProtection.IsIndestructible(player, recipient));
                Assert.False(stack?.HasPlayerHexproof(active.Position) == true);
                GoldfishEffects.CreateToken(player, 2);
                var later = player.Board.Single(piece => piece != recipient);
                Assert.False(TableProtection.IsActive(player, later));
                Assert.False(TableProtection.IsIndestructible(player, later));
            }
            if (game.Turn == 2)
            {
                Assert.NotNull(recipient);
                Assert.False(TableProtection.IsActive(game.Seats[0].Player, recipient));
                Assert.False(TableProtection.IsIndestructible(game.Seats[0].Player, recipient));
            }
        });
    }

    [Fact]
    public void Profile_RequiresExactEnabledInstant_RejectsWrongDurationAndKeywords()
    {
        var disabled = Read("Heroic Intervention", """{"card":"Heroic Intervention","enabled":false}""");
        Assert.Empty(disabled.Rules);
        Assert.Equal(Answer.TargetedRemoval | Answer.Destroy, disabled.Answers);
        Assert.Equal(disabled.Answers, Read("Heroic Intervention").Answers);
        Assert.Empty(Read("Heroic Intervention", type: "Sorcery").Rules);
        Assert.Empty(Read("Heroic Intervention", oracle: Text.Replace("hexproof", "shroud")).Rules);
        Assert.Empty(Read("Guard").Rules);
        Assert.Throws<InvalidDataException>(() => Read("Guard", Local, "Sorcery"));
        Assert.Throws<InvalidDataException>(() => Read("Guard", Local, oracle: Text + "\nDraw a card."));
        Assert.Throws<InvalidDataException>(() => Read("Guard", Local.Replace("untilEndOfTurn", "permanent")));
        Assert.Throws<InvalidDataException>(() => Read("Guard", Local.Replace("\"hexproof\"", "\"shroud\"")));
        Assert.Throws<InvalidDataException>(() => Read("Guard", Local.Replace("indestructible until", "haste until")));
    }

    [Fact]
    public void Cast_CounteredProtection_GrantsNeitherAbility()
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Body], [Read("Heroic Intervention")]);
        decks[1] = Deck([Blank], [TableAnswerTestDecks.Interaction("Counter target spell.")]);
        var stack = new GoldfishStackPilot(new StackAnswer(1, 1, 1)) { UseCardModels = true };
        var game = Game(decks, stack);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            active.Player.Resolve(0);
            var target = Assert.Single(active.Player.Board);
            game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.False(active.Player.Cast(1, free: true));
            Assert.Equal(StackOutcome.Countered, stack.RootOutcome);
            Assert.False(TableProtection.IsActive(active.Player, target));
            Assert.False(TableProtection.IsIndestructible(active.Player, target));
        });
    }

    [Theory]
    [InlineData(false, 0, true)]
    [InlineData(true, 0, true)]
    [InlineData(true, 1, true)]
    [InlineData(true, 2, false)]
    [InlineData(true, 2, false, true)]
    [InlineData(true, 1, false, false, 1)]
    [InlineData(true, 2, true, false, 0, true)]
    public void Respond_ThreatenedCommander_CanBeShotBeforeProtectionResolves(bool pilot, int counters, bool survives,
        bool bounce = false, int damage = 0, bool indestructible = false)
    {
        var exile = Assert.Single(Profile(Card("Exile", "Instant", "Exile target creature.", "{W}", 1)).Library,
            card => card.Name == "Exile");
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [exile, Ballista]);
        decks[1] = Deck([Body], [Read("Guard", Local)]);
        decks[2] = Deck([Blank], [TableAnswerTestDecks.Interaction("Return target creature to its owner's hand.")]);
        TableGame game = null!;
        Permanent? target = null;
        bool pending = false;
        bool bounced = false;
        GoldfishStackPilot? stack = null;
        stack = pilot ? new GoldfishStackPilot
        {
            UseCardModels = true,
            RecordTrace = true,
            BeforePriority = _ =>
            {
                var owner = game.Seats[1].Player;
                if (bounce && !bounced && target is not null && stack!.Trace.Any(line => line.StartsWith("Counter shot ")))
                {
                    bounced = true;
                    stack.QueueTargetedResponse(game.Seats[2], 1, new(game.Seats[1], target));
                }
                if (target is not null && owner.Hand.Count == 0 && !TableProtection.IsActive(owner, target))
                {
                    pending = true;
                }
            },
        } : null;
        stack?.UseTablePolicy();
        game = Game(decks, stack);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var owner = game.Seats[1];
            owner.Player.Resolve(0);
            target = Assert.Single(owner.Player.Board);
            target.TemporaryIndestructible = indestructible;
            if (damage != 0)
            {
                stack!.MarkDamage(target, damage);
            }
            GoldfishEffects.CreateToken(owner.Player, 3);
            var other = owner.Player.Board.Single(piece => piece != target);
            owner.Player.Hand.Clear();
            owner.Player.Hand.Add(1);
            owner.Player.Mana.Float(new Mana(ManaColor.Green, 2));
            if (counters > 0)
            {
                active.Player.Hand.Remove(2);
                active.Player.Resolve(2, powerCounters: counters);
            }
            game.Seats[2].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            active.Player.Cast(1, free: true, target: new TableRemoval.Target(owner, target, exile.TableInteraction, active));

            Assert.Equal(pilot, pending);
            Assert.Equal(1, owner.CoreRemovalHeroicInterventionsUsed);
            Assert.Empty(owner.Player.Hand);
            Assert.Equal(0, owner.Player.Mana.Available);
            Assert.True(TableProtection.IsActive(owner.Player, other));
            Assert.Equal(survives, !target.Removed);
            Assert.Equal(survives, TableProtection.IsActive(owner.Player, target));
            if (stack is not null)
            {
                Assert.Null(stack.StopReason);
                int shots = survives ? 0 : bounce ? 1 : 2 - damage;
                Assert.Equal(shots, stack.Trace.Count(line => line.StartsWith("Counter shot ")));
                if (bounce)
                {
                    Assert.True(bounced);
                    Assert.Contains(stack.Trace, line => line.EndsWith(" AllTargetsIllegal"));
                    Assert.Equal(1, active.Player.Board.Single(piece => piece.Id == 2).PowerCounters);
                }
            }
        });
    }

    [Fact]
    public void Respond_FirstCommanderTooLarge_ShootsSecondBeforeProtection()
    {
        var bounce = Assert.Single(Profile(Card("Undo", "Sorcery",
            "Return two target creatures to their owners' hands.", "{1}{U}{U}", 3)).Library, card => card.Name == "Undo");
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [bounce, Ballista]);
        decks[1] = Deck([Body with { Name = "Large", Toughness = 5 }, Body], [Read("Guard", Local)]);
        var stack = new GoldfishStackPilot { UseCardModels = true, RecordTrace = true };
        stack.UseTablePolicy();
        var game = Game(decks, stack);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var owner = game.Seats[1];
            owner.Player.Resolve(0);
            owner.Player.Resolve(1);
            var first = owner.Player.Board.Single(piece => piece.Id == 0);
            var second = owner.Player.Board.Single(piece => piece.Id == 1);
            owner.Player.Hand.Clear();
            owner.Player.Hand.Add(2);
            owner.Player.Mana.Float(new Mana(ManaColor.Green, 2));
            active.Player.Hand.Remove(2);
            active.Player.Resolve(2, powerCounters: 2);

            stack.CastTargeted(active, 1, new(owner, first), new(owner, second));

            Assert.Null(stack.StopReason);
            Assert.Equal(1, owner.CoreRemovalHeroicInterventionsUsed);
            Assert.True(TableProtection.IsActive(owner.Player, first));
            Assert.True(second.Removed);
            Assert.Equal(2, stack.Trace.Count(line => line.StartsWith("Counter shot ")));
        });
    }

    private static TableGame Game(GoldfishDeck[] decks, GoldfishStackPilot? pilot) =>
        new(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);

    private static GoldfishCard Read(string name, string? local = null, string type = "Instant", string oracle = Text)
    {
        var rules = local is null ? GoldfishCardRules.Default : GoldfishMerchantTests.LocalRules(local);
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Leader", "Legendary Creature", ""), IsCommander = true, Quantity = 1 },
            new DeckCardEntry { Card = Card(name, type, oracle, "{1}{G}", 2), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return deck.Library.Single(card => card.Name == name);
    }

    private static readonly GoldfishCard Body = new()
    {
        Name = "Commander",
        IsCreature = true,
        IsPermanent = true,
        Types = CardType.Creature,
        Power = 2,
        Toughness = 2,
    };

    private static readonly GoldfishCard Ballista = new()
    {
        Name = "Walking Ballista",
        IsCreature = true,
        IsPermanent = true,
        Types = CardType.Artifact | CardType.Creature,
        CounterDamage = TableTestDecks.CounterDamage(true),
        CastingCost = new Cost { HasX = true },
        OracleText = "This creature enters with X +1/+1 counters on it.\n{4}: Put a +1/+1 counter on this creature.\nRemove a +1/+1 counter from this creature: It deals 1 damage to any target.",
    };
}
