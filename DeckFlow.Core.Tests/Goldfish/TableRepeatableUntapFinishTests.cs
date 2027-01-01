using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Board-only repeatable untap finishes with live mana, readiness, and interaction.</summary>
public sealed class TableRepeatableUntapFinishTests
{
    /// <summary>The finish uses current board state and remains opt-in.</summary>
    [Theory]
    [InlineData("legal", true)]
    [InlineData("disabled", false)]
    [InlineData("not enough mana", false)]
    [InlineData("one land", false)]
    [InlineData("restricted land", false)]
    [InlineData("tapped land", false)]
    [InlineData("new Elder", false)]
    [InlineData("new Sharpshooter", false)]
    [InlineData("missing Staff", false)]
    [InlineData("unknown equipment", false)]
    [InlineData("shroud", false)]
    [InlineData("damage prevention", false)]
    [InlineData("Seal of Primordium", false)]
    [InlineData("Walking Ballista", false)]
    [InlineData("Blood Moon", false)]
    [InlineData("Living Plane", false)]
    [InlineData("Vedalken Orrery", false)]
    [InlineData("opposing mana ability", true)]
    [InlineData("nonactive pilot", false)]
    public void Run_RepeatableUntapFinish_RequiresLegalBoard(string scenario, bool wins)
    {
        TableGame game = Game(enabled: scenario != "disabled");
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var pilot = scenario == "nonactive pilot" ? game.Seats[1] : active;
            SetBoard(pilot, game.Turn, scenario);
            string? opposingText = scenario switch
            {
                "damage prevention" => "Prevent all damage that would be dealt to you.",
                "Seal of Primordium" => "Sacrifice this enchantment: Destroy target artifact or enchantment.",
                "Walking Ballista" => "Remove a +1/+1 counter from this creature: It deals 1 damage to any target.",
                "Blood Moon" => "Nonbasic lands are Mountains.",
                "Living Plane" => "All lands are 1/1 creatures that are still lands.",
                "Vedalken Orrery" => "You may cast spells as though they had flash.",
                "opposing mana ability" => "{T}: Add {G}.",
                _ => null,
            };
            if (opposingText is not null)
            {
                Add(game.Seats[1], new GoldfishCard { Name = scenario, IsPermanent = true, OracleText = opposingText }, id: 81);
            }

            pilot.Player.Policy.CheckBoardCombo();
            Assert.Equal(wins, game.WonByRepeatableUntapFinish);
            if (!wins)
            {
                pilot.Player.Board.Clear();
            }
        });

        Assert.Equal(wins, game.Winner is not null);
        if (wins)
        {
            Assert.Equal(TableLossCause.Combo, game.WinCause);
        }
    }

    /// <summary>Supported removal can resolve, and unresolved answers to activated abilities make the finish unsafe.</summary>
    [Theory]
    [InlineData("Instant", "Destroy target land.", true)]
    [InlineData("Instant", "Counter target activated or triggered ability.", false)]
    [InlineData("Land", "Channel — {1}{U}, Discard this card: Return target artifact to its owner's hand.", false)]
    public void Run_RepeatableUntapFinish_OpposingAnswerStopsWin(string type, string oracle, bool answersThroughRemovalWindow)
    {
        var answer = Profile(Card("Opponent answer", type, oracle, "{1}", 1))
            .Library.Single(card => card.Name == "Opponent answer");
        TableGame game = Game(enabled: true, removal: answer);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            SetBoard(active, game.Turn, "legal");
            var opponent = game.Seats[1];
            opponent.Player.Hand.Clear();
            opponent.Player.Hand.Add(1);
            opponent.Player.EnterLand(2, false);

            active.Player.Policy.CastNext();

            Assert.False(game.WonByRepeatableUntapFinish);
            Assert.Equal(answersThroughRemovalWindow ? 1 : 0, active.CombosStopped);
            Assert.Equal(answersThroughRemovalWindow, opponent.Player.Hand.Count == 0);
            Assert.Equal(!answersThroughRemovalWindow,
                active.Player.Board.Any(permanent => permanent.Card.Name == "Gaea's Cradle"));
            active.Player.Board.Clear();
        });

        Assert.Null(game.Winner);
    }

    private const string AlternateReset = """
        {"card":"Relay","note":"Reset a tapped creature and the source.","untapLoop":{
          "requires":"artifact","abilities":[
            {"line":"{RESET}: Untap this artifact.","action":"untap","target":"self","cost":"{RESET}"},
            {"line":"{COST}, {T}: Untap target creature.","action":"untap","target":"creature","cost":"{COST}, {T}"}
          ]}}
        """;

    [Theory]
    [InlineData(1, 2, true, false)]
    [InlineData(1, 2, true, true)]
    [InlineData(2, 2, false, false)]
    [InlineData(2, 2, false, true)]
    [InlineData(1, 4, false, false)]
    public void Run_AlternateReset_RequiresStrictlyPositiveManaPerCycle(int reset, int untap, bool wins, bool stack)
    {
        var rules = GoldfishMerchantTests.LocalRules(AlternateReset.Replace("RESET", reset.ToString()).Replace("COST", untap.ToString()));
        var game = Game(true, rules: rules, stack: stack);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            // Three creatures and a Forest yield exactly four mana per cycle.
            SetBoard(seat, game.Turn, "not enough mana");
            Replace(seat, 24, card => card with
            {
                Name = "Relay",
                OracleText = "{RESET}: Untap this artifact.\n{COST}, {T}: Untap target creature."
                    .Replace("RESET", reset.ToString()).Replace("COST", untap.ToString()),
            });
            seat.Player.Policy.CheckBoardCombo();
            Assert.Equal(wins, game.WonByRepeatableUntapFinish);
            seat.Player.Board.Clear();
        });
        Assert.Equal(wins, game.Winner is not null);
    }

    [Theory]
    [InlineData("Gaea's Cradle")]
    [InlineData("Staff of Domination")]
    [InlineData("Argothian Elder")]
    [InlineData("Goblin Sharpshooter")]
    public void Run_DisabledAbility_DeclinesProofEvenWithCorrectNameAndText(string name)
    {
        var rules = GoldfishMerchantTests.LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        CheckDeclined(Game(true, rules: rules), (_, _) => { });
    }

    [Theory]
    [InlineData("protected rival")]
    [InlineData("same creature twice")]
    [InlineData("untap limit")]
    [InlineData("duplicate line")]
    [InlineData("inactive charge")]
    [InlineData("activation lock")]
    [InlineData("life reaction")]
    [InlineData("stale ability")]
    [InlineData("unrecognized land")]
    [InlineData("unresolved rider")]
    public void Run_IncompleteProof_DeclinesWithoutConsumingPieces(string problem)
    {
        CheckDeclined(Game(true), (seat, game) =>
        {
            switch (problem)
            {
                case "protected rival":
                    game.Seats[2].ProtectedUntilUntap = true;
                    break;
                case "same creature twice":
                    Replace(seat, 21, card => card, newId: 20);
                    break;
                case "untap limit":
                    Replace(seat, 20, card => card with { OracleText = card.OracleText + "\nActivate only once each turn." });
                    break;
                case "duplicate line":
                    Replace(seat, 20, card => card with { OracleText = card.OracleText + "\n" + card.OracleText });
                    break;
                case "inactive charge":
                    Replace(seat, 20, card => card with
                    {
                        Lines = [new GoldfishOracleLine(card.OracleText, GoldfishLineStatus.Read) { MinimumCharge = 4 }],
                    });
                    break;
                case "activation lock":
                    Add(game.Seats[1], new GoldfishCard
                    {
                        Name = "Suppression",
                        IsPermanent = true,
                        CastingRestrictions = [new("Lock", GoldfishCastingRestrictions.Kind.OpponentsDuringYourTurn,
                            ActivationTypes: CardType.Artifact)],
                    }, 81);
                    break;
                case "life reaction":
                    Add(game.Seats[1], new GoldfishCard
                    {
                        Name = "Interference",
                        IsPermanent = true,
                        Effects = [new Effect(EffectKind.LifeGain, Trigger.OpponentLifeLost, 3)],
                    }, 81);
                    break;
                case "stale ability":
                    Replace(seat, 24, card => card with { OracleText = card.OracleText.Replace("{3}", "{1}") });
                    break;
                case "unrecognized land":
                    Replace(seat, 25, card => card with { Name = "Unpriced land" });
                    break;
                case "unresolved rider":
                    Add(game.Seats[1], new GoldfishCard
                    {
                        Name = "Unresolved land",
                        IsLand = true,
                        OracleText = "Cycling {2} ({2}, Discard this card: Draw a card.)\n{T}: Tap target creature.",
                    }, 41);
                    break;
            }
        });
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void Run_PaidSingleLandUntap_RequiresOneLandWithPositiveNetOutput(int creatures, bool wins)
    {
        const string line = "{1}, {T}: Untap target land.";
        var rules = GoldfishMerchantTests.LocalRules("""
            {"card":"Channeler","note":"Untap a single target.","untapLoop":{"requires":"creature","abilities":[
              {"line":"{1}, {T}: Untap target land.","action":"untap","target":"land","count":1,"cost":"{1}, {T}"}
            ]}}
            """);
        var game = Game(true, rules: rules);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            SetBoard(seat, game.Turn, "legal");
            Replace(seat, 20, card => card with { Name = "Channeler", OracleText = line });
            for (int i = 4; i < creatures; i++)
            {
                Add(seat, Creature("Creature token", ""), i + 30);
            }
            seat.Player.Policy.CheckBoardCombo();
            Assert.Equal(wins, game.WonByRepeatableUntapFinish);
            seat.Player.Board.Clear();
        });
    }

    [Fact]
    public void Run_AlternateCreatureCountingLand_UsesLiveCreatureCount()
    {
        var rules = GoldfishMerchantTests.LocalRules("""
            {"card":"Garden","note":"Count creatures.","untapLoop":{"requires":"land","abilities":[
              {"line":"{T}: Add {U} for each creature you control.","action":"addMana","color":"blue","per":"creature","cost":"{T}"}
            ]}}
            """);
        var game = Game(true, rules: rules);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            SetBoard(seat, game.Turn, "legal");
            Replace(seat, 25, card => card with { Name = "Garden", OracleText = "{T}: Add {U} for each creature you control." });
            seat.Player.Policy.CheckBoardCombo();
            Assert.True(game.WonByRepeatableUntapFinish);
        });
    }

    [Fact]
    public void Run_ThreatDiscoveryWithRepeatableUntapEnabled_RecordsComboWins()
    {
        var elder = Creature("Argothian Elder", "{T}: Untap two target lands.") with { IsModelled = true };
        var shooter = Creature("Goblin Sharpshooter", "{T}: This creature deals 1 damage to any target.") with { IsModelled = true };
        var staff = Spell("Staff of Domination", 3) with
        {
            IsPermanent = true,
            Types = CardType.Artifact,
            Effects = [new Effect(EffectKind.LifeGain, Trigger.Resolution, 1)],
            OracleText = "{1}: Untap this artifact.\n{3}, {T}: Untap target creature.",
        };
        var land = Land with
        {
            Name = "Fixture mana land",
            IsBasicLand = false,
            LandMana = new Mana(ManaColor.Green, 3),
            OracleText = "{T}: Add {G}{G}{G}.",
        };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([elder, shooter], [.. Enumerable.Repeat(land, 40), .. Enumerable.Repeat(staff, 20)]);
        var options = new TableOptions { Games = 100, Seed = 7, Threats = true, EnableRepeatableUntapFinish = true };
        var settings = new TableThreatSettings(DiscoveryGames: options.Games, DiscoveryFirstGame: 0,
            ConfirmationPairs: 1, ConfirmationRange: 1, Workers: 1);

        var report = TableSimulator.Run(decks, options, settings, default);

        Assert.True(report.Seats[0].ComboWins > 0);
        Assert.Equal(report.Seats[0].WinRate, report.Threats![0].StepOneWinRate);

        var threat = new TableThreatFinder.Threat(0, 1, decks[1].Library[0].Name, 0, 0, 0, 0, 0, 0);
        foreach (bool enabled in new[] { true, false })
        {
            var finder = new TableThreatFinder(decks, enableRepeatableUntapFinish: enabled);
            var pairs = finder.RecordPairs(threat, 7, 0, settings, default);
            var total = new TableThreatPairs.Sample();
            pairs.CountOutcomes(0, new TableThreatPairs.Sample[256], ref total, default, null);
            Assert.Equal(1, total.Count);
            Assert.Equal(enabled ? 1 : 0, total.PresentWinRate);
            Assert.Equal(enabled ? 1 : 0, total.AbsentWinRate);
        }
    }

    [Fact]
    public void Profile_LoopOnlyAbilities_KeepOrdinaryCardSelectionUnchanged()
    {
        const string name = "Staff of Domination";
        var source = Profile(Card(name, "Artifact",
            "{1}: Untap this artifact.\n{3}, {T}: Untap target creature.",
            "{3}", 3)).Library.First(card => card.Name == name);

        Assert.All(source.Lines, line => Assert.Equal(GoldfishLineStatus.PartlyRead, line.Status));
        Assert.False(source.IsModelled);
    }

    [Fact]
    public void StartOwnTurn_DamageSourceWithPrintedUntapRestriction_RemainsTapped()
    {
        const string name = "Goblin Sharpshooter";
        var source = Profile(Card(name, "Creature — Goblin",
            "This creature doesn't untap during your untap step.\nWhenever a creature dies, untap this creature.\n{T}: This creature deals 1 damage to any target.",
            "{2}{R}", 3) with
        { Power = "1", Toughness = "1" }).Library.First(card => card.Name == name);
        var game = Game(true);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var creature = Add(seat, source, 21);
            creature.Tapped = true;
            seat.Player.EndTurnState();
            seat.Player.StartOwnTurn();
            Assert.True(creature.Tapped);
        });
    }

    [Theory]
    [InlineData("untap", "destroy")]
    [InlineData("target creature", "target land")]
    [InlineData("Untap this artifact", "Untap this creature")]
    [InlineData("{COST}, {T}", "{U}, {T}")]
    [InlineData("creature\",\"cost", "land\",\"cost")]
    public void Read_MismatchedOrUnsupportedCostAndAction_RejectsShortcut(string old, string replacement)
    {
        string invalid = AlternateReset.Replace(old, replacement).Replace("RESET", "1").Replace("COST", "3");
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(invalid));
    }

    private static void CheckDeclined(TableGame game, Action<TableGame.Seat, TableGame> change)
    {
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            SetBoard(seat, game.Turn, "legal");
            change(seat, game);
            seat.Player.Policy.CheckBoardCombo();
            Assert.False(game.WonByRepeatableUntapFinish);
            Assert.All(seat.Player.Board, piece => Assert.False(piece.Tapped));
            seat.Player.Board.Clear();
        });
        Assert.Null(game.Winner);
    }

    private static void Replace(TableGame.Seat seat, int id, Func<GoldfishCard, GoldfishCard> update, int? newId = null)
    {
        var board = seat.Player.Board;
        var source = Assert.Single(board, piece => piece.Id == id);
        board.Remove(source);
        Add(seat, update(source.Card), newId ?? id);
    }

    /// <summary>Creates a deterministic table with a deck containing the proposed repeatable finish.</summary>
    private static TableGame Game(bool enabled, GoldfishCard? removal = null, GoldfishCardRules? rules = null, bool stack = false)
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = decks[0] with { CardRules = rules ?? GoldfishCardRules.Default };
        if (removal is not null)
        {
            decks[1] = Deck([Blank], [removal, Land]);
        }

        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true },
            enableRepeatableUntapFinish: enabled, stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
    }

    /// <summary>Installs the fixture pieces, lands, and answers for the finish attempt.</summary>
    private static void SetBoard(TableGame.Seat seat, int turn, string scenario)
    {
        Add(seat, Creature("Argothian Elder", "{T}: Untap two target lands."), 20, scenario == "new Elder" ? turn : 0);
        Add(seat, Creature("Goblin Sharpshooter", "{T}: This creature deals 1 damage to any target."), 21,
            scenario == "new Sharpshooter" ? turn : 0);
        Add(seat, Creature("Creature token", ""), 22);
        if (scenario != "not enough mana")
        {
            Add(seat, Creature("Creature token", ""), 23);
        }

        if (scenario != "missing Staff")
        {
            Add(seat, new GoldfishCard
            {
                Name = "Staff of Domination",
                IsPermanent = true,
                Types = CardType.Artifact,
                OracleText = "{1}: Untap this artifact.\n{3}, {T}: Untap target creature.",
            }, 24);
        }

        Add(seat, new GoldfishCard
        {
            Name = "Gaea's Cradle",
            IsLand = true,
            OracleText = "{T}: Add {G} for each creature you control.",
        }, 25);
        if (scenario != "one land")
        {
            var land = new GoldfishCard
            {
                Name = "Forest",
                IsLand = true,
                IsBasicLand = true,
                LandMana = new Mana(ManaColor.Green, 1),
            };
            if (scenario == "restricted land")
            {
                land = land with
                {
                    Name = "Restricted land",
                    IsBasicLand = false,
                    OracleText = "{T}: Add {G}. Spend this mana only to cast creature spells.",
                };
            }

            Add(seat, land, 26, scenario == "Living Plane" ? turn : 0).Tapped = scenario == "tapped land";
        }

        if (scenario is "unknown equipment" or "shroud")
        {
            Add(seat, new GoldfishCard
            {
                Name = "Unknown permanent",
                IsPermanent = true,
                Types = scenario == "unknown equipment" ? CardType.Equipment : CardType.Enchantment,
                OracleText = scenario == "shroud" ? "Creatures you control have shroud." : "",
            }, 27);
        }
    }

    /// <summary>Builds a creature with the required untap-loop role and printed ability.</summary>
    private static GoldfishCard Creature(string name, string oracleText) => new()
    {
        Name = name,
        IsPermanent = true,
        IsCreature = true,
        Types = CardType.Creature,
        OracleText = oracleText,
        Toughness = 1,
    };

    /// <summary>Places a fixture piece on the table with its specified permanent state.</summary>
    private static Permanent Add(TableGame.Seat seat, GoldfishCard card, int id, int turn = 0)
    {
        var permanent = new Permanent(card, id, turn, card.IsLand, false, card.IsCreature ? 1 : 0);
        seat.Player.Board.Add(permanent);
        return permanent;
    }
}
