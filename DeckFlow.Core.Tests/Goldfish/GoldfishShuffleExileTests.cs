using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishShuffleExileTests
{
    private const string Urza = "Urza, Lord High Artificer";
    private const string Other = "Library Keeper";
    private const string Text = ": Shuffle your library, then exile the top card. Until end of turn, you may play that card without paying its mana cost.";
    private const string Rule = """
        {"card":"Library Keeper","note":"Play from exile.","shuffleExile":{
          "line":"{2}: Shuffle your library, then exile the top card. Until end of turn, you may play that card without paying its mana cost.",
          "cost":"{2}","playFree":true,"duration":"untilEndOfTurn"}}
        """;

    private static GoldfishCard Expensive => TableTestDecks.Creature("Giant", 7) with
    {
        ManaValue = 7,
        CastingCost = new Cost { Generic = 7 },
    };

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Activate_ShuffleExile_ResolvesBeforeSeparateFreeCast(bool stack, bool local)
    {
        var rules = local ? LocalRules(Rule) : GoldfishCardRules.Default;
        var source = local ? Read(Other, "{2}" + Text, rules) : Read(Urza, "{5}" + Text, rules);
        var deck = Deck([Blank], [source, Blank, Blank, Blank, Blank, Blank, Blank, Expensive, Expensive]) with { CardRules = rules };
        GoldfishPlayer? paying = null;
        bool responded = false;
        var pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (paying is null || responded || paying.Mana.Available != 0)
                {
                    return;
                }
                responded = true;
                Assert.Empty(paying.PlayableExile);
                Assert.Equal(8, paying.TopCard);
                paying.Remove(Assert.Single(paying.Board));
                paying.MillFromTop(1);
            },
        } : null;
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool checkedActivation = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Deploy(player);
            player.Mana.Float(new Mana(ManaColor.Blue, local ? 2 : 5));
            paying = player;
            player.Policy.Activate();
            paying = null;

            int id = stack ? 9 : 8;
            Assert.Equal(stack, responded);
            Assert.Equal(0, player.Mana.Available);
            Assert.Equal(id, Assert.Single(player.PlayableExile));
            Assert.DoesNotContain(player.Board, p => p.Id == id);
            Assert.Equal(0, player.CostToPay(id, out _, out _).Generic);
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext(exileOnly: true));
            Assert.Empty(player.PlayableExile);
            Assert.Contains(player.Board, p => p.Id == id);
            Assert.Equal(7, player.CostToPay(id, out _, out _).Generic);
            checkedActivation = true;
        });
        Assert.True(checkedActivation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlayOwnTurn_ExiledLand_UsesOnlyAnAvailableLandPlay(bool playedLand)
    {
        var source = Read(Urza, "{5}" + Text, GoldfishCardRules.Default);
        var player = Open(source, Land, Land, Land, Land, Land, playedLand ? Land : Blank, Blank, Land);
        Deploy(player);
        for (int id = 2; id <= 6; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.EnterLand(id);
        }
        player.StartOwnTurn();
        player.PlayOwnTurn();

        Assert.Equal(!playedLand, player.Board.Any(p => p.Id == 9));
        Assert.Equal(playedLand, player.PlayableExile.Contains(9));
        player.EndTurnState();
        Assert.Empty(player.PlayableExile);
    }

    [Fact]
    public void Activate_FreePermission_IsPerCardAndExpires()
    {
        var source = Read(Urza, "{5}" + Text, GoldfishCardRules.Default);
        var player = Open(source, Blank, Blank, Blank, Blank, Blank, Blank, Expensive, Expensive);
        Deploy(player);
        player.ExilePlayableTop();
        player.Mana.Float(new Mana(ManaColor.Blue, 5));
        player.Policy.Activate();

        Assert.Equal(7, player.CostToPay(8, out _, out _).Generic);
        Assert.Equal(0, player.CostToPay(9, out _, out _).Generic);
        player.EndTurnState();
        Assert.Empty(player.PlayableExile);
        Assert.Equal(7, player.CostToPay(9, out _, out _).Generic);
    }

    [Theory]
    [InlineData("true", "false")]
    [InlineData("untilEndOfTurn", "untilYourNextTurn")]
    [InlineData("{2}", "{0}")]
    [InlineData("{2}", "{X}")]
    [InlineData("{2}:", "{3}:")]
    [InlineData("then exile", "then draw")]
    public void Load_WrongCostOrPermission_Rejects(string from, string to)
    {
        Assert.Throws<InvalidDataException>(() => LocalRules(Rule.Replace(from, to)));
    }

    [Fact]
    public void Profile_MissingPrintedAbility_RejectsLocalAndSkipsBundled()
    {
        Assert.Throws<InvalidDataException>(() => Read(Other, "{3}" + Text, LocalRules(Rule)));
        var card = Read(Urza, "{3}" + Text, GoldfishCardRules.Default);
        Assert.DoesNotContain(card.Effects, effect => effect.ActivationCost is not null);
    }

    [Theory]
    [InlineData(" \"This creature has flying.\"")]
    [InlineData(" Then draw a card.")]
    public void Profile_ExtraPrintedRider_CannotBindByPrefix(string suffix)
    {
        Assert.Throws<InvalidDataException>(() => Read(Other, "{2}" + Text + suffix, LocalRules(Rule)));
        var card = Read(Urza, "{5}" + Text + suffix, GoldfishCardRules.Default);
        Assert.DoesNotContain(card.Effects, effect => effect.ActivationCost is not null);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void CastNext_FreePlayWithSpareMana_UsesZeroXOrSingleTarget(bool stack, bool overload)
    {
        const string bounce = "Return target nonland permanent you don't control to its owner's hand."
            + "\nOverload {6}{U} (You may cast this spell for its overload cost. If you do, change \"target\" in its text to \"each.\")";
        var spell = overload
            ? Assert.Single(Profile(Card("Cyclonic Rift", "Instant", bounce, "{1}{U}", 2)).Library, card => card.Name == "Cyclonic Rift")
            : new GoldfishCard
            {
                Name = "Walking Ballista",
                IsCreature = true,
                IsPermanent = true,
                Types = CardType.Artifact | CardType.Creature,
                CounterDamage = TableTestDecks.CounterDamage(true),
                CastingCost = new Cost { HasX = true },
                OracleText = "This creature enters with X +1/+1 counters on it.\n{4}: Put a +1/+1 counter on this creature.\nRemove a +1/+1 counter from this creature: It deals 1 damage to any target.",
            };
        var source = Read(Urza, "{5}" + Text, GoldfishCardRules.Default);
        var deck = Deck([Blank], [source, Blank, Blank, Blank, Blank, Blank, Blank, spell]);
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool checkedCast = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Deploy(player);
            player.Mana.Float(new Mana(ManaColor.Blue, 5));
            player.Policy.Activate();
            Assert.Equal(8, Assert.Single(player.PlayableExile));
            player.Mana.Float(new Mana(ManaColor.Blue, 8));
            var first = TableTestDecks.AddCreature(game.Seats[1], Expensive);
            var second = TableTestDecks.AddCreature(game.Seats[1], Expensive);

            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext(exileOnly: true));
            Assert.Equal(8, player.Mana.Available);
            Assert.Empty(player.PlayableExile);
            if (overload)
            {
                Assert.NotEqual(first.Removed, second.Removed);
                Assert.Equal(0, seat.SweepersCast);
            }
            else
            {
                Assert.DoesNotContain(player.Board, permanent => permanent.Id == 8);
                Assert.Contains(8, player.Graveyard);
            }
            checkedCast = true;
        });
        Assert.True(checkedCast);
    }

    [Fact]
    public void PlayOwnTurn_FreePermanent_CanTriggerAtStartOfCombat()
    {
        var source = Read(Urza, "{5}" + Text, GoldfishCardRules.Default);
        var ally = Expensive with { Effects = [new Effect(EffectKind.LifeGain, Trigger.CombatStart, 3)] };
        var player = Open(source, Land, Land, Land, Land, Land, Blank, Blank, ally);
        Deploy(player);
        for (int id = 2; id <= 6; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.EnterLand(id);
        }
        player.StartOwnTurn();
        double life = player.Driver.Life;
        player.PlayOwnTurn();
        Assert.Contains(player.Board, piece => piece.Id == 9);
        Assert.Equal(life + 3, player.Driver.Life);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_ExileBlockedByOpponent_KeepsPermissionUntilLegal(bool stack)
    {
        var source = Read(Urza, "{5}" + Text, GoldfishCardRules.Default);
        var restriction = Read("Drannith Magistrate", "Your opponents can't cast spells from anywhere other than their hands.",
            GoldfishCardRules.Default);
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [source, Blank, Blank, Blank, Blank, Blank, Blank, Expensive]);
        decks[1] = Deck([Blank], [restriction]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var rival = game.Seats[1].Player;
            Deploy(rival);
            var player = seat.Player;
            Deploy(player);
            player.Mana.Float(new Mana(ManaColor.Blue, 5));
            player.Policy.Activate();
            Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext(exileOnly: true));
            Assert.Equal(8, Assert.Single(player.PlayableExile));
            rival.Remove(Assert.Single(rival.Board));
            Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext(exileOnly: true));
            Assert.Empty(player.PlayableExile);
        });
        Assert.True(ran);
    }

    private static GoldfishCard Read(string name, string text, GoldfishCardRules rules)
    {
        var source = Card(name, "Legendary Creature — Human Artificer", text, "{2}{U}{U}", 4);
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static GoldfishPlayer Open(params GoldfishCard[] opening)
    {
        var script = new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true };
        var player = new GoldfishGame(Deck([Blank], opening), null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        return player;
    }

    private static void Deploy(GoldfishPlayer player)
    {
        Assert.True(player.Hand.Remove(1));
        player.Resolve(1);
    }
}
