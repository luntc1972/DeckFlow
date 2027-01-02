using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks utility land targeting, priority, activation restrictions and resolution.</summary>
public sealed class GoldfishLandTargetTests
{
    private const string Passage = "Rogue's Passage";
    private const string Okina = "Okina, Temple to the Grandfathers";
    private const string Minamo = "Minamo, School at Water's Edge";
    private const string Evasion = "{4}, {T}: Target creature can't be blocked this turn.";
    private const string Pump = "{G}, {T}: Target legendary creature gets +1/+1 until end of turn.";
    private const string Untap = "{U}, {T}: Untap target legendary permanent.";
    private static GoldfishCard Hero => Creature("Champion", 3) with { IsLegendary = true, HasHaste = true };

    [Theory]
    [InlineData(Passage, Evasion)]
    [InlineData(Okina, Pump)]
    [InlineData(Minamo, Untap)]
    public void Profile_PrintedActivation_IsOwnedOnlyWhenEnabled(string name, string line)
    {
        var enabled = Read(name, line, GoldfishCardRules.Default);
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(enabled.Lines).Status);
        Assert.Empty(enabled.Effects);
        var disabled = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        var card = Read(name, line, disabled);
        Assert.Equal(GoldfishLineStatus.Unread, Assert.Single(card.Lines).Status);
        var player = Open(disabled, card, Hero);
        player.Board[1].Tapped = name == Minamo;
        player.Mana.Float(new Mana(GoldfishMana.AnyColor, 4));
        player.Policy.Activate();
        Assert.False(player.Board[0].Tapped);
    }

    [Theory]
    [InlineData("Shroud", false)]
    [InlineData("Protection from colorless", false)]
    [InlineData("Protection from everything", false)]
    [InlineData("Protection from green", true)]
    [InlineData("Hexproof", true)]
    [InlineData("", true)]
    public void Activate_Passage_RespectsControllerAndSourceProtection(string text, bool legal)
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Passage }, Hero with { OracleText = text });
        player.Mana.Float(new Mana(ManaColor.Colorless, 4));
        player.Policy.Activate();
        Assert.Equal(legal, player.Board[0].Tapped);
        Assert.Equal(legal, player.Board[1].TemporaryUnblockable);
        Assert.Equal(legal ? 0 : 5, player.Mana.Available);
    }

    [Theory]
    [InlineData(Passage, true)]
    [InlineData(Passage, false)]
    [InlineData(Okina, true)]
    [InlineData(Okina, false)]
    public void Activate_CombatLandWithDefender_PrefersAttackerOrPreservesMana(string name, bool hasAttacker)
    {
        var wall = Hero with { Name = "Wall", HasDefender = true, Power = 8 };
        var land = Land with { Name = name };
        var player = hasAttacker ? Open(GoldfishCardRules.Default, land, wall, Hero) : Open(GoldfishCardRules.Default, land, wall);
        var source = player.Board[0];
        var defender = player.Board[1];
        int cost = name == Passage ? 4 : 1;
        player.Mana.Float(new Mana(ManaColor.Green, cost));
        player.Policy.Activate();

        Assert.Equal(hasAttacker, source.Tapped);
        Assert.False(defender.TemporaryUnblockable);
        Assert.Equal(0, defender.TemporaryPower);
        if (hasAttacker)
        {
            Assert.Equal(name == Passage, player.Board[2].TemporaryUnblockable);
            Assert.Equal(name == Okina ? 1 : 0, player.Board[2].TemporaryPower);
        }
        else
        {
            Assert.Equal(cost + 1, player.Mana.Available);
            var choice = new GoldfishPlayer.LandActivationChoice(source, source.Card.LandActivation!, null, null, defender);
            Assert.True(player.PayLandActivation(choice, spend: true));
            Assert.True(player.ResolveLandActivation(choice));
        }
    }

    [Fact]
    public void Activate_Okina_ReservesAnEligibleLegendInsteadOfTappingItForMana()
    {
        var dork = Hero with { PermanentMana = new Mana(ManaColor.Green, 1) };
        var player = Open(GoldfishCardRules.Default, Land with { Name = Okina }, dork,
            Creature("Giant", 8) with { HasHaste = true }, Hero with { HasHaste = false, Power = 7 });
        player.Policy.Activate();
        Assert.All(player.Board, piece => Assert.False(piece.Tapped));
        player.Mana.Float(new Mana(ManaColor.Green, 1));
        player.Policy.Activate();
        Assert.True(player.Board[0].Tapped);
        Assert.False(player.Board[1].Tapped);
        Assert.Equal(1, player.Board[1].TemporaryPower);
        Assert.Equal(1, player.Board[1].TemporaryToughness);
        Assert.Equal(0, player.Board[2].TemporaryPower);
        Assert.Equal(0, player.Board[3].TemporaryPower);
    }

    [Fact]
    public void Activate_Minamo_UntapsLegendaryArtifactOnceAndSkipsTheSource()
    {
        var source = Land with { Name = Minamo, IsLegendary = true };
        var relic = Blank with { Name = "Relic", IsPermanent = true, Types = CardType.Artifact, IsLegendary = true };
        var player = Open(GoldfishCardRules.Default, source, relic);
        player.Mana.Float(new Mana(ManaColor.Blue, 2));
        player.Policy.Activate();
        Assert.False(player.Board[0].Tapped);
        player.Tap(player.Board[1]);
        player.Policy.Activate();
        Assert.True(player.Board[0].Tapped);
        Assert.False(player.Board[1].Tapped);
        player.Board[0].Tapped = false;
        player.Policy.Activate();
        Assert.False(player.Board[0].Tapped);
        Assert.Equal(2, player.Mana.Available);
    }

    [Fact]
    public void PayLandActivation_MinamoTargetsItself_LegalButPilotDeclines()
    {
        var player = Open(GoldfishCardRules.Default, Land with { Name = Minamo, IsLegendary = true });
        var source = Assert.Single(player.Board);
        player.Mana.Float(new Mana(ManaColor.Blue, 1));
        player.Policy.Activate();
        Assert.Equal(2, player.Mana.Available);

        var choice = new GoldfishPlayer.LandActivationChoice(source, source.Card.LandActivation!, null, null, source);
        Assert.True(player.PayLandActivation(choice, spend: true));
        Assert.True(source.Tapped);
        Assert.True(player.ResolveLandActivation(choice));
        Assert.False(source.Tapped);
        Assert.Equal(1, player.Mana.Available);
        Assert.False(player.PayLandActivation(choice, spend: true));
    }

    [Fact]
    public void ResolveLandActivation_AnotherEffectAlreadyUntappedCreature_TargetRemainsLegal()
    {
        const string name = "Hidden Spring";
        const string line = "{G}, {T}: Untap target creature.";
        var rules = LocalRules($$"""
            {"card":"{{name}}","note":"Untap a creature.","landActivation":{
              "line":"{{line}}","cost":"{G}","tap":true,"action":"untap","target":"creature"} }
            """);
        var player = Open(rules, Read(name, line, rules), Hero with { IsLegendary = false });
        var source = player.Board[0];
        var target = player.Board[1];
        player.Tap(target);
        player.Mana.Float(new Mana(ManaColor.Green, 1));
        var choice = new GoldfishPlayer.LandActivationChoice(source, source.Card.LandActivation!, null, null, target);
        Assert.True(player.PayLandActivation(choice, spend: true));
        target.Tapped = false;
        Assert.True(player.ResolveLandActivation(choice));
        Assert.False(target.Tapped);
    }

    [Fact]
    public void Activate_AnimatedSourceCannotPayBothTapCosts_UsesSeparateHelper()
    {
        const string name = "River Fort";
        const string line = "{1}, {T}, Tap an untapped creature you control: Target creature can't be blocked this turn.";
        var rules = LocalRules($$"""
            {"card":"{{name}}","note":"Tap an additional creature.","landActivation":{
              "line":"{{line}}","cost":"{1}","tap":true,"tapCreature":true,"action":"cantBeBlocked",
              "target":"creature","duration":"untilEndOfTurn"} }
            """);
        var player = Open(rules, Read(name, line, rules) with { HasHaste = true }, Hero, Creature("Helper", 1));
        var source = player.Board[0];
        source.AnimatedBasePower = 2;
        Assert.True(player.Ready(source));
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        var invalid = new GoldfishPlayer.LandActivationChoice(source, source.Card.LandActivation!, source, null, player.Board[1]);
        Assert.False(player.PayLandActivation(invalid, spend: false));
        player.Policy.Activate();
        Assert.True(source.Tapped);
        Assert.False(player.Board[1].Tapped);
        Assert.True(player.Board[1].TemporaryUnblockable);
        Assert.True(player.Board[2].Tapped);
    }

    [Theory]
    [InlineData("{0}", "legendaryPermanent")]
    [InlineData("{U}", "tappedPermanent")]
    public void Load_UnsupportedUntapCostOrTarget_RejectsRule(string cost, string target)
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Wrong Water","note":"Invalid ability.","landActivation":{
              "line":"{{cost}}, {T}: Untap target legendary permanent.",
              "cost":"{{cost}}","tap":true,"action":"untap","target":"{{target}}"} }
            """));
        Assert.Contains("landActivation", error.Message);
    }

    [Fact]
    public void Load_UnsupportedEvasionDuration_RejectsRule()
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Wrong Passage","note":"Invalid duration.","landActivation":{
              "line":"{{Evasion}}","cost":"{4}","tap":true,"action":"cantBeBlocked",
              "target":"creature","duration":"forever"} }
            """));
        Assert.Contains("landActivation.duration", error.Message);
    }

    [Fact]
    public void Activate_LocalPump_AppliesConfiguredStatsToOrdinaryCreature()
    {
        const string name = "Hill Camp";
        const string line = "{2}, {T}: Target creature gets +2/+3 until end of turn.";
        var rules = LocalRules($$"""
            {"card":"{{name}}","note":"Strengthen one attacker.","landActivation":{
              "line":"{{line}}","cost":"{2}","tap":true,"action":"pump","target":"creature",
              "power":2,"toughness":3,"duration":"untilEndOfTurn"} }
            """);
        var player = Open(rules, Read(name, line, rules), Hero with { IsLegendary = false });
        player.Mana.Float(new Mana(ManaColor.Colorless, 2));
        player.Policy.Activate();
        Assert.Equal(2, player.Board[1].TemporaryPower);
        Assert.Equal(3, player.Board[1].TemporaryToughness);
    }

    [Theory]
    [InlineData("stay", true)]
    [InlineData("gainShroud", false)]
    [InlineData("loseLegendary", false)]
    [InlineData("leaveAndReturn", false)]
    [InlineData("tap", true)]
    [InlineData("removeSource", true)]
    public void Activate_TargetChangesBeforeResolution_RechecksOriginalObject(string response, bool resolves)
    {
        var decks = Create();
        decks[0] = Deck([Blank], [Land with { Name = Okina }, Hero, Hero with { Power = 1 }]);
        GoldfishPlayer? pending = null;
        bool answered = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (pending is null || answered)
                {
                    return;
                }
                answered = true;
                var source = pending.Board[0];
                var target = pending.Board[1];
                Assert.True(source.Tapped);
                Assert.Equal(0, pending.Mana.Available);
                Assert.Equal(0, target.TemporaryPower);
                switch (response)
                {
                    case "gainShroud":
                        target.SetFace(target.Card with { OracleText = "Shroud" });
                        break;
                    case "loseLegendary":
                        target.SetFace(target.Card with { IsLegendary = false });
                        break;
                    case "leaveAndReturn":
                        pending.ReturnToHand(target);
                        Assert.True(pending.Hand.Remove(2));
                        pending.Resolve(2);
                        break;
                    case "tap":
                        pending.Tap(target);
                        break;
                    case "removeSource":
                        pending.Remove(source);
                        break;
                }
            },
        };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Place(player, 3);
            player.Mana.Float(new Mana(ManaColor.Green, 1));
            pending = player;
            player.Policy.Activate();
            pending = null;
            Assert.Equal(resolves ? 1 : 0, player.Board.Single(piece => piece.Id == 2).TemporaryPower);
            Assert.Equal(0, player.Board.Single(piece => piece.Id == 3).TemporaryPower);
        });
        Assert.True(answered);
    }

    private static GoldfishCard Read(string name, string line, GoldfishCardRules rules)
    {
        var source = Card(name, "Land", line);
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static GoldfishPlayer Open(GoldfishCardRules rules, params GoldfishCard[] cards)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules };
        var script = new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        Place(player, cards.Length);
        return player;
    }

    private static void Place(GoldfishPlayer player, int count)
    {
        Assert.True(player.Hand.Remove(1));
        player.EnterLand(1);
        for (int id = 2; id <= count; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.Resolve(id);
        }
    }
}
