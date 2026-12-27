using System;

using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.Manabase;

using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Phase 2 (plan-presence): <see cref="PlanRoleClassifier"/> — the pure 3-source role resolver
/// (crowd categories → combo piece → oracle-text heuristic, first-hit-wins). The I/O that fetches
/// categories and the combo set lives in the service; this tests the pure decision. Counter handling
/// is mode-dependent: a pure counterspell earns Interaction only in cEDH.
/// </summary>
public sealed class PlanRoleClassifierTests
{
    [Theory]
    [InlineData("Polluted Delta", "Land", "{T}, Pay 1 life, Sacrifice this land: Search your library for an Island or Swamp card, put it onto the battlefield, then shuffle.", null)]
    [InlineData("Evolving Wilds", "Land", "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle.", "Tutor")]
    [InlineData("Evolving Wilds", "Land", "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle.", null)]
    [InlineData("Cabaretti Courtyard", "Land", "When this land enters, sacrifice it. When you do, search your library for a basic Mountain, Forest, or Plains card, put it onto the battlefield tapped, then shuffle and you gain 1 life.", null)]
    [InlineData("Krosan Verge", "Land", "This land enters tapped.\n{T}: Add {C}.\n{2}, {T}, Sacrifice this land: Search your library for a Forest card and a Plains card, put them onto the battlefield tapped, then shuffle.", null)]
    [InlineData("Misty Rainforest", "Land", "{T}, Pay 1 life, Sacrifice this land: Search your library for a Forest or Island card, put it onto the battlefield, then shuffle.", "Tutor")]
    [InlineData("Myriad Landscape", "Land", "This land enters tapped.\n{T}: Add {C}.\n{2}, {T}, Sacrifice this land: Search your library for up to two basic land cards that share a land type, put them onto the battlefield tapped, then shuffle.", "Tutor")]
    public void Classify_LandOnlyFetchLand_DoesNotEarnTutorCombo(string name, string typeLine, string oracle, string? category)
    {
        CardFact fact = Fact(typeLine, oracle, name);
        PlanRole roles = PlanRoleClassifier.Classify(fact, category is null ? [] : [category], isComboPiece: false, ManabaseMode.Cedh);

        Assert.False(roles.HasFlag(PlanRole.TutorCombo));
    }

    [Fact]
    public void Classify_AdventureTutorFace_HasTutorCombo()
    {
        const string front = "Double strike\nOther creatures you control get +1/+0 for each Aura and Equipment attached to Kellan.";
        const string back = "Search your library for an Aura or Equipment card, reveal it, put it into your hand, then shuffle.";
        var fact = new CardFact
        {
            Name = "Kellan, the Fae-Blooded // Birthright Boon",
            Quantity = 1,
            TypeLine = "Legendary Creature — Human Faerie",
            OracleText = string.Join("\n", front, back),
            FrontFaceOracleText = front,
            FaceOracleTexts = [front, back]
        };
        PlanRole roles = PlanRoleClassifier.Classify(fact, [], isComboPiece: false, ManabaseMode.Cedh);

        Assert.True(roles.HasFlag(PlanRole.TutorCombo));
    }

    [Fact]
    public void Classify_NoFaceOracleTextsWithJoinedTutorText_HasTutorCombo()
    {
        var fact = new CardFact
        {
            Name = "Draw // Search",
            Quantity = 1,
            TypeLine = "Sorcery // Sorcery",
            FrontFaceOracleText = "Draw two cards.",
            OracleText = "Draw two cards.\nSearch your library for a card, put it into your hand, then shuffle.",
            FaceOracleTexts = []
        };
        PlanRole roles = PlanRoleClassifier.Classify(fact, [], isComboPiece: false, ManabaseMode.Cedh);

        Assert.True(roles.HasFlag(PlanRole.TutorCombo));
    }

    [Fact]
    public void Classify_LandOnlyFetchLandComboPiece_KeepsTutorCombo()
    {
        CardFact fact = Fact("Land", "{T}, Pay 1 life, Sacrifice this land: Search your library for an Island or Swamp card, put it onto the battlefield, then shuffle.", "Polluted Delta");
        PlanRole roles = PlanRoleClassifier.Classify(fact, [], isComboPiece: true, ManabaseMode.Cedh);

        Assert.True(roles.HasFlag(PlanRole.TutorCombo));
    }

    [Theory]
    [InlineData("Demonic Tutor", "Sorcery", "Search your library for a card, put that card into your hand, then shuffle.")]
    [InlineData("Farseek", "Sorcery", "Search your library for a Plains, Island, Swamp, or Mountain card, put it onto the battlefield tapped, then shuffle.")]
    [InlineData("Nature's Lore", "Sorcery", "Search your library for a Forest card, put that card onto the battlefield, then shuffle.")]
    [InlineData("Three Visits", "Sorcery", "Search your library for a Forest card, put it onto the battlefield, then shuffle.")]
    [InlineData("Urza's Saga", "Enchantment Land — Urza's Saga", "(As this Saga enters and after your draw step, add a lore counter. Sacrifice after III.)\nI — This Saga gains \"{T}: Add {C}.\"\nII — This Saga gains \"{2}, {T}: Create a 0/0 colorless Construct artifact creature token with 'This token gets +1/+1 for each artifact you control.'\"\nIII — Search your library for an artifact card with mana cost {0} or {1}, put it onto the battlefield, then shuffle.")]
    [InlineData("Tolaria West", "Land", "This land enters tapped.\n{T}: Add {U}.\nTransmute {1}{U}{U} ({1}{U}{U}, Discard this card: Search your library for a card with mana value 0, reveal it, put it into your hand, then shuffle. Transmute only as a sorcery.)")]
    [InlineData("Inventors' Fair", "Legendary Land", "At the beginning of your upkeep, if you control three or more artifacts, you gain 1 life.\n{T}: Add {C}.\n{4}, {T}, Sacrifice Inventors' Fair: Search your library for an artifact card, reveal it, put it into your hand, then shuffle. Activate only if you control three or more artifacts.")]
    [InlineData("Sanctum of Ugin", "Land", "{T}: Add {C}.\nWhenever you cast a colorless spell with mana value 7 or greater, you may sacrifice this land. If you do, search your library for a colorless creature card, reveal it, put it into your hand, then shuffle.")]
    public void Classify_TutorThatCanFindNonland_KeepsTutorCombo(string name, string typeLine, string oracle)
    {
        CardFact fact = Fact(typeLine, oracle, name);
        PlanRole roles = PlanRoleClassifier.Classify(fact, [], isComboPiece: false, ManabaseMode.Cedh);

        Assert.True(roles.HasFlag(PlanRole.TutorCombo));
    }

    [Fact]
    public void Classify_SpellFrontMdfcWithLandFace_KeepsTutorCombo()
    {
        const string front = "Search your library for an instant card or a card with flash, reveal it, put it into your hand, then shuffle.";
        CardFact fact = Fact("Instant // Land", front + "\n\nThis land enters tapped.\n{T}: Add {U} or {B}.", "Waterlogged Teachings // Inundated Archive") with
        {
            FrontFaceOracleText = front,
            HasLandFace = true,
        };
        PlanRole roles = PlanRoleClassifier.Classify(fact, [], isComboPiece: false, ManabaseMode.Cedh);

        Assert.True(roles.HasFlag(PlanRole.TutorCombo));
    }

    [Theory]
    [InlineData("Lórien Revealed", "Sorcery", "Draw three cards.\nIslandcycling {1} ({1}, Discard this card: Search your library for an Island card, reveal it, put it into your hand, then shuffle.)")]
    [InlineData("Monstrosity of the Lake", "Legendary Creature — Kraken", "When Monstrosity of the Lake enters, you may pay {5}. If you do, tap all creatures your opponents control, then put a stun counter on each of those creatures. (If a permanent with a stun counter would become untapped, remove one from it instead.)\nIslandcycling {2} ({2}, Discard this card: Search your library for an Island card, reveal it, put it into your hand, then shuffle.)")]
    public void Classify_IslandcyclingCard_EarnsTutorCombo(string name, string typeLine, string oracle)
    {
        CardFact fact = Fact(typeLine, oracle, name);
        PlanRole roles = PlanRoleClassifier.Classify(fact, [], isComboPiece: false, ManabaseMode.Cedh);

        Assert.True(roles.HasFlag(PlanRole.TutorCombo));
    }

    private static CardFact Fact(string typeLine, string? oracle = null, string name = "Card") => new()
    {
        Name = name,
        Quantity = 1,
        TypeLine = typeLine,
        OracleText = oracle,
    };

    [Theory]
    [InlineData("Win Condition", PlanRole.Payoff)]
    [InlineData("Finisher", PlanRole.Payoff)]
    [InlineData("Removal", PlanRole.Interaction)]
    [InlineData("Protection", PlanRole.Interaction)]
    [InlineData("Tutor", PlanRole.TutorCombo)]
    [InlineData("Combo Piece", PlanRole.TutorCombo)]
    [InlineData("Card Draw", PlanRole.Engine)]
    [InlineData("Value Engine", PlanRole.Engine)]
    public void FromCategories_MapsKeywordToRole(string category, PlanRole expected)
    {
        // These keywords are mode-independent; Casual is representative.
        Assert.Equal(expected, PlanRoleClassifier.FromCategories(new[] { category }, ManabaseMode.Casual));
    }

    [Theory]
    [InlineData(ManabaseMode.Cedh, PlanRole.Interaction)]
    [InlineData(ManabaseMode.Casual, PlanRole.None)]
    public void FromCategories_CounterTag_IsInteractionOnlyInCedh(ManabaseMode mode, PlanRole expected)
    {
        Assert.Equal(expected, PlanRoleClassifier.FromCategories(new[] { "Counterspell" }, mode));
    }

    // Why: harvested corpus cards like Cordial Vampire and Blade of the Bloodchief wear "Counters"
    // for the +1/+1-counters theme, not because they counter spells.
    [Theory]
    [InlineData("Counters")]
    [InlineData("Counters Matter")]
    [InlineData("+1/+1 Counters")]
    [InlineData("counters")]
    [InlineData("Encounter")]
    [InlineData("Encounters")]
    public void FromCategories_CountersSynergyTag_IsNotACounterspell(string category)
    {
        Assert.Equal(PlanRole.None, PlanRoleClassifier.FromCategories(new[] { category }, ManabaseMode.Cedh));
    }

    [Theory]
    [InlineData("Counterspell")]
    [InlineData("Counterspells")]
    [InlineData("Counter")]
    [InlineData("Counter Magic")]
    [InlineData("Countermagic")]
    [InlineData("Counter-magic")]
    public void FromCategories_CounterspellTagVariants_StillEarnInteractionInCedhOnly(string category)
    {
        Assert.Equal(PlanRole.Interaction, PlanRoleClassifier.FromCategories(new[] { category }, ManabaseMode.Cedh));
        Assert.Equal(PlanRole.None, PlanRoleClassifier.FromCategories(new[] { category }, ManabaseMode.Casual));
    }

    [Theory]
    [InlineData("counter doubler")]
    [InlineData("counter synergy")]
    [InlineData("+1/+1 counter")]
    [InlineData("charge counter")]
    [InlineData("counter manipulation")]
    [InlineData("counter multiplier")]
    [InlineData("remove counter")]
    [InlineData("counter generation")]
    [InlineData("+1/+1 counter support")]
    [InlineData("-1/-1 counter")]
    [InlineData("counter enhancer")]
    [InlineData("counter increase")]
    [InlineData("counter booster")]
    public void CounterMechanicCategory_DoesNotEarnInteraction(string category)
    {
        PlanRole roles = PlanRoleClassifier.FromCategories(new[] { category }, ManabaseMode.Cedh);

        Assert.Equal(PlanRole.None, roles & PlanRole.Interaction);
        Assert.Equal(roles != PlanRole.None, PlanRoleClassifier.CategoryMapsToPlanRole(category));
    }

    [Theory]
    [InlineData("counter")]
    [InlineData("counter spell")]
    [InlineData("counter spells")]
    [InlineData("counter magic")]
    [InlineData("counter(spell)")]
    [InlineData("counterspell")]
    [InlineData("counterspells")]
    public void CounterspellCategory_StillEarnsInteraction(string category)
    {
        PlanRole roles = PlanRoleClassifier.FromCategories(new[] { category }, ManabaseMode.Cedh);

        Assert.True(roles.HasFlag(PlanRole.Interaction));
        Assert.True(PlanRoleClassifier.CategoryMapsToPlanRole(category));
    }

    [Fact]
    public void CounterPayoffCategory_EarnsPayoffWithoutInteraction()
    {
        const string category = "counter payoff";
        PlanRole roles = PlanRoleClassifier.FromCategories(new[] { category }, ManabaseMode.Cedh);

        Assert.Equal(PlanRole.Payoff, roles);
        Assert.True(PlanRoleClassifier.CategoryMapsToPlanRole(category));
    }

    [Theory]
    [InlineData("mana advantage")]
    [InlineData("ramp/mana advantage")]
    public void ManaAdvantageCategory_DoesNotEarnEngine(string category)
    {
        PlanRole roles = PlanRoleClassifier.FromCategories(new[] { category }, ManabaseMode.Cedh);

        Assert.Equal(PlanRole.None, roles & PlanRole.Engine);
        Assert.Equal(roles != PlanRole.None, PlanRoleClassifier.CategoryMapsToPlanRole(category));
    }

    [Theory]
    [InlineData("card advantage")]
    [InlineData("advantage")]
    [InlineData("card_advantage")]
    [InlineData("cardadvantage")]
    [InlineData("card-advantage")]
    [InlineData("card advantage/selection")]
    public void CardAdvantageCategory_StillEarnsEngine(string category)
    {
        PlanRole roles = PlanRoleClassifier.FromCategories(new[] { category }, ManabaseMode.Cedh);

        Assert.True(roles.HasFlag(PlanRole.Engine));
        Assert.True(PlanRoleClassifier.CategoryMapsToPlanRole(category));
    }

    [Theory]
    [InlineData("Counters")]
    [InlineData("Counters Matter")]
    [InlineData("+1/+1 Counters")]
    [InlineData("counters")]
    [InlineData("Encounter")]
    [InlineData("Encounters")]
    [InlineData("Counterspell")]
    [InlineData("Counterspells")]
    [InlineData("Counter")]
    [InlineData("Counter Magic")]
    [InlineData("Countermagic")]
    [InlineData("Counter-magic")]
    public void CategoryMapsToPlanRole_MatchesCedhFromCategories_ForCounterVocabulary(string categoryName)
    {
        Assert.Equal(
            PlanRoleClassifier.CategoryMapsToPlanRole(categoryName),
            PlanRoleClassifier.FromCategories(new[] { categoryName }, ManabaseMode.Cedh) != PlanRole.None);
    }

    [Theory]
    [InlineData("Ramp")]
    [InlineData("Mana Rock")]
    [InlineData("Lands")]
    [InlineData("Utility")]
    public void FromCategories_ResourceTags_YieldNone(string category)
    {
        Assert.Equal(PlanRole.None, PlanRoleClassifier.FromCategories(new[] { category }, ManabaseMode.Casual));
    }

    [Fact]
    public void FromCategories_MultipleTags_CombineAsFlags()
    {
        PlanRole roles = PlanRoleClassifier.FromCategories(new[] { "Win Condition", "Card Draw" }, ManabaseMode.Casual);

        Assert.Equal(PlanRole.Payoff | PlanRole.Engine, roles);
    }

    [Fact]
    public void FromHeuristic_PermanentDraw_IsEngine_ButOneShotDrawSpellIsNot()
    {
        PlanRole engine = PlanRoleClassifier.FromHeuristic(
            Fact("Artifact", "At the beginning of your upkeep, draw a card."), ManabaseMode.Casual);
        Assert.True(engine.HasFlag(PlanRole.Engine));

        PlanRole oneShot = PlanRoleClassifier.FromHeuristic(
            Fact("Sorcery", "Draw two cards."), ManabaseMode.Casual);
        Assert.False(oneShot.HasFlag(PlanRole.Engine));
    }

    [Fact]
    public void FromHeuristic_UsesFrontFaceOracleTextBeforeJoinedOracleText()
    {
        CardFact fact = Fact("Battle // Artifact", "When this enters, scry 2.")
            with
        {
            FrontFaceOracleText = "When this enters, scry 2.",
            OracleText = "When this enters, scry 2. // At the beginning of your upkeep, draw a card.",
        };

        PlanRole roles = PlanRoleClassifier.FromHeuristic(fact, ManabaseMode.Casual);

        Assert.False(roles.HasFlag(PlanRole.Engine));
    }

    [Fact]
    public void FromHeuristic_TutorAndInteractionAndPayoff_Detected()
    {
        Assert.True(PlanRoleClassifier.FromHeuristic(
            Fact("Sorcery", "Search your library for a card, then shuffle."), ManabaseMode.Casual).HasFlag(PlanRole.TutorCombo));

        Assert.True(PlanRoleClassifier.FromHeuristic(
            Fact("Instant", "Destroy target creature."), ManabaseMode.Casual).HasFlag(PlanRole.Interaction));

        Assert.True(PlanRoleClassifier.FromHeuristic(
            Fact("Sorcery", "Take an extra turn after this one."), ManabaseMode.Casual).HasFlag(PlanRole.Payoff));
    }

    [Fact]
    public void FromHeuristic_PureCounterspell_StrippedInCasual_KeptInCedh()
    {
        CardFact counter = Fact("Instant", "Counter target spell.");
        Assert.False(PlanRoleClassifier.FromHeuristic(counter, ManabaseMode.Casual).HasFlag(PlanRole.Interaction));
        Assert.True(PlanRoleClassifier.FromHeuristic(counter, ManabaseMode.Cedh).HasFlag(PlanRole.Interaction));
    }

    [Fact]
    public void FromHeuristic_NarrowCounter_StrippedInCasual_KeptInCedh()
    {
        // Negate-style narrow counter: DeckStatClassifier.IsCounterspellCard misses it (exact
        // "counter target spell" only), but the casual carve-out still strips it.
        CardFact negate = Fact("Instant", "Counter target noncreature spell.");
        Assert.False(PlanRoleClassifier.FromHeuristic(negate, ManabaseMode.Casual).HasFlag(PlanRole.Interaction));
        Assert.True(PlanRoleClassifier.FromHeuristic(negate, ManabaseMode.Cedh).HasFlag(PlanRole.Interaction));
    }

    [Fact]
    public void FromHeuristic_RemovalAndCounterWithRemoval_KeptInCasual()
    {
        // Real removal always counts, even in casual.
        Assert.True(PlanRoleClassifier.FromHeuristic(
            Fact("Instant", "Destroy target creature."), ManabaseMode.Casual).HasFlag(PlanRole.Interaction));

        // A counter that ALSO removes has removal merit beyond the counter, so it stays.
        Assert.True(PlanRoleClassifier.FromHeuristic(
            Fact("Instant", "Counter target spell. Destroy target creature."), ManabaseMode.Casual)
            .HasFlag(PlanRole.Interaction));

        // Board wipes and non-counter instants (burn, combat tricks) are interaction in both modes.
        Assert.True(PlanRoleClassifier.FromHeuristic(
            Fact("Sorcery", "Destroy all creatures."), ManabaseMode.Casual).HasFlag(PlanRole.Interaction));
        Assert.True(PlanRoleClassifier.FromHeuristic(
            Fact("Instant", "Deal 3 damage to any target."), ManabaseMode.Casual).HasFlag(PlanRole.Interaction));
    }

    [Theory]
    [InlineData(ManabaseMode.Casual)]
    [InlineData(ManabaseMode.Cedh)]
    public void FromHeuristic_ProtectionPermanent_EarnsInteractionInBothModes(ManabaseMode mode)
    {
        // Why: spike 002 found this artifact case is invisible today because it is not an Instant so
        // IsInteractionCard misses it, there is no destroy/exile verb so IsBoardWipeCard misses it,
        // and IsTargetedRemovalCard excludes "you control". The third case covers the singular
        // "phases out" arm that IsProtectionCard actually matches; the plural-subject "permanents
        // you control phase out" phrasing is now asserted directly below (plan 09.1-02 widened the
        // needle table to include it — no longer deferred under D-06).
        Assert.True(PlanRoleClassifier.FromHeuristic(
            Fact("Artifact", "{T}: Target creature you control gains hexproof until end of turn."), mode)
            .HasFlag(PlanRole.Interaction));

        Assert.True(PlanRoleClassifier.FromHeuristic(
            Fact("Creature — Human Soldier", "{2}{W}: This creature gains indestructible until end of turn."), mode)
            .HasFlag(PlanRole.Interaction));

        Assert.True(PlanRoleClassifier.FromHeuristic(
            Fact("Artifact", "{T}: Target creature phases out."), mode)
            .HasFlag(PlanRole.Interaction));
    }

    // Why: proves plan 09.1-02's widened plural-subject "phase out" needle reaches
    // PlanRoleClassifier.FromHeuristic in all three ManabaseMode values (the existing theory above
    // only covers Casual/Cedh; this one deliberately also covers Focused so the gap does not
    // perpetuate). Uses a non-curated name ("Uncatalogued fixture") — StaxProtectionCatalog already
    // lists "Teferi's Protection", whose real oracle text happens to use plural-subject phrasing, so
    // a Fact built from its real name and text would pass on the curated-name path even if the new
    // plural needle were missing or broken, proving nothing about the vocabulary this task ships.
    [Theory]
    [InlineData(ManabaseMode.Casual)]
    [InlineData(ManabaseMode.Focused)]
    [InlineData(ManabaseMode.Cedh)]
    public void FromHeuristic_PluralPhaseOutPermanent_EarnsInteractionInAllModes(ManabaseMode mode)
    {
        CardFact fact = Fact(
            "Artifact",
            "{T}: Permanents you control phase out.",
            name: "Uncatalogued fixture");

        Assert.True(PlanRoleClassifier.FromHeuristic(fact, mode).HasFlag(PlanRole.Interaction));
    }

    // Why: proves plan 09.1-01's Mother of Runes classification (singular "gains protection from")
    // reaches PlanRoleClassifier.FromHeuristic in both modes. Asserted with HasFlag, not equality —
    // a Creature with a tap ability may legitimately earn more than Interaction, and an equality
    // assertion would encode a claim this plan has not measured.
    [Theory]
    [InlineData(ManabaseMode.Casual)]
    [InlineData(ManabaseMode.Cedh)]
    public void FromHeuristic_MotherOfRunes_EarnsInteractionInBothModes(ManabaseMode mode)
    {
        CardFact fact = Fact(
            "Creature — Human Cleric",
            "{T}: Target creature you control gains protection from the color of your choice until end of turn.",
            name: "Mother of Runes");

        Assert.True(PlanRoleClassifier.FromHeuristic(fact, mode).HasFlag(PlanRole.Interaction));
    }

    // Why: the permanent-only gate in Classify must not strip Interaction here — a Creature is a
    // permanent, so Mother of Runes's protection merit survives Classify, not just FromHeuristic.
    [Fact]
    public void Classify_MotherOfRunes_HasInteractionFlag()
    {
        CardFact fact = Fact(
            "Creature — Human Cleric",
            "{T}: Target creature you control gains protection from the color of your choice until end of turn.",
            name: "Mother of Runes");

        PlanRole roles = PlanRoleClassifier.Classify(fact, Array.Empty<string>(), isComboPiece: false, ManabaseMode.Casual);

        Assert.True(roles.HasFlag(PlanRole.Interaction));
    }

    [Fact]
    public void Classify_ProtectionPermanent_IsInteractionAndNothingElse()
    {
        CardFact artifactFact = Fact("Artifact", "{T}: Target creature you control gains hexproof until end of turn.");

        Assert.Equal(
            PlanRole.Interaction,
            PlanRoleClassifier.Classify(artifactFact, Array.Empty<string>(), isComboPiece: false, ManabaseMode.Casual));
    }

    [Fact]
    public void Classify_ProtectionInstant_IsStillStrippedByPermanentGate()
    {
        CardFact instantFact = Fact(
            "Instant",
            "Permanents you control gain indestructible until end of turn.",
            name: "Heroic Intervention");

        Assert.True(PlanRoleClassifier.FromHeuristic(instantFact, ManabaseMode.Casual).HasFlag(PlanRole.Interaction));
        Assert.Equal(
            PlanRole.None,
            PlanRoleClassifier.Classify(instantFact, Array.Empty<string>(), false, ManabaseMode.Casual));
    }

    [Fact]
    public void FromHeuristic_PlainCreature_YieldsNone()
    {
        Assert.Equal(PlanRole.None, PlanRoleClassifier.FromHeuristic(
            Fact("Creature — Bear", "Vanilla 2/2."), ManabaseMode.Casual));
    }

    [Fact]
    public void Classify_CategoriesWinOverComboAndHeuristic()
    {
        // Card is a combo piece AND its oracle text would tutor, but a Payoff category is present:
        // first-hit-wins means the category role is used, not TutorCombo.
        CardFact fact = Fact("Creature", "Search your library for a card.");

        PlanRole roles = PlanRoleClassifier.Classify(fact, new[] { "Win Condition" }, isComboPiece: true, ManabaseMode.Casual);

        Assert.Equal(PlanRole.Payoff, roles);
    }

    [Fact]
    public void Classify_ComboPieceWins_WhenNoCategoryRole()
    {
        // Resource-only category (no role) + combo piece -> TutorCombo, heuristic not consulted.
        CardFact fact = Fact("Creature", "Vanilla.");

        PlanRole roles = PlanRoleClassifier.Classify(fact, new[] { "Ramp" }, isComboPiece: true, ManabaseMode.Casual);

        Assert.Equal(PlanRole.TutorCombo, roles);
    }

    [Theory]
    [InlineData(ManabaseMode.Cedh)]
    [InlineData(ManabaseMode.Casual)]
    public void Classify_PureCounterspell_IsNeverAPlan_PermanentGate(ManabaseMode mode)
    {
        // Permanents-only plan gate: an instant counterspell leaves nothing on the board to advance the
        // win, so it earns no plan role in EITHER mode — even cEDH, where the heuristic would otherwise
        // grant Interaction. The mode carve-out still lives in FromHeuristic; the permanent gate at
        // Classify overrides it for non-permanent front faces.
        CardFact fact = Fact("Instant", "Counter target spell.");

        PlanRole roles = PlanRoleClassifier.Classify(fact, Array.Empty<string>(), isComboPiece: false, mode);

        Assert.Equal(PlanRole.None, roles);
    }

    [Fact]
    public void Classify_CedhInstantCounter_PreservesPreGateInteractionSignal_WhileReturningNone()
    {
        CardFact fact = Fact("Instant", "Counter target spell.");

        PlanRole roles = PlanRoleClassifier.Classify(
            fact,
            Array.Empty<string>(),
            isComboPiece: false,
            ManabaseMode.Cedh,
            out bool interactionMeritPreGate);

        Assert.True(interactionMeritPreGate);
        Assert.False(roles.HasFlag(PlanRole.Interaction));
        Assert.Equal(PlanRole.None, roles);
    }

    [Theory]
    [InlineData("Instant", "Destroy target creature.")]          // removal → Interaction (stripped)
    [InlineData("Sorcery", "Take an extra turn after this one.")] // extra-turn finisher → Payoff (stripped)
    [InlineData("Sorcery", "Destroy all creatures.")]            // board wipe → Interaction (stripped)
    public void Classify_NonPermanentPayoffOrInteraction_EarnsNoPlan(string typeLine, string oracle)
    {
        // Each oracle IS detected by FromHeuristic, but Payoff/Interaction require a permanent: a one-shot
        // instant/sorcery threat or answer leaves nothing on the board, so the gate strips it.
        Assert.NotEqual(PlanRole.None, PlanRoleClassifier.FromHeuristic(Fact(typeLine, oracle), ManabaseMode.Cedh));

        Assert.Equal(
            PlanRole.None,
            PlanRoleClassifier.Classify(Fact(typeLine, oracle), Array.Empty<string>(), isComboPiece: false, ManabaseMode.Cedh));
    }

    [Fact]
    public void Classify_NonPermanentTutor_IsKept()
    {
        // A sorcery tutor points at the permanent win, so TutorCombo survives the permanent gate — both
        // from the oracle heuristic and from combo-piece membership.
        Assert.Equal(
            PlanRole.TutorCombo,
            PlanRoleClassifier.Classify(Fact("Sorcery", "Search your library for a card."), Array.Empty<string>(), isComboPiece: false, ManabaseMode.Casual));

        Assert.Equal(
            PlanRole.TutorCombo,
            PlanRoleClassifier.Classify(Fact("Instant", "Vanilla."), Array.Empty<string>(), isComboPiece: true, ManabaseMode.Casual));
    }

    [Fact]
    public void Classify_NonPermanentCardDraw_IsKept()
    {
        // Card advantage furthers the plan even as a one-shot: a sorcery tagged "Card Draw" keeps Engine.
        Assert.Equal(
            PlanRole.Engine,
            PlanRoleClassifier.Classify(Fact("Sorcery", "Draw two cards."), new[] { "Card Draw" }, isComboPiece: false, ManabaseMode.Casual));
    }

    [Theory]
    [InlineData("Impact Tremors", "Enchantment", "Whenever a creature you control enters, this enchantment deals 1 damage to each opponent.", null)]
    [InlineData("Triumph of the Hordes", "Sorcery", "Until end of turn, creatures you control get +1/+1 and gain trample and infect. (Creatures with infect deal damage to creatures in the form of -1/-1 counters and to players in the form of poison counters.)", "Finisher")]
    public void Classify_CutLabPayoffCards_DoNotEarnPlanPayoff(string name, string typeLine, string oracle, string? category)
    {
        CardFact fact = Fact(typeLine, oracle, name);

        PlanRole roles = PlanRoleClassifier.Classify(fact, category is null ? [] : [category], isComboPiece: false, ManabaseMode.Casual);

        Assert.False(roles.HasFlag(PlanRole.Payoff));
    }

    [Fact]
    public void Classify_NonPermanentPayoffCategory_IsStripped()
    {
        // A sorcery tagged "Win Condition" earns Payoff from categories, which the permanent gate strips —
        // the category wins first-hit, so combo membership is not consulted here.
        CardFact sorcery = Fact("Sorcery", "Deal 5 damage to each opponent.");

        Assert.Equal(
            PlanRole.None,
            PlanRoleClassifier.Classify(sorcery, new[] { "Win Condition" }, isComboPiece: true, ManabaseMode.Casual));
    }

    [Theory]
    [InlineData(false, false, PlanRole.None)]
    [InlineData(true, false, PlanRole.Engine)]
    [InlineData(false, true, PlanRole.TutorCombo)]
    public void Classify_StormFinisher_PreservesRoles(bool hasCategory, bool isComboPiece, PlanRole expectedRoles)
    {
        string[] categories = hasCategory ? ["Card Draw"] : [];
        CardFact tendrils = Fact("Sorcery", "Storm\nTarget player loses 2 life and you gain 2 life.", "Tendrils of Agony");

        PlanRole roles = PlanRoleClassifier.Classify(
            tendrils, categories, isComboPiece, ManabaseMode.Casual, out _, out bool finisher);

        Assert.Equal(expectedRoles, roles);
        Assert.True(finisher);
    }

    [Fact]
    public void Classify_PermanentPayoff_IsKept()
    {
        // A creature finisher is a permanent, so its Payoff role survives the gate.
        CardFact creature = Fact("Creature — Avatar", "Whenever this attacks, each opponent loses 3 life.");

        PlanRole roles = PlanRoleClassifier.Classify(creature, new[] { "Win Condition" }, isComboPiece: false, ManabaseMode.Casual);

        Assert.Equal(PlanRole.Payoff, roles);
    }

    [Fact]
    public void Classify_AdventureCreatureFront_IsPermanent_RoleKept()
    {
        // Bonecrusher Giant: "Creature — Giant // Instant — Adventure". The FRONT is a permanent, so the
        // card is a valid plan even though its adventure back is an instant.
        CardFact adventure = Fact("Creature — Giant // Instant — Adventure", "Whenever this attacks...");

        PlanRole roles = PlanRoleClassifier.Classify(adventure, new[] { "Finisher" }, isComboPiece: false, ManabaseMode.Casual);

        Assert.Equal(PlanRole.Payoff, roles);
    }

    [Fact]
    public void Classify_SpellLandMdfc_JudgedOnInstantFront_EarnsNoPlan()
    {
        // Malakir Rebirth // Malakir Mire: the FRONT is an instant (the land back is a land, never a
        // plan), so even a "Removal"/combo tag earns nothing.
        CardFact mdfc = Fact("Instant // Land", "Return target creature card... // Malakir Mire enters tapped.");

        Assert.Equal(
            PlanRole.None,
            PlanRoleClassifier.Classify(mdfc, new[] { "Removal" }, isComboPiece: true, ManabaseMode.Cedh));
    }

    [Fact]
    public void Classify_PermanentFrontDfc_IsKept()
    {
        // A creature/creature (or creature/land back) DFC whose FRONT is a permanent qualifies.
        CardFact dfc = Fact("Creature — Werewolf // Creature — Werewolf", "Whenever this attacks...");

        Assert.Equal(
            PlanRole.Payoff,
            PlanRoleClassifier.Classify(dfc, new[] { "Win Condition" }, isComboPiece: false, ManabaseMode.Casual));
    }

    [Theory]
    [InlineData("brewing")]
    [InlineData("drawing cards")]
    [InlineData("big swing")]
    [InlineData("window")]
    [InlineData("twin")]
    [InlineData("twins")]
    [InlineData("twincon")]
    [InlineData("winota")]
    [InlineData("winnow")]
    [InlineData("crewing")]
    public void FromCategories_EmbeddedWinTag_DoesNotEarnPayoff(string category)
    {
        PlanRole roles = PlanRoleClassifier.FromCategories(new[] { category }, ManabaseMode.Cedh);

        Assert.Equal(PlanRole.None, roles & PlanRole.Payoff);
        Assert.Equal(roles != PlanRole.None, PlanRoleClassifier.CategoryMapsToPlanRole(category));
    }

    [Theory]
    [InlineData("win condition")]
    [InlineData("alt win")]
    [InlineData("win-con")]
    [InlineData("win con")]
    [InlineData("wincon")]
    [InlineData("wincons")]
    [InlineData("alt wincon")]
    [InlineData("combo/wincon")]
    [InlineData("wins")]
    [InlineData("game winners")]
    [InlineData("winning")]
    public void FromCategories_WinTag_EarnsPayoff(string category)
    {
        PlanRole roles = PlanRoleClassifier.FromCategories(new[] { category }, ManabaseMode.Cedh);

        Assert.True(roles.HasFlag(PlanRole.Payoff));
        Assert.True(PlanRoleClassifier.CategoryMapsToPlanRole(category));
    }

    [Theory]
    [InlineData("Win Condition")]
    [InlineData("Card Draw")]
    [InlineData("Removal")]
    [InlineData("counterspells")]
    [InlineData("tutor")]
    [InlineData("Ramp")]
    [InlineData("landfall")]
    [InlineData("tokens")]
    public void CategoryMapsToPlanRole_MatchesCedhFromCategories(string categoryName)
    {
        Assert.Equal(
            PlanRoleClassifier.CategoryMapsToPlanRole(categoryName),
            PlanRoleClassifier.FromCategories(new[] { categoryName }, ManabaseMode.Cedh) != PlanRole.None);
    }
}
