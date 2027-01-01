using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishExchangeRiderTests
{
    private const string Name = "Snort";
    private const string Exchange = "Each player may discard their hand and draw five cards.";
    private const string Text = Exchange + " Then Snort deals 5 damage to each opponent who discarded their hand this way.";
    private const string Flashback = "Flashback {5}{R} (You may cast this card from your graveyard for its flashback cost. Then exile it.)";
    private const string Printed = Text + "\n" + Flashback;
    private const string Alias = "Local reset";
    private const string LocalLine = Exchange + " Then Local reset deals 2 damage to each opponent who discarded their hand this way.";
    private const string LocalText = LocalLine + "\nFlashback {2}{U}";

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Cast_OnlyOpponentsWhoAcceptTakeDamage(bool stack, bool local)
    {
        var card = local ? Profiled(Alias, LocalText, Rules()) : Profiled();
        Run(card, Pilot(stack), (game, p) =>
        {
            Trim(p, 3);
            var empty = game.Seats[1];
            var holding = game.Seats[2];
            var protectedSeat = game.Seats[3];
            Assert.True(empty.Player.Hand.Remove(2));
            empty.Player.Resolve(2);
            Assert.True(empty.Player.HasPlayerHexproof);
            Trim(empty.Player, 0);
            Trim(protectedSeat.Player, 2);
            protectedSeat.ProtectedUntilUntap = true;
            int[] original = holding.Player.Hand.ToArray();
            Assert.True(p.Cast(1, free: true));
            Assert.Equal(5, p.Hand.Count);
            Assert.Equal(40, game.Seats[0].Life);
            Assert.Equal(5, empty.Player.Hand.Count);
            Assert.Equal(local ? 38 : 35, empty.Life);
            Assert.Equal(original, holding.Player.Hand.ToArray());
            Assert.Equal(40, holding.Life);
            Assert.Equal(5, protectedSeat.Player.Hand.Count);
            Assert.Equal(40, protectedSeat.Life);
            Assert.Contains(1, p.Graveyard);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_OptionalDamage_DeclinesLethalAndShortLibrary(bool stack)
    {
        Run(Profiled(), Pilot(stack), (game, p) =>
        {
            var threatened = game.Seats[1];
            var shortDeck = game.Seats[2];
            Trim(threatened.Player, 1);
            Trim(shortDeck.Player, 1);
            shortDeck.Player.MillFromTop(shortDeck.Player.Library.Length - 4);
            threatened.Life = 5;
            Assert.True(p.Cast(1, free: true));
            Assert.Single(threatened.Player.Hand);
            Assert.Equal(5, threatened.Life);
            Assert.Single(shortDeck.Player.Hand);
            Assert.Equal(40, shortDeck.Life);
            Assert.Equal(6, p.Hand.Count);
        });
    }

    [Fact]
    public void Resolve_HandsChangedDuringPriority_MakesDecisionsAtResolution()
    {
        Action? respond = null;
        var pilot = new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => respond?.Invoke() };
        Run(Profiled(), pilot, (game, p) =>
        {
            var first = game.Seats[1];
            var second = game.Seats[2];
            Trim(first.Player, 1);
            respond = () =>
            {
                respond = null;
                first.Player.Draw(4);
                Trim(second.Player, 1);
            };
            Assert.True(p.Cast(1, free: true));
            Assert.Equal(40, first.Life);
            Assert.Equal(35, second.Life);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_FlashbackPaysAlternateCostOnlyOnceAndCopiesReconsiderOffers(bool stack)
    {
        Run(Profiled(Alias, LocalText, Rules()), Pilot(stack), (game, p) =>
        {
            Assert.True(p.Hand.Remove(1));
            p.RecordGraveyardCard(1);
            Trim(p, 2);
            Assert.True(p.Cast(2, free: true));
            Trim(game.Seats[1].Player, 1);
            p.Mana.Float(new Mana(ManaColor.Red, 3));
            Assert.Equal(GoldfishCastResult.None, p.Policy.CastNext());
            Assert.Equal(3, p.Mana.Available);
            Assert.Contains(1, p.Graveyard);
            p.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.Equal(GoldfishCastResult.Progress, p.Policy.CastNext());
            Assert.Equal(2, p.SpellsCastThisTurn);
            Assert.Equal(1, p.Mana.Available);
            Assert.DoesNotContain(1, p.Graveyard);
            Assert.DoesNotContain(1, p.Hand);
            Assert.Equal(5, p.Hand.Count);
            Assert.Equal(38, game.Seats[1].Life);
            Trim(p, 0);
            p.Mana.Float(new Mana(ManaColor.Blue, 4));
            Assert.Equal(GoldfishCastResult.None, p.Policy.CastNext());
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_CounteredFlashback_SpendsCostAndExilesEvenOnReturn(bool bounce)
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1)) { UseCardModels = true };
        Run(Profiled(), pilot, (game, p) =>
        {
            Assert.True(p.Hand.Remove(1));
            p.RecordGraveyardCard(1);
            p.Hand.Remove(2);
            Trim(p, 2);
            p.Mana.Float(new Mana(ManaColor.Red, 6));
            game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 3));
            Assert.Equal(GoldfishCastResult.Progress, p.Policy.CastNext());
            Assert.Equal(1, p.SpellsCastThisTurn);
            Assert.Equal(0, p.Mana.Available);
            Assert.Empty(p.Graveyard);
            Assert.DoesNotContain(1, p.Hand);
            Assert.Equal(2, p.Hand.Count);
            Assert.Single(game.Seats[1].Player.Graveyard);
        }, bounce);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_DisabledOrUnrecognizedRider_NeverExtractsAnUnconditionalDraw(bool disabled)
    {
        var card = disabled
            ? Profiled(Name, Printed, LocalRules("""{"card":"Snort","enabled":false}"""))
            : Profiled("Unrecognized", Printed.Replace(Name, "Unrecognized"));
        Assert.Empty(card.Rules);
        Assert.DoesNotContain(card.Effects, e => e.Kind == EffectKind.Draw);
        Run(card, Pilot(true), (game, p) =>
        {
            Trim(p, 2);
            Trim(game.Seats[1].Player, 1);
            Assert.True(p.Cast(1, free: true));
            Assert.Single(p.Hand);
            Assert.Single(game.Seats[1].Player.Hand);
            Assert.Equal(40, game.Seats[1].Life);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_SevenCardExchange_NormalPaymentOnly(bool stack)
    {
        const string text = "Sneak {2}{R} (You may cast this spell for {2}{R} if you also return an unblocked attacker you control to hand during the declare blockers step.)\n"
            + "Each player may discard their hand and draw seven cards.";
        var card = Profile(Card("Raphael's Technique", "Instant", text, "{4}{R}{R}", 6)).Library[0];
        Run(card, Pilot(stack), (game, p) =>
        {
            // Leave the exchange and two blanks. No other spells compete for payment.
            p.Hand.Remove(2);
            Trim(p, 3);
            Trim(game.Seats[1].Player, 1);
            p.Mana.Float(new Mana(ManaColor.Red, 3));
            Assert.Equal(GoldfishCastResult.None, p.Policy.CastNext());
            p.Mana.Float(new Mana(ManaColor.Red, 3));
            Assert.Equal(GoldfishCastResult.Progress, p.Policy.CastNext());
            Assert.Equal(0, p.Mana.Available);
            Assert.Equal(7, p.Hand.Count);
            Assert.Equal(7, game.Seats[1].Player.Hand.Count);
            Assert.Equal(40, game.Seats[1].Life);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_HandOrZoneChangesDuringRitual_ReconsidersFlashbackBeforeSpending(bool refill)
    {
        Action? respond = null;
        var pilot = new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => respond?.Invoke() };
        var ritual = Spell("Quick mana", 1) with
        {
            Types = CardType.Instant,
            CastingCost = GoldfishCostParser.Parse("{R}"),
            Ritual = new GoldfishRitual(ManaColor.Red, 3, null, false, false, false),
        };
        Run(Profiled(), pilot, (_, p) =>
        {
            Assert.True(p.Hand.Remove(1));
            p.RecordGraveyardCard(1);
            Trim(p, 1);
            p.Mana.Float(new Mana(ManaColor.Red, 4));
            respond = () =>
            {
                respond = null;
                if (refill)
                {
                    p.Draw(5);
                    return;
                }
                Assert.True(p.TakeFromGraveyard(1));
                p.RecordGraveyardCard(1);
            };
            Assert.Equal(GoldfishCastResult.Progress, p.Policy.CastNext());
            Assert.Null(respond);
            Assert.Equal(1, p.SpellsCastThisTurn);
            Assert.Contains(1, p.Graveyard);
            Assert.Contains(2, p.Graveyard);
            Assert.Equal(6, p.Mana.Available);
            Assert.Equal(refill ? 5 : 0, p.Hand.Count);
        }, second: ritual);
    }

    [Fact]
    public void Cast_FlashbackCopyStillResolvesWhenOriginalIsCountered()
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 2, RootId: 2)) { UseCardModels = true };
        Run(Profiled(), pilot, (game, p) =>
        {
            Assert.True(p.Hand.Remove(1));
            p.RecordGraveyardCard(1);
            Trim(p, 2);
            Assert.True(p.Cast(2, free: true));
            Trim(game.Seats[1].Player, 1);
            p.Mana.Float(new Mana(ManaColor.Red, 6));
            game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.Equal(GoldfishCastResult.Progress, p.Policy.CastNext());
            Assert.Equal(StackOutcome.Countered, pilot.RootOutcome);
            Assert.Equal(2, p.SpellsCastThisTurn);
            Assert.Equal(0, p.Mana.Available);
            Assert.DoesNotContain(1, p.Graveyard);
            Assert.Equal(5, p.Hand.Count);
            Assert.Equal(35, game.Seats[1].Life);
        });
    }

    [Fact]
    public void Read_RiderAndFlashbackMustMatchPrintedAmounts()
    {
        Assert.Throws<InvalidDataException>(() => Rules(3));
        Assert.Throws<InvalidDataException>(() => Profiled(Alias, LocalText.Replace("{2}", "{3}"), Rules()));
        Assert.Throws<InvalidDataException>(() => Profiled(Alias, LocalLine, Rules()));
        Assert.Throws<InvalidDataException>(() => Rules(cost: "{X}{U}"));
        Assert.Empty(Profiled(Name, Printed.Replace("5 damage", "6 damage")).Rules);
    }

    private static GoldfishCardRules Rules(int damage = 2, string cost = "{2}{U}") =>
        LocalRules($$"""
            {"card":"Local reset","note":"Offer five cards.","rules":[{
              "line":"{{LocalLine}}","when":"spellResolution","flashback":"{{cost}}",
              "do":[{"action":"exchangeHand","count":5,"choice":"netGain","scope":"eachPlayer",
              "damageToAcceptingOpponents":{{damage}}}]
            }]}
            """);

    private static GoldfishCard Profiled(string name = Name, string text = Printed, GoldfishCardRules? rules = null)
    {
        var data = Card(name, "Sorcery", text, "{3}{R}", 4);
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = data, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static GoldfishStackPilot? Pilot(bool stack) => stack ? new GoldfishStackPilot { UseCardModels = true } : null;

    private static void Trim(GoldfishPlayer player, int count) =>
        player.Hand.RemoveRange(count, player.Hand.Count - count);

    private static void Run(GoldfishCard source, GoldfishStackPilot? pilot,
        Action<TableGame, GoldfishPlayer> test, bool bounce = false, GoldfishCard? second = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [source, second ?? (Spell("Galvanic Iteration", 0) with { Types = CardType.Instant })]);
        var ward = Profile(Card("Ward", "Instant", "You gain hexproof until end of turn.", "{U}", 1)).Library[0];
        decks[1] = Deck([Blank], [bounce ? Bounce() : TableAnswerTestDecks.Interaction("Counter target spell."), ward]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                ran = true;
                test(game, active.Player);
            }
        });
        Assert.True(ran);
        Assert.Null(pilot?.StopReason);
    }

    private static GoldfishCard Bounce()
    {
        const string text = "Gift a Treasure\nReturn target spell to its owner's hand. If the gift was promised, players can't cast spells this turn.";
        return Profile(Card("Bilbo's Gambit", "Instant", text, "{1}{U}", 2)).Library[0];
    }
}
