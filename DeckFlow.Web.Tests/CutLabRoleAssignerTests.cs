using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.CutLab;

using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Coverage for pure Cut Lab role assignment across the nine fixed slot keys.</summary>
public sealed class CutLabRoleAssignerTests
{
    [Fact]
    public void AssignRoles_LandOnlyFetchLand_IsLandsWithoutTutor()
    {
        CardFact fact = Fact("Polluted Delta", "Land", "{T}, Pay 1 life, Sacrifice this land: Search your library for an Island or Swamp card, put it onto the battlefield, then shuffle.");
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Cedh);

        Assert.Equal(["lands"], roles);
    }

    [Fact]
    public void AssignRoles_SpellFrontMdfcTutor_KeepsTutor()
    {
        const string front = "Search your library for an instant card or a card with flash, reveal it, put it into your hand, then shuffle.";
        CardFact fact = Fact("Waterlogged Teachings // Inundated Archive", "Instant // Land", front + "\n\nThis land enters tapped.\n{T}: Add {U} or {B}.") with
        {
            FrontFaceOracleText = front,
            HasLandFace = true,
        };
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Cedh);

        Assert.Contains("lands", roles);
        Assert.Contains("tutor", roles);
    }

    [Fact]
    public void AssignRoles_MappedAdventureTutorFace_HasTutorRole()
    {
        const string front = "Double strike\nOther creatures you control get +1/+0 for each Aura and Equipment attached to Kellan.";
        const string back = "Search your library for an Aura or Equipment card, reveal it, put it into your hand, then shuffle.";
        var card = new ScryfallCardData
        {
            Name = "Kellan, the Fae-Blooded // Birthright Boon",
            TypeLine = "Legendary Creature — Human Faerie // Sorcery — Adventure",
            ManaCost = "{2}{R} // {1}{W}",
            Cmc = 3,
            Layout = "adventure",
            CardFaces =
            [
                new()
                {
                    Name = "Kellan, the Fae-Blooded",
                    ManaCost = "{2}{R}",
                    TypeLine = "Legendary Creature — Human Faerie",
                    OracleText = front
                },
                new()
                {
                    Name = "Birthright Boon",
                    ManaCost = "{1}{W}",
                    TypeLine = "Sorcery — Adventure",
                    OracleText = back
                }
            ]
        };
        CardFact fact = ScryfallCardFactMapper.ToCardFact(card, 1);

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Cedh);

        Assert.Contains(CutLabRoleKeys.Tutor, roles);
    }

    [Fact]
    public void AssignRoles_IslandcyclingSpell_HasTutorRole()
    {
        CardFact fact = Fact("Lórien Revealed", "Sorcery", "Draw three cards.\nIslandcycling {1} ({1}, Discard this card: Search your library for an Island card, reveal it, put it into your hand, then shuffle.)");
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Cedh);

        Assert.Contains(CutLabRoleKeys.Tutor, roles);
    }

    [Theory]
    [InlineData("Three Visits", "Search your library for a Forest card, put it onto the battlefield, then shuffle.")]
    [InlineData("Farseek", "Search your library for a Plains, Island, Swamp, or Mountain card, put it onto the battlefield tapped, then shuffle.")]
    public void AssignRoles_TypedLandSearchToBattlefield_HasRampAndTutorRoles(string name, string oracleText)
    {
        CardFact fact = Fact(name, "Sorcery", oracleText);
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Cedh);

        Assert.Contains(CutLabRoleKeys.Tutor, roles);
        Assert.Contains(CutLabRoleKeys.Ramp, roles);
    }

    [Fact]
    public void AssignRoles_Forest_MapsToExactlyLands()
    {
        CardFact fact = Fact(
            "Forest",
            "Basic Land — Forest");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            Array.Empty<string>(),
            ManabaseMode.Casual);

        Assert.Equal(["lands"], roles);
    }

    [Fact]
    public void AssignRoles_BasicLandWithNoisyCrowdCategories_StaysLandsOnly()
    {
        CardFact fact = Fact(
            "Mountain",
            "Basic Land — Mountain",
            oracle: "{T}: Add {R}.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            ["Removal", "Board Wipe", "Win Condition"],
            ManabaseMode.Casual);

        Assert.Equal(["lands"], roles);
    }

    [Fact]
    public void AssignRoles_LandWithOnlyRemovalCategory_DoesNotGainInteraction()
    {
        CardFact fact = Fact("Category-Only Land", "Land", oracle: "{T}: Add {C}.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Removal"], ManabaseMode.Casual);

        Assert.Equal(["lands"], roles);
    }

    [Fact]
    public void AssignRoles_CounterspellInCasual_MapsToTargetedInteraction()
    {
        CardFact fact = Fact("Counterspell", "Instant", oracle: "Counter target spell.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Contains("interaction-targeted", roles);
    }

    [Theory]
    [InlineData("Deadly Rollick", "If you control a commander, you may cast this spell without paying its mana cost.\nExile target creature.")]
    [InlineData("Get Lost", "Destroy target creature, enchantment, or planeswalker. Its controller creates two Map tokens. (They're artifacts with \"{1}, {T}, Sacrifice this token: Target creature you control explores. Activate only as a sorcery.\")")]
    [InlineData("Reaper King", "Whenever another Scarecrow you control enters, destroy target permanent.")]
    [InlineData("Aura Shards", "Whenever a creature you control enters, you may destroy target artifact or enchantment.")]
    [InlineData("Mixed Control Destruction", "Destroy target creature you control and target creature an opponent controls.")]
    [InlineData("Mixed Control Bounce", "Return target creature you control and target creature you don't control to their owners' hands.")]
    [InlineData("Opposing Creature Toughness Reduction", "Whenever a creature you control attacks, target creature defending player controls gets -2/-2 until end of turn.")]
    public void AssignRoles_TargetedRemovalOracleInCasual_MapsToTargetedInteraction(string name, string oracle)
    {
        AssertTargetedNotMass(name, "Instant", oracle);
    }

    [Theory]
    [InlineData("Mindbreak Trap", "Instant — Trap", "If an opponent cast three or more spells this turn, you may pay {0} rather than pay this spell's mana cost.\nExile any number of target spells.")]
    [InlineData("Kogla, the Titan Ape", "Legendary Creature — Ape", "When Kogla enters, it fights up to one target creature you don't control.\nWhenever Kogla attacks, destroy target artifact or enchantment defending player controls.\n{1}{G}: Return target Human you control to its owner's hand. Kogla gains indestructible until end of turn.")]
    [InlineData("Ulamog, the Ceaseless Hunger", "Legendary Creature — Eldrazi", "When you cast this spell, exile two target permanents.\nIndestructible\nWhenever Ulamog attacks, defending player exiles the top twenty cards of their library.")]
    [InlineData("Phelia, Exuberant Shepherd", "Legendary Creature — Dog", "Flash\nWhenever Phelia attacks, exile up to one other target nonland permanent. At the beginning of the next end step, return that card to the battlefield under its owner's control. If it entered under your control, put a +1/+1 counter on Phelia.")]
    [InlineData("Solitude", "Creature — Elemental Incarnation", "Flash\nLifelink\nWhen this creature enters, exile up to one other target creature. That creature's controller gains life equal to its power.\nEvoke—Exile a white card from your hand.")]
    [InlineData("Aven Interrupter", "Creature — Bird Rogue", "Flash\nFlying\nWhen this creature enters, exile target spell. It becomes plotted. (Its owner may cast it as a sorcery on a later turn without paying its mana cost.)\nSpells your opponents cast from graveyards or from exile cost {2} more to cast.")]
    [InlineData("Sigil of Sleep", "Enchantment — Aura", "Enchant creature\nWhenever enchanted creature deals damage to a player, return target creature that player controls to its owner's hand.")]
    [InlineData("Curtains' Call", "Instant", "Undaunted (This spell costs {1} less to cast for each opponent.)\nDestroy two target creatures.")]
    [InlineData("Villainous Wealth", "Sorcery", "Target opponent exiles the top X cards of their library. You may cast any number of spells with mana value X or less from among them without paying their mana costs.")]
    [InlineData("Praetor's Grasp", "Sorcery", "Search target opponent's library for a card and exile it face down. Then that player shuffles. You may play that card for as long as it remains exiled.")]
    [InlineData("Heat Shimmer", "Sorcery", "Create a token that's a copy of target creature, except it has haste and \"At the beginning of the end step, exile this token.\"")]
    [InlineData("Destroy Cost Player Effect", "Artifact", "Destroy target artifact: Target player draws a card.")]
    [InlineData("Opponent Library Exile", "Sorcery", "Target opponent exiles the top card of their library")]
    [InlineData("Own Library Exile", "Sorcery", "Exile target card from your library.")]
    [InlineData("Opponent Hand Exile", "Sorcery", "Target opponent reveals their hand. Exile target card from that player's hand.")]
    public void AssignRoles_LegacyTargetedRemovalWording_KeepsTargetedInteraction(string name, string typeLine, string oracle)
    {
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(Fact(name, typeLine, oracle), [], ManabaseMode.Casual);

        Assert.Contains(CutLabRoleKeys.InteractionTargeted, roles);
    }

    [Theory]
    [InlineData("Mindbreak Trap", "Exile any number of target spells")]
    [InlineData("Kogla, the Titan Ape", "Destroy target artifact or enchantment defending player controls")]
    [InlineData("Ulamog, the Ceaseless Hunger", "Exile two target permanents")]
    [InlineData("Phelia, Exuberant Shepherd", "Exile up to one other target nonland permanent")]
    [InlineData("Solitude", "Exile up to one other target creature")]
    [InlineData("Aven Interrupter", "Exile target spell")]
    [InlineData("Sigil of Sleep", "Return target creature that player controls to its owner's hand")]
    [InlineData("Curtains' Call", "Destroy two target creatures")]
    public void AssignRoles_TargetedRemovalEffectWithLegacyVeto_MapsToTargetedInteraction(string name, string effect)
    {
        // "You control" vetoes the legacy predicate without changing the affected target.
        CardFact fact = Fact(name, "Instant", $"{effect} if you control a commander.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Contains(CutLabRoleKeys.InteractionTargeted, roles);
    }

    [Fact]
    public void AssignRoles_SettleTheWreckage_IsMassNotTargeted()
    {
        CardFact fact = Fact("Settle the Wreckage", "Instant", "Exile all attacking creatures target player controls.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Contains(CutLabRoleKeys.InteractionMass, roles);
        Assert.DoesNotContain(CutLabRoleKeys.InteractionTargeted, roles);
    }

    [Theory]
    [InlineData("Tyrant's Familiar", "Creature — Dragon", "Flying, haste\nLieutenant — As long as you control your commander, this creature gets +2/+2 and has \"Whenever this creature attacks, it deals 7 damage to target creature defending player controls.\"")]
    [InlineData("Hamato Ninpo", "Instant", "Hamato Ninpo deals 4 damage to target attacking or blocking creature.")]
    [InlineData("Olivia Damage Only", "Legendary Creature — Vampire", "{1}{R}: Olivia Damage Only deals 1 damage to another target creature.")]
    [InlineData("Plain Bolt Creature", "Instant", "Plain Bolt Creature deals 3 damage to target creature.")]
    [InlineData("Creature Or Walker", "Sorcery", "Creature Or Walker deals 5 damage to target creature or planeswalker.")]
    [InlineData("Ram Through", "Instant", "Target creature you control deals damage equal to its power to target creature you don't control.")]
    [InlineData("Up To One Creature", "Instant", "X deals 2 damage to up to one target creature.")]
    [InlineData("Up To Two Creatures", "Instant", "X deals 1 damage to each of up to two target creatures.")]
    [InlineData("Divided Creature Damage", "Instant", "X deals 4 damage divided as you choose among any number of target creatures.")]
    [InlineData("Color Restricted Damage", "Instant", "X deals 3 damage to target white or blue creature.")]
    [InlineData("Compound Restricted Damage", "Instant", "X deals 2 damage to target nonartifact, nonblack creature.")]
    [InlineData("Graveyard Scaled Damage", "Instant", "X deals damage to target creature equal to the number of instant and sorcery cards in your graveyard.")]
    [InlineData("Optional Creature Damage", "Instant", "When this creature enters, you may have it deal 2 damage to target creature.")]
    [InlineData("Each Creature Deals Damage", "Instant", "Up to two target creatures you control each deal damage equal to their power to another target creature.")]
    [InlineData("Multiple Counts Divided Damage", "Instant", "X deals 4 damage divided as you choose among one, two, or three target creatures.")]
    [InlineData("Damage To Each Of Two", "Instant", "X deals 2 damage to each of two target creatures.")]
    [InlineData("Player And Creature Damage", "Instant", "X deals 1 damage to target player or planeswalker and 1 damage to target creature that player or that planeswalker's controller controls.")]
    [InlineData("Creature Or Player", "Instant", "X deals 3 damage to target creature or player.")]
    public void AssignRoles_TargetedCreatureDamageOracleInCasual_MapsToTargetedInteraction(string name, string typeLine, string oracle)
    {
        AssertTargetedNotMass(name, typeLine, oracle);
    }

    [Theory]
    [InlineData("Memnarch", "Legendary Artifact Creature — Wizard", "{1}{U}{U}: Target permanent becomes an artifact in addition to its other types. (This effect lasts indefinitely.)\n{3}{U}: Gain control of target artifact. (This effect lasts indefinitely.)")]
    [InlineData("Merieke Ri Berit", "Legendary Creature — Human", "Merieke Ri Berit doesn't untap during your untap step.\n{T}: Gain control of target creature for as long as you control Merieke Ri Berit. When Merieke Ri Berit leaves the battlefield or becomes untapped, destroy that creature. It can't be regenerated.")]
    [InlineData("Olivia Theft Only", "Legendary Creature — Vampire", "{3}{B}{B}: Gain control of target Vampire for as long as you control Olivia Theft Only.")]
    [InlineData("Plain Theft", "Sorcery", "Gain control of target permanent.")]
    [InlineData("Opponent Creature Theft", "Sorcery", "Gain control of target creature an opponent controls.")]
    [InlineData("Opponent Artifact Theft", "Sorcery", "Gain control of target artifact an opponent controls.")]
    [InlineData("Noncontrolled Permanent Theft", "Sorcery", "Gain control of target permanent you don't control.")]
    [InlineData("Modal Theft", "Sorcery", "• Gain control of target creature until end of turn.")]
    [InlineData("Saga Theft", "Enchantment — Saga", "I — Gain control of target creature for as long as this Saga remains on the battlefield.")]
    [InlineData("Duration First Theft", "Sorcery", "Until end of turn, gain control of target creature and it gains haste.")]
    [InlineData("Landfall Theft", "Creature", "Landfall — Whenever a land you control enters, you may gain control of target creature for as long as you control this creature.")]
    [InlineData("Kicked Theft", "Creature", "When this creature enters, if it was kicked, gain control of target artifact.")]
    [InlineData("Untap And Steal", "Instant", "Untap target creature and gain control of it until end of turn. That creature gains haste until end of turn.")]
    public void AssignRoles_TargetedPermanentTheftOracleInCasual_MapsToTargetedInteraction(string name, string typeLine, string oracle)
    {
        AssertTargetedNotMass(name, typeLine, oracle);
    }

    private static void AssertTargetedNotMass(string name, string typeLine, string oracle)
    {
        CardFact fact = Fact(name, typeLine, oracle);

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Contains(CutLabRoleKeys.InteractionTargeted, roles);
        Assert.DoesNotContain(CutLabRoleKeys.InteractionMass, roles);
    }

    [Theory]
    [InlineData("Prevent Damage", "Instant", "Prevent the next 4 damage that would be dealt to target creature this turn.")]
    [InlineData("Face Burn", "Instant", "Face Burn deals 4 damage to target opponent.")]
    [InlineData("Player Burn", "Sorcery", "Player Burn deals 3 damage to target player or planeswalker.")]
    [InlineData("Own Creature Damage", "Instant", "Own Creature Damage deals 4 damage to target creature you control.")]
    [InlineData("Opponent May Steal", "Sorcery", "An opponent may gain control of target creature you control.")]
    [InlineData("Spell Theft", "Instant", "Gain control of target spell. You may choose new targets for it.")]
    [InlineData("Turn Theft", "Sorcery", "You control target player during that player's next turn.")]
    [InlineData("Conditional Theft Clause", "Enchantment", "Whenever you gain control of a creature, draw a card.")]
    [InlineData("Opponent Gains Control", "Sorcery", "Target opponent gains control of target creature you control.")]
    [InlineData("Own Permanent Type List", "Instant", "Destroy target creature, enchantment, or planeswalker you control.")]
    [InlineData("Own Permanent And Or", "Instant", "Exile X target artifacts and/or creatures you control.")]
    [InlineData("Own Creature Destruction", "Instant", "Destroy target creature you control.")]
    [InlineData("Own Creature Damage Wording", "Instant", "X deals 4 damage to target creature you control.")]
    [InlineData("The Dominion Bracelet", "Artifact", "Exile The Dominion Bracelet: You control target opponent during their next turn.")]
    [InlineData("Exile Cost Own Target", "Artifact", "Exile a card from your graveyard: Target creature you control gains haste.")]
    [InlineData("Own Graveyard Exile", "Instant", "Exile target card from your graveyard")]
    [InlineData("Any Target Damage", "Instant", "X deals 4 damage to any target.")]
    [InlineData("Player Or Walker Damage", "Instant", "X deals 3 damage to target player or planeswalker.")]
    [InlineData("Opponent Damage", "Instant", "X deals 4 damage to target opponent.")]
    [InlineData("Attacking Creature Power Reduction", "Instant", "Target attacking creature gets -3/-0 until end of turn.")]
    [InlineData("Opposing Creature Power Reduction", "Instant", "Whenever a creature you control attacks, target creature defending player controls gets -2/-0 until end of turn.")]
    [InlineData("Variable Opposing Creature Power Reduction", "Instant", "Whenever a creature you control attacks, target creature defending player controls gets -X/-0 until end of turn.")]
    [InlineData("Opposing Creature Toughness Increase", "Instant", "Whenever a creature you control attacks, target creature defending player controls gets -1/+1 until end of turn.")]
    [InlineData("Own Creatures Bounce", "Instant", "Return two target creatures you control to their owner's hand.")]
    [InlineData("Damage To Creature Controller", "Instant", "X deals 3 damage to target creature's controller.")]
    [InlineData("Damage To Creature Owner", "Instant", "X deals 3 damage to target creature's owner.")]
    [InlineData("Qualified Own Creature Destruction", "Instant", "Destroy target creature with power 3 or less you control.")]
    [InlineData("Damage Trigger", "Instant", "Whenever a creature you control deals damage to target creature, draw a card.")]
    [InlineData("Damage To Noncreature Permanent", "Instant", "X deals 4 damage to target noncreature, nonland permanent.")]
    [InlineData("Untap And Steal Own Creature", "Instant", "Untap target creature you control and gain control of it.")]
    public void AssignRoles_DamageOrControlWordingThatIsNotRemovalInCasual_DoesNotMapToTargetedInteraction(string name, string typeLine, string oracle)
    {
        CardFact fact = Fact(name, typeLine, oracle);

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.DoesNotContain(CutLabRoleKeys.InteractionTargeted, roles);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AssignRoles_TriggeredLegendaryCreatureRemovalOracleInCasual_MapsToTargetedInteraction(bool isCommander)
    {
        CardFact fact = Fact(
            "Reaper King",
            "Legendary Artifact Creature — Scarecrow",
            "Other Scarecrow creatures you control get +1/+1.\nWhenever another Scarecrow you control enters, destroy target permanent.") with
        {
            IsCommander = isCommander,
        };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Contains(CutLabRoleKeys.InteractionTargeted, roles);
        Assert.DoesNotContain(CutLabRoleKeys.InteractionMass, roles);
    }

    [Theory]
    [InlineData("Change the target of target spell with a single target. You lose life equal to that spell's mana value.", true)]
    [InlineData("You may choose new targets for target spell or ability.", true)]
    [InlineData("Change the target of target spell or ability with a single target.", true)]
    [InlineData("Copy target instant or sorcery spell. You may choose new targets for the copy.", false)]
    public void AssignRoles_SpellRedirectionOracleInCasual_MapsOnlyRedirectsToTargetedInteraction(string oracle, bool expected)
    {
        CardFact fact = Fact("Spell redirection", "Instant", oracle: oracle);

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Equal(expected, roles.Contains("interaction-targeted"));
    }

    [Fact]
    public void AssignRoles_RegrowthOracleInCasual_DoesNotMapToTargetedInteraction()
    {
        CardFact fact = Fact(
            "Regrowth",
            "Sorcery",
            oracle: "Return target card from your graveyard to your hand.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.DoesNotContain("interaction-targeted", roles);
    }

    [Fact]
    public void AssignRoles_InteractionCategoryWithoutRemovalOracle_MapsToTargetedInteraction()
    {
        CardFact fact = Fact("Category Interaction", "Creature");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Interaction"], ManabaseMode.Casual);

        Assert.Contains("interaction-targeted", roles);
    }

    [Fact]
    public void AssignRoles_ProtectionCategory_DoesNotMapToTargetedInteraction()
    {
        CardFact fact = Fact("Mother of Runes", "Creature", oracle: "{T}: Target creature you control gains protection from the color of your choice until end of turn.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Protection"], ManabaseMode.Casual);

        Assert.DoesNotContain("interaction-targeted", roles);
    }

    [Fact]
    public void AssignRoles_LandFaceWithOracleCounterspellAndNoCategories_RetainsInteraction()
    {
        CardFact fact = Fact("Jwari Disruption // Jwari Ruins", "Instant // Land", oracle: "Counter target spell unless its controller pays {1}.") with { HasLandFace = true };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Cedh);

        Assert.Contains("lands", roles);
        Assert.Contains("interaction-targeted", roles);
    }

    [Fact]
    public void AssignRoles_LandFaceWithOracleCounterspellAndLandCategory_RetainsInteraction()
    {
        CardFact fact = Fact("Jwari Disruption // Jwari Ruins", "Instant // Land", oracle: "Counter target spell unless its controller pays {1}.") with { HasLandFace = true };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Land"], ManabaseMode.Cedh);

        Assert.Contains("interaction-targeted", roles);
    }

    [Fact]
    public void AssignRoles_LandWithOracleWinConditionAndNoCategories_RetainsPayoff()
    {
        CardFact fact = Fact("Oracle Win Land", "Land", oracle: "You win the game.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Contains("lands", roles);
        Assert.Contains("payoffs", roles);
    }

    [Fact]
    public void AssignRoles_LandFaceWithOnlyCounterspellCategory_DoesNotGainInteraction()
    {
        CardFact fact = Fact("Category-Only Land", "Land", oracle: "{T}: Add {C}.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Counterspell"], ManabaseMode.Cedh);

        Assert.Equal(["lands"], roles);
    }

    [Fact]
    public void AssignRoles_LandFaceWithOracleCounterspellAndCounterspellCategory_RetainsInteraction()
    {
        CardFact fact = Fact("Jwari Disruption // Jwari Ruins", "Instant // Land", oracle: "Counter target spell unless its controller pays {1}.") with { HasLandFace = true };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Counterspell"], ManabaseMode.Cedh);

        Assert.Contains("interaction-targeted", roles);
    }

    [Fact]
    public void AssignRoles_LandFaceWithOracleBounceAndInteractionCategory_RetainsInteraction()
    {
        CardFact fact = Fact("Sink into Stupor // Soporific Springs", "Instant // Land", oracle: "Return target spell or nonland permanent an opponent controls to its owner's hand.") with { HasLandFace = true };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Interaction"], ManabaseMode.Cedh);

        Assert.Contains("interaction-targeted", roles);
    }

    [Fact]
    public void AssignRoles_LandFaceWithOnlyInteractionCategory_DoesNotGainInteraction()
    {
        CardFact fact = Fact("Category-Only Modal Land", "Instant // Land", oracle: "{T}: Add {C}.") with { HasLandFace = true };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Interaction"], ManabaseMode.Cedh);

        Assert.DoesNotContain("interaction-targeted", roles);
    }

    [Fact]
    public void AssignRoles_CasualLandFaceWithOracleCounterspellAndInteractionCategory_RetainsInteraction()
    {
        CardFact fact = Fact("Jwari Disruption // Jwari Ruins", "Instant // Land", oracle: "Counter target spell unless its controller pays {1}.") with { HasLandFace = true };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Interaction"], ManabaseMode.Casual);

        Assert.Contains("interaction-targeted", roles);
    }

    [Fact]
    public void AssignRoles_CasualLandFaceWithOracleBounceAndInteractionCategory_RetainsInteraction()
    {
        CardFact fact = Fact("Sink into Stupor // Soporific Springs", "Instant // Land", oracle: "Return target spell or nonland permanent an opponent controls to its owner's hand.") with { HasLandFace = true };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Interaction"], ManabaseMode.Casual);

        Assert.Contains("interaction-targeted", roles);
    }

    [Fact]
    public void AssignRoles_MappedSpellFrontMdfc_KeepsLandsAndSpellFaceInteraction()
    {
        var card = new ScryfallCardData
        {
            Name = "Fell the Profane // Fell Mire",
            TypeLine = "Instant // Land",
            Cmc = 4,
            Layout = "modal_dfc",
            ProducedMana = ["B"],
            CardFaces =
            [
                new()
                {
                    Name = "Fell the Profane",
                    ManaCost = "{2}{B}{B}",
                    TypeLine = "Instant",
                    OracleText = "Destroy target creature or planeswalker."
                },
                new()
                {
                    Name = "Fell Mire",
                    ManaCost = "",
                    TypeLine = "Land",
                    OracleText = "As this land enters, you may pay 3 life. If you don't, it enters tapped.\n{T}: Add {B}."
                }
            ]
        };
        CardFact fact = ScryfallCardFactMapper.ToCardFact(card, 1);
        Assert.NotNull(fact.LandFaceOracleText);

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Contains("lands", roles);
        Assert.Contains("interaction-targeted", roles);
    }

    [Theory]
    [InlineData("Interaction")]
    [InlineData("Counterspell")]
    public void AssignRoles_CasualLandFaceWithOnlyInteractionCategory_MapsToExactlyLands(string category)
    {
        CardFact fact = Fact("Category-Only Modal Land", "Instant // Land", oracle: "{T}: Add {C}.") with { HasLandFace = true };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [category], ManabaseMode.Casual);

        Assert.Equal(["lands"], roles);
    }

    [Theory]
    [InlineData("You win the game.", true)]
    [InlineData("{T}: Add {C}.", false)]
    public void AssignRoles_LandFaceWithWinConditionCategory_UsesOracleForPayoff(string oracle, bool expectsPayoff)
    {
        CardFact fact = Fact("Win-Tagged Modal Land", "Sorcery // Land", oracle: oracle) with { HasLandFace = true };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Win Condition"], ManabaseMode.Cedh);

        Assert.Equal(expectsPayoff, roles.Contains("payoffs"));
    }

    [Theory]
    [InlineData("Boseiju, Who Endures", "Legendary Land", "Channel \u2014 {1}{G}, Discard Boseiju, Who Endures: Destroy target artifact, enchantment, or nonbasic land an opponent controls.", false)]
    [InlineData("Fell the Profane // Fell Mire", "Sorcery // Land", "Destroy target creature or planeswalker.", true)]
    public void AssignRoles_LandWithOracleRemoval_RetainsTargetedInteraction(string name, string typeLine, string oracle, bool hasLandFace)
    {
        CardFact fact = Fact(name, typeLine, oracle: oracle) with { HasLandFace = hasLandFace };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Contains("lands", roles);
        Assert.Contains("interaction-targeted", roles);
    }

    [Fact]
    public void AssignRoles_Cultivate_MapsToRampOnly()
    {
        CardFact fact = Fact(
            "Cultivate",
            "Sorcery",
            oracle: "Search your library for up to two basic land cards, reveal those cards, put one onto the battlefield tapped and the other into your hand, then shuffle.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            Array.Empty<string>(),
            ManabaseMode.Casual);

        Assert.Equal(["ramp"], roles);
    }

    // Why: singular "gains protection from" is the ROADMAP-named D-06 defect (09.1-RESEARCH.md).
    // Assert.Contains rather than Assert.Equal, because a Cleric with a tap ability may
    // legitimately earn other roles beyond protection and pinning the whole list would make this
    // test fail for reasons unrelated to protection.
    [Fact]
    public void AssignRoles_MotherOfRunes_MapsToProtectionOnly()
    {
        CardFact fact = Fact(
            "Mother of Runes",
            "Creature — Human Cleric",
            oracle: "{T}: Target creature you control gains protection from the color of your choice until end of turn.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            Array.Empty<string>(),
            ManabaseMode.Casual);

        Assert.Equal(["protection"], roles);
    }

    [Fact]
    public void AssignRoles_DarkRitual_MapsToRampOnly()
    {
        CardFact fact = Fact("Dark Ritual", "Instant", oracle: "Add {B}{B}{B}.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Equal(["ramp"], roles);
    }

    [Fact]
    public void AssignRoles_WishclawTalisman_MapsToTutorOnly()
    {
        CardFact fact = Fact(
            "Wishclaw Talisman",
            "Artifact",
            oracle: "{1}, {T}, Remove a wish counter from Wishclaw Talisman: Search your library for a card, put it into your hand, then shuffle. An opponent gains control of Wishclaw Talisman. Activate only during your turn.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Equal(["tutor"], roles);
    }

    [Fact]
    public void AssignRoles_ManaSymbolRock_IncludesRamp()
    {
        CardFact fact = Fact(
            "Talisman of Dominance",
            "Artifact",
            oracle: "{T}: Add {C}.\n{T}, Pay 1 life: Add {U} or {B}.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            Array.Empty<string>(),
            ManabaseMode.Casual);

        Assert.Contains("ramp", roles);
    }

    [Fact]
    public void AssignRoles_ModalDfcLandFront_MapsToLandsAndNotRamp()
    {
        CardFact fact = Fact(
            "Bala Ged Sanctuary // Bala Ged Recovery",
            "Land // Sorcery",
            oracle: "{T}: Add {G}. // Return target card from your graveyard to your hand.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            Array.Empty<string>(),
            ManabaseMode.Casual);

        Assert.Equal(["lands", "recursion"], roles);
    }

    [Fact]
    public void AssignRoles_ModalDfcSpellFrontWithLandBack_MapsToLandsAndNotRamp()
    {
        CardFact fact = Fact(
            "Sea Gate Restoration // Sea Gate, Reborn",
            "Sorcery // Land",
            oracle: "Draw cards equal to the number of cards in your hand plus one. You have no maximum hand size. // As Sea Gate, Reborn enters, you may pay 3 life. If you don't, it enters tapped.\n{T}: Add {U}.")
            with
        {
            FrontFaceOracleText = "Draw cards equal to the number of cards in your hand plus one. You have no maximum hand size.",
            HasLandFace = true,
        };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            Array.Empty<string>(),
            ManabaseMode.Casual);

        Assert.Contains("lands", roles);
        Assert.DoesNotContain("ramp", roles);
    }

    [Fact]
    public void AssignRoles_UsesFrontFaceOracleTextBeforeJoinedOracleText()
    {
        CardFact fact = Fact(
            "Invasion of Insight // Insight Engine",
            "Battle // Artifact",
            oracle: "When Invasion of Insight enters, scry 2. // At the beginning of your upkeep, draw a card.")
            with
        {
            FrontFaceOracleText = "When Invasion of Insight enters, scry 2.",
        };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            Array.Empty<string>(),
            ManabaseMode.Casual);

        Assert.DoesNotContain("draw", roles);
    }

    [Fact]
    public void AssignRoles_UnclassifiedResolvedCard_FallsBackToOther()
    {
        CardFact fact = Fact(
            "Hill Giant",
            "Creature — Giant",
            oracle: "A simple creature.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            Array.Empty<string>(),
            ManabaseMode.Casual);

        Assert.Equal(["other"], roles);
    }

    [Fact]
    public void AssignRoles_WipeByOracleHeuristic_IsMassOnly()
    {
        CardFact fact = Fact(
            "Wrath of God",
            "Sorcery",
            oracle: "Destroy all creatures. They can't be regenerated.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            Array.Empty<string>(),
            ManabaseMode.Casual);

        Assert.Equal(["interaction-mass"], roles);
    }

    [Theory]
    [InlineData("wipe")]
    [InlineData("Board Wipe")]
    [InlineData("Board Wipes")]
    [InlineData("BOARD WIPE")]
    public void AssignRoles_WipeCategoryTagWithoutHeuristic_IsMassOnly(string category)
    {
        CardFact fact = Fact(
            "Cyclonic Redirection",
            "Instant",
            oracle: "Return all nonland permanents that player controls to their owner's hand.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            [category],
            ManabaseMode.Casual);

        Assert.Equal(["interaction-mass"], roles);
    }

    [Fact]
    public void AssignRoles_SwordsToPlowshares_IsTargetedOnlyInCasualViaPreGateSignal()
    {
        CardFact fact = Fact(
            "Swords to Plowshares",
            "Instant",
            oracle: "Exile target creature. Its controller gains life equal to its power.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            Array.Empty<string>(),
            ManabaseMode.Casual);

        Assert.Equal(["interaction-targeted"], roles);
    }

    [Fact]
    public void AssignRoles_Pongify_MapsToTargetedRemovalOnly()
    {
        CardFact fact = Fact(
            "Pongify",
            "Instant",
            oracle: "Destroy target creature. It can't be regenerated. That creature's controller creates a 3/3 green Ape creature token.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Equal(["interaction-targeted"], roles);
    }

    [Theory]
    [InlineData(ManabaseMode.Cedh)]
    [InlineData(ManabaseMode.Casual)]
    public void AssignRoles_Counterspell_MapsToTargetedInteractionInEveryMode(ManabaseMode mode)
    {
        CardFact fact = Fact(
            "Counterspell",
            "Instant",
            oracle: "Counter target spell.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            Array.Empty<string>(),
            mode);

        Assert.Equal(["interaction-targeted"], roles);
    }

    [Fact]
    public void AssignRoles_GenericInteractionCategoryWithoutPredicate_MapsToTargetedInteraction()
    {
        CardFact fact = Fact(
            "Flexible Answer",
            "Artifact",
            oracle: "Artifacts you control enter untapped.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            ["answer"],
            ManabaseMode.Casual);

        Assert.Equal(["interaction-targeted"], roles);
    }

    [Fact]
    public void AssignRoles_InteractionRolesStayMutuallyExclusiveAcrossRepresentativeCards()
    {
        (CardFact Fact, IReadOnlyList<string> Categories, ManabaseMode Mode)[] samples =
        [
            (Fact("Wrath of God", "Sorcery", "Destroy all creatures. They can't be regenerated."), Array.Empty<string>(), ManabaseMode.Casual),
            (Fact("Cyclonic Redirection", "Instant", "Return all nonland permanents that player controls to their owner's hand."), ["Board Wipe"], ManabaseMode.Casual),
            (Fact("Swords to Plowshares", "Instant", "Exile target creature. Its controller gains life equal to its power."), Array.Empty<string>(), ManabaseMode.Casual),
            (Fact("Counterspell", "Instant", "Counter target spell."), Array.Empty<string>(), ManabaseMode.Cedh),
            (Fact("Flexible Answer", "Artifact", "Artifacts you control enter untapped."), ["answer"], ManabaseMode.Casual),
        ];

        foreach ((CardFact sampleFact, IReadOnlyList<string> categories, ManabaseMode mode) in samples)
        {
            IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(sampleFact, categories, mode);
            Assert.False(
                roles.Contains("interaction-targeted", StringComparer.Ordinal)
                && roles.Contains("interaction-mass", StringComparer.Ordinal),
                sampleFact.Name);
        }
    }

    [Fact]
    public void AssignRoles_RecruitPermanent_HasDrawAndEngineRoles()
    {
        var fact = new CardFact
        {
            Name = "The Queen of Dale",
            Quantity = 1,
            TypeLine = "Legendary Creature — Human Noble",
            ManaCost = "{1}{W}",
            ManaValue = 2,
            OracleText = "Whenever an opponent casts their first noncreature spell each turn, you recruit. (Draw a card, then discard a card. If you discarded a nonland card, create a 1/1 white Human Soldier creature token.)",
        };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Contains("draw", roles);
        Assert.Contains("engines", roles);
    }

    [Fact]
    public void AssignRoles_RecruitInstant_HasDrawWithoutEngine()
    {
        CardFact fact = Fact(
            "Sound the Trumpets",
            "Instant",
            oracle: "Counter target spell. If that spell's mana value was 2 or less, recruit. (Draw a card, then discard a card. If you discarded a nonland card, create a 1/1 white Human Soldier creature token.)");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.DoesNotContain("engines", roles);
        Assert.Contains("draw", roles);
    }

    [Fact]
    public void AssignRoles_RhysticStudy_CanHoldDrawAndEngineRoles()
    {
        CardFact fact = Fact(
            "Rhystic Study",
            "Enchantment",
            oracle: "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            new[] { "Card Draw" },
            ManabaseMode.Casual);

        Assert.Equal(["draw", "engines"], roles);
    }

    [Fact]
    public void AssignRoles_OneShotDrawSpell_NotEngine()
    {
        CardFact fact = Fact(
            "Quick Study",
            "Instant",
            oracle: "Draw two cards.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            new[] { "Card Draw" },
            ManabaseMode.Casual);

        Assert.Equal(["draw"], roles);
    }

    [Fact]
    public void AssignRoles_PermanentDrawEngine_IsEngine()
    {
        CardFact fact = Fact(
            "Phyrexian Arena",
            "Enchantment",
            oracle: "At the beginning of your upkeep, draw a card and you lose 1 life.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            new[] { "Card Draw" },
            ManabaseMode.Casual);

        Assert.Equal(["draw", "engines"], roles);
    }

    [Fact]
    public void AssignRoles_IsochronScepter_MapsToOtherOnly()
    {
        CardFact fact = Fact(
            "Isochron Scepter",
            "Artifact",
            oracle: "Imprint — When Isochron Scepter enters, you may exile an instant card with mana value 2 or less from your hand.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            Array.Empty<string>(),
            ManabaseMode.Casual);

        Assert.Equal(["other"], roles);
    }

    [Fact]
    public void AssignRoles_TendrilsOfAgony_HasWinconRole()
    {
        CardFact fact = Fact(
            "Tendrils of Agony",
            "Sorcery",
            oracle: "Target player loses 2 life and you gain 2 life.\nStorm (When you cast this spell, copy it for each spell cast before it this turn. You may choose new targets for the copies.)") with
        {
            ManaCost = "{2}{B}{B}",
            ManaValue = 4,
        };

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Contains("wincons", roles);
    }

    [Theory]
    [InlineData("Brain Freeze", "Instant", "Target player mills three cards.")]
    [InlineData("Empty the Warrens", "Sorcery", "Create two 1/1 red Goblin creature tokens.")]
    public void AssignRoles_NonFinisherStormSpell_HasNoWinconRole(string name, string typeLine, string effect)
    {
        CardFact fact = Fact(name, typeLine, effect + "\nStorm");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.DoesNotContain("wincons", roles);
    }

    [Fact]
    public void AssignRoles_TormentOfHailfire_IsWinconDespitePlanRolePermanentGate()
    {
        CardFact fact = Fact(
            "Torment of Hailfire",
            "Sorcery",
            oracle: "Repeat the following process X times. Each opponent loses 3 life unless that player sacrifices a nonland permanent or discards a card.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            fact,
            new[] { "Win Condition" },
            ManabaseMode.Casual);

        Assert.Equal(["wincons"], roles);
    }

    [Theory]
    [InlineData("casual", ManabaseMode.Casual)]
    [InlineData("focused", ManabaseMode.Focused)]
    [InlineData("cedh", ManabaseMode.Cedh)]
    [InlineData("3", ManabaseMode.Casual)]
    [InlineData("   ", ManabaseMode.Casual)]
    public void ResolveMode_MapsStableKeysAndDefaultsForUnknownValues(string playExperience, ManabaseMode expected)
    {
        Assert.Equal(expected, CutLabRoleAssigner.ResolveMode(playExperience));
    }

    [Theory]
    [InlineData("cEDH", ManabaseMode.Cedh)]
    [InlineData("CeDh", ManabaseMode.Cedh)]
    [InlineData("Focused", ManabaseMode.Focused)]
    [InlineData("fOCUSED", ManabaseMode.Focused)]
    [InlineData("Casual", ManabaseMode.Casual)]
    [InlineData("", ManabaseMode.Casual)]
    [InlineData("unknown", ManabaseMode.Casual)]
    public void ResolveMode_MapsPlayExperienceLabels(string? playExperience, ManabaseMode expected)
    {
        Assert.Equal(expected, CutLabRoleAssigner.ResolveMode(playExperience));
    }

    [Fact]
    public void ResolveMode_Null_FallsBackToCasual()
    {
        Assert.Equal(ManabaseMode.Casual, CutLabRoleAssigner.ResolveMode(null));
    }

    [Fact]
    public void AssignRoles_Reanimate_MatchesRecursionContract()
    {
        CardFact fact = Fact("Reanimate", "Sorcery", "Put target creature card from a graveyard onto the battlefield under your control. You lose life equal to that card's mana value.");
        Assert.Equal(["recursion"], CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual));
    }

    [Fact]
    public void AssignRoles_TheSoulStone_MatchesRecursionContract()
    {
        CardFact fact = Fact("The Soul Stone", "Legendary Artifact — Infinity Stone", "Indestructible\n{T}: Add {B}.\n{6}{B}, {T}, Exile a creature you control: Harness The Soul Stone. (Once harnessed, its ∞ ability is active.)\n∞ — At the beginning of your upkeep, return target creature card from your graveyard to the battlefield.");
        Assert.Equal(["ramp", "recursion"], CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual));
    }

    [Fact]
    public void AssignRoles_BojukaBog_MatchesRecursionContract()
    {
        CardFact fact = Fact("Bojuka Bog", "Land", "This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}.");
        Assert.Equal(["lands", "interaction-targeted"], CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual));
    }

    [Fact]
    public void AssignRoles_MultipleRolesIncludingRecursion_UsesCanonicalOrder()
    {
        CardFact fact = Fact("Mind Stone", "Artifact", "{T}: Add {C}.\n{1}, {T}, Sacrifice Mind Stone: Draw a card.");

        var roles = CutLabRoleAssigner.AssignRoles(fact, ["Recursion"], ManabaseMode.Casual);

        Assert.Equal(["ramp", "draw", "engines", "recursion"], roles);
        Assert.Equal(CutLabRoleOverrideRules.CanonicalOrder.Where(roles.Contains), roles);
    }

    [Fact]
    public void AssignRoles_RecursionTagOnly_EmitsRecursion()
    {
        Assert.Equal(["recursion"], CutLabRoleAssigner.AssignRoles(Fact("Category-only", "Artifact", ""), ["Recursion"], ManabaseMode.Casual));
    }

    [Fact]
    public void AssignRoles_RecursionOnBackFace_DoesNotReadPastExplicitFront()
    {
        CardFact fact = Fact("Bala Ged Sanctuary // Bala Ged Recovery", "Land // Sorcery",
            "{T}: Add {G}. // Return target card from your graveyard to your hand.") with
        {
            FrontFaceOracleText = "{T}: Add {G}.",
        };
        Assert.Equal(["lands"], CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual));
    }

    [Fact]
    public void AssignRoles_StaxTagOnly_EmitsStax()
    {
        Assert.Equal(["stax"], CutLabRoleAssigner.AssignRoles(Fact("Category-only", "Artifact", ""), ["StAx"], ManabaseMode.Casual));
    }

    [Theory]
    [InlineData("Authority of the Consuls", "Creatures your opponents control enter tapped.", true)]
    [InlineData("Silence", "Your opponents can't cast spells this turn.", false)]
    public void AssignRoles_StaxDetector_MatchesContract(string name, string oracle, bool expected)
    {
        Assert.Equal(expected, CutLabRoleAssigner.AssignRoles(Fact(name, "Enchantment", oracle), [], ManabaseMode.Casual).Contains("stax"));
    }

    [Fact]
    public void AssignRoles_StaxOnBackFace_DoesNotReadPastExplicitFront()
    {
        CardFact fact = Fact("Synthetic", "Artifact", "Creatures your opponents control enter tapped.") with
        {
            FrontFaceOracleText = "{T}: Add {C}.",
        };
        Assert.DoesNotContain("stax", CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual));
    }

    [Theory]
    [InlineData("Boseiju, Who Endures", "G", "Channel — {1}{G}, Discard Boseiju, Who Endures: Destroy target artifact, enchantment, or nonbasic land an opponent controls. That player may search their library for a land card with a basic land type, put it onto the battlefield, then shuffle. This ability costs {1} less to activate for each legendary creature you control.", true, true, false)]
    [InlineData("Otawara, Soaring City", "U", "Channel — {3}{U}, Discard Otawara, Soaring City: Return target artifact, creature, enchantment, or planeswalker to its owner's hand. This ability costs {1} less to activate for each legendary creature you control.", false, true, false)]
    [InlineData("Eiganjo, Seat of the Empire", "W", "Channel — {2}{W}, Discard Eiganjo, Seat of the Empire: Eiganjo, Seat of the Empire deals 4 damage to target attacking or blocking creature. This ability costs {1} less to activate for each legendary creature you control.", false, true, false)]
    [InlineData("Takenuma, Abandoned Mire", "B", "Channel — {3}{B}, Discard Takenuma, Abandoned Mire: Mill three cards, then return a creature or planeswalker card from your graveyard to your hand. This ability costs {1} less to activate for each legendary creature you control.", false, false, true)]
    [InlineData("Sokenzan, Crucible of Defiance", "R", "Channel — {3}{R}, Discard Sokenzan, Crucible of Defiance: Create two 1/1 colorless Spirit creature tokens. They gain haste until end of turn. This ability costs {1} less to activate for each legendary creature you control.", false, false, false)]
    public void AssignRoles_ChannelLands_InteractionDependsOnFinalRoles(
        string name, string color, string ability, bool legacyInteraction, bool finalInteraction, bool recursion)
    {
        CardFact fact = Fact(name, "Legendary Land", $"{{T}}: Add {{{color}}}.\n{ability}") with
        {
            IsInstantSpeed = CardInstantSpeed.IsInstantSpeed(["Legendary Land"], ["Channel"]),
        };
        string[] Expected(bool interaction) => interaction
            ? ["lands", "interaction-targeted"]
            : recursion ? ["lands", "recursion"] : ["lands"];

        Assert.Equal(Expected(legacyInteraction), CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Cedh));
        Assert.Equal(Expected(legacyInteraction), CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Cedh, simFinalRoles: false));
        Assert.Equal(Expected(finalInteraction), CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Cedh, simFinalRoles: true));
    }

    private static CardFact Fact(string name, string typeLine, string? oracle = null) => new()
    {
        Name = name,
        Quantity = 1,
        TypeLine = typeLine,
        OracleText = oracle,
        ManaValue = 0,
    };
}
