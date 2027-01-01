using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishTokenEvasionTests
{
    private const string Printed = "Martha Jones";
    private const string Line = "Whenever you sacrifice a Clue, Martha Jones and up to one other target creature can't be blocked this turn.";
    private const string Scout = "River Scout";
    private const string FoodLine = "Whenever you sacrifice a Food, River Scout can't be blocked this turn.";
    private const string Local = """
        {"card":"River Scout","note":"Evasion on Food.","abilities":[{
          "line":"Whenever you sacrifice a Food, River Scout can't be blocked this turn.",
          "requires":"creature","when":"tokenSacrificed","tokens":["food"],
          "kind":"cantBeBlocked","duration":"untilEndOfTurn","affected":"source"}]}
        """;

    [Fact]
    public void Profile_DisabledEvasion_RetainsEntryInvestigation()
    {
        var rules = LocalRules("""{"card":"Martha Jones","enabled":false}""");
        var card = Read(Printed, "When Martha Jones enters, investigate.\n" + Line, rules);
        Assert.Equal(EffectKind.Investigate, Assert.Single(card.Effects).Kind);
        Assert.True(card.Lines[1].NeedsReading);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Activate_FoodOnLocalCard_OnlySourceGainsEvasion(bool stack, bool food)
    {
        Play(stack, LocalRules(Local), Scout, FoodLine, food ? GoldfishTokenType.Food : GoldfishTokenType.Clue,
            (player, source, ally) =>
            {
                Assert.Equal(food, source.TemporaryUnblockable);
                Assert.False(ally.TemporaryUnblockable);
                player.EndTurnState();
                Assert.False(source.TemporaryUnblockable);
            });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_StrongestAllyHasShroud_SelectsLegalAttacker(bool stack)
    {
        Play(stack, GoldfishCardRules.Default, Printed, Line, GoldfishTokenType.Clue, (player, source, ally) =>
        {
            Assert.True(source.TemporaryUnblockable);
            Assert.True(ally.TemporaryUnblockable);
            Assert.False(player.Board.Single(piece => piece.Power == 9).TemporaryUnblockable);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_NoLegalAlly_SourceStillGainsEvasion(bool stack)
    {
        Play(stack, GoldfishCardRules.Default, Printed, Line, GoldfishTokenType.Clue, (_, source, ally) =>
        {
            Assert.True(source.TemporaryUnblockable);
            Assert.False(ally.TemporaryUnblockable);
        }, protectedAlly: true);
    }

    [Theory]
    [InlineData(false, "Creatures you control have shroud.", false)]
    [InlineData(true, "Creatures you control have shroud.", false)]
    [InlineData(true, "Creatures you control have protection from blue.", false)]
    [InlineData(true, "Creatures you control have protection from green.", true)]
    [InlineData(true, "Creatures you control can't be the targets of spells or abilities.", false)]
    [InlineData(true, "Creatures you control have hexproof.", true)]
    [InlineData(true, "Other creatures you control have shroud.", false)]
    [InlineData(true, "Creatures you control have shroud. (They can't be the targets of spells or abilities.)", false)]
    [InlineData(true, "Creatures you control have vigilance and shroud.", false)]
    [InlineData(true, "Creatures you control have haste, and protection from blue and from red.", false)]
    [InlineData(true, "Creatures you control have haste, and protection from black and from red.", true)]
    public void Activate_TeamGrant_RespectsProtectionWithoutTargetingSource(bool stack, string text, bool grantAlly)
    {
        Play(stack, GoldfishCardRules.Default, Printed, Line, GoldfishTokenType.Clue, (_, source, ally) =>
        {
            Assert.True(source.TemporaryUnblockable);
            Assert.Equal(grantAlly, ally.TemporaryUnblockable);
        }, teamGrant: text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayOwnTurn_EvasionOnlyAtFullLife_PreservesFoodAfterCombat(bool stack)
    {
        var rules = LocalRules(Local);
        var leader = Read(Scout, FoodLine, rules);
        var deck = Deck([leader], [Land, Land]) with { CardRules = rules };
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var player = seat.Player;
            player.Board.Add(new GoldfishPlayer.Permanent(leader, 0, 0, false, false, 3));
            player.MakeTokens(GoldfishTokenType.Food, 1);
            player.EnterLand(1);
            player.EnterLand(2);
            player.PlayOwnTurn();
            Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Activate_ChoseOptionalTarget_RechecksItOnResolution(bool removeSource)
    {
        bool responded = false;
        Play(true, GoldfishCardRules.Default, Printed, Line, GoldfishTokenType.Clue, (_, source, ally) =>
        {
            Assert.True(responded);
            Assert.False(source.TemporaryUnblockable);
            Assert.Equal(removeSource, ally.TemporaryUnblockable);
        }, (player, source, ally) =>
        {
            responded = true;
            player.Remove(removeSource ? source : ally);
        });
    }

    [Theory]
    [InlineData("food", "treasure")]
    [InlineData("food", "clue")]
    [InlineData("source", "sourceAndUpToOneOther")]
    [InlineData("untilEndOfTurn", "permanent")]
    [InlineData("source", "allCreatures")]
    public void Load_UnsupportedEvasion_RejectsRule(string from, string to) =>
        Assert.Throws<InvalidDataException>(() => LocalRules(Local.Replace(from, to)));

    private static GoldfishCard Read(string name, string text, GoldfishCardRules rules)
    {
        var card = Card(name, "Legendary Creature", text, "{2}{U}", 3) with { Power = "3", Toughness = "2" };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = card, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private delegate void Inspect(GoldfishPlayer player, GoldfishPlayer.Permanent source, GoldfishPlayer.Permanent ally);

    private static void Play(bool stack, GoldfishCardRules rules, string name, string text, GoldfishTokenType type,
        Inspect verify, Inspect? respond = null, bool protectedAlly = false, string? teamGrant = null)
    {
        var leader = Read(name, text, rules);
        var deck = Deck([leader], []) with { CardRules = rules };
        Action? response = null;
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => response?.Invoke() } : null;
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var player = seat.Player;
            var source = new GoldfishPlayer.Permanent(leader, 0, 0, false, false, 3);
            var friend = Creature("Ally", 4) with { OracleText = protectedAlly ? "Protection from blue" : "" };
            var ally = new GoldfishPlayer.Permanent(friend, -1, 0, false, false, 4);
            var warded = Creature("Hidden", 9) with { OracleText = "Shroud" };
            player.Board.AddRange([source, ally, new GoldfishPlayer.Permanent(warded, -1, 0, false, false, 9)]);
            if (teamGrant is not null)
            {
                player.Board.Add(new GoldfishPlayer.Permanent(Blank with { OracleText = teamGrant }, -1, 0, false, false, 0));
            }
            player.MakeTokens(type, 1);
            player.Mana.Float(new Mana(ManaColor.Colorless, 2));
            response = () =>
            {
                response = null;
                respond?.Invoke(player, source, ally);
            };
            player.UseTokens(type);
            response = null;
            verify(player, source, ally);
        });
        Assert.True(ran);
    }
}
