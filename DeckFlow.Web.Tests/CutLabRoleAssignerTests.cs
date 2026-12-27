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

        Assert.Equal(["payoffs", "wincons"], roles);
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

    private const string ImpactTremorsOracle = "Whenever a creature you control enters, this enchantment deals 1 damage to each opponent.";
    private const string BloodArtistOracle = "Whenever this creature or another creature dies, target player loses 1 life and you gain 1 life.";
    private const string MayhemDevilOracle = "Whenever a player sacrifices a permanent, this creature deals 1 damage to any target.";
    private const string CoatOfArmsOracle = "Each creature gets +1/+1 for each other creature on the battlefield that shares at least one creature type with it. (For example, if two Goblin Warriors and a Goblin Shaman are on the battlefield, each gets +2/+2.)";
    private const string LightningBoltOracle = "Lightning Bolt deals 3 damage to any target.";

    [Theory]
    [InlineData("Impact Tremors", "Enchantment", ImpactTremorsOracle)]
    [InlineData("Blood Artist", "Creature — Vampire", BloodArtistOracle)]
    [InlineData("Guttersnipe", "Creature — Goblin Shaman", "Whenever you cast an instant or sorcery spell, this creature deals 2 damage to each opponent.")]
    [InlineData("Purphoros, God of the Forge", "Legendary Enchantment Creature — God", "Indestructible\nAs long as your devotion to red is less than five, Purphoros isn't a creature.\nWhenever another creature you control enters, Purphoros deals 2 damage to each opponent.\n{2}{R}: Creatures you control get +1/+0 until end of turn.")]
    [InlineData("Sanguine Bond", "Enchantment", "Whenever you gain life, target opponent loses that much life.")]
    [InlineData("Mayhem Devil", "Creature — Devil", MayhemDevilOracle)]
    [InlineData("Warstorm Surge", "Enchantment", "Whenever a creature you control enters, it deals damage equal to its power to any target.")]
    [InlineData("Niv-Mizzet, Parun", "Legendary Creature — Dragon Wizard", "This spell can't be countered.\nFlying\nWhenever you draw a card, Niv-Mizzet deals 1 damage to any target.\nWhenever a player casts an instant or sorcery spell, you draw a card.")]
    [InlineData("Orcish Bowmasters", "Creature — Orc Archer", "Flash\nWhen this creature enters and whenever an opponent draws a card except the first one they draw in each of their draw steps, this creature deals 1 damage to any target. Then amass Orcs 1.")]
    [InlineData("Aetherflux Reservoir", "Artifact", "Whenever you cast a spell, you gain 1 life for each spell you've cast this turn.\nPay 50 life: This artifact deals 50 damage to any target.")]
    [InlineData("Shared Animosity", "Enchantment", "Whenever a creature you control attacks, it gets +1/+0 until end of turn for each other attacking creature that shares a creature type with it.")]
    [InlineData("Coat of Arms", "Artifact", CoatOfArmsOracle)]
    [InlineData("Cathars' Crusade", "Enchantment", "Whenever a creature you control enters, put a +1/+1 counter on each creature you control.")]
    [InlineData("Beastmaster Ascension", "Enchantment", "Whenever a creature you control attacks, you may put a quest counter on this enchantment.\nAs long as this enchantment has seven or more quest counters on it, creatures you control get +5/+5.")]
    [InlineData("Avenger of Zendikar", "Creature — Elemental", "When this creature enters, create a 0/1 green Plant creature token for each land you control.\nLandfall — Whenever a land you control enters, you may put a +1/+1 counter on each Plant creature you control.")]
    [InlineData("Overrun", "Sorcery", "Creatures you control get +3/+3 and gain trample until end of turn. (Each of those creatures can deal excess combat damage to the player or planeswalker it's attacking.)")]
    [InlineData("Exsanguinate", "Sorcery", "Each opponent loses X life. You gain life equal to the life lost this way.")]
    [InlineData("Return of the Wildspeaker", "Instant", "Choose one —\n• Draw cards equal to the greatest power among non-Human creatures you control.\n• Non-Human creatures you control get +3/+3 until end of turn.")]
    [InlineData("Felidar Retreat", "Enchantment", "Landfall — Whenever a land you control enters, choose one —\n• Create a 2/2 white Cat Beast creature token.\n• Put a +1/+1 counter on each creature you control. Those creatures gain vigilance until end of turn.")]
    [InlineData("Door of Destinies", "Artifact", "As this artifact enters, choose a creature type.\nWhenever you cast a spell of the chosen type, put a charge counter on this artifact.\nCreatures you control of the chosen type get +1/+1 for each charge counter on this artifact.")]
    [InlineData("Chronicle of Victory", "Legendary Artifact", "As Chronicle of Victory enters, choose a creature type.\nCreatures you control of the chosen type get +2/+2 and have first strike and trample.\nWhenever you cast a spell of the chosen type, draw a card.")]
    [InlineData("Thunderfoot Baloth", "Creature — Beast", "Trample\nLieutenant — As long as you control your commander, this creature gets +2/+2 and other creatures you control get +2/+2 and have trample.")]
    [InlineData("Elvish Warmaster", "Creature — Elf Warrior", "Whenever one or more other Elves you control enter, create a 1/1 green Elf Warrior creature token. This ability triggers only once each turn.\n{5}{G}{G}: Elves you control get +2/+2 and gain deathtouch until end of turn.")]
    [InlineData("Tendershoot Dryad", "Creature — Dryad", "Ascend (If you control ten or more permanents, you get the city's blessing for the rest of the game.)\nAt the beginning of each upkeep, create a 1/1 green Saproling creature token.\nSaprolings you control get +2/+2 as long as you have the city's blessing.")]
    [InlineData("Ouroboroid", "Creature — Plant Wurm", "At the beginning of combat on your turn, put X +1/+1 counters on each creature you control, where X is this creature's power.")]
    [InlineData("Unholy Annex // Ritual Chamber", "Enchantment — Room", "At the beginning of your end step, draw a card. If you control a Demon, each opponent loses 2 life and you gain 2 life. Otherwise, you lose 2 life.\n(You may cast either half. That door unlocks on the battlefield. As a sorcery, you may pay the mana cost of a locked door to unlock it.)")]
    [InlineData("Caldera Pyremaw", "Creature — Dragon", "Flying\nWhenever you cast an instant or sorcery spell, put a +1/+1 counter on this creature. Then this creature deals damage equal to its power to target opponent.")]
    [InlineData("Black Waltz No. 3", "Legendary Creature — Wizard", "Flying, deathtouch\nWhenever you cast a noncreature spell, Black Waltz No. 3 deals 2 damage to each opponent.")]
    [InlineData("Relentless Assault", "Sorcery", "Untap all creatures that attacked this turn. After this main phase, there is an additional combat phase followed by an additional main phase.")]
    [InlineData("Agent of the Iron Throne", "Legendary Enchantment — Background", "Commander creatures you own have \"Whenever an artifact or creature you control is put into a graveyard from the battlefield, each opponent loses 1 life.\"")]
    [InlineData("Bio-Asset Allocator", "Artifact Creature — Borg", "Artifact creatures you control have \"Whenever this creature attacks, each opponent loses 1 life and you gain 1 life.\"")]
    [InlineData("Caretaker's Talent", "Enchantment — Class", "(Gain the next level as a sorcery to add its ability.)\nWhenever one or more tokens you control enter, draw a card. This ability triggers only once each turn.\n{W}: Level 2\nWhen this Class becomes level 2, create a token that's a copy of target token you control.\n{3}{W}: Level 3\nCreature tokens you control get +2/+2.")]
    [InlineData("Summon: Knights of Round", "Enchantment Creature — Saga Knight", "(As this Saga enters and after your draw step, add a lore counter. Sacrifice after V.)\nI, II, III, IV — Create three 2/2 white Knight creature tokens.\nV — Ultimate End — Other creatures you control get +2/+2 until end of turn. Put an indestructible counter on each of them.\nIndestructible")]
    [InlineData("Moraug, Fury of Akoum", "Legendary Creature — Minotaur Warrior", "Each creature you control gets +1/+0 for each time it has attacked this turn.\nLandfall — Whenever a land you control enters, if it's your main phase, there's an additional combat phase after this phase. At the beginning of that combat, untap all creatures you control.")]
    [InlineData("Sheoldred, the Apocalypse", "Legendary Creature — Phyrexian Praetor", "Deathtouch\nWhenever you draw a card, you gain 2 life.\nWhenever an opponent draws a card, they lose 2 life.")]
    [InlineData("Massacre Wurm", "Creature — Phyrexian Wurm", "When this creature enters, creatures your opponents control get -2/-2 until end of turn.\nWhenever a creature an opponent controls dies, that player loses 2 life.")]
    [InlineData("Kambal, Consul of Allocation", "Legendary Creature — Human Advisor", "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.")]
    [InlineData("Nekusar, the Mindrazer", "Legendary Creature — Zombie Wizard", "At the beginning of each player's draw step, that player draws an additional card.\nWhenever an opponent draws a card, Nekusar deals 1 damage to that player.")]
    [InlineData("Razorkin Needlehead", "Creature — Human Assassin", "This creature has first strike during your turn.\nWhenever an opponent draws a card, this creature deals 1 damage to them.")]
    [InlineData("Suture Priest", "Creature — Phyrexian Cleric", "Whenever another creature you control enters, you may gain 1 life.\nWhenever a creature an opponent controls enters, you may have that player lose 1 life.")]
    [InlineData("Bloodchief Ascension", "Enchantment", "At the beginning of each end step, if an opponent lost 2 or more life this turn, you may put a quest counter on this enchantment. (Damage causes loss of life.)\nWhenever a card is put into an opponent's graveyard from anywhere, if this enchantment has three or more quest counters on it, you may have that player lose 2 life. If you do, you gain 2 life.")]
    [InlineData("Painful Quandary", "Enchantment", "Whenever an opponent casts a spell, that player loses 5 life unless they discard a card.")]
    [InlineData("Emberwilde Captain", "Creature — Djinn Pirate", "When this creature enters, you become the monarch.\nWhenever an opponent attacks you while you're the monarch, this creature deals damage to that player equal to the number of cards in their hand.")]
    [InlineData("Gleeful Arsonist", "Creature — Human Wizard", "Whenever an opponent casts a noncreature spell, this creature deals damage equal to its power to that player.\nUndying (When this creature dies, if it had no +1/+1 counters on it, return it to the battlefield under its owner's control with a +1/+1 counter on it.)")]
    [InlineData("Vial Smasher the Fierce", "Legendary Creature — Goblin Berserker", "Whenever you cast your first spell each turn, choose an opponent at random. Vial Smasher deals damage equal to that spell's mana value to that player or a planeswalker that player controls.\nPartner (You can have two commanders if both have partner.)")]
    [InlineData("Barrensteppe Siege", "Enchantment", "As this enchantment enters, choose Abzan or Mardu.\n• Abzan — At the beginning of your end step, put a +1/+1 counter on each creature you control.\n• Mardu — At the beginning of your end step, if a creature died under your control this turn, each opponent sacrifices a creature of their choice.")]
    [InlineData("Cordial Vampire", "Creature — Vampire", "Whenever this creature or another creature dies, put a +1/+1 counter on each Vampire you control.")]
    [InlineData("Eggnogger's 'Stache", "Artifact", "Lands you control have \"{T}: Refill your mug with a festive drink.\" (If you don't have a mug, go grab a mug! It's the holidays!)\nAt the beginning of combat on your turn, if you have a drink 'stache, put two +1/+1 counters on each creature you control.")]
    [InlineData("Opponent's Upkeep", "Enchantment", "At the beginning of each opponent's upkeep, that opponent loses 1 life.")]
    [InlineData("Creature Controller", "Enchantment", "Whenever a creature an opponent controls dies, this enchantment deals 1 damage to its controller.")]
    [InlineData("Permanent Controller", "Enchantment", "Whenever a permanent an opponent controls leaves the battlefield, that permanent's controller loses 2 life.")]
    [InlineData("Spell Controller", "Enchantment", "Whenever an opponent copies a spell, this enchantment deals 1 damage to that spell's controller.")]
    [InlineData("Team Double Strike", "Instant", "Creatures you control gain double strike until end of turn.")]
    [InlineData("Steel Overseer", "Artifact Creature — Construct", "{T}: Put a +1/+1 counter on each artifact creature you control.")]
    [InlineData("Shalai, Voice of Plenty", "Legendary Creature — Angel", "Flying\nYou, planeswalkers you control, and other creatures you control have hexproof.\n{4}{G}{G}: Put a +1/+1 counter on each creature you control.")]
    [InlineData("Mikaeus, the Lunarch", "Legendary Creature — Human Cleric", "Mikaeus enters with X +1/+1 counters on it.\n{T}: Put a +1/+1 counter on Mikaeus.\n{T}, Remove a +1/+1 counter from Mikaeus: Put a +1/+1 counter on each other creature you control.")]
    [InlineData("Brainstealer Dragon", "Creature — Dragon Horror", "Flying\nAt the beginning of your end step, exile the top card of each opponent's library. You may play those cards for as long as they remain exiled. If you cast a spell this way, you may spend mana as though it were mana of any color to cast it.\nWhenever a nonland permanent an opponent owns enters the battlefield under your control, they lose life equal to its mana value.")]
    [InlineData("Palantír of Orthanc", "Legendary Artifact", "At the beginning of your end step, put an influence counter on Palantír of Orthanc and scry 2. Then target opponent may have you draw a card. If that player doesn't, you mill X cards, where X is the number of influence counters on Palantír of Orthanc, and that player loses life equal to the total mana value of those cards.")]
    [InlineData("Kediss, Emberclaw Familiar", "Legendary Creature — Elemental Lizard", "Whenever a commander you control deals combat damage to an opponent, it deals that much damage to each other opponent.\nPartner (You can have two commanders if both have partner.)")]
    [InlineData("Stuffy Doll", "Artifact Creature — Construct", "Indestructible\nAs this creature enters, choose a player.\nWhenever this creature is dealt damage, it deals that much damage to the chosen player.\n{T}: This creature deals 1 damage to itself.")]
    [InlineData("Revenge of Ravens", "Enchantment", "Whenever a creature attacks you or a planeswalker you control, that creature's controller loses 1 life and you gain 1 life.")]
    [InlineData("Raid Bombardment", "Enchantment", "Whenever a creature you control with power 2 or less attacks, this enchantment deals 1 damage to the player or planeswalker that creature is attacking.")]
    [InlineData("Hellrider", "Creature — Devil", "Haste\nWhenever a creature you control attacks, this creature deals 1 damage to the player or planeswalker it's attacking.")]
    [InlineData("Canopy Gargantuan", "Creature — Dragon", "Flying, ward {2}\nAt the beginning of your upkeep, put a number of +1/+1 counters on each other creature you control equal to that creature's toughness.")]
    [InlineData("Akroma's Will", "Instant", "Choose one. If you control a commander as you cast this spell, you may choose both instead.\n• Creatures you control gain flying, vigilance, and double strike until end of turn.\n• Creatures you control gain lifelink, indestructible, and protection from each color until end of turn.")]
    [InlineData("Rise of the Eldrazi", "Sorcery", "This spell can't be countered.\nDestroy target permanent. Target player draws four cards. Take an extra turn after this one.\nExile Rise of the Eldrazi.")]
    [InlineData("Karn's Temporal Sundering", "Legendary Sorcery", "(You may cast a legendary sorcery only if you control a legendary creature or planeswalker.)\nTarget player takes an extra turn after this one. Return up to one target nonland permanent to its owner's hand. Exile Karn's Temporal Sundering.")]
    [InlineData("Attack Reward", "Enchantment", "Whenever a creature you control attacks, this enchantment deals 1 damage to the defending player.")]
    [InlineData("Delete", "Sorcery", "Delete deals X damage to each nonartifact creature and each player.")]
    [InlineData("Soulfire Eruption", "Sorcery", "Choose any number of target creatures, planeswalkers, and/or players. For each of them, exile the top card of your library, then Soulfire Eruption deals damage equal to that card's mana value to that permanent or player. You may play the exiled cards until the end of your next turn.")]
    [InlineData("Firestorm", "Instant", "As an additional cost to cast this spell, discard X cards.\nFirestorm deals X damage to each of X targets.")]
    [InlineData("Fumulus, the Infestation", "Legendary Creature — Vampire Insect", "Flying, deathtouch\nWhenever a player sacrifices a nontoken creature, create a 1/1 black Insect creature token with flying.\nWhenever an Insect, Leech, Slug, or Worm you control attacks, defending player loses 1 life and you gain 1 life.")]
    [InlineData("Brutal Hordechief", "Creature — Orc Warrior", "Whenever a creature you control attacks, defending player loses 1 life and you gain 1 life.\n{3}{R/W}{R/W}: Creatures your opponents control block this turn if able, and you choose how those creatures block.")]
    [InlineData("Leeching Sliver", "Creature — Sliver", "Whenever a Sliver you control attacks, defending player loses 1 life.")]
    [InlineData("Entropic Battlecruiser", "Artifact — Spacecraft", "Station (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. Station only as a sorcery. It's an artifact creature at 8+.)\n1+ | Whenever an opponent discards a card, they lose 3 life.\n8+ | Flying, deathtouch\nWhenever this Spacecraft attacks, each opponent discards a card. Each opponent who can't loses 3 life.")]
    [InlineData("Triggered Planeswalker", "Legendary Planeswalker", "+1: Draw a card.\nWhenever a creature you control attacks, defending player loses 1 life.")]
    public void AssignRoles_PayoffOracleWithNoCategories_HasPayoff(string name, string typeLine, string oracle)
    {
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(Fact(name, typeLine, oracle), [], ManabaseMode.Casual);

        Assert.Contains("payoffs", roles);
    }

    [Fact]
    public void AssignRoles_QuotedGrantedAbility_PreservesOnlySharedPermanentPayoff()
    {
        const string name = "Quoted granted ability";
        const string oracle = "Whenever you cast a spell, create a token with \"At the beginning of your end step, each opponent loses 1 life.\"";

        Assert.False(CutLabPayoffText.IsPayoff("Enchantment", oracle, name));
        Assert.Contains("payoffs", CutLabRoleAssigner.AssignRoles(Fact(name, "Enchantment", oracle), [], ManabaseMode.Casual));
        Assert.DoesNotContain("payoffs", CutLabRoleAssigner.AssignRoles(Fact(name, "Sorcery", oracle), [], ManabaseMode.Casual));
    }

    [Theory]
    [InlineData("All That Glitters", "Enchantment — Aura", "Enchant creature\nEnchanted creature gets +1/+1 for each artifact and/or enchantment you control.")]
    [InlineData("Storm-Kiln Artist", "Creature — Dwarf Shaman", "This creature gets +1/+0 for each artifact you control.\nMagecraft — Whenever you cast or copy an instant or sorcery spell, create a Treasure token. (It's an artifact with \"{T}, Sacrifice this token: Add one mana of any color.\")")]
    [InlineData("Ethereal Armor", "Enchantment — Aura", "Enchant creature\nEnchanted creature gets +1/+1 for each enchantment you control and has first strike.")]
    [InlineData("Glorious Anthem", "Enchantment", "Creatures you control get +1/+1.")]
    [InlineData("Bastion Protector", "Creature — Human Soldier", "Commander creatures you control get +2/+2 and have indestructible.")]
    [InlineData("Walking Ballista", "Artifact Creature — Construct", "This creature enters with X +1/+1 counters on it.\n{4}: Put a +1/+1 counter on this creature.\nRemove a +1/+1 counter from this creature: It deals 1 damage to any target.")]
    [InlineData("Goblin Bombardment", "Enchantment", "Sacrifice a creature: This enchantment deals 1 damage to any target.")]
    [InlineData("Inferno Titan", "Creature — Giant", "{R}: This creature gets +1/+0 until end of turn.\nWhenever this creature enters or attacks, it deals 3 damage divided as you choose among one, two, or three targets.")]
    [InlineData("Lightning Bolt", "Instant", LightningBoltOracle)]
    [InlineData("Shivan Dragon", "Creature — Dragon", "Flying\n{R}: This creature gets +1/+0 until end of turn.")]
    [InlineData("Sulfuric Vortex", "Enchantment", "At the beginning of each player's upkeep, this enchantment deals 2 damage to that player.\nIf a player would gain life, that player gains no life instead.")]
    [InlineData("Soul Warden", "Creature — Human Cleric", "Whenever another creature enters, you gain 1 life.")]
    [InlineData("Flopsie, Bumi's Buddy", "Legendary Creature — Ape Goat", "When Flopsie enters, put a +1/+1 counter on each creature you control.\nEach creature you control with power 4 or greater can't be blocked by more than one creature.")]
    [InlineData("Temur Battle Rage", "Instant", "Target creature gains double strike until end of turn.\nFerocious — That creature also gains trample until end of turn if you control a creature with power 4 or greater.")]
    [InlineData("Assault Strobe", "Sorcery", "Target creature gains double strike until end of turn. (It deals both first-strike and regular combat damage.)")]
    [InlineData("Oliphaunt", "Creature — Elephant", "Trample\nWhenever this creature attacks, another target creature you control gets +2/+0 and gains trample until end of turn.\nMountaincycling {1} ({1}, Discard this card: Search your library for a Mountain card, reveal it, put it into your hand, then shuffle.)")]
    [InlineData("Arabella, Abandoned Doll", "Legendary Artifact Creature — Toy", "Whenever Arabella attacks, it deals X damage to each opponent and you gain X life, where X is the number of creatures you control with power 2 or less.")]
    [InlineData("Mysidian Elder", "Creature — Human Wizard", "When this creature enters, create a 0/1 black Wizard creature token with \"Whenever you cast a noncreature spell, this token deals 1 damage to each opponent.\"")]
    [InlineData("Intangible Virtue", "Enchantment", "Creature tokens you control get +1/+1 and have vigilance.")]
    [InlineData("Rising of the Day", "Enchantment", "Creatures you control have haste.\nLegendary creatures you control get +1/+0.")]
    [InlineData("Manabarbs", "Enchantment", "Whenever a player taps a land for mana, this enchantment deals 1 damage to that player.")]
    [InlineData("Quietus Spike", "Artifact — Equipment", "Equipped creature has deathtouch.\nWhenever equipped creature deals combat damage to a player, that player loses half their life, rounded up.\nEquip {3}")]
    [InlineData("Ballista Charger", "Artifact — Vehicle", "Whenever this Vehicle attacks, it deals 1 damage to any target.\nCrew 3 (Tap any number of creatures you control with total power 3 or more: This Vehicle becomes an artifact creature until end of turn.)")]
    [InlineData("Buccaneer's Bravado", "Instant", "Choose one —\n• Target creature gets +1/+1 and gains first strike until end of turn.\n• Target Pirate gets +1/+1 and gains double strike until end of turn.")]
    [InlineData("Violent Urge", "Instant", "Target creature gets +1/+0 and gains first strike until end of turn.\nDelirium — If there are four or more card types among cards in your graveyard, that creature gains double strike until end of turn.")]
    [InlineData("Quick Draw", "Instant", "Target creature you control gets +1/+1 and gains first strike until end of turn. Creatures target opponent controls lose first strike and double strike until end of turn.")]
    [InlineData("Practiced Offense", "Sorcery", "Put a +1/+1 counter on each creature target player controls. Target creature gains your choice of double strike or lifelink until end of turn.\nFlashback {1}{W} (You may cast this card from your graveyard for its flashback cost. Then exile it.)")]
    [InlineData("Eriette's Whisper", "Sorcery", "Target opponent discards two cards. Create a Wicked Role token attached to up to one target creature you control. (If you control another Role on it, put that one into the graveyard. Enchanted creature gets +1/+1. When this token is put into a graveyard, each opponent loses 1 life.)")]
    [InlineData("Twisted Fealty", "Sorcery", "Gain control of target creature until end of turn. Untap that creature. It gains haste until end of turn.\nCreate a Wicked Role token attached to up to one target creature. (If you control another Role on it, put that one into the graveyard. Enchanted creature gets +1/+1. When this token is put into a graveyard, each opponent loses 1 life.)")]
    [InlineData("Champions of Archery // Join the Group", "Legendary Creature — Human Archer", "Reach\nCommanders you control get +X/+0, where X is the number of commanders you control.")]
    [InlineData("Single Creature Double Strike", "Instant", "Untap target creature. It gains double strike until end of turn.")]
    [InlineData("Smaug the Magnificent", "Legendary Creature — Dragon", "Flying, haste\nWhenever Smaug attacks, he deals damage equal to the number of Treasures you control to any target.\nAt the beginning of your upkeep, create a Treasure token.")]
    [InlineData("Dáin of the Ancient Halls", "Legendary Creature — Dwarf Noble", "Vigilance, haste\nWhenever Dáin attacks, he deals damage equal to the number of Dwarves you control to each opponent.")]
    [InlineData("Elspeth, Storm Slayer", "Legendary Planeswalker — Elspeth", "If one or more tokens would be created under your control, twice that many of those tokens are created instead.\n+1: Create a 1/1 white Soldier creature token.\n0: Put a +1/+1 counter on each creature you control. Those creatures gain flying until your next turn.\n−3: Destroy target creature an opponent controls with mana value 3 or greater.")]
    [InlineData("Eldrazi Monument", "Artifact", "Creatures you control get +1/+1 and have flying and indestructible.\nAt the beginning of your upkeep, sacrifice a creature. If you can't, sacrifice this artifact.")]
    [InlineData("The Example Captain", "Legendary Creature — Human", "Whenever Example attacks, it deals 2 damage to each opponent.")]
    [InlineData("Sacrificial Captain", "Legendary Creature — Human", "{T}, Sacrifice Sacrificial: Put a +1/+1 counter on each creature you control.")]
    [InlineData("Ornate Statue", "Artifact", "Exile this artifact: Put a +1/+1 counter on each creature you control.")]
    [InlineData("Nissa, Ascended Animist", "Legendary Planeswalker — Nissa", "Compleated ({G/P} can be paid with {G} or 2 life. For each {G/P} paid with life, this planeswalker enters with two fewer loyalty counters.)\n+1: Create an X/X green Phyrexian Horror creature token, where X is Nissa's loyalty.\n−1: Destroy target artifact or enchantment.\n−7: Until end of turn, creatures you control get +1/+1 for each Forest you control and gain trample.")]
    [InlineData("Garruk Wildspeaker", "Legendary Planeswalker — Garruk", "+1: Untap two target lands.\n−1: Create a 3/3 green Beast creature token.\n−4: Creatures you control get +3/+3 and gain trample until end of turn.")]
    [InlineData("Sorin the Mirthless", "Legendary Planeswalker — Sorin", "+1: Look at the top card of your library. You may reveal that card and put it into your hand. If you do, you lose life equal to its mana value.\n−2: Create a 2/3 black Vampire creature token with flying and lifelink.\n−7: Sorin deals 13 damage to any target. You gain 13 life.")]
    [InlineData("Ajani, Wise Counselor", "Legendary Planeswalker — Ajani", "+2: You gain 1 life for each creature you control.\n−3: Creatures you control get +2/+2 until end of turn.\n−9: Put X +1/+1 counters on target creature, where X is your life total.")]
    [InlineData("Mindspring Merfolk", "Creature — Merfolk Wizard", "Exhaust — {X}{U}{U}, {T}: Draw X cards. Put a +1/+1 counter on each Merfolk creature you control. (Activate each exhaust ability only once.)")]
    [InlineData("Split Instant", "Instant", "Draw a card. // Each opponent loses 10 life.")]
    [InlineData("Modal Loyalty", "Legendary Planeswalker", "0: Choose one —\n• Creatures you control get +3/+3 until end of turn.\n• Draw a card.\n-X: This planeswalker deals 12 damage to any target.")]
    [InlineData("Pain for All", "Enchantment — Aura", "Enchant creature you control\nWhen this Aura enters, enchanted creature deals damage equal to its power to any other target.\nWhenever enchanted creature is dealt damage, it deals that much damage to each opponent.")]
    [InlineData("Relic Bind", "Enchantment — Aura", "Enchant artifact an opponent controls\nWhenever enchanted artifact becomes tapped, choose one —\n• This Aura deals 1 damage to target player or planeswalker.\n• Target player gains 1 life.")]
    [InlineData("Heart of Bogardan", "Enchantment", "Cumulative upkeep {2} (At the beginning of your upkeep, put an age counter on this permanent, then sacrifice it unless you pay its upkeep cost for each age counter on it.)\nWhen a player doesn't pay this enchantment's cumulative upkeep, this enchantment deals X damage to target player or planeswalker and each creature that player or that planeswalker's controller controls, where X is twice the number of age counters on this enchantment minus 2.")]
    [InlineData("Electro, Assaulting Battery", "Legendary Creature — Human Villain", "Flying\nYou don't lose unspent red mana as steps and phases end.\nWhenever you cast an instant or sorcery spell, add {R}.\nWhen Electro leaves the battlefield, you may pay {X}. When you do, he deals X damage to target player.")]
    public void AssignRoles_NonPayoffOracleWithNoCategories_HasNoPayoff(string name, string typeLine, string oracle)
    {
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(Fact(name, typeLine, oracle), [], ManabaseMode.Casual);

        Assert.DoesNotContain("payoffs", roles);
    }

    [Theory]
    [InlineData("Craterhoof Behemoth", "Creature — Beast", "Haste\nWhen this creature enters, creatures you control gain trample and get +X/+X until end of turn, where X is the number of creatures you control.")]
    [InlineData("Moonshaker Cavalry", "Creature — Spirit Knight", "Flying\nWhen this creature enters, creatures you control gain flying and get +X/+X until end of turn, where X is the number of creatures you control.")]
    [InlineData("Craterclaw Colossus", "Artifact Creature — Beast Construct", "Haste\nWhen this creature enters, creatures you control gain trample and get +X/+0 until end of turn, where X is the number of artifacts you control.")]
    [InlineData("Praetorhoof Behemoth", "Creature — Phyrexian Praetor Beast", "Haste\nWhen Praetorhoof Behemoth enters the battlefield, you may search your library and reveal any number of Praetors from among cards in your library and hand. Creatures you control gain trample and get +X/+X until end of turn, where X is the number of Praetors you have showing from among your hand, library, battlefield, and graveyard. Then shuffle.")]
    [InlineData("Overwhelming Victory", "Instant — Lesson", "Overwhelming Victory deals 5 damage to target creature. Each creature you control gains trample and gets +X/+0 until end of turn, where X is the amount of excess damage dealt this way.")]
    [InlineData("Tromp the Domains", "Sorcery", "Domain — Until end of turn, creatures you control gain trample and get +1/+1 for each basic land type among lands you control.")]
    [InlineData("Haldir, Lórien Lieutenant", "Legendary Creature — Elf Soldier", "Haldir enters with X +1/+1 counters on it.\nVigilance\n{5}{G}: Until end of turn, other Elves you control gain vigilance and get +1/+1 for each +1/+1 counter on Haldir.")]
    [InlineData("List Rally", "Sorcery", "Creatures you control gain flying, vigilance, and trample and get +2/+2 until end of turn.")]
    [InlineData("Trailing Comma Rally", "Sorcery", "Creatures you control gain trample, and get +2/+2 until end of turn.")]
    [InlineData("Trailing Comma List Rally", "Sorcery", "Creatures you control gain trample, haste, and get +2/+2 until end of turn.")]
    [InlineData("Future Keyword Rally", "Sorcery", "Creatures you control gain futurekeyword and get +2/+2 until end of turn.")]
    [InlineData("Protected Rally", "Sorcery", "Creatures you control gain first strike, lifelink, and protection from red and get +2/+2 until end of turn.")]
    public void AssignRoles_TeamPumpThatGrantsAbilityWithNoCategories_HasPayoff(string name, string typeLine, string oracle)
    {
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(Fact(name, typeLine, oracle), [], ManabaseMode.Casual);

        Assert.Single(roles, role => role == "payoffs");
        Assert.DoesNotContain("other", roles);
    }

    [Theory]
    [InlineData("Dragon Throne of Tarkir", "Legendary Artifact — Equipment", "Equipped creature has defender and \"{2}, {T}: Other creatures you control gain trample and get +X/+X until end of turn, where X is this creature's power.\"\nEquip {3}")]
    [InlineData("Elspeth, Undaunted Hero", "Legendary Planeswalker — Elspeth", "+2: Put a +1/+1 counter on each of up to two target creatures.\n−2: Search your library and/or graveyard for a card named Sunlit Hoplite and put it onto the battlefield. If you search your library this way, shuffle.\n−8: Until end of turn, creatures you control gain flying and get +X/+X, where X is your devotion to white.")]
    [InlineData("Mirkwood Channeler", "Creature — Elf Druid", "At the beginning of combat on your turn, target Elf you control gains trample and gets +X/+X until end of turn, where X is the number of Forests you control.")]
    [InlineData("Small Rally", "Sorcery", "Creatures you control gain trample and get +1/+1 until end of turn.")]
    [InlineData("Commander Rally", "Sorcery", "Commanders you control gain trample and get +3/+3 until end of turn.")]
    [InlineData("Split Rally", "Sorcery", "Creatures you control gain haste and target creature gets +3/+3 until end of turn.")]
    [InlineData("Second Subject Rally", "Sorcery", "Creatures you control gain haste and target creature gains trample and gets +3/+3 until end of turn.")]
    [InlineData("Comma Subject Rally", "Sorcery", "Creatures you control gain haste, and target creature gains trample and gets +3/+3 until end of turn.")]
    [InlineData("Lost Flight Rally", "Sorcery", "Creatures you control gain haste and target creature loses flying and gets +3/+3 until end of turn.")]
    [InlineData("Dragon Change Rally", "Sorcery", "Creatures you control gain haste and target creature becomes a Dragon and gets +3/+3 until end of turn.")]
    [InlineData("Untapped Self Rally", "Sorcery", "Creatures you control gain haste and this creature untaps and gets +3/+3 until end of turn.")]
    [InlineData("Compulsory Attack Rally", "Sorcery", "Creatures you control have vigilance and this creature attacks each combat and gets +3/+3.")]
    [InlineData("Untapped Equipment Rally", "Sorcery", "Creatures you control gain haste and equipped creature untaps and gets +3/+3 until end of turn.")]
    [InlineData("Commander Untap Rally", "Sorcery", "Creatures you control gain haste and your commander untaps and gets +3/+3 until end of turn.")]
    [InlineData("Temporary Haste Rally", "Sorcery", "Creatures you control gain haste until end of turn and your commander untaps and gets +3/+3 until end of turn.")]
    [InlineData("Krenko Untap Rally", "Sorcery", "Creatures you control gain haste, and Krenko untaps and gets +3/+3 until end of turn.")]
    [InlineData("Krenko Attack Rally", "Sorcery", "Creatures you control have vigilance and Krenko attacks each combat and gets +3/+3.")]
    [InlineData("Grounded Goblin Rally", "Sorcery", "Creatures you control gain haste and each Goblin loses flying and gets +3/+3 until end of turn.")]
    [InlineData("Single Untap Rally", "Sorcery", "Creatures you control gain haste and one of them untaps and gets +3/+3 until end of turn.")]
    [InlineData("Goblin Untap Rally", "Sorcery", "Creatures you control gain haste and Goblins untap and get +2/+2 until end of turn.")]
    public void AssignRoles_NonPayoffPumpThatGrantsAbilityWithNoCategories_HasNoPayoff(string name, string typeLine, string oracle)
    {
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(Fact(name, typeLine, oracle), [], ManabaseMode.Casual);

        Assert.DoesNotContain("payoffs", roles);
    }

    [Theory]
    [InlineData("Triumph of the Hordes", "Until end of turn, creatures you control get +1/+1 and gain trample and infect. (Creatures with infect deal damage to creatures in the form of -1/-1 counters and to players in the form of poison counters.)")]
    [InlineData("Time Warp", "Target player takes an extra turn after this one.")]
    public void AssignRoles_SorceryWithFinisherCategory_HasPayoff(string name, string oracle)
    {
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(Fact(name, "Sorcery", oracle), ["Finisher"], ManabaseMode.Casual);

        Assert.Contains("payoffs", roles);
    }

    [Theory]
    [InlineData("Akroma's Will", "Instant", "Choose one. If you control a commander as you cast this spell, you may choose both instead.\n• Creatures you control gain flying, vigilance, and double strike until end of turn.\n• Creatures you control gain lifelink, indestructible, and protection from each color until end of turn.", "Protection")]
    [InlineData("Karn's Temporal Sundering", "Legendary Sorcery", "(You may cast a legendary sorcery only if you control a legendary creature or planeswalker.)\nTarget player takes an extra turn after this one. Return up to one target nonland permanent to its owner's hand. Exile Karn's Temporal Sundering.", "Removal")]
    [InlineData("Rise of the Eldrazi", "Sorcery", "This spell can't be countered.\nDestroy target permanent. Target player draws four cards. Take an extra turn after this one. Exile Rise of the Eldrazi.", "Removal")]
    [InlineData("Maestros Charm", "Instant", "Choose one —\n• Look at the top five cards of your library. Put one of those cards into your hand and the rest into your graveyard.\n• Each opponent loses 3 life and you gain 3 life.\n• Maestros Charm deals 5 damage to target creature or planeswalker.", "Removal")]
    [InlineData("Season of Loss", "Sorcery", "Choose up to five {P} worth of modes. You may choose the same mode more than once.\n• {P} — Each player sacrifices a creature.\n• {P}{P} — Draw a card for each creature you controlled that died this turn.\n• {P}{P}{P} — Each opponent loses life equal to the number of creature cards in your graveyard.", "Removal")]
    [InlineData("Plea for Power", "Sorcery", "Will of the council — Starting with you, each player votes for time or knowledge. If time gets more votes, take an extra turn after this one. If knowledge gets more votes or the vote is tied, draw three cards.", "Draw")]
    [InlineData("Time Walk", "Sorcery", "Take an extra turn after this one.", "Draw")]
    public void AssignRoles_SpellWithOtherRoleCategory_HasPayoff(string name, string typeLine, string oracle, string category)
    {
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(Fact(name, typeLine, oracle), [category], ManabaseMode.Casual);

        Assert.Contains("payoffs", roles);
    }

    [Theory]
    [InlineData("Chandra's Ignition", "Sorcery", "Target creature you control deals damage equal to its power to each other creature and each opponent.", true)]
    [InlineData("Chandra's Ignition", "Sorcery", "Target creature you control deals damage equal to its power to each other creature and each opponent.", true, "Removal")]
    [InlineData("Crackle with Power", "Sorcery", "Crackle with Power deals five times X damage to each of up to X targets.", true)]
    [InlineData("Comet Storm", "Instant", "Multikicker {1} (You may pay an additional {1} any number of times as you cast this spell.)\nChoose any target, then choose another target for each time this spell was kicked. Comet Storm deals X damage to each of them.", true)]
    [InlineData("Electrodominance", "Instant", "Electrodominance deals X damage to any target. You may cast a spell with mana value X or less from your hand without paying its mana cost.", true)]
    [InlineData("Jaya's Immolating Inferno", "Legendary Sorcery", "(You may cast a legendary sorcery only if you control a legendary creature or planeswalker.)\nJaya's Immolating Inferno deals X damage to each of up to three targets.", true)]
    [InlineData("Fireball", "Sorcery", "This spell costs {1} more to cast for each target beyond the first.\nFireball deals X damage divided evenly, rounded down, among any number of targets.", true)]
    [InlineData("Banefire", "Sorcery", "Banefire deals X damage to any target.\nIf X is 5 or more, this spell can't be countered and the damage can't be prevented.", true)]
    [InlineData("Fling", "Instant", "As an additional cost to cast this spell, sacrifice a creature.\nFling deals damage equal to the sacrificed creature's power to any target.", true)]
    [InlineData("Price of Progress", "Instant", "Price of Progress deals damage to each player equal to twice the number of nonbasic lands that player controls.", true)]
    [InlineData("Earthquake", "Sorcery", "Earthquake deals X damage to each creature without flying and each player.", true)]
    [InlineData("Fateful Tempest", "Sorcery", "Council's dilemma — Starting with you, each player votes for past or present. You mill a card for each past vote, then Fateful Tempest deals damage to each opponent equal to the total mana value of cards milled this way. Exile the top card of your library for each present vote. Until the end of your next turn, you may play the exiled cards.", true)]
    [InlineData("Corrupt", "Sorcery", "Corrupt deals damage to any target equal to the number of Swamps you control. You gain life equal to the damage dealt this way.", true)]
    [InlineData("Goblin War Strike", "Sorcery", "Goblin War Strike deals damage to target player or planeswalker equal to the number of Goblins you control.", true)]
    [InlineData("Explosive Singularity", "Sorcery", "As an additional cost to cast this spell, you may tap any number of untapped creatures you control. This spell costs {1} less to cast for each creature tapped this way.\nExplosive Singularity deals 10 damage to any target.", true)]
    [InlineData("Sorin's Vengeance", "Sorcery", "Sorin's Vengeance deals 10 damage to target player or planeswalker and you gain 10 life.", true)]
    [InlineData("Blood for the Blood God!", "Instant", "This spell costs {1} less to cast for each creature that died this turn.\nDiscard your hand, then draw eight cards. Blood for the Blood God! deals 8 damage to each opponent. Exile Blood for the Blood God!", true)]
    [InlineData("Lightning Bolt", "Instant", "Lightning Bolt deals 3 damage to any target.", false)]
    [InlineData("Bump in the Night", "Sorcery", "Target opponent loses 3 life.\nFlashback {5}{R}", false, "Removal")]
    [InlineData("Vraska's Scorn", "Sorcery", "Target opponent loses 4 life. You may search your library and/or graveyard for a card named Vraska, Scheming Gorgon, reveal it, and put it into your hand. If you search your library this way, shuffle.", false, "Removal")]
    [InlineData("Foul-Tongue Shriek", "Instant", "Target opponent loses 1 life for each attacking creature you control. You gain that much life.", true, "Removal")]
    [InlineData("Last Stand", "Sorcery", "Target opponent loses 2 life for each Swamp you control. Last Stand deals damage to target creature equal to the number of Mountains you control. Create a 1/1 green Saproling creature token for each Forest you control. You gain 2 life for each Plains you control. Draw a card for each Island you control, then discard that many cards.", true, "Removal")]
    [InlineData("Boros Charm", "Instant", "Choose one —\n• Boros Charm deals 4 damage to target player or planeswalker.\n• Permanents you control gain indestructible until end of turn.\n• Target creature gains double strike until end of turn.", false)]
    [InlineData("Delayed Blast Fireball", "Instant", "Delayed Blast Fireball deals 2 damage to each opponent and each creature they control. If this spell was cast from exile, it deals 5 damage to each opponent and each creature they control instead.\nForetell {4}{R}{R} (During your turn, you may pay {2} and exile this card from your hand face down. Cast it on a later turn for its foretell cost.)", false)]
    [InlineData("Blasphemous Act", "Sorcery", "This spell costs {1} less to cast for each creature on the battlefield.\nBlasphemous Act deals 13 damage to each creature.", false)]
    [InlineData("Mizzium Mortars", "Sorcery", "Mizzium Mortars deals 4 damage to target creature you don't control.\nOverload {3}{R}{R}{R} (You may cast this spell for its overload cost. If you do, change \"target\" in its text to \"each.\")", false)]
    [InlineData("Savage Twister", "Sorcery", "Savage Twister deals X damage to each creature.", false)]
    [InlineData("Chain Reaction", "Sorcery", "Chain Reaction deals X damage to each creature, where X is the number of creatures on the battlefield.", false)]
    [InlineData("Star of Extinction", "Sorcery", "Destroy target land. Star of Extinction deals 20 damage to each creature and each planeswalker.", false)]
    [InlineData("Hunter's Insight", "Instant", "Choose target creature you control. Whenever that creature deals combat damage to a player or planeswalker this turn, draw that many cards.", false, "Draw")]
    [InlineData("Killian's Confidence", "Sorcery", "Target creature gets +1/+1 until end of turn. Draw a card.\nWhenever one or more creatures you control deal combat damage to a player, you may pay {W/B}. If you do, return this card from your graveyard to your hand.", false, "Draw")]
    [InlineData("Final Act", "Sorcery", "Choose one or more —\n• Destroy all creatures.\n• Destroy all planeswalkers.\n• Destroy all battles.\n• Exile all graveyards.\n• Each opponent loses all counters.", false, "Removal")]
    [InlineData("Perch Protection", "Instant", "Gift an extra turn (You may promise an opponent a gift as you cast this spell. If you do, they take an extra turn after this one.)\nCreate four 2/2 blue Bird creature tokens with flying. If the gift was promised, all permanents you control phase out, and until your next turn, your life total can't change and you gain protection from everything.\nExile Perch Protection.", false, "Protection")]
    [InlineData("Damage Spell", "Instant", "This spell deals twice X damage to any other target.", true)]
    [InlineData("Damage Spell", "Instant", "Choose target opponent. This spell deals that much damage to that player.", true)]
    [InlineData("Damage Spell", "Instant", "This spell deals 1 damage to each other player for each card you drew this turn.", true)]
    [InlineData("Damage Spell", "Instant", "This spell deals 7 damage to each player.", false)]
    [InlineData("Damage Spell", "Instant", "Choose up to three target creatures. This spell deals X damage to each of them.", false)]
    [InlineData("Damage Spell", "Instant", "This spell deals X damage divided as you choose among any number of target creatures.", false)]
    [InlineData("Damage Spell", "Instant", "This spell deals 8 damage to you.", false)]
    [InlineData("Damage Spell", "Instant", "Destroy target permanent. This spell deals 8 damage to its controller.", false)]
    public void AssignRoles_DamageAndTaggedSpellPayoffs(string name, string typeLine, string oracle, bool expected, string? category = null)
    {
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(
            Fact(name, typeLine, oracle), category is null ? [] : [category], ManabaseMode.Casual);

        Assert.Equal(expected, roles.Contains("payoffs"));
    }

    [Fact]
    public void AssignRoles_TemurBattleRageWithFinisherCategory_HasPayoff()
    {
        CardFact fact = Fact("Temur Battle Rage", "Instant",
            "Target creature gains double strike until end of turn.\nFerocious — That creature also gains trample until end of turn if you control a creature with power 4 or greater.");

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Finisher"], ManabaseMode.Casual);

        Assert.Contains("payoffs", roles);
    }

    [Fact]
    public void AssignRoles_LightningBoltWithBurnCategory_HasNoPayoff()
    {
        CardFact fact = Fact("Lightning Bolt", "Instant", LightningBoltOracle);

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Burn"], ManabaseMode.Casual);

        Assert.DoesNotContain("payoffs", roles);
    }

    [Fact]
    public void AssignRoles_BloodArtistWithCardDrawCategory_HasPayoff()
    {
        CardFact fact = Fact("Blood Artist", "Creature — Vampire", BloodArtistOracle);

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Card Draw"], ManabaseMode.Casual);

        Assert.Contains("payoffs", roles);
    }

    [Fact]
    public void AssignRoles_MayhemDevilWithRemovalCategory_HasTargetedInteractionAndPayoff()
    {
        CardFact fact = Fact("Mayhem Devil", "Creature — Devil", MayhemDevilOracle);

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, ["Removal"], ManabaseMode.Casual);

        Assert.Contains("interaction-targeted", roles);
        Assert.Contains("payoffs", roles);
    }

    [Fact]
    public void AssignRoles_LandWithPayoffTrigger_HasNoPayoff()
    {
        CardFact fact = Fact("Payoff Trigger Land", "Land", ImpactTremorsOracle);

        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);

        Assert.Contains("lands", roles);
        Assert.DoesNotContain("payoffs", roles);
    }

    [Theory]
    [InlineData("Impact Tremors", "Enchantment", ImpactTremorsOracle)]
    [InlineData("Coat of Arms", "Artifact", CoatOfArmsOracle)]
    public void AssignRoles_PayoffOracleWithNoCategories_HasNoWincon(string name, string typeLine, string oracle)
    {
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(Fact(name, typeLine, oracle), [], ManabaseMode.Casual);

        Assert.DoesNotContain("wincons", roles);
    }

    [Theory]
    [InlineData("Alandra, Sky Dreamer", "Legendary Creature — Merfolk Wizard", "Whenever you draw your second card each turn, create a 2/2 blue Drake creature token with flying.\nWhenever you draw your fifth card each turn, Alandra and Drakes you control each get +X/+X until end of turn, where X is the number of cards in your hand.")]
    [InlineData("Aurelia, the Law Above", "Legendary Creature — Angel", "Flying, vigilance, haste\nWhenever a player attacks with three or more creatures, you draw a card.\nWhenever a player attacks with five or more creatures, Aurelia deals 3 damage to each of your opponents and you gain 3 life.")]
    [InlineData("Black Vise", "Artifact", "As this artifact enters, choose an opponent.\nAt the beginning of the chosen player's upkeep, this artifact deals X damage to that player, where X is the number of cards in their hand minus 4.")]
    [InlineData("Broodwarden", "Creature — Eldrazi Drone", "Eldrazi Spawn creatures you control get +2/+1.")]
    [InlineData("Champions from Beyond", "Enchantment", "When this enchantment enters, create X 1/1 colorless Hero creature tokens.\nLight Party — Whenever you attack with four or more creatures, scry 2, then draw a card.\nFull Party — Whenever you attack with eight or more creatures, those creatures get +4/+4 until end of turn.")]
    [InlineData("Death Cloud", "Sorcery", "Each player loses X life, discards X cards, sacrifices X creatures of their choice, then sacrifices X lands of their choice.")]
    [InlineData("Flameblade Angel", "Creature — Angel", "Flying\nWhenever a source an opponent controls deals damage to you or a permanent you control, you may have this creature deal 1 damage to that source's controller.")]
    [InlineData("Keranos, God of Storms", "Legendary Enchantment Creature — God", "Indestructible\nAs long as your devotion to blue and red is less than seven, Keranos isn't a creature.\nReveal the first card you draw on each of your turns. Whenever you reveal a land card this way, draw a card. Whenever you reveal a nonland card this way, Keranos deals 3 damage to any target.")]
    [InlineData("Ob Nixilis, Unshackled", "Legendary Creature — Demon", "Flying, trample\nWhenever an opponent searches their library, that player sacrifices a creature of their choice and loses 10 life.\nWhenever another creature dies, put a +1/+1 counter on Ob Nixilis.")]
    [InlineData("Overwhelming Stampede", "Sorcery", "Until end of turn, creatures you control gain trample and get +X/+X, where X is the greatest power among creatures you control.")]
    [InlineData("Raggadragga, Goreguts Boss", "Legendary Creature — Human Boar", "Each creature you control with a mana ability gets +2/+2.\nWhenever a creature you control with a mana ability attacks, untap it.\nWhenever you cast a spell, if at least seven mana was spent to cast it, untap target creature. It gets +7/+7 and gains trample until end of turn.")]
    [InlineData("The Rack", "Artifact", "As this artifact enters, choose an opponent.\nAt the beginning of the chosen player's upkeep, this artifact deals X damage to that player, where X is 3 minus the number of cards in their hand.")]
    [InlineData("Triumph of the Hordes", "Sorcery", "Until end of turn, creatures you control get +1/+1 and gain trample and infect. (Creatures with infect deal damage to creatures in the form of -1/-1 counters and to players in the form of poison counters.)")]
    [InlineData("Vaan, Street Thief", "Legendary Creature — Human Scout", "Whenever one or more Scouts, Pirates, and/or Rogues you control deal combat damage to a player, exile the top card of that player's library. You may cast it. If you don't, create a Treasure token.\nWhenever you cast a spell you don't own, put a +1/+1 counter on each Scout, Pirate, and Rogue you control.")]
    public void AssignRoles_PayoffAddExceptions_HavePayoffsWithoutTags(string name, string typeLine, string oracle)
    {
        IReadOnlyList<string> roles = CutLabRoleAssigner.AssignRoles(Fact(name, typeLine, oracle), [], ManabaseMode.Casual);

        Assert.Single(roles, role => role == "payoffs");
        Assert.DoesNotContain("other", roles);

        if (name == "Keranos, God of Storms")
        {
            Assert.Contains("draw", roles);
            Assert.Contains("engines", roles);

            IReadOnlyList<string> withStax = CutLabRoleAssigner.AssignRoles(Fact(name, typeLine, oracle), ["stax"], ManabaseMode.Casual);
            Assert.Equal(["draw", "engines", "payoffs", "stax"],
                withStax.Where(role => role is "draw" or "engines" or "payoffs" or "stax"));
        }
    }

    [Theory]
    [InlineData("Armageddon Clock", "Artifact", "At the beginning of your upkeep, put a doom counter on this artifact.\nAt the beginning of your draw step, this artifact deals damage equal to the number of doom counters on it to each player.\n{4}: Remove a doom counter from this artifact. Any player may activate this ability but only during any upkeep step.")]
    [InlineData("Bellowing Mauler", "Creature — Ogre Warrior", "At the beginning of your end step, each player loses 4 life unless they sacrifice a nontoken creature of their choice.")]
    [InlineData("Blood Tyrant", "Creature — Vampire", "Flying, trample\nAt the beginning of your upkeep, each player loses 1 life. Put a +1/+1 counter on this creature for each 1 life lost this way.\nWhenever a player loses the game, put five +1/+1 counters on this creature.")]
    [InlineData("Coalhauler Swine", "Creature — Boar Beast", "Whenever this creature is dealt damage, it deals that much damage to each player.")]
    [InlineData("Descent into Avernus", "Enchantment", "At the beginning of your upkeep, put two descent counters on this enchantment. Then each player creates X Treasure tokens and this enchantment deals X damage to each player, where X is the number of descent counters on this enchantment.")]
    [InlineData("Desolation", "Enchantment", "At the beginning of each end step, each player who tapped a land for mana this turn sacrifices a land of their choice. This enchantment deals 2 damage to each player who sacrificed a Plains this way.")]
    [InlineData("Rumbling Slum", "Creature — Elemental", "At the beginning of your upkeep, this creature deals 1 damage to each player.")]
    [InlineData("Shadowheart, Sharran Cleric", "Legendary Creature — Human Elf Cleric", "Deathtouch\nSpecialize {2}. Activate only if a player has 13 or less life.\nAt the beginning of your end step, Shadowheart deals 1 damage to each player.")]
    [InlineData("Spawn of Mayhem", "Creature — Demon", "Spectacle {1}{B}{B} (You may cast this spell for its spectacle cost rather than its mana cost if an opponent lost life this turn.)\nFlying, trample\nAt the beginning of your upkeep, this creature deals 1 damage to each player. Then if you have 10 or less life, put a +1/+1 counter on this creature.")]
    [InlineData("Triskaidekaphobia", "Enchantment", "At the beginning of your upkeep, choose one —\n• Each player with exactly 13 life loses the game, then each player gains 1 life.\n• Each player with exactly 13 life loses the game, then each player loses 1 life.")]
    public void AssignRoles_PayoffRemoveExceptions_HaveNoPayoffsEvenWithFinisherTag(string name, string typeLine, string oracle)
    {
        CardFact fact = Fact(name, typeLine, oracle);
        IReadOnlyList<string> untagged = CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual);
        string[] tags = name == "Desolation" ? ["finisher", "stax"] : ["finisher"];
        IReadOnlyList<string> tagged = CutLabRoleAssigner.AssignRoles(fact, tags, ManabaseMode.Casual);

        Assert.DoesNotContain("payoffs", untagged);
        Assert.DoesNotContain("payoffs", tagged);
        Assert.Contains("payoffs", CutLabRoleAssigner.AssignRoles(fact with { Name = "Renamed Card" }, ["finisher"], ManabaseMode.Casual));

        switch (name)
        {
            case "Descent into Avernus":
                Assert.Contains("ramp", untagged);
                break;
            case "Desolation":
                Assert.Contains("stax", tagged);
                break;
            case "Rumbling Slum":
                Assert.Equal(["other"], untagged);
                break;
        }
    }

    [Fact]
    public void AssignRoles_PayoffException_UsesCardName()
    {
        CardFact fact = Fact("Black Vise", "Artifact", "Flying");

        Assert.Equal(["payoffs"], CutLabRoleAssigner.AssignRoles(fact, [], ManabaseMode.Casual));
        Assert.Equal(["other"], CutLabRoleAssigner.AssignRoles(fact with { Name = "Renamed Black Vise" }, [], ManabaseMode.Casual));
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
