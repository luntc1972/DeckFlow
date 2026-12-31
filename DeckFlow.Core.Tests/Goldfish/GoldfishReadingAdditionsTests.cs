using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Verifies the exact effects and activation and subtype options available to JSON readings.</summary>
public sealed class GoldfishReadingAdditionsTests
{
    private const string Fixture = "Reading Fixture";
    private const string UnknownLine = "Choose a color.";
    private const string Food = """{"kind":"food","trigger":"resolution","amount":3}""";
    private const string SacrificeDraw = """{"kind":"draw","trigger":"activation","amount":1,"manaCost":0,"taps":false,"sacrificesSource":true}""";
    private const string SacrificeFood = """{"kind":"food","trigger":"activation","amount":1,"manaCost":1,"taps":false,"sacrificesSource":true}""";
    private const string ElfToken = """{"kind":"tokens","trigger":"resolution","count":1,"power":1,"creatureType":"Elf"}""";

    /// <summary>Accepts the amount endpoints and rejects negative, fractional, and excessive exact amounts.</summary>
    [Theory]
    [InlineData("lifeLoss", "resolution", "", EffectKind.LifeLoss, "lose 10 life")]
    [InlineData("clue", "resolution", "", EffectKind.Investigate, "Clue")]
    [InlineData("food", "resolution", "", EffectKind.Food, "Food")]
    [InlineData("blood", "resolution", "", EffectKind.Blood, "Blood")]
    [InlineData("spellsCostLess", "continuous", ""","spells":"creature" """, EffectKind.SpellsCostLess, "creature")]
    [InlineData("scry", "resolution", "", EffectKind.Scry, "scry 10")]
    [InlineData("surveil", "resolution", "", EffectKind.Surveil, "surveil 10")]
    public void ExactAmountsAreWholeNumbersFromZeroToTen(
        string kind, string trigger, string extra, EffectKind expected, string description)
    {
        string EffectJson(string amount) => $$"""{"kind":"{{kind}}","trigger":"{{trigger}}","amount":{{amount}}{{extra}}}""";

        var zero = Assert.Single(Read(EffectJson("0")).Effects);
        Assert.Equal(expected, zero.Kind);
        Assert.Equal(0, zero.Amount);
        Assert.True(zero.FromReading);
        Assert.Null(zero.Approximation);

        GoldfishReading ten = Read(EffectJson("10"));
        Assert.Equal(10, Assert.Single(ten.Effects).Amount);
        Assert.Contains(description, GoldfishReadingDescription.Describe(ten), StringComparison.OrdinalIgnoreCase);

        foreach (string invalid in new[] { "-1", "1.5", "11" })
        {
            Refused(EffectJson(invalid), ".amount");
        }
    }

    /// <summary>Preserves the limits on reducers and source counters.</summary>
    [Fact]
    public void ReducersRequireContinuousAndActivatedSourceCountersRequireApproximation()
    {
        Refused("""{"kind":"spellsCostLess","trigger":"resolution","amount":1,"spells":"all"}""", "requires continuous");
        const string selfCounters = """{"kind":"selfCounters","trigger":"activation","amount":1,"manaCost":1,"taps":false}""";
        Refused(selfCounters, "requires an approximate reading");
        Assert.NotNull(Assert.Single(Read(selfCounters, approximate: true).Effects).Approximation);
    }

    /// <summary>Accepts exact source counters for each opponent trigger.</summary>
    [Theory]
    [InlineData("opponentDraws")]
    [InlineData("opponentSecondDraw")]
    [InlineData("opponentNoncreatureCast")]
    [InlineData("opponentSearches")]
    public void OpponentTriggersAllowExactSourceCounters(string trigger)
    {
        var effect = Assert.Single(Read($$"""{"kind":"selfCounters","trigger":"{{trigger}}","amount":1}""").Effects);

        Assert.Equal(EffectKind.SourceCounter, effect.Kind);
        Assert.Equal(GoldfishReadingReader.Triggers[trigger], effect.Trigger);
        Assert.Equal(1, effect.Amount);
        Assert.Null(effect.Approximation);
    }

    /// <summary>Requires an approximation for source counters at the start of a turn.</summary>
    [Fact]
    public void TurnStartSourceCountersRequireApproximation() =>
        Refused("""{"kind":"selfCounters","trigger":"turnStart","amount":1}""", "selfCounters requires an approximate reading");

    /// <summary>Accepts scry and surveil on each supported exact trigger except continuous.</summary>
    [Theory]
    [InlineData("scry")]
    [InlineData("surveil")]
    public void LibraryOrderingRequiresAnExactNoncontinuousTrigger(string kind)
    {
        foreach (var (name, trigger) in GoldfishReadingReader.Triggers)
        {
            string activation = trigger == Trigger.Activation ? ""","manaCost":1,"taps":false""" : "";
            string effect = $$"""{"kind":"{{kind}}","trigger":"{{name}}","amount":2{{activation}}}""";
            if (trigger == Trigger.Continuous || GoldfishEffects.RequiresApproximation(trigger))
            {
                Refused(effect, ".trigger");
            }
            else
            {
                Assert.Equal(trigger, Assert.Single(Read(effect).Effects).Trigger);
            }
        }

        Refused($$"""{"kind":"{{kind}}","trigger":"resolution","amount":1}""", "requires an exact reading", approximate: true);
    }

    /// <summary>Allows sacrificing the source as the entire cost, and defaults the option to false.</summary>
    [Fact]
    public void SacrificingTheSourceIsAnOptionalActivationCost()
    {
        GoldfishReading reading = Read(SacrificeDraw);
        Assert.True(Assert.Single(reading.Effects).SacrificesSource);
        Assert.Contains("sacrifice this permanent", GoldfishReadingDescription.Describe(reading));
        Assert.False(Assert.Single(Read(Food).Effects).SacrificesSource);

        const string explicitFalse = """{"kind":"food","trigger":"activation","amount":1,"manaCost":1,"taps":false,"sacrificesSource":false}""";
        Assert.False(Assert.Single(Read(explicitFalse).Effects).SacrificesSource);
        Refused(explicitFalse.Replace("\"manaCost\":1", "\"manaCost\":0"), ".manaCost");
        Refused(explicitFalse.Replace("false}", "\"false\"}"), "expected a boolean");
        Refused("""{"kind":"food","trigger":"resolution","amount":1,"sacrificesSource":false}""", "only activation accepts");
        Refused($"{SacrificeDraw},{explicitFalse}", "only one activated effect");
        Assert.Equal(2, Read($"{SacrificeDraw},{Food}").Effects.Count);
    }

    /// <summary>Rejects sacrifice costs that depend on keeping the source around.</summary>
    [Theory]
    [InlineData("""{"kind":"selfCounters","trigger":"activation","amount":1,"manaCost":0,"taps":false,"sacrificesSource":true}""", true)]
    [InlineData("""{"kind":"teamPump","trigger":"activation","amount":1,"duration":"lasting","excludesSource":false,"manaCost":0,"taps":false,"sacrificesSource":true}""", false)]
    [InlineData("""{"kind":"teamPump","trigger":"activation","amount":1,"duration":"until end of turn","excludesSource":true,"manaCost":0,"taps":false,"sacrificesSource":true}""", false)]
    public void SacrificeRefusesSourceCountersAndIncompatiblePumps(string effect, bool approximate) =>
        Refused(effect, ".sacrificesSource", approximate);

    /// <summary>Allows one properly capitalized subtype on tokens and pumps only.</summary>
    [Fact]
    public void CreatureTypeIsAnOptionalSingleSubtype()
    {
        Assert.Null(Assert.Single(Read(Food).Effects).CreatureType);
        Refused("""{"kind":"food","trigger":"resolution","amount":1,"creatureType":"Elf"}""", "only tokens and teamPump");
        foreach (string invalid in new[] { "", "elf", "Elf Warrior", "-Elf", "Elf-", "Elf''Warrior", "Elf2" })
        {
            Refused(ElfToken.Replace("Elf", invalid), ".creatureType");
        }

        Refused(ElfToken.Replace("\"Elf\"", "true"), ".creatureType");
        foreach (string valid in new[] { "Elf", "Assembly-Worker", "C'tan" })
        {
            GoldfishReading reading = Read(ElfToken.Replace("Elf", valid));
            Assert.Equal(valid, Assert.Single(reading.Effects).TokenSubtypes);
            Assert.Contains($"{valid} creature tokens", GoldfishReadingDescription.Describe(reading));
        }

        GoldfishReading pump = Read(ElfPump("resolution", "until end of turn"));
        Assert.Equal("Elf", Assert.Single(pump.Effects).CreatureType);
        Assert.Contains("other Elf creatures", GoldfishReadingDescription.Describe(pump));
    }

    /// <summary>Documents the new kinds, limits and options with executable examples.</summary>
    [Fact]
    public void BriefDocumentsTheAdditionsAndTheirExamples()
    {
        string brief = GoldfishReadingBrief.Build(Array.Empty<GoldfishCard>(), []);
        foreach (string addition in new[] { "lifeLoss", "clue", "food", "blood", "spellsCostLess", "scry", "surveil",
            "sacrificesSource", "creatureType", "0 to 10", "noncreature, nonland card that makes no mana", "approximate-only" })
        {
            Assert.Contains(addition, brief);
        }

        string examples = brief.Split("```json", StringSplitOptions.None)[1].Split("```", StringSplitOptions.None)[0];
        GoldfishReadingResult result = GoldfishReadingReader.Read(examples);
        Assert.Empty(result.Errors);
        Assert.Contains(result.Readings, reading => reading.IsExact && reading.Effects.Any(effect => effect.Kind == EffectKind.Food));
        Assert.Contains(result.Readings, reading => reading.Effects.Any(effect => effect.Kind == EffectKind.Scry));
        Assert.Contains(result.Readings, reading => reading.Effects.Any(effect => effect.SacrificesSource));
        Assert.Contains(result.Readings, reading => reading.Effects.Any(effect => effect.TokenSubtypes == "Elf"));
    }

    /// <summary>Resolves exact life loss and the three artifact token effects.</summary>
    [Fact]
    public void ExactLifeLossFoodClueAndBloodResolveInGame()
    {
        var foodAndLife = ReadCard(Food + """,{"kind":"lifeLoss","trigger":"resolution","amount":2}""", "Food and life");
        var clueAndBlood = ReadCard(
            """{"kind":"clue","trigger":"resolution","amount":2},{"kind":"blood","trigger":"resolution","amount":1}""", "Clue and Blood");
        GoldfishGame game = Game(Deck([Blank], [foodAndLife, clueAndBlood]));
        GoldfishPlayer player = game.Player!;
        player.Open();
        double life = game.Life;

        player.Resolve(Id(player, foodAndLife.Name));
        player.Resolve(Id(player, clueAndBlood.Name));

        Assert.Equal(life - 2, game.Life);
        Assert.Equal(3, player.TokenCount(GoldfishTokenType.Food));
        Assert.Equal(2, player.TokenCount(GoldfishTokenType.Clue));
        Assert.Equal(1, player.TokenCount(GoldfishTokenType.Blood));
    }

    /// <summary>Applies the new exact discount to the selected spells while the source remains in play.</summary>
    [Fact]
    public void ExactReducerMakesOnlyMatchingSpellsCheaper()
    {
        var reducer = ReadCard("""{"kind":"spellsCostLess","trigger":"continuous","amount":2,"spells":"creature"}""");
        var creature = Creature("Elf", "Elf") with { CastingCost = new Cost { Generic = 3 } };
        var spell = Spell("Other spell", 3);
        GoldfishPlayer player = Open(Deck([Blank], [reducer, creature, spell]));
        int creatureId = Id(player, creature.Name);

        Assert.Equal(3, player.CostToPay(creatureId, out _).Generic);
        player.Resolve(Id(player, reducer.Name));
        Assert.Equal(1, player.CostToPay(creatureId, out _).Generic);
        Assert.Equal(3, player.CostToPay(Id(player, spell.Name), out _).Generic);
        player.Remove(Assert.Single(player.Board));
        Assert.Equal(3, player.CostToPay(creatureId, out _).Generic);
    }

    /// <summary>Mills the unwanted card regardless of its position and leaves the wanted card on top.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SurveilTwoKeepsTheWantedCardInEitherOrder(bool wantedOnTop)
    {
        var source = ReadCard("""{"kind":"surveil","trigger":"resolution","amount":2}""");
        GoldfishPlayer player = Open(Deck([Blank], [source, Spell("Wanted", 2), Blank with { Name = "Unwanted" }]));
        int wanted = Id(player, "Wanted");
        int unwanted = Id(player, "Unwanted");
        ArrangeLibrary(player, wantedOnTop ? [wanted, unwanted] : [unwanted, wanted]);

        player.Resolve(Id(player, source.Name));

        Assert.Equal(wanted, player.TopCard);
        Assert.Equal(new[] { unwanted }, player.Graveyard);
        player.Hand.Remove(wanted);
        player.Draw(1);
        Assert.Equal(wanted, player.Hand[^1]);
    }

    /// <summary>Keeps the wanted card on top and moves the unwanted card below cards outside the scry.</summary>
    [Fact]
    public void ScryTwoMovesTheUnwantedCardToTheBottom()
    {
        var source = ReadCard("""{"kind":"scry","trigger":"resolution","amount":2}""");
        GoldfishPlayer player = Open(Deck([Blank], [source, Spell("Wanted", 2), Blank with { Name = "Unwanted" }, Land]));
        int wanted = Id(player, "Wanted");
        int unwanted = Id(player, "Unwanted");
        ArrangeLibrary(player, unwanted, wanted, Id(player, Land.Name));

        player.Resolve(Id(player, source.Name));

        Assert.Equal(unwanted, player.Library[0]);
        Assert.Empty(player.Graveyard);
        player.Hand.Remove(wanted);
        player.Draw(1);
        Assert.Equal(wanted, player.Hand[^1]);
    }

    /// <summary>Preserves the native land's single-card choice and limits the look to the cards remaining.</summary>
    [Theory]
    [InlineData("surveil", 1, false)]
    [InlineData("surveil", 1, true)]
    [InlineData("surveil", 2, false)]
    [InlineData("scry", 2, false)]
    public void LibraryOrderingHandlesOneCardRemaining(string kind, int amount, bool shippedLand)
    {
        var source = shippedLand
            ? GoldfishShippedRuleTests.ShippedCard("Shadowy Backstreet")
            : ReadCard($$"""{"kind":"{{kind}}","trigger":"resolution","amount":{{amount}}}""");
        GoldfishPlayer player = Open(Deck([Blank], [source, Blank with { Name = "Unwanted" }]));
        int unwanted = Id(player, "Unwanted");
        ArrangeLibrary(player, unwanted);

        Action<int> play = shippedLand ? id => player.EnterLand(id) : id => player.Resolve(id);
        play(Id(player, source.Name));

        if (kind == "surveil")
        {
            Assert.Equal(-1, player.TopCard);
            Assert.Equal(new[] { unwanted }, player.Graveyard);
        }
        else
        {
            Assert.Equal(unwanted, player.TopCard);
            Assert.Empty(player.Graveyard);
        }
    }

    /// <summary>Each shipped land orders exactly one card on its own entry.</summary>
    [Theory]
    [InlineData("The Grey Havens", false, false)]
    [InlineData("Temple of Enlightenment", true, false)]
    [InlineData("Temple of Mystery", true, false)]
    [InlineData("Temple of Plenty", true, false)]
    [InlineData("Shadowy Backstreet", true, true)]
    [InlineData("Thundering Falls", true, true)]
    public void ShippedLandOrdersOneOnEntry(string name, bool tapped, bool surveil)
    {
        GoldfishCard source = GoldfishShippedRuleTests.ShippedCard(name);
        GoldfishDeck deck = Deck([Blank], [source, Blank with { Name = "First" }, Blank with { Name = "Second" }, Land]);
        Assert.Null(source.SimulationNote);
        Assert.True(new GoldfishDeckFacts(deck).HasLandModels);
        Assert.Equal(1, GoldfishPolicy.Threat(source));
        GoldfishPlayer player = Open(deck);
        int first = Id(player, "First");
        int second = Id(player, "Second");
        ArrangeLibrary(player, first, second, Id(player, Land.Name));

        player.EnterLand(Id(player, name));
        player.EnterLand(Id(player, Land.Name));

        Assert.Equal(tapped, OnBoard(player, name).Tapped);
        Assert.Equal(second, player.TopCard);
        if (surveil)
        {
            Assert.Equal(first, Assert.Single(player.Graveyard));
            Assert.Equal(2, player.Library.Length);
        }
        else
        {
            Assert.Empty(player.Graveyard);
            Assert.Equal(first, player.Library[0]);
            Assert.Equal(3, player.Library.Length);
        }
    }

    /// <summary>A new land listens only to its own entry regardless of whether it is tapped.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void JsonLandEntryPlaysForANameWithNoModel(bool tapped)
    {
        var land = ReadCard("""{"kind":"lifeGain","trigger":"landEnters","amount":2}""", "Fixture Grove", "Land");
        Assert.Null(land.SimulationNote);
        GoldfishPlayer player = Open(Deck([Blank], [land, Land]));
        double life = player.Driver.Life;

        player.EnterLand(Id(player, land.Name), forceTapped: tapped);
        player.EnterLand(Id(player, Land.Name));

        Assert.Equal(life + 2, player.Driver.Life);
    }

    /// <summary>A new spell listener works with only a JSON rule and ignores nonspells and other spell types.</summary>
    [Fact]
    public void JsonMagecraftPlaysForANameWithNoModel()
    {
        var listener = ReadCard("""{"kind":"lifeGain","trigger":"magecraft","amount":2}""", "Fixture Scribe");
        var spell = Spell("Fixture Sorcery", 0) with { Types = CardType.Sorcery };
        GoldfishDeck deck = Deck([Blank], [listener, spell, Spell("Other spell", 0)]);
        Assert.Null(listener.SimulationNote);
        Assert.True(new GoldfishDeckFacts(deck).HasRalModels);
        Assert.Equal(2, GoldfishPolicy.Threat(listener));
        GoldfishPlayer player = Open(deck);
        double life = player.Driver.Life;

        player.Resolve(Id(player, listener.Name));
        Assert.True(player.Cast(Id(player, "Other spell")));
        Assert.Equal(life, player.Driver.Life);
        Assert.True(player.Cast(Id(player, spell.Name)));
        Assert.Equal(life + 2, player.Driver.Life);
    }

    /// <summary>A magecraft effect with no inherent threat still gives its card a threat of one.</summary>
    [Fact]
    public void JsonMagecraftHasMinimumThreat()
    {
        var listener = ReadCard("""{"kind":"scry","trigger":"magecraft","amount":1}""", "Fixture Scryer");
        var nonlistener = ReadCard("""{"kind":"scry","trigger":"resolution","amount":1}""", listener.Name);

        Assert.Null(listener.SimulationNote);
        Assert.Equal(0, GoldfishPolicy.Threat(nonlistener));
        Assert.Equal(1, GoldfishPolicy.Threat(listener));
    }

    /// <summary>A card needs a land type to listen for its own land entry.</summary>
    [Fact]
    public void LandEntersIsRefusedForNonland()
    {
        var deck = Profile(Card(Fixture, "Artifact", UnknownLine));
        var readings = GoldfishReadingReader.Read(Json("""{"kind":"draw","trigger":"landEnters","amount":1}"""));
        Assert.Empty(readings.Errors);

        var application = GoldfishReadingApplicator.Apply(deck, readings);

        Assert.Empty(application.AppliedReadings);
        Assert.Contains("landEnters, which requires a land card", Assert.Single(application.Warnings));
    }

    /// <summary>Event triggers cannot have activation costs.</summary>
    [Theory]
    [InlineData("landEnters", "\"manaCost\":1")]
    [InlineData("landEnters", "\"taps\":true")]
    [InlineData("landEnters", "\"sacrificesSource\":true")]
    [InlineData("magecraft", "\"manaCost\":1")]
    [InlineData("magecraft", "\"taps\":true")]
    [InlineData("magecraft", "\"sacrificesSource\":true")]
    [InlineData("opponentDraws", "\"manaCost\":1")]
    [InlineData("opponentDraws", "\"taps\":true")]
    [InlineData("opponentDraws", "\"sacrificesSource\":true")]
    [InlineData("opponentSecondDraw", "\"manaCost\":1")]
    [InlineData("opponentSecondDraw", "\"taps\":true")]
    [InlineData("opponentSecondDraw", "\"sacrificesSource\":true")]
    [InlineData("opponentNoncreatureCast", "\"manaCost\":1")]
    [InlineData("opponentNoncreatureCast", "\"taps\":true")]
    [InlineData("opponentNoncreatureCast", "\"sacrificesSource\":true")]
    public void NewEventTriggerRefusesAnActivationCost(string trigger, string cost) =>
        Refused($$"""{"kind":"draw","trigger":"{{trigger}}","amount":1,{{cost}}}""", "do not accept activation costs");

    /// <summary>Preserves the order of both the milled cards and the cards that stay on top.</summary>
    [Fact]
    public void SurveilKeepsBothGroupsInOriginalOrder()
    {
        var source = ReadCard("""{"kind":"surveil","trigger":"resolution","amount":4}""");
        GoldfishPlayer player = Open(Deck([Blank],
            [source, Spell("Keep first", 1), Spell("Keep second", 1), Blank with { Name = "Mill first" }, Blank with { Name = "Mill second" }]));
        int keepFirst = Id(player, "Keep first");
        int keepSecond = Id(player, "Keep second");
        int millFirst = Id(player, "Mill first");
        int millSecond = Id(player, "Mill second");
        ArrangeLibrary(player, keepFirst, millFirst, keepSecond, millSecond);

        player.Resolve(Id(player, source.Name));

        Assert.Equal(new[] { millFirst, millSecond }, player.Graveyard);
        Assert.Equal(new[] { keepSecond, keepFirst }, player.Library.ToArray());
    }

    /// <summary>Refuses sacrifice on protected card classes through both applicator entry points.</summary>
    [Theory]
    [InlineData("creature")]
    [InlineData("land")]
    [InlineData("land face")]
    [InlineData("permanent mana")]
    [InlineData("conditional mana")]
    [InlineData("sacrifice mana")]
    [InlineData("land mana")]
    public void SacrificeReadingLeavesProtectedCardsUnchanged(string restriction)
    {
        GoldfishCard original = Profile(Card(Fixture, "Artifact", UnknownLine)).Library.Single(card => card.Name == Fixture);
        var mana = new Mana(ManaColor.Colorless, 1);
        GoldfishCard card = restriction switch
        {
            "creature" => original with { IsCreature = true },
            "land" => original with { IsLand = true },
            "land face" => original with { HasLandFace = true },
            "permanent mana" => original with { PermanentMana = mana },
            "conditional mana" => original with { ConditionalMana = ManaCondition.Metalcraft },
            "sacrifice mana" => original with { SacrificeMana = mana },
            "land mana" => original with { LandMana = mana },
            _ => throw new ArgumentOutOfRangeException(nameof(restriction)),
        };
        GoldfishDeck deck = Deck([Blank], [card]);
        GoldfishReadingResult result = GoldfishReadingReader.Read(Json(SacrificeDraw));
        Assert.Empty(result.Errors);
        var user = GoldfishReadingApplicator.Apply(deck, result);
        var shipped = GoldfishReadingApplicator.ApplyShipped(deck, result.Readings.ToLookup(reading => reading.Card));

        foreach (GoldfishReadingApplication application in new[] { user, shipped })
        {
            Assert.Empty(application.AppliedReadings);
            Assert.Contains("cannot use sacrificesSource", Assert.Single(application.Warnings));
            Assert.Same(card, application.Deck.Library[0]);
        }
    }

    /// <summary>Spends the source once even when sacrificing it is the only activation cost.</summary>
    [Fact]
    public void SacrificeOnlyActivationRunsOnce()
    {
        var source = ReadCard(SacrificeDraw);
        GoldfishPlayer player = Open(Deck([Blank], [source]));
        int id = Id(player, source.Name);
        player.Resolve(id);
        int hand = player.Hand.Count;

        player.Policy.Activate();
        player.Policy.Activate();

        Assert.Equal(hand + 1, player.Hand.Count);
        Assert.Contains(id, player.Graveyard);
        Assert.Empty(player.Board);
    }

    /// <summary>Records the sacrificed source before the card milled by the activation.</summary>
    [Fact]
    public void SacrificeActivationRecordsSourceBeforeSurveiledCard()
    {
        var source = ReadCard("""{"kind":"surveil","trigger":"activation","amount":1,"manaCost":0,"taps":false,"sacrificesSource":true}""");
        GoldfishPlayer player = Open(Deck([Blank], [source, Blank with { Name = "Unwanted" }]));
        int sourceId = Id(player, source.Name);
        int unwanted = Id(player, "Unwanted");
        ArrangeLibrary(player, unwanted);
        player.Resolve(sourceId);

        player.Policy.Activate();

        Assert.Equal(new[] { sourceId, unwanted }, player.Graveyard);
    }

    /// <summary>Protects commanders, deck combo pieces and tokens from self-sacrifice.</summary>
    [Theory]
    [InlineData("commander")]
    [InlineData("combo piece")]
    [InlineData("token")]
    public void SacrificeActivationSkipsProtectedSourcesWithoutSpendingMana(string protectedSource)
    {
        var source = ReadCard(SacrificeFood);
        GoldfishCombo[] combos = protectedSource == "combo piece" ? [new([source.Name, "Partner"], GoldfishComboResult.Win)] : [];
        GoldfishPlayer player = Open(Deck(protectedSource == "commander" ? [source] : [Blank],
            protectedSource == "commander" ? [] : [source, Spell("Partner", 1)], combos));
        if (protectedSource == "token")
        {
            player.Board.Add(new GoldfishPlayer.Permanent(source, -1, 0, false, false, 0));
        }
        else
        {
            player.Resolve(Id(player, source.Name));
        }

        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        player.Policy.Activate();

        Assert.Single(player.Board, permanent => permanent.Card == source);
        Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));
        Assert.True(player.Mana.Pay(new Cost { Generic = 1 }, spend: false));
    }

    /// <summary>Excludes the source during mana payment even if it has acquired a mana ability.</summary>
    [Fact]
    public void SacrificeSourceCannotPayItsOwnManaCost()
    {
        var source = ReadCard(SacrificeFood) with { PermanentMana = new Mana(ManaColor.Colorless, 1) };
        GoldfishPlayer player = Open(Deck([Blank], [source]));
        int id = Id(player, source.Name);
        player.Resolve(id);
        var permanent = Assert.Single(player.Board);

        player.Policy.Activate();
        Assert.False(permanent.Removed);
        Assert.False(permanent.Tapped);
        Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));

        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        player.Policy.Activate();

        Assert.True(permanent.Removed);
        Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
    }

    /// <summary>Routes a sacrificed artifact through the existing leaving and graveyard effects.</summary>
    [Fact]
    public void SacrificeRunsTheArtifactsLeavingEffect()
    {
        var source = ReadCard(SacrificeFood) with { Name = "U.S.S. Enterprise-C, Time-Tossed" };
        GoldfishPlayer player = Open(Deck([Blank], [source, Spell("Original hand", 1), Spell("New hand", 1)]));
        int id = Id(player, source.Name);
        player.Resolve(id);
        int original = Id(player, "Original hand");
        int replacement = Id(player, "New hand");
        player.Hand.Clear();
        player.Hand.Add(original);
        ArrangeLibrary(player, replacement);
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));

        player.Policy.Activate();

        Assert.Equal(replacement, Assert.Single(player.Hand));
        Assert.Contains(original, player.Graveyard);
        Assert.Contains(id, player.Graveyard);
        Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
    }

    /// <summary>Stops the ability when Treasure payment eliminates the pilot or removes the source.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SacrificeActivationStopsWhenManaPaymentEndsPlayOrRemovesTheSource(bool removesSource)
    {
        var source = ReadCard(SacrificeFood.Replace("\"taps\":false", "\"taps\":true"));
        var listener = new Effect(removesSource ? EffectKind.Echo : EffectKind.Draw, Trigger.TokenSacrificed, 1)
        {
            TokenType = GoldfishTokenType.Treasure,
        };
        source = source with { Effects = [.. source.Effects, listener] };
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [source]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
        GoldfishPlayer player = game.Seats[0].Player;
        player.Open();
        ArrangeLibrary(player);
        var permanent = new GoldfishPlayer.Permanent(source, Id(player, source.Name), 0, false, false, 0,
            ownerTurns: player.Driver.OwnTurns - 1);
        player.Board.Add(permanent);
        player.MakeTokens(GoldfishTokenType.Treasure, 1);

        player.Policy.Activate();

        Assert.Equal(0, player.TokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));
        Assert.False(permanent.Tapped);
        Assert.Equal(removesSource, permanent.Removed);
        Assert.Equal(!removesSource, player.Driver.Finished);
    }

    /// <summary>Keeps a one-use draw out of repeatable mana-combo payoff selection.</summary>
    [Fact]
    public void SacrificeCannotPayOffARepeatableManaCombo()
    {
        var source = ReadCard(SacrificeDraw);
        var combo = new GoldfishCombo(["Other"], GoldfishComboResult.Mana);
        Effect effect = Assert.Single(source.Effects);
        Assert.Single(combo.Payoffs([source with { Effects = [effect with { SacrificesSource = false }] }]));
        Assert.Empty(combo.Payoffs([source]));
    }

    /// <summary>Filters the three kinds of pumps by subtype, including typed tokens and changelings.</summary>
    [Theory]
    [InlineData("resolution", "until end of turn")]
    [InlineData("resolution", "lasting")]
    [InlineData("continuous", "lasting")]
    public void ElfPumpsAffectElvesAndChangelingsButExcludeTheSource(string trigger, string duration)
    {
        var source = ReadCard(ElfPump(trigger, duration), "Elf source", "Creature — Elf") with { Power = 1 };
        var tokenMaker = ReadCard(ElfToken, "Elf maker");
        var elf = Creature("Elf ally", "Elf");
        var changeling = Creature("Changeling ally", "Shapeshifter") with { OracleText = "Changeling (This card is every creature type.)" };
        var human = Creature("Human ally", "Human");
        GoldfishPlayer player = Open(Deck([Blank], [source, tokenMaker, elf, changeling, human]));
        foreach (GoldfishCard card in new[] { elf, changeling, human, tokenMaker, source })
        {
            player.Resolve(Id(player, card.Name));
        }

        var token = Assert.Single(player.Board, permanent => permanent.Id < 0);
        Assert.Equal(new[] { "Elf" }, token.Card.CreatureSubtypes);
        Assert.Equal(3, GoldfishEffects.Power(player, token));
        Assert.Equal(3, GoldfishEffects.Power(player, OnBoard(player, elf.Name)));
        Assert.Equal(3, GoldfishEffects.Power(player, OnBoard(player, changeling.Name)));
        Assert.Equal(1, GoldfishEffects.Power(player, OnBoard(player, human.Name)));
        Assert.Equal(1, GoldfishEffects.Power(player, OnBoard(player, source.Name)));
    }

    /// <summary>Preserves Winota's Human and changeling classification.</summary>
    [Fact]
    public void WinotaStillTreatsHumansAndChangelingsAsHumans()
    {
        Assert.True(GoldfishWinota.IsHuman(Creature("Human", "Human")));
        Assert.True(GoldfishWinota.IsHuman(Creature("Changeling", "Shapeshifter") with { OracleText = "Changeling" }));
        Assert.False(GoldfishWinota.IsHuman(Creature("Elf", "Elf")));
    }

    /// <summary>Casts an otherwise unmodeled Food artifact in the pilot's normal turn loop.</summary>
    [Fact]
    public void PilotCastsAnArtifactWithOnlyAnExactFoodReading()
    {
        var banquet = ReadCard(Food, "Bag End Banquet", line: "When this artifact enters, create three Food tokens.");
        GoldfishGame game = Game(Deck([Blank], [banquet, Land]));

        game.Play();

        Assert.NotNull(OnBoard(game.Player!, banquet.Name));
        Assert.Equal(3, game.Player!.TokenCount(GoldfishTokenType.Food));
    }

    /// <summary>Gives the new useful readings a cast score and preserves native and harmful scores.</summary>
    [Theory]
    [InlineData("food", EffectKind.Food)]
    [InlineData("clue", EffectKind.Investigate)]
    [InlineData("blood", EffectKind.Blood)]
    [InlineData("scry", EffectKind.Scry)]
    [InlineData("surveil", EffectKind.Surveil)]
    [InlineData("lifeLoss", EffectKind.LifeLoss)]
    public void HelpfulExactReadingsRaiseScoreWithoutChangingNativeEffects(string kind, EffectKind effectKind)
    {
        var reading = ReadCard($$"""{"kind":"{{kind}}","trigger":"resolution","amount":1}""");
        var native = reading with
        {
            Name = "Native",
            Effects = [new Effect(effectKind, Trigger.Resolution, 1)],
        };
        GoldfishPlayer player = Open(Deck([Blank], [reading, native]));

        Assert.Equal(effectKind == EffectKind.LifeLoss ? 0 : 1, player.Policy.Score(Id(player, reading.Name), reading));
        Assert.Equal(0, player.Policy.Score(Id(player, native.Name), native));
    }

    /// <summary>Declines a lethal exact entry cost and pays it when there is enough life.</summary>
    [Theory]
    [InlineData(5, false)]
    [InlineData(20, true)]
    public void ExactEntryLifeLossAffectsArtifactCastAffordability(int life, bool canCast)
    {
        var card = ReadCard("""
            {"kind":"lifeLoss","trigger":"resolution","amount":5},
            {"kind":"draw","trigger":"resolution","amount":1}
            """);
        GoldfishPlayer player = Open(Deck([Blank], [card]));
        var game = (GoldfishGame)player.Driver;
        game.Life = life;
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));

        Assert.Equal(canCast, player.Cast(Id(player, card.Name)));
        Assert.Equal((double)(canCast ? life - 5 : life), game.Life);
        Assert.Equal(canCast, player.Board.Any(permanent => permanent.Card.Name == card.Name));
    }

    /// <summary>Casts a permanent at exactly the amount of life its native entry effect will cost.</summary>
    [Fact]
    public void NativeEntryLifeLossDoesNotPreventArtifactCastAtFiveLife()
    {
        GoldfishDeck deck = Profile(Card(Fixture, "Artifact", "When this artifact enters, you lose 5 life.", "{1}", 1));
        GoldfishCard card = Assert.Single(deck.Library, card => card.Name == Fixture);
        Effect effect = Assert.Single(card.Effects);
        Assert.Equal(EffectKind.LifeLoss, effect.Kind);
        Assert.False(effect.FromReading);

        GoldfishPlayer player = Open(Deck([Blank], [card]));
        var game = (GoldfishGame)player.Driver;
        game.Life = 5;
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));

        Assert.True(player.Cast(Id(player, card.Name)));
        Assert.Equal(0d, game.Life);
        Assert.Contains(player.Board, permanent => permanent.Card.Name == card.Name);
    }

    /// <summary>Rejects a sacrifice activation on artifacts with name-modelled mana.</summary>
    [Theory]
    [InlineData("Pentad Prism")]
    [InlineData("Springleaf Drum")]
    public void SacrificeRefusesNameModelledManaMakers(string name)
    {
        GoldfishDeck deck = Profile(Card(name, "Artifact", UnknownLine, "{1}", 1));

        GoldfishReadingApplication application = GoldfishReadingApplicator.Apply(
            deck, GoldfishReadingReader.Read(Json(SacrificeDraw, name)));

        Assert.Contains("the simulator already plays it", Assert.Single(application.Warnings));
        Assert.Empty(application.AppliedReadings);
        Assert.Same(deck, application.Deck);
    }

    /// <summary>Requires an untapped source and taps it before it leaves.</summary>
    [Fact]
    public void SacrificeActivationWithTapCostRequiresAnUntappedSource()
    {
        var card = ReadCard("""{"kind":"food","trigger":"activation","amount":1,"manaCost":0,"taps":true,"sacrificesSource":true}""");
        GoldfishPlayer player = Open(Deck([Blank], [card]));
        player.Resolve(Id(player, card.Name), entersTapped: true);
        var permanent = OnBoard(player, card.Name);

        player.Policy.Activate();

        Assert.False(permanent.Removed);
        Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));

        permanent.Tapped = false;
        player.Policy.Activate();

        Assert.True(permanent.Tapped);
        Assert.True(permanent.Removed);
        Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
    }

    /// <summary>Uses Ulamog's graveyard reset to distinguish one mill batch from separate mill calls.</summary>
    [Fact]
    public void SurveilMillsAllUnwantedCardsInOneBatch()
    {
        var source = ReadCard("""{"kind":"surveil","trigger":"resolution","amount":2}""");
        var ulamog = Blank with { Name = "Ulamog, the Infinite Gyre" };
        var unwanted = Blank with { Name = "Unwanted" };
        var manaModel = Blank with { Name = "Pentad Prism" };
        GoldfishPlayer player = Open(Deck([Blank], [source, ulamog, unwanted, manaModel]));
        ArrangeLibrary(player, Id(player, ulamog.Name), Id(player, unwanted.Name));

        player.Resolve(Id(player, source.Name));

        Assert.Empty(player.Library.ToArray());
        Assert.Empty(player.Graveyard);
    }

    /// <summary>Preserves the current scores of zero-amount exact effects.</summary>
    [Theory]
    [InlineData("draw", 500)]
    [InlineData("food", 0)]
    public void ZeroAmountExactEffectsKeepTheirPolicyScores(string kind, int expected)
    {
        var card = ReadCard($$"""{"kind":"{{kind}}","trigger":"resolution","amount":0}""");
        GoldfishPlayer player = Open(Deck([Blank], [card]));

        Assert.Equal(expected, player.Policy.Score(Id(player, card.Name), card));
    }

    /// <summary>Applies the same additions through the profiler's shipped-rule path.</summary>
    [Theory]
    [InlineData("""{"kind":"lifeLoss","trigger":"resolution","amount":2}""", EffectKind.LifeLoss)]
    [InlineData("""{"kind":"clue","trigger":"resolution","amount":1}""", EffectKind.Investigate)]
    [InlineData(Food, EffectKind.Food)]
    [InlineData("""{"kind":"blood","trigger":"resolution","amount":1}""", EffectKind.Blood)]
    [InlineData("""{"kind":"spellsCostLess","trigger":"continuous","amount":1,"spells":"all"}""", EffectKind.SpellsCostLess)]
    [InlineData("""{"kind":"scry","trigger":"resolution","amount":2}""", EffectKind.Scry)]
    [InlineData("""{"kind":"surveil","trigger":"resolution","amount":2}""", EffectKind.Surveil)]
    [InlineData(SacrificeDraw, EffectKind.Draw)]
    [InlineData(ElfToken, EffectKind.Tokens)]
    [InlineData("""{"kind":"teamPump","trigger":"continuous","amount":2,"duration":"lasting","excludesSource":true,"creatureType":"Elf"}""",
        EffectKind.TeamPump)]
    public void ShippedRulesApplyTheNewEffectsAndOptions(string json, EffectKind expected)
    {
        GoldfishDeck deck = GoldfishCardProfiler.Profile(
            [
                new DeckCardEntry { Card = Card(Fixture, "Artifact", UnknownLine, "{1}", 1), Quantity = 1 },
                new DeckCardEntry
                {
                    Card = Card("Forest", "Basic Land — Forest", "({T}: Add {G}.)") with { ProducedMana = ["G"] },
                    Quantity = 59,
                },
                new DeckCardEntry { Card = Card("Commander", "Legendary Creature — Dog", "", "{W}", 1), Quantity = 1, IsCommander = true },
            ],
            combos: null, ruleText: Json(json));

        GoldfishCard card = Assert.Single(deck.Library, card => card.Name == Fixture);
        Effect effect = Assert.Single(card.Effects);
        Assert.Equal(expected, effect.Kind);
        Assert.Equal(Assert.Single(Read(json).Effects), effect);
        if (expected == EffectKind.Food)
        {
            GoldfishPlayer player = Open(deck);
            player.Resolve(Id(player, Fixture));
            Assert.Equal(3, player.TokenCount(GoldfishTokenType.Food));
        }
    }

    /// <summary>Builds an Elf pump for the selected timing and duration.</summary>
    private static string ElfPump(string trigger, string duration) =>
        $$"""{"kind":"teamPump","trigger":"{{trigger}}","amount":2,"duration":"{{duration}}","excludesSource":true,"creatureType":"Elf"}""";

    /// <summary>Wraps effects as a single reading with the requested outcome.</summary>
    private static string Json(string effects, string card = Fixture, string line = UnknownLine, bool approximate = false)
    {
        string outcome = approximate ? """ "approximate","reason":"The outcome varies." """ : """ "effects" """;
        return $$"""[{"card":"{{card}}","line":"{{line}}","outcome":{{outcome}},"effects":[{{effects}}]}]""";
    }

    /// <summary>Reads and validates an effect fixture.</summary>
    private static GoldfishReading Read(string effects, bool approximate = false)
    {
        GoldfishReadingResult result = GoldfishReadingReader.Read(Json(effects, approximate: approximate));
        Assert.Empty(result.Errors);
        return Assert.Single(result.Readings);
    }

    /// <summary>Verifies a malformed or unsupported reading fails with the expected message.</summary>
    private static void Refused(string effect, string message, bool approximate = false)
    {
        GoldfishReadingResult result = GoldfishReadingReader.Read(Json(effect, approximate: approximate));
        Assert.Empty(result.Readings);
        Assert.Contains(message, Assert.Single(result.Errors));
    }

    /// <summary>Profiles a fixture card and applies the supplied JSON reading.</summary>
    private static GoldfishCard ReadCard(string effects, string name = Fixture, string type = "Artifact", string line = UnknownLine)
    {
        GoldfishDeck deck = Profile(Card(name, type, line, "{1}", 1) with { Power = "1" });
        GoldfishReadingResult result = GoldfishReadingReader.Read(Json(effects, name, line));
        Assert.Empty(result.Errors);
        GoldfishReadingApplication application = GoldfishReadingApplicator.Apply(deck, result);
        Assert.Empty(application.Warnings);
        Assert.Single(application.AppliedReadings);
        return Assert.Single(application.Deck.Library, card => card.Name == name);
    }

    /// <summary>Creates an ordinary one-power creature with the specified subtype.</summary>
    private static GoldfishCard Creature(string name, string type) => Spell(name, 1) with
    {
        Types = CardType.Creature,
        IsCreature = true,
        IsPermanent = true,
        Power = 1,
        CreatureSubtypes = [type],
    };

    /// <summary>Creates a game with deterministic opening cards and library order.</summary>
    private static GoldfishGame Game(GoldfishDeck deck) =>
        new(deck, null, 1, 0, null, new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });

    /// <summary>Opens a deterministic fixture for isolated player actions.</summary>
    private static GoldfishPlayer Open(GoldfishDeck deck)
    {
        GoldfishPlayer player = Game(deck).Player!;
        player.Open();
        return player;
    }

    /// <summary>Locates the unique slot for a named card.</summary>
    private static int Id(GoldfishPlayer player, string name) =>
        Enumerable.Range(0, player.Cards.Count).Single(id => player.Card(id).Name == name);

    /// <summary>Locates a named permanent on the battlefield.</summary>
    private static GoldfishPlayer.Permanent OnBoard(GoldfishPlayer player, string name) =>
        Assert.Single(player.Board, permanent => permanent.Card.Name == name);

    /// <summary>Sets an exact remaining library without creating unrelated graveyard entries.</summary>
    private static void ArrangeLibrary(GoldfishPlayer player, params int[] fromTop)
    {
        while (player.TopCard >= 0)
        {
            player.RemoveTop();
        }

        foreach (int id in fromTop.Reverse())
        {
            player.PutOnTop(id);
        }
    }
}
