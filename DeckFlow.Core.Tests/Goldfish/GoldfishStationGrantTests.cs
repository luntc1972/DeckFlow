using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using ScryfallFaceData = DeckFlow.Core.Manabase.ScryfallFaceData;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishStationGrantTests
{
    private const string Elevator = "The Eternity Elevator";
    private const string Raider = "K'Vort-Class Raider";
    private const string Broodship = "Exploration Broodship";
    private const string ManaLine = "{T}: Add X mana of any one color, where X is the number of charge counters on The Eternity Elevator.";
    private const string ManaText = "{T}: Add {C}{C}{C}.\nStation\n20+ | " + ManaLine;
    private const string Protection = "During your turn, this Spacecraft and creatures you control have hexproof.";
    private const string RaiderText = Protection + "\nStation\n4+ | Flying, menace, haste";
    private const string Permission = "Once during each of your turns, you may cast a permanent spell from your graveyard by sacrificing a land in addition to paying its other costs.";
    private const string BroodshipText = "Station\n3+ | You may play an additional land on each of your turns.\n8+ | Flying\n" + Permission;
    private const string Other = "Survey Cruiser";
    private const string OtherJson = """
        {"card":"Survey Cruiser","note":"Give hexproof on your turn.","abilities":[
          {"line":"During your turn, this Spacecraft and creatures you control have hexproof.",
           "requires":"spacecraft","when":"yourTurn","kind":"hexproofDuringYourTurn","appliesTo":"sourceAndCreatures"}]}
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mana_LiveTier_OffersOneColorOrThePrintedColorlessMode(bool stack)
    {
        var ship = Read(Elevator, ManaText);
        Run(ship, stack, (player, _) =>
        {
            var source = Assert.Single(player.Board);
            source.Charge = 19;
            var blue = Pips(ManaColor.Blue);
            var colorless = Pips(ManaColor.Colorless, ManaColor.Colorless, ManaColor.Colorless);
            Assert.True(player.Mana.Pay(colorless, spend: false));
            Assert.False(player.Mana.Pay(blue, spend: false));
            Assert.False(player.Mana.Pay(new Cost { Generic = 4 }, spend: false));

            source.Charge++;
            Assert.True(player.Mana.Pay(colorless, spend: false));
            Assert.False(player.Mana.Pay(Pips(ManaColor.Blue, ManaColor.Red), spend: false));
            Assert.False(player.Mana.Pay(Pips(ManaColor.Blue, ManaColor.Colorless), spend: false));
            Assert.True(player.Mana.Pay(new Cost { Generic = 20 }, spend: false));
            Assert.False(player.Mana.Pay(new Cost { Generic = 21 }, spend: false));
            source.Charge--;
            Assert.False(player.Mana.Pay(blue, spend: false));
            source.Charge++;
            Assert.True(player.Mana.Pay(blue));
            Assert.True(source.Tapped);
            Assert.Equal(20, source.Charge);
            Assert.False(player.Mana.Pay(Pips(ManaColor.Red), spend: false));
            Assert.True(player.Mana.Pay(new Cost { Generic = 18, Symbols = [new Symbol(ManaColor.Blue)] }));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mana_TwoCopies_ChooseDifferentColorsIndependently(bool stack)
    {
        var ship = Read(Elevator, ManaText);
        Run(ship, stack, (player, _) =>
        {
            player.Board[0].Charge = 20;
            Assert.True(player.Hand.Remove(6));
            player.Resolve(6, charge: 20);
            Assert.True(player.Mana.Pay(Pips(ManaColor.Red, ManaColor.Blue)));
            Assert.All(player.Board, source => Assert.True(source.Tapped));
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Hexproof_OwnTurn_ProtectsUnstationedSourceAndCreaturesOnly(bool stack, bool local)
    {
        var rules = local ? LocalRules(OtherJson) : GoldfishCardRules.Default;
        var ship = Read(local ? Other : Raider, RaiderText, rules);
        Run(ship, stack, (player, _) =>
        {
            var source = Assert.Single(player.Board);
            Assert.True(player.Hand.Remove(3));
            player.Resolve(3);
            var creature = player.Board[1];
            Assert.True(player.Hand.Remove(2));
            player.EnterLand(2);
            Assert.True(TableProtection.IsActive(player, source));
            Assert.True(TableProtection.IsActive(player, creature));
            Assert.False(TableProtection.IsActive(player, player.Board[2]));
            Assert.False(TableProtection.IsIndestructible(player, creature));
            player.Remove(source);
            Assert.False(TableProtection.IsActive(player, creature));
        }, rules);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Graveyard_LiveTierAndCastLock_PaysOnceBeforeAnyResponse(bool stack)
    {
        var ship = Read(Broodship, BroodshipText);
        Assert.Equal(3, Assert.Single(ship.Effects, e => e.Kind == EffectKind.AdditionalLand).MinimumCharge);
        bool responded = false;
        Run(ship, stack, (player, opponent) =>
        {
            var source = Assert.Single(player.Board);
            foreach (int id in new[] { 2, 4 })
            {
                Assert.True(player.Hand.Remove(id));
                player.EnterLand(id);
            }
            foreach (int id in new[] { 3, 5 })
            {
                Assert.True(player.Hand.Remove(id));
                player.RecordGraveyardCard(id);
            }

            source.Charge = 8;
            opponent.Resolve(0);
            player.Policy.Activate();
            Assert.Equal(0, player.SpellsCastThisTurn);
            Assert.All(player.Board, p => Assert.False(p.Tapped));
            opponent.Remove(Assert.Single(opponent.Board));
            source.Charge--;
            player.Policy.Activate();
            Assert.Equal(0, player.SpellsCastThisTurn);
            Assert.Equal(2, player.Graveyard.Count);
            source.Charge++;
            player.Policy.Activate();
            player.Policy.Activate();
            Assert.Equal(1, player.SpellsCastThisTurn);
            Assert.Single(player.Board, p => p.Land);
            Assert.Single(player.Board, p => p.Id is 3 or 5);
            Assert.Single(player.Graveyard, id => id is 3 or 5);
            Assert.Single(player.Graveyard, id => id is 2 or 4);
        }, priority: player =>
        {
            if (responded || player.SpellsCastThisTurn == 0)
            {
                return;
            }
            responded = true;
            Assert.Single(player.Board, p => p.Land);
            Assert.DoesNotContain(player.Board, p => p.Id is 3 or 5);
            Assert.Single(player.Graveyard, id => id is 2 or 4);
            Assert.Single(player.Graveyard, id => id is 3 or 5);
        });
        Assert.Equal(stack, responded);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Pay_ChargedSourceAndTreasure_SpendsRepeatableManaFirst(bool stack, bool colored)
    {
        Run(Read(Elevator, ManaText), stack, (player, _) =>
        {
            var source = Assert.Single(player.Board);
            source.Charge = 20;
            player.MakeTokens(GoldfishTokenType.Treasure, 1);
            Assert.True(player.Mana.Pay(colored ? Pips(ManaColor.Blue) : new Cost { Generic = 1 }));
            Assert.Equal(1, player.Mana.Treasure);
            Assert.True(source.Tapped);
            Assert.True(player.Mana.Pay(new Cost { Generic = 19 }));
            Assert.Equal(1, player.Mana.Treasure);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PlanRituals_UnspentVariableSource_CanChangeColorForFollowUp(bool stack, bool landFirst)
    {
        var ritual = Card("Dark Ritual", "Instant", "Add {B}{B}{B}.", "{B}", 1) with { ProducedMana = ["B"] };
        var dark = Profile(ritual).Library.First(c => c.Name == ritual.Name);
        Run(Read(Elevator, ManaText), stack, (player, _) =>
        {
            var source = Assert.Single(player.Board);
            source.Charge = 20;
            var swamp = Land with { LandMana = new Mana(ManaColor.Black, 1) };
            player.Board.Insert(landFirst ? 0 : 1, new GoldfishPlayer.Permanent(swamp, 2, 0, true, false, 0));
            Assert.True(player.Hand.Remove(2));
            var followUp = Pips(ManaColor.Blue, ManaColor.Black, ManaColor.Black, ManaColor.Black);
            var plan = player.Mana.PlanRituals(followUp);
            Assert.Equal([7], plan);
            Assert.All(player.Board, piece => Assert.False(piece.Tapped));
            Assert.True(player.Mana.CastRituals(plan!));
            Assert.False(source.Tapped);
            Assert.True(player.Mana.Pay(followUp));
            Assert.True(source.Tapped);
        }, extra: dark);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mana_ArtifactThreshold_StillGatesTheSecondColor(bool stack)
    {
        var rock = Card("Mox Opal", "Legendary Artifact",
            "Metalcraft — {T}: Add one mana of any color. Activate only if you control three or more artifacts.", "{0}", 0) with
        {
            ProducedMana = ["W", "U", "B", "R", "G"],
        };
        var opal = Profile(rock).Library.First(c => c.Name == "Mox Opal");
        var ship = Read(Elevator, ManaText);
        Run(ship, stack, (player, _) =>
        {
            player.Board[0].Charge = 20;
            Assert.True(player.Hand.Remove(7));
            player.Resolve(7);
            var colors = Pips(ManaColor.Red, ManaColor.Blue);
            Assert.False(player.Mana.Pay(colors, spend: false));
            Assert.True(player.Hand.Remove(6));
            player.Resolve(6);
            Assert.True(player.Mana.Pay(colors));
            Assert.True(player.Board[1].Tapped);
        }, extra: opal);
    }

    [Fact]
    public void Read_ModalCard_LeavesOrdinaryLandFaceIntact()
    {
        var modal = Card("Cargo Ship // Pier", "Artifact — Spacecraft // Land", "", "{2}", 2) with
        {
            Layout = "modal_dfc",
            ProducedMana = ["G"],
            CardFaces =
            [
                new ScryfallFaceData { Name = "Cargo Ship", TypeLine = "Artifact — Spacecraft", ManaCost = "{2}", OracleText = "Station" },
                new ScryfallFaceData { Name = "Pier", TypeLine = "Land", OracleText = "{T}: Add {G}." },
            ],
        };
        var card = Profile(modal).Library[0];
        Assert.True(card.HasLandFace);
        Assert.Equal(0, card.PermanentMana.Amount);
        Assert.Equal(new Mana(ManaColor.Green, 1), card.LandMana);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hexproof_DisabledRule_DoesNotProtectSourceByName(bool stack)
    {
        var rules = LocalRules("""{"card":"K'Vort-Class Raider","enabled":false}""");
        Run(Read(Raider, RaiderText, rules), stack, (player, _) =>
            Assert.False(TableProtection.IsActive(player, Assert.Single(player.Board))), rules);
    }

    [Fact]
    public void Read_ChangedTierOrLine_RejectsStaleGrants()
    {
        var ship = Read(Broodship, BroodshipText.Replace("8+", "7+"));
        Assert.DoesNotContain(ship.Effects, e => e.Kind == EffectKind.CastFromGraveyard);
        Assert.Contains(ship.Effects, e => e.Kind == EffectKind.AdditionalLand);
        Assert.DoesNotContain(Read(Raider, RaiderText.Replace(Protection, Protection + " Draw a card.")).Effects,
            e => e.Kind == EffectKind.HexproofDuringYourTurn);
        var stale = Read(Elevator, ManaText.Replace("Add X mana", "Add two mana"));
        Assert.DoesNotContain(stale.Effects, e => e.Kind == EffectKind.ManaEqualToCharge);
        Assert.Equal(new Mana(ManaColor.Colorless, 3), stale.PermanentMana);
    }

    [Fact]
    public void Profile_ExactStationAbility_CoversThresholdAndEntireInstruction()
    {
        var disabled = LocalRules("""{"card":"The Eternity Elevator","enabled":false}""");
        Assert.False(Read(Elevator, ManaText).Lines.Last().NeedsReading);
        Assert.True(Read(Elevator, ManaText, disabled).Lines.Last().NeedsReading);
        Assert.True(Read(Elevator, ManaText.Replace("20+", "19+")).Lines.Last().NeedsReading);
    }

    [Theory]
    [InlineData(Elevator, ManaText)]
    [InlineData(Broodship, BroodshipText)]
    [InlineData(Raider, RaiderText)]
    public void Read_DisabledRule_KeepsOnlyUnrelatedAbilities(string name, string text)
    {
        var rules = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        var ship = Read(name, text, rules);
        Assert.DoesNotContain(ship.Effects, e => e.Kind is EffectKind.ManaEqualToCharge
            or EffectKind.HexproofDuringYourTurn or EffectKind.CastFromGraveyard);
        if (name == Elevator)
        {
            Assert.Equal(new Mana(ManaColor.Colorless, 3), ship.PermanentMana);
        }
        if (name == Broodship)
        {
            Assert.Contains(ship.Effects, e => e.Kind == EffectKind.AdditionalLand);
        }
    }

    [Theory]
    [InlineData("sourceAndCreatures", "creatures")]
    [InlineData("yourTurn", "always")]
    [InlineData("spacecraft", "artifact")]
    [InlineData("hexproof.", "shroud.")]
    public void Read_MalformedGrant_RejectsRule(string before, string after) =>
        Assert.Throws<InvalidDataException>(() => LocalRules(OtherJson.Replace(before, after)));

    private static Cost Pips(params ManaColor[] colors) => new() { Symbols = colors.Select(c => new Symbol(c)).ToArray() };

    private static GoldfishCard Read(string name, string text, GoldfishCardRules? rules = null)
    {
        var source = Card(name, "Artifact — Spacecraft", text, "{2}", 2);
        source = name == Elevator ? source with { ProducedMana = ["C", "W", "U", "B", "R", "G"] }
            : source with { Power = "4", Toughness = "4" };
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static void Run(GoldfishCard ship, bool stack, Action<GoldfishPlayer, GoldfishPlayer> test,
        GoldfishCardRules? rules = null, Action<GoldfishPlayer>? priority = null, GoldfishCard? extra = null)
    {
        var creature = TableTestDecks.Creature("Bear", 2) with { CastingCost = new Cost { Generic = 1 }, ManaValue = 1 };
        var deck = Deck([Blank], [ship, Land, creature, Land, creature, ship, extra ?? Blank]) with
        {
            CardRules = rules ?? GoldfishCardRules.Default,
        };
        var guard = Profile(Card("Drannith Magistrate", "Creature — Human",
            "Your opponents can't cast spells from anywhere other than their hands.", "{1}{W}", 2) with
        {
            Power = "1",
            Toughness = "3",
        }).Library.First(c => c.Name == "Drannith Magistrate");
        GoldfishPlayer? current = null;
        bool ran = false;
        var pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (current is not null)
                {
                    priority?.Invoke(current);
                }
            },
        } : null;
        var game = new TableGame([deck, Deck([guard], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Assert.True(player.Hand.Remove(1));
            player.Resolve(1);
            current = player;
            test(player, game.Seats[1].Player);
            current = null;
            ran = true;
        });
        Assert.True(ran);
    }
}
