using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishLandAnimationTests
{
    private const string Nexus = "Inkmoth Nexus";
    private const string Vault = "Mutavault";
    private const string NexusLine = "{1}: This land becomes a 1/1 Phyrexian Blinkmoth artifact creature with flying and infect until end of turn. It's still a land.";
    private const string VaultLine = "{1}: This land becomes a 2/2 creature with all creature types until end of turn. It's still a land.";
    private static GoldfishScript Script => new() { KeepDeckOrder = true, KeepOpeningHand = true, CombatRoll = () => 1 };

    [Theory]
    [InlineData(Nexus, NexusLine)]
    [InlineData(Vault, VaultLine)]
    public void Profile_PrintChangedOrDisabled_NoAnimationOrCombatKeywords(string name, string line)
    {
        var disabled = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        Check(disabled, line);
        Check(GoldfishCardRules.Default, line.Replace("{1}", "{2}"));

        void Check(GoldfishCardRules rules, string text)
        {
            var card = Read(name, text, rules);
            Assert.Equal(GoldfishLineStatus.Unread, Assert.Single(card.Lines).Status);
            var player = Open(rules, card);
            var land = Place(player);
            player.Mana.Float(new Mana(ManaColor.Colorless, 1));

            player.Policy.Activate();

            Assert.False(land.Creature);
            Assert.False(land.Artifact);
            Assert.False(land.Card.HasFlying);
            Assert.DoesNotContain(land.Card.Effects, effect => effect.Kind == EffectKind.Infect);
            Assert.Equal(2, player.Mana.Available);
        }
    }

    [Theory]
    [InlineData(Nexus, NexusLine, 1, true)]
    [InlineData(Vault, VaultLine, 2, false)]
    public void Activate_LandBecomesAttackerOnce_RetainsManaAndExpiresAtCleanup(string name, string line, int size, bool infect)
    {
        var rules = GoldfishCardRules.Default;
        var card = Read(name, line, rules);
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(card.Lines).Status);
        var player = Open(rules, card);
        var land = Place(player);
        var printed = land.Card;
        player.Policy.Activate();
        Assert.False(land.Creature);
        player.Mana.Float(new Mana(ManaColor.Colorless, 2));

        player.Policy.Activate();
        player.Policy.Activate();

        Assert.True(land.Land && land.Creature && land.Card.IsLand && land.Card.IsCreature);
        Assert.False(land.Tapped);
        Assert.Equal(2, player.Mana.Available);
        Assert.Equal(size, GoldfishEffects.Power(player, land));
        Assert.Equal(size, GoldfishEffects.Toughness(player, land));
        Assert.Equal(infect, land.Artifact);
        Assert.Equal(infect ? 1 : 0, player.ArtifactCount);
        Assert.Equal(infect, GoldfishEffects.HasFlying(player, land));
        Assert.Equal(infect, land.Card.IsEvasive);
        Assert.True(GoldfishWinota.IsCreatureType(land.Card, "Blinkmoth"));
        Assert.True(GoldfishWinota.IsCreatureType(land.Card, "Phyrexian"));
        Assert.Equal(!infect, GoldfishWinota.IsHuman(land.Card));

        player.Driver.Attack([land]);
        Assert.Equal(infect, player.Driver.HasPoisonedOpponent);
        player.EndTurnState();

        Assert.Same(printed, land.Card);
        Assert.False(land.Creature);
        Assert.False(land.Artifact);
        Assert.False(land.Card.HasFlying);
        Assert.Equal(0, player.ArtifactCount);
        Assert.Equal(0, land.Power);
    }

    [Fact]
    public void Activate_NewLand_SkipsCombatSpendButCanLegallyPayWithItsOwnMana()
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Vault });
        var land = Place(player, turn: player.Driver.Turn);
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        player.Policy.Activate();
        Assert.False(land.Creature);
        Assert.Equal(2, player.Mana.Available);
        player.Mana.ClearFloating();

        var ability = Assert.IsType<GoldfishLandActivation>(land.Card.LandActivation);
        var choice = new GoldfishPlayer.LandActivationChoice(land, ability, null, null);
        Assert.True(player.PayLandActivation(choice, spend: false));
        Assert.False(land.Tapped);
        Assert.True(player.PayLandActivation(choice, spend: true));
        Assert.True(land.Tapped);
        Assert.True(player.ResolveLandActivation(choice));
        Assert.True(land.Creature);
        Assert.False(player.Ready(land));
        Assert.Equal(0, player.Mana.Available);
    }

    [Fact]
    public void EndTurnState_TemporaryHasteOnAnimatedLand_RestoresOriginalLand()
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Nexus }, Spell("Finale of Devastation", 2), Creature("Scout", 2));
        var land = Place(player, turn: player.Driver.Turn);
        var original = land.Card;
        var choice = new GoldfishPlayer.LandActivationChoice(land, land.Card.LandActivation!, null, null);
        Assert.True(player.PayLandActivation(choice, spend: true));
        Assert.True(player.ResolveLandActivation(choice));
        Assert.False(player.Ready(land));

        Assert.True(player.Hand.Remove(3));
        player.Resolve(3);
        var scout = Assert.Single(player.Board, p => p.Id == 3);
        Assert.False(player.Ready(scout));
        Assert.True(player.Hand.Remove(2));
        player.Mana.Float(new Mana(ManaColor.Colorless, 10));
        player.Resolve(2);
        Assert.True(player.Ready(land));
        Assert.True(player.Ready(scout));

        player.EndTurnState();
        Assert.False(player.Ready(scout));
        Assert.False(land.TemporaryHaste);
        Assert.Same(original, land.Card);
        Assert.False(land.Artifact);
        Assert.False(land.Creature);
    }

    [Fact]
    public void Activate_LocalCopy_UsesDifferentCostStatsAndTraitsOnAnAlreadyTappedLand()
    {
        const string name = "Shifting Shore";
        const string line = "{2}: This land becomes a 2/4 Bird creature with flying until end of turn. It's still a land.";
        var rules = LocalRules($$"""
            {"card":"{{name}}","note":"Animates for combat.","landActivation":{
              "line":"{{line}}","cost":"{2}","tap":false,"action":"animate","duration":"untilEndOfTurn",
              "power":2,"toughness":4,"subtypes":["Bird"],"flying":true} }
            """);
        var player = Open(rules, Read(name, line, rules));
        var land = Place(player);
        land.Tapped = true;
        var baseFace = land.Card with
        {
            Power = 3,
            Toughness = 5,
            Effects = [new Effect(EffectKind.Lifelink, Trigger.Continuous, 1)],
        };
        land.SetFace(baseFace);
        var choice = new GoldfishPlayer.LandActivationChoice(land, land.Card.LandActivation!, null, null);
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        Assert.False(player.PayLandActivation(choice, spend: true));
        Assert.Equal(1, player.Mana.Available);
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        Assert.True(player.PayLandActivation(choice, spend: true));
        Assert.Equal(0, player.Mana.Available);
        Assert.True(player.ResolveLandActivation(choice));

        Assert.Equal(2, GoldfishEffects.Power(player, land));
        Assert.Equal(4, GoldfishEffects.Toughness(player, land));
        Assert.True(land.Card.HasFlying);
        Assert.True(GoldfishWinota.IsCreatureType(land.Card, "Bird"));
        Assert.False(GoldfishWinota.IsHuman(land.Card));
        Assert.False(land.Artifact);
        Assert.Equal(EffectKind.Lifelink, Assert.Single(land.Card.Effects).Kind);
        GoldfishEffects.AddPowerCounters(player, land, 1);
        Assert.Equal(3, GoldfishEffects.Power(player, land));
        Assert.Equal(5, GoldfishEffects.Toughness(player, land));
        player.EndTurnState();
        Assert.Same(baseFace, land.Card);
        Assert.Equal(1, land.PowerCounters);
        Assert.Equal(4, land.Power);
    }

    [Theory]
    [InlineData(Vault, true)]
    [InlineData(Nexus, false)]
    public void Activate_CreatureTypes_ApplyToTeamPumpsAndCrewCosts(string name, bool pilot)
    {
        var source = Creature("Crew leader", 1) with
        {
            Effects =
            [
                new Effect(EffectKind.TeamPump, Trigger.Continuous, 1) { CreatureType = "Pilot" },
                new Effect(EffectKind.ChargedSpacecraftSearch, Trigger.Activation, 1)
                    { ActivationSubtype = "Pilot", ActivationCreatures = 1 },
            ],
        };
        var ship = GoldfishStationTests.Ship();
        var player = Open(GoldfishCardRules.Default, Land with { Name = name }, source, Blank, Blank, Blank, Blank, Blank, ship);
        var land = Place(player);
        Assert.True(player.Hand.Remove(2));
        player.Resolve(2);
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        player.ActivateLandModels();

        Assert.Equal(pilot ? 3 : 1, GoldfishEffects.Power(player, land));
        player.Policy.ActivateCreatureTaps();

        Assert.Equal(pilot, land.Tapped);
        Assert.Equal(pilot, player.Board.Exists(piece => piece.Card == ship && piece.Charge == 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_Stack_LandIsAnimatedOnlyOnResolutionAndOnlyIfStillPresent(bool blink)
    {
        GoldfishPlayer? pending = null;
        Permanent? source = null;
        bool responded = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (pending is null || responded)
                {
                    return;
                }
                responded = true;
                Assert.NotNull(source);
                Assert.False(source.Creature);
                Assert.False(source.Tapped);
                Assert.Equal(1, pending.Mana.Available);
                if (blink)
                {
                    pending.ReturnToHand(source);
                    Assert.True(pending.Hand.Remove(1));
                    pending.EnterLand(1);
                }
            },
        };
        var decks = Create();
        decks[0] = Deck([Blank], [Land with { Name = Nexus }]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            source = Place(player);
            player.Mana.Float(new Mana(ManaColor.Colorless, 1));
            pending = player;
            player.Policy.Activate();
            pending = null;
            var current = Assert.Single(player.Board);
            Assert.Equal(!blink, current.Creature);
            Assert.Equal(!blink, current.Artifact);
            Assert.Equal(!blink, source.Creature);
            current.Tapped = true;
        });
        Assert.True(responded);
        Assert.NotNull(source);
        Assert.False(source.Creature);
        Assert.False(source.Artifact);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EndTurnState_EquippedAnimatedLand_DetachesEvenWhenPhasedOut(bool slip)
    {
        var decks = Create();
        decks[0] = Deck([Blank], [Land with { Name = Nexus }, Blank with { Name = "Gear", Types = CardType.Artifact }]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script);
        var seat = game.Seats[0];
        var player = seat.Player;
        player.Open();
        var land = Place(player);
        var printed = land.Card;
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        player.ActivateLandModels();
        Assert.True(land.Creature);
        Assert.True(player.Hand.Remove(2));
        var equipment = new Permanent(player.Card(2), 2, 0, false, false, 0);
        player.Board.Add(equipment);
        equipment.AttachTo(land);
        if (slip)
        {
            game.SlipCreature(seat, land);
            Assert.Empty(player.Board);
        }
        Assert.Same(land, equipment.EquippedCreature);

        player.EndTurnState();
        TableGame.ReturnPhasedCreatures(seat);

        Assert.Contains(land, player.Board);
        Assert.Contains(equipment, player.Board);
        Assert.Same(printed, land.Card);
        Assert.False(land.Creature);
        Assert.Empty(land.AttachedEquipment);
        Assert.Null(equipment.EquippedCreature);
    }

    [Theory]
    [InlineData("true", "2", "untilEndOfTurn", "")]
    [InlineData("false", "0", "untilEndOfTurn", "")]
    [InlineData("false", "2", "forever", "")]
    [InlineData("false", "2", "untilEndOfTurn", ",\"subtypes\":[\"Pilot\"]")]
    [InlineData("false", "2", "untilEndOfTurn", ",\"tapCreature\":true")]
    public void Load_InvalidAnimation_RejectsRule(string tap, string toughness, string duration, string extra)
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Shore","note":"Invalid animation.","landActivation":{
              "line":"{{VaultLine}}","cost":"{1}","tap":{{tap}},"action":"animate","duration":"{{duration}}",
              "power":2,"toughness":{{toughness}},"allCreatureTypes":true{{extra}}} }
            """));
        Assert.Contains("landActivation", error.Message);
    }

    private static GoldfishCard Read(string name, string text, GoldfishCardRules rules)
    {
        var source = Card(name, "Land", text) with { ProducedMana = ["C"] };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static GoldfishPlayer Open(GoldfishCardRules rules, params GoldfishCard[] cards)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), Script).Player!;
        player.Open();
        player.StartOwnTurn();
        return player;
    }

    private static Permanent Place(GoldfishPlayer player, int turn = -1)
    {
        Assert.True(player.Hand.Remove(1));
        var land = new Permanent(player.Card(1), 1, turn, true, false, 0);
        player.Board.Add(land);
        return land;
    }
}
