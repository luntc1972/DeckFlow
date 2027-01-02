using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks an optional return as a new planeswalker and the supported loyalty choices.</summary>
public sealed class GoldfishRalCoinTests
{
    private const string Front = "Ral, Monsoon Mage";
    private const string Back = "Ral, Leyline Prodigy";
    private const string FullName = Front + " // " + Back;
    private const string AliasName = "Ari, Traveler // Ari, Returned";
    private const string Discount = "Instant and sorcery spells you cast cost {1} less to cast.";
    private const string Flip = "Whenever you cast an instant or sorcery spell during your turn, flip a coin. If you lose the flip, Ral deals 1 damage to you. If you win the flip, you may exile Ral. If you do, return him to the battlefield transformed under his owner's control.";
    private const string Extra = "Ral enters with an additional loyalty counter on him for each instant and sorcery spell you've cast this turn.";
    private const string Plus = "+1: Until your next turn, instant and sorcery spells you cast cost {1} less to cast.";
    private const string Minus = "−2: Ral deals 2 damage divided as you choose among one or two targets. Draw a card if you control a blue permanent other than Ral.";
    private const string Ultimate = "−8: Exile the top eight cards of your library. You may cast instant and sorcery spells from among them this turn without paying their mana costs.";

    internal static GoldfishCard Printed() => Read(GoldfishCardRules.Default);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Cast_TransformOnWin_UsesCurrentTurnAndLoyaltyDiscount(bool stack, bool alias)
    {
        var card = alias ? Read(Rules(), alias: true) : Printed();
        Assert.Equal(GoldfishCardStatus.Partial, card.ReadingStatus);
        GoldfishPlayer? owner = null;
        int initial = alias ? 4 : 3;
        int reduction = alias ? 2 : 1;
        bool priority = false;
        bool expired = false;
        Play(card, stack, true, (game, seat) =>
        {
            var p = seat.Player;
            if (game.Turn == 1)
            {
                var old = Assert.Single(p.Board);
                Assert.Equal(2, p.CostToPay(1, out _).Generic);
                Assert.True(p.Cast(1, free: true));
                Assert.True(old.Removed);
                var walker = Assert.Single(p.Board);
                Assert.NotSame(old, walker);
                Assert.Equal(initial, walker.LoyaltyCounters);
                Assert.Equal(3, p.CostToPay(2, out _).Generic);
                owner = p;
                p.Policy.Activate();
                owner = null;
                p.Policy.Activate();
                Assert.Equal(initial + 1, walker.LoyaltyCounters);
                Assert.Equal(3 - reduction, p.CostToPay(2, out _).Generic);
                p.Remove(walker);
                Assert.Equal(3 - reduction, p.CostToPay(2, out _).Generic);
            }
            if (game.Turn == 5)
            {
                Assert.Equal(3, p.CostToPay(2, out _).Generic);
                expired = true;
            }
        }, pilot =>
        {
            if (owner is null || pilot.Depth != 1 || priority)
            {
                return;
            }
            priority = true;
            Assert.Equal(initial + 1, owner.Board[0].LoyaltyCounters);
            Assert.Equal(3, owner.CostToPay(2, out _).Generic);
        });
        Assert.Equal(stack, priority);
        Assert.True(expired);
    }

    [Theory]
    [InlineData(false, "none")]
    [InlineData(true, "none")]
    [InlineData(true, "protect")]
    [InlineData(true, "removeColor")]
    public void Activate_LocksOneOpponentAndRechecksAnotherPermanentAtResolution(bool stack, string response)
    {
        TableGame.Seat? enemy = null;
        GoldfishPlayer? player = null;
        bool responded = false;
        Play(Printed(), stack, true, (game, seat) =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var p = seat.Player;
            Assert.True(p.Cast(1, free: true));
            var walker = Assert.Single(p.Board);
            Assert.True(p.Hand.Remove(3));
            p.Resolve(3);
            int before = p.Hand.Count;
            enemy = game.OpponentWithHighestThreat(seat, requireTargetable: true);
            Assert.NotNull(enemy);
            player = p;
            p.Policy.Activate();
            player = null;
            Assert.Equal(1, walker.LoyaltyCounters);
            Assert.Equal(before + (response == "none" ? 1 : 0), p.Hand.Count);
            Assert.Equal(response == "protect" ? 40 : 38, enemy.Life);
            Assert.All(game.Seats.Where(s => s != enemy), s => Assert.Equal(40, s.Life));
        }, pilot =>
        {
            if (player is null || pilot.Depth != 1 || responded)
            {
                return;
            }
            responded = true;
            Assert.Equal(1, player.Board[0].LoyaltyCounters);
            Assert.Equal(40, enemy!.Life);
            if (response == "protect")
            {
                enemy.Game.ProtectUntilUntap(enemy);
            }
            else if (response == "removeColor")
            {
                player.Remove(player.Board[1]);
            }
        });
        Assert.Equal(stack, responded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_DisabledOrStaleFace_KeepsOrdinaryFrontDiscountWithoutFlip(bool stale)
    {
        var rules = stale ? GoldfishCardRules.Default : LocalRules($$"""{"card":"{{FullName}}","enabled":false}""");
        var card = Read(rules, stale: stale);
        Play(card, true, true, (game, seat) =>
        {
            if (game.Turn == 1)
            {
                var p = seat.Player;
                Assert.Equal(2, p.CostToPay(1, out _).Generic);
                Assert.True(p.Cast(1, free: true));
                Assert.True(Assert.Single(p.Board).Creature);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_RenamedLoss_UsesPrintedDamage(bool stack) =>
        Play(Read(Rules(), alias: true), stack, false, (game, seat) =>
        {
            if (game.Turn == 1)
            {
                Assert.True(seat.Player.Cast(1, free: true));
                Assert.Equal(38, seat.Life);
                Assert.True(Assert.Single(seat.Player.Board).Creature);
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_FrontRemovedInResponse_WinCannotReturnItButLossStillDealsDamage(bool win)
    {
        GoldfishPlayer? armed = null;
        bool responded = false;
        Play(Printed(), true, win, (game, seat) =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            armed = seat.Player;
            Assert.True(armed.Cast(1, free: true));
            Assert.True(responded);
            Assert.Empty(armed.Board);
            Assert.Equal(win ? 40 : 39, seat.Life);
            armed = null;
        }, pilot =>
        {
            if (armed is not null && !responded && pilot.Depth >= 2)
            {
                responded = true;
                armed.Remove(Assert.Single(armed.Board));
            }
        });
    }

    [Fact]
    public void Read_LegacyLocalCopyOfBundledRule_StillBinds()
    {
        var rules = LocalRules($$"""
            {"card":"{{FullName}}","note":"Original local syntax.","coinTransform":{
              "line":"{{Flip}}","lossDamage":1,"entry":"{{Extra}}","startingLoyalty":2,"colors":["blue","red"],
              "loyalty":[
                {"line":"{{Minus}}","cost":-2,"action":"damageThenDrawIfColor","count":2,"color":"blue","require":"otherPermanentOfColor","pick":"oneOpponent"},
                {"line":"{{Plus}}","cost":1,"action":"reduceInstantSorceryCost","count":1,"until":"yourNextTurn"}
              ]
            }
            }
            """);
        Assert.Equal(Back, Read(rules).ReturnedPlaneswalker?.Name);
    }

    private const string AlternateFlip = "Whenever you cast a noncreature spell, flip a coin. If you lose the flip, you may exile Ari. If you do, return her to the battlefield transformed under her owner's control. If you win the flip, you gain 2 life.";
    private const string AlternateEntry = "Ari enters with two additional loyalty counters on her for each spell you've cast this turn.";

    private static GoldfishCardRules AlternateRules(int bonus = 2, string turn = "any", string win = "gainLife") => LocalRules($$"""
        {"card":"{{AliasName}}","note":"Choose which flip transforms and count every spell this turn.","coinTransform":{
          "line":"{{AlternateFlip}}","turn":"{{turn}}","when":"castNoncreature",
          "lose":{"kind":"returnTransformed","optional":true},"win":{"kind":"{{win}}","count":2},
          "entry":"{{AlternateEntry}}","entryBonus":{"per":"spell","count":{{bonus}}},
          "startingLoyalty":3,"colors":["red","green"],
          "loyalty":[
            {"line":"{{Minus.Replace("Ral", "Ari").Replace("blue", "green")}}","cost":-2,"action":"damageThenDrawIfColor","count":2,"color":"green","require":"otherPermanentOfColor","pick":"oneOpponent"},
            {"line":"{{Plus.Replace("{1}", "{2}")}}","cost":1,"action":"reduceInstantSorceryCost","count":2,"until":"yourNextTurn"}
          ]
        }
        }
        """);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Cast_AlternateFlipOnLoss_CountsOnlySpellsFromThisTurn(bool stack, bool opponentTurn)
    {
        var card = Read(AlternateRules(), alias: true, flip: AlternateFlip, bonus: AlternateEntry);
        var body = TableAnswerTestDecks.Body("Early creature", 2, 1);
        bool transformed = false;
        Play(card, stack, false, (game, seat) =>
        {
            var player = game.Seats[0].Player;
            if (game.Turn == 1)
            {
                Assert.True(player.Cast(1, free: true));
                Assert.Contains(player.Board, source => source.Card.Name == AliasName);
            }
            if (game.Turn != (opponentTurn ? 2 : 1))
            {
                return;
            }
            Assert.True(player.Cast(2, free: true));
            var walker = Assert.Single(player.Board, source => source.Card.Name == "Ari, Returned");
            Assert.Equal(opponentTurn ? 5 : 7, walker.LoyaltyCounters);
            Assert.Equal(40, game.Seats[0].Life);
            transformed = true;
        }, first: body);
        Assert.True(transformed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_AlternateFlipOnWin_GainsLifeAndKeepsSource(bool stack)
    {
        var card = Read(AlternateRules(), alias: true, flip: AlternateFlip, bonus: AlternateEntry);
        Play(card, stack, true, (game, seat) =>
        {
            if (game.Turn == 1)
            {
                Assert.True(seat.Player.Cast(1, free: true));
                Assert.Equal(42, seat.Life);
                Assert.Equal(AliasName, Assert.Single(seat.Player.Board).Card.Name);
            }
        });
    }

    [Fact]
    public void Read_AlternateRuleRejectsMismatchedTimingBonusAndOutcomes()
    {
        Assert.Throws<InvalidDataException>(() => AlternateRules(bonus: 1));
        Assert.Throws<InvalidDataException>(() => AlternateRules(turn: "own"));
        Assert.Throws<InvalidDataException>(() => AlternateRules(win: "damageSelf"));
        Assert.Throws<InvalidDataException>(() => AlternateRules(win: "returnTransformed"));
        Assert.Throws<InvalidDataException>(() => Read(AlternateRules(), alias: true));
    }

    [Fact]
    public void Read_MismatchedCostDamageOrFace_RejectsLocalRule()
    {
        Assert.Throws<InvalidDataException>(() => Rules(invalid: true));
        Assert.Throws<InvalidDataException>(() => Read(Rules(), alias: true, stale: true));
    }

    private static GoldfishCardRules Rules(bool invalid = false) => LocalRules($$"""
        {"card":"{{AliasName}}","note":"A paid spell can return the mage transformed.","coinTransform":{
          "line":"{{Flip.Replace("Ral", "Ari").Replace("1 damage", "2 damage")}}","lossDamage":{{(invalid ? 1 : 2)}},
          "entry":"{{Extra.Replace("Ral", "Ari")}}","startingLoyalty":3,"colors":["red","green"],
          "loyalty":[
            {"line":"{{Minus.Replace("Ral", "Ari").Replace("blue", "green")}}","cost":-2,"action":"damageThenDrawIfColor","count":2,"color":"green","require":"otherPermanentOfColor","pick":"oneOpponent"},
            {"line":"{{Plus.Replace("{1}", "{2}")}}","cost":1,"action":"reduceInstantSorceryCost","count":2,"until":"yourNextTurn"}
          ]
        }
        }
        """);

    [Theory]
    [InlineData(null, false, true)]
    [InlineData("transform", true, true)]
    [InlineData("modal_dfc", false, false)]
    public void Read_OlderFaceWording_StillRequiresTransformCompatibleLayout(string? layout, bool oldText, bool bound)
    {
        var card = Read(GoldfishCardRules.Default, layout: layout, oldText: oldText);
        Assert.Equal(bound, card.ReturnedPlaneswalker is not null);
    }

    private static GoldfishCard Read(GoldfishCardRules rules, bool alias = false, bool stale = false,
        string? layout = "transform", bool oldText = false, string? flip = null, string? bonus = null)
    {
        string[] names = (alias ? AliasName : FullName).Split(" // ");
        string name = names[0].Split(',')[0];
        string attack = flip ?? Flip.Replace("Ral", name).Replace("1 damage", alias ? "2 damage" : "1 damage");
        string plus = Plus.Replace("{1}", alias ? "{2}" : "{1}");
        string minus = Minus.Replace("Ral", name).Replace("blue", alias ? "green" : "blue");
        string entry = bonus ?? Extra.Replace("Ral", name);
        if (oldText)
        {
            attack = attack.Replace(name, names[0]);
            entry = entry.Replace(name, names[1]).Replace(" enters ", " enters the battlefield ");
        }
        var raw = new ScryfallCardData
        {
            Name = alias ? AliasName : FullName,
            Cmc = 2,
            TypeLine = "Legendary Creature // Legendary Planeswalker",
            Layout = layout,
            CardFaces =
            [
                new ScryfallFaceData
                {
                    Name = names[0], TypeLine = "Legendary Creature — Human Wizard", ManaCost = "{1}{R}",
                    OracleText = Discount + "\n" + attack, Power = "1", Toughness = "3",
                },
                new ScryfallFaceData
                {
                    Name = names[1], TypeLine = "Legendary Planeswalker — " + name,
                    Loyalty = stale ? "9" : alias ? "3" : "2",
                    OracleText = $"{entry}\n{plus}\n{minus}\n{Ultimate}",
                },
            ],
        };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = raw, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static void Play(GoldfishCard card, bool stack, bool win, Action<TableGame, TableGame.Seat> check,
        Action<GoldfishStackPilot>? response = null, GoldfishCard? first = null)
    {
        var spell = Profile(Card("Spell", "Instant", "", "{3}{U}", 4)).Library.First(c => c.Name == "Spell");
        var blue = Blank with { Name = "Blue permanent", IsPermanent = true, PermanentColors = ManaColor.Blue };
        var deck = Deck([card], [first ?? spell, spell, blue]);
        GoldfishStackPilot? pilot = null;
        if (stack)
        {
            pilot = new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => response?.Invoke(pilot!) };
        }
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true, CoinFlip = () => win }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                seat.Player.Resolve(0);
                pilot?.FinishModelAction();
                ran = true;
            }
            check(game, seat);
        });
        Assert.True(ran);
        Assert.Null(pilot?.StopReason);
    }
}
