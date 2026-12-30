using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises profiled entry rules through real permanent and token resolution.</summary>
public sealed class GoldfishCreatureEntryRuleTests
{
    private const string AttendantLine = "Whenever another creature enters, you may gain 1 life.";
    private const string AuthorityText = "Creatures your opponents control enter tapped.\n" +
        "Whenever a creature an opponent controls enters, you gain 1 life.";

    private static GoldfishCard Attendant { get; } = Read("Soul's Attendant", "Creature", AttendantLine);
    private static GoldfishCard Authority { get; } = Read("Authority of the Consuls", "Enchantment", AuthorityText);
    private static GoldfishCard Bear { get; } = Creature("Bear", 2);
    private static GoldfishCard Construct { get; } = Creature("Construct", 2) with { Types = CardType.Creature | CardType.Artifact };
    private static GoldfishCard Gandalf { get; } = Creature("Gandalf the White", 4) with { IsLegendary = true };

    [Fact]
    public void Resolve_CompoundSelfEntry_PreservesHaliyaLifeGain()
    {
        var haliya = Read("Haliya, Guided by Light", "Legendary Creature",
            "Whenever Haliya or another creature or artifact you control enters, you gain 1 life.");
        var (owner, _) = Open([haliya], [Bear]);

        Deploy(owner, 1);

        Assert.Equal(41, owner.Life);
    }

    /// <summary>Each source sees other creatures once, including an opponent with the same deck-local card id.</summary>
    [Fact]
    public void Resolve_TwoAttendantsAndAuthority_GainsPerEligibleSource()
    {
        var (owner, rival) = Open([Attendant, Attendant, Authority, Bear], [Bear]);
        Deploy(owner, 1);
        Assert.Equal(40, owner.Life);
        Deploy(owner, 2);
        Assert.Equal(41, owner.Life);
        Deploy(owner, 3);
        Assert.Equal(41, owner.Life);
        Deploy(owner, 4);
        Assert.Equal(43, owner.Life);
        Assert.False(owner.Player.Board.Last().Tapped);

        Deploy(rival, 1);
        Assert.Equal(46, owner.Life);
        Assert.Equal(40, rival.Life);
        Assert.True(Assert.Single(rival.Player.Board).Tapped);
    }

    /// <summary>The solo driver has no table seats to notify for a friendly token.</summary>
    [Fact]
    public void CreateToken_SoloGame_OnlyAttendantGains()
    {
        var game = new GoldfishGame(Deck([Blank], [Attendant, Authority]), null, 1, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var player = game.Player!;
        player.Open();
        player.Hand.Remove(1);
        player.Resolve(1);
        player.Hand.Remove(2);
        player.Resolve(2);
        var token = GoldfishEffects.CreateToken(player, 1);

        Assert.Equal(41, game.Life);
        Assert.False(token.Tapped);
    }

    /// <summary>A noncreature artifact does not qualify for either effect.</summary>
    [Fact]
    public void Resolve_OpposingArtifact_NeitherTapsNorGains()
    {
        var artifact = Blank with { Name = "Relic", IsPermanent = true, Types = CardType.Artifact };
        var (owner, rival) = Open([Attendant, Authority], [artifact]);
        Deploy(owner, 1);
        Deploy(owner, 2);
        Deploy(rival, 1);

        Assert.Equal(40, owner.Life);
        Assert.False(Assert.Single(rival.Player.Board).Tapped);
    }

    /// <summary>Leaving the battlefield and losing the game both end a source's effects.</summary>
    [Fact]
    public void Resolve_RemovedAttendantThenLostAuthority_StopsListening()
    {
        var (owner, rival) = Open([Attendant, Authority], [Bear, Bear]);
        Deploy(owner, 1);
        Deploy(owner, 2);
        owner.Player.RemoveCreatures([owner.Player.Board[0]]);
        Deploy(rival, 1);
        Assert.Equal(41, owner.Life);
        Assert.True(Assert.Single(rival.Player.Board).Tapped);

        owner.Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
        Deploy(rival, 2);
        Assert.False(rival.Player.Board.Last().Tapped);
        Assert.Equal(41, owner.Life);
    }

    /// <summary>Each creature token counts once, even when the game announces a batch.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreateTokens_SingleThenThreeOpposingTokens_GainsAndTapsPerCreature(bool batch)
    {
        var observer = Creature("Observer", 1, new Effect(EffectKind.LifeGain, Trigger.TokenBatchEntered, 1));
        var (owner, rival) = Open([Authority, Attendant], [batch ? observer : Bear]);
        Deploy(owner, 1);
        Deploy(owner, 2);
        Assert.Equal(batch, rival.Player.HasTokenBatchEvents);

        var single = GoldfishEffects.CreateToken(rival.Player, 1);
        Assert.True(single.Tapped);
        Assert.Equal(42, owner.Life);
        GoldfishEffects.ApplyEffect(rival.Player, new Effect(EffectKind.Tokens, Trigger.Resolution, 3, TokenPower: 1), null);
        Assert.Equal(48, owner.Life);
        Assert.Equal(4, rival.Player.Board.Count);
        Assert.All(rival.Player.Board, token => Assert.True(token.Tapped));
    }

    /// <summary>Gandalf doubles only abilities controlled by his controller, regardless of the entrant's controller.</summary>
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void Resolve_ArtifactCreature_DoublesOnlyListenersControlledByGandalfOwner(bool ownGandalf, int gain)
    {
        var (owner, rival) = Open([Attendant, Gandalf, Construct], [Gandalf, Construct]);
        if (ownGandalf)
        {
            Deploy(owner, 2);
        }
        else
        {
            Deploy(rival, 1);
        }
        Deploy(owner, 1);
        Deploy(owner, 3);
        Assert.Equal(40 + gain, owner.Life);
        Deploy(rival, 2);
        Assert.Equal(40 + 2 * gain, owner.Life);
    }

    /// <summary>Local decisions can suppress both gains independently of Authority's native replacement.</summary>
    [Fact]
    public void Resolve_DeclinedAttendantAndDisabledAuthority_StillTapsWithoutGain()
    {
        var rules = LocalRules("""
            {"card":"Soul's Attendant","note":"Decline the gain.","rules":[
              {"line":"Whenever another creature enters, you may gain 1 life.","when":"otherCreatureEnters",
               "controller":"any","do":[{"action":"gainLife","count":1,"choice":"decline"}]}]}
            """, """{"card":"Authority of the Consuls","enabled":false}""");
        var attendant = Read("Soul's Attendant", "Creature", AttendantLine, rules);
        var authority = Read("Authority of the Consuls", "Enchantment", AuthorityText, rules);
        var (owner, rival) = Open([attendant, authority], [Bear]);
        Deploy(owner, 1);
        Deploy(owner, 2);
        Deploy(rival, 1);

        Assert.Equal(40, owner.Life);
        Assert.True(Assert.Single(rival.Player.Board).Tapped);
    }

    /// <summary>A third card exercises the same listener without a curated model in the deck.</summary>
    [Fact]
    public void Resolve_LocalRuleForFriendlyCreatures_GainsOnlyForAnotherFriendlyCreature()
    {
        const string line = "Whenever another creature you control enters, you may gain 2 life.";
        var rules = LocalRules($$"""
            {"card":"Village Watcher","note":"Watch friendly creatures.","rules":[
              {"line":"{{line}}","when":"otherCreatureEnters","controller":"you",
               "do":[{"action":"gainLife","count":2,"choice":"accept"}]}]}
            """);
        var watcher = Read("Village Watcher", "Creature", line, rules);
        Assert.Single(watcher.Rules);
        var (owner, rival) = Open([watcher, Bear], [Bear]);
        Deploy(owner, 1);
        Deploy(rival, 1);
        Assert.Equal(40, owner.Life);
        Deploy(owner, 2);
        Assert.Equal(42, owner.Life);
        Assert.Equal(40, rival.Life);
    }

    /// <summary>The native parser already executes this mandatory gain for friendly creatures.</summary>
    [Fact]
    public void Profile_AlreadyParsedFriendlyGain_RejectsDuplicateRule()
    {
        const string line = "Whenever another creature you control enters, you gain 2 life.";
        var rules = LocalRules($$"""
            {"card":"Village Watcher","note":"Watch friendly creatures.","rules":[
              {"line":"{{line}}","when":"otherCreatureEnters","controller":"you",
               "do":[{"action":"gainLife","count":2,"choice":"required"}]}]}
            """);

        var error = Assert.Throws<InvalidDataException>(() => Read("Village Watcher", "Creature", line, rules));

        Assert.Contains("existing generic effect", error.Message);
    }

    /// <summary>One gain creates one token. The same listener cannot repeat along its own trigger path.</summary>
    [Fact]
    public void Resolve_LifeGainCreatesCreature_StopsCycleAndAllowsNextEntry()
    {
        var maker = Creature("Maker", 1, new Effect(EffectKind.Tokens, Trigger.LifeGained, 1, TokenPower: 1));
        var (owner, rival) = Open([maker, Attendant], [Bear, Bear]);
        Deploy(owner, 1);
        Deploy(owner, 2);

        Deploy(rival, 1);
        Assert.Equal(41, owner.Life);
        Assert.Equal(3, owner.Player.Board.Count);

        Deploy(rival, 2);
        Assert.Equal(42, owner.Life);
        Assert.Equal(4, owner.Player.Board.Count);
    }

    /// <summary>Each attacking copy sees the other copy alongside the original's two triggers.</summary>
    [Fact]
    public void Attack_MyriadListenerCopies_SeeEachOther()
    {
        var attacker = Attendant with
        {
            Power = 2,
            HasHaste = true,
            Effects = [new Effect(EffectKind.Myriad, Trigger.Continuous, 1)],
        };
        var game = new GoldfishGame(Deck([Blank], [attacker]), null, 1, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var player = game.Player!;
        player.Open();
        player.Hand.Remove(1);
        player.Resolve(1);

        GoldfishCombat.Attack(player);

        Assert.Equal(44, game.Life);
        Assert.Single(player.Board);
    }

    [Theory]
    [InlineData("any", "required", 4)]
    [InlineData("you", "accept", 2)]
    [InlineData("opponent", "required", 2)]
    [InlineData("any", "decline", 0)]
    public void Resolve_DrawListener_FiltersEntriesAndDoublesForGandalf(string controller, string choice, int draws)
    {
        const string line = "Whenever another creature enters, consult the stars.";
        var rules = LocalRules($$"""
            {"card":"Watcher","note":"Observe entries.","rules":[{"when":"otherCreatureEnters","line":"{{line}}",
              "controller":"{{controller}}","do":[{"action":"draw","count":1,"choice":"{{choice}}"}]}]}
            """);
        var watcher = Read("Watcher", "Creature", line, rules);
        var (owner, rival) = Open([Gandalf, watcher, Construct], [Bear]);
        Deploy(owner, 1);
        Deploy(owner, 2);
        Deploy(owner, 3);
        Deploy(rival, 1);
        GoldfishEffects.CreateToken(rival.Player, 1);
        Assert.Equal(4 + draws, owner.Player.Hand.Count);
        Assert.Equal(40, owner.Life);
    }

    [Fact]
    public void Resolve_EntryActions_ApplyDrawAndGainInOrder()
    {
        const string line = "When Scout enters, consult the stars.";
        var rules = LocalRules($$"""
            {"card":"Scout","note":"Draw and gain.","rules":[{"when":"enters","line":"{{line}}",
              "do":[{"action":"draw","count":2,"choice":"required"},{"action":"gainLife","count":3,"choice":"accept"}]}]}
            """);
        var (owner, _) = Open([Read("Scout", "Creature", line, rules)], [Bear]);
        Deploy(owner, 1);
        Assert.Equal(8, owner.Player.Hand.Count);
        Assert.Equal(43, owner.Life);
    }

    private static GoldfishCardRules LocalRules(params string[] files)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            for (int i = 0; i < files.Length; i++)
            {
                File.WriteAllText(Path.Combine(folder.FullName, $"{i}.json"), files[i]);
            }
            return GoldfishCardRules.Load(folder.FullName);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static GoldfishCard Read(string name, string type, string text, GoldfishCardRules? rules = null)
    {
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card(name, type, text, "{W}", 1), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return deck.Library.Single(card => card.Name == name);
    }

    private static (TableGame.Seat Owner, TableGame.Seat Rival) Open(GoldfishCard[] owner, GoldfishCard[] rival)
    {
        var decks = Create();
        decks[2] = Deck([Blank], owner);
        decks[0] = Deck([Blank], rival);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        game.Seats[2].Player.Open();
        game.Seats[0].Player.Open();
        return (game.Seats[2], game.Seats[0]);
    }

    private static void Deploy(TableGame.Seat seat, int id)
    {
        Assert.True(seat.Player.Hand.Remove(id));
        seat.Player.Resolve(id);
    }
}
