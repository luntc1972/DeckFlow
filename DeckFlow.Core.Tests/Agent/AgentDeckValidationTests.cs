using DeckFlow.Core.Agent;
using DeckFlow.Core.Modular;
using DeckFlow.Core.Normalization;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentDeckValidationTests
{
    private static readonly Guid Commander = new("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Partner = new("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Land = new("00000000-0000-0000-0000-000000000003");
    private static readonly Guid Other = new("00000000-0000-0000-0000-000000000004");

    [Fact]
    public void Validate_LegalityLookupDisabled_BlocksUnknown()
    {
        var deck = Deck();
        var result = new AgentDeckValidator(Commanders(), null).Validate(Spec(deck), deck, Names());
        Assert.Equal(AgentDeckValidationStatus.BlockedUnknown, result.Status);
        Assert.Contains(result.Unknowns, issue => issue.Reason == AgentDeckValidationReason.LegalityUnknown);
    }

    [Fact]
    public void Validate_CommandersIncludedInCount_Exactly100()
    {
        var deck = Deck();
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(deck).Status);
        var shortDeck = Deck(98);
        Assert.Contains(Validate(shortDeck).Failures, issue => issue.Reason == AgentDeckValidationReason.CardCount);

        var pair = Deck(98, pair: true);
        var result = Validate(pair);
        Assert.Equal(AgentDeckValidationStatus.Pass, result.Status);
        Assert.Equal(100L, result.TotalCardCount);
        var wrongSlot = new[] { Entry(AgentDeckValidationTests.Commander, 2, AgentZone.CommandZone), Entry(Land, 98) };
        Assert.Contains(Validate(wrongSlot, Spec(deck)).Failures,
            issue => issue.Reason == AgentDeckValidationReason.CommanderSlots);
        Assert.Contains(Validate(deck, Spec(deck) with
        {
            Constraints = new AgentConstraints { ProhibitedCards = [Land] }
        }).Failures, issue => issue.Reason == AgentDeckValidationReason.ProhibitedCard);
    }

    [Fact]
    public void Validate_MissingIdentity_NotColorless()
    {
        var deck = Deck();
        var catalog = Catalog();
        catalog.Facts[CardNormalizer.Normalize("Island")] = null;
        Assert.Equal(AgentDeckValidationStatus.BlockedUnknown, Validate(deck, catalog: catalog).Status);

        catalog = Catalog();
        catalog.Facts[CardNormalizer.Normalize("First")] = Legal([]) with { ColorIdentity = null! };
        Assert.Contains(Validate(deck, catalog: catalog).Unknowns,
            issue => issue.Reason == AgentDeckValidationReason.ColorIdentityUnknown);

        catalog = Catalog();
        catalog.Facts[CardNormalizer.Normalize("First")] = Legal([]);
        Assert.Contains(Validate(deck, catalog: catalog).Failures,
            issue => issue.Reason == AgentDeckValidationReason.ColorIdentity);
        catalog.Facts[CardNormalizer.Normalize("Island")] = Legal([], exempt: true);
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(deck, catalog: catalog).Status);

        var facts = Commanders();
        facts.Facts[AgentDeckValidationTests.Commander] = facts.Facts[AgentDeckValidationTests.Commander] with { Keywords = null };
        Assert.Contains(Validate(deck, commanders: facts).Unknowns,
            issue => issue.Reason == AgentDeckValidationReason.CommanderEligibilityUnknown);

        var names = Names();
        names.Remove(Land);
        Assert.Contains(new AgentDeckValidator(Commanders(), Catalog()).Validate(Spec(deck), deck, names).Unknowns,
            issue => issue.Reason == AgentDeckValidationReason.CanonicalIdentityUnknown);
    }

    [Fact]
    public void Validate_DuplicateAlias_Rejects()
    {
        // Two input aliases (including a face name) resolve to the same canonical ID.
        var deck = new[] { Entry(AgentDeckValidationTests.Commander, 1, AgentZone.CommandZone), Entry(Land, 98), Entry(Land, 1) };
        Assert.Contains(Validate(deck).Failures, issue => issue.Reason == AgentDeckValidationReason.DuplicateCard);

        // Different printings resolve to the same canonical full card name.
        var printings = new[] { Entry(AgentDeckValidationTests.Commander, 1, AgentZone.CommandZone), Entry(Land, 98), Entry(Other, 1) };
        var names = Names();
        names[Other] = "Island";
        Assert.Contains(new AgentDeckValidator(Commanders(), Catalog()).Validate(Spec(printings), printings, names).Failures,
            issue => issue.Reason == AgentDeckValidationReason.DuplicateCard);
    }

    [Fact]
    public void Validate_LegalCopyException_Allows()
    {
        var deck = new[] { Entry(AgentDeckValidationTests.Commander, 1, AgentZone.CommandZone), Entry(Land, 92), Entry(Other, 7) };
        var catalog = Catalog();
        catalog.Facts[CardNormalizer.Normalize("Other")] = ModularCardLegalityRules.CreateFacts(
            "Other", "Creature", ["A deck can have up to seven cards named Other."], ["U"],
            new Dictionary<string, string> { ["commander"] = "legal" });
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(deck, catalog: catalog).Status);

        var excess = new[] { Entry(AgentDeckValidationTests.Commander, 1, AgentZone.CommandZone), Entry(Land, 91), Entry(Other, 8) };
        var requestedException = Spec(excess) with
        {
            Constraints = new AgentConstraints { LegalQuantityExceptions = [Entry(Other, 8)] }
        };
        Assert.Contains(Validate(excess, requestedException, catalog: catalog).Failures,
            issue => issue.Reason == AgentDeckValidationReason.CopyLimit);
        catalog.Facts[CardNormalizer.Normalize("Other")] = Legal(["U"]) with { IsBanned = true };
        Assert.Contains(Validate(deck, catalog: catalog).Failures, issue => issue.Reason == AgentDeckValidationReason.BannedCard);
    }

    [Fact]
    public void Validate_IncompatiblePair_Rejects()
    {
        var deck = Deck(98, pair: true);
        var facts = Commanders();
        facts.Facts[Partner] = Creature("Friends forever");
        Assert.Contains(Validate(deck, commanders: facts).Failures, issue => issue.Reason == AgentDeckValidationReason.CommanderPair);

        facts.Facts[AgentDeckValidationTests.Commander] = Creature("Partner with Someone Else");
        facts.Facts[Partner] = Creature("Partner with First");
        facts.Facts[AgentDeckValidationTests.Commander] = facts.Facts[AgentDeckValidationTests.Commander] with { Keywords = ["Partner"] };
        facts.Facts[Partner] = facts.Facts[Partner] with { Keywords = ["Partner"] };
        Assert.Contains(Validate(deck, commanders: facts).Failures, issue => issue.Reason == AgentDeckValidationReason.CommanderPair);

        facts.Facts[Partner] = Creature("Partner") with { FaceTexts = null };
        Assert.Equal(AgentDeckValidationStatus.BlockedUnknown, Validate(deck, commanders: facts).Status);

        facts.Facts[AgentDeckValidationTests.Commander] = Creature("Partner—Alpha") with { Keywords = ["Partner"] };
        facts.Facts[Partner] = Creature("Partner—Beta") with { Keywords = ["Partner"] };
        Assert.Contains(Validate(deck, commanders: facts).Failures, issue => issue.Reason == AgentDeckValidationReason.CommanderPair);

        facts.Facts[Partner] = Creature("Partner");
        Assert.Contains(Validate(deck, commanders: facts).Failures, issue => issue.Reason == AgentDeckValidationReason.CommanderPair);

        facts.Facts[AgentDeckValidationTests.Commander] = Creature("") with { TypeLine = "Legendary Enchantment — Background" };
        Assert.Contains(Validate(Deck(), commanders: facts).Failures, issue => issue.Reason == AgentDeckValidationReason.CommanderEligibility);

        facts.Facts[AgentDeckValidationTests.Commander] = Creature("Doctor's companion");
        facts.Facts[Partner] = Creature("") with { TypeLine = "Legendary Creature — Time Lord Doctor Wizard" };
        Assert.Contains(Validate(deck, commanders: facts).Failures, issue => issue.Reason == AgentDeckValidationReason.CommanderPair);
    }

    [Theory]
    [InlineData("Land // Legendary Creature — Demon", "Flying, lifelink, indestructible, haste")]
    [InlineData("Legendary Planeswalker — Test // Legendary Planeswalker — Test", "Test can be your commander.")]
    public void Validate_OnlyBackFaceIsEligible_RejectsCommander(string typeLine, string backText)
    {
        var facts = Commanders();
        facts.Facts[Commander] = Creature("") with
        {
            TypeLine = typeLine,
            OracleText = $"Front-face rules text.\n//\n{backText}",
            Keywords = [],
            FaceTexts = ["Front-face rules text.", backText]
        };

        Assert.Contains(Validate(Deck(), commanders: facts).Failures,
            issue => issue.Reason == AgentDeckValidationReason.CommanderEligibility);
    }

    [Theory]
    [InlineData("As long as Grist, the Hunger Tide isn't on the battlefield, it's a 1/1 Insect creature in addition to its other types.", true)]
    [InlineData("As long as Test is on the battlefield, it's a 1/1 Insect creature in addition to its other types.", false)]
    [InlineData("+1: Create a 1/1 Insect creature token.", false)]
    public void Validate_PlaneswalkerWithCreatureAbility_RequiresOffBattlefieldCreatureStatus(string oracleText, bool eligible)
    {
        var facts = Commanders();
        facts.Facts[Commander] = Creature(oracleText) with
        {
            TypeLine = "Legendary Planeswalker — Grist",
            Keywords = []
        };

        var result = Validate(Deck(), commanders: facts);
        if (eligible)
        {
            Assert.Equal(AgentDeckValidationStatus.Pass, result.Status);
        }
        else
        {
            Assert.Contains(result.Failures, issue => issue.Reason == AgentDeckValidationReason.CommanderEligibility);
        }
    }

    [Fact]
    public void Validate_SupportedPairAndBackground_Allows()
    {
        var deck = Deck(98, pair: true);
        var facts = Commanders();
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(deck, commanders: facts).Status);

        facts.Facts[AgentDeckValidationTests.Commander] = Creature("Flying\nPartner—Alpha") with { Keywords = [] };
        facts.Facts[Partner] = Creature("Partner - Alpha (Reminder text.)") with { Keywords = [] };
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(deck, commanders: facts).Status);

        facts.Facts[AgentDeckValidationTests.Commander] = Creature("") with
        {
            Keywords = ["Partner with"],
            FaceTexts = ["Partner with Second (Reminder text.)"]
        };
        facts.Facts[Partner] = Creature("Partner with First");
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(deck, commanders: facts).Status);

        facts.Facts[AgentDeckValidationTests.Commander] = Creature("Friends forever");
        facts.Facts[Partner] = Creature("Friends forever");
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(deck, commanders: facts).Status);

        facts.Facts[AgentDeckValidationTests.Commander] = Creature("Choose a Background");
        facts.Facts[Partner] = Creature("") with { TypeLine = "Legendary Enchantment — Background" };
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(deck, commanders: facts).Status);

        facts.Facts[AgentDeckValidationTests.Commander] = Creature("Doctor's companion");
        facts.Facts[Partner] = Creature("") with { TypeLine = "Legendary Creature — Time Lord Doctor" };
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(deck, commanders: facts).Status);
    }

    [Fact]
    public void Validate_OutsideSealedPool_Rejects()
    {
        var original = Deck(100);
        var deck = new[] { Entry(AgentDeckValidationTests.Commander, 1, AgentZone.CommandZone), Entry(Land, 98), Entry(Other, 1) };
        Assert.Contains(Validate(deck, Spec(original)).Failures, issue => issue.Reason == AgentDeckValidationReason.Pool);

        var spec = Spec(original) with
        {
            Constraints = new AgentConstraints { LockedCards = [Entry(Land, 100)] }
        };
        Assert.Contains(Validate(Deck(), spec).Failures, issue => issue.Reason == AgentDeckValidationReason.LockedQuantity);
        var overLocked = spec with
        {
            Constraints = new AgentConstraints { LockedCards = [Entry(Land, 98)] }
        };
        Assert.Contains(Validate(Deck(), overLocked).Failures, issue => issue.Reason == AgentDeckValidationReason.LockedQuantity);

        spec = spec with
        {
            Constraints = new AgentConstraints
            {
                RequiredPackages = [new AgentRequiredPackage { Cards = [Entry(Land, 99)], RequiredConditions = ["Verified path"] }]
            }
        };
        Assert.Contains(Validate(Deck(), spec).Unknowns, issue => issue.Reason == AgentDeckValidationReason.RequiredPackageConditions);
        Assert.Contains(Validate(Deck(98), spec).Failures, issue => issue.Reason == AgentDeckValidationReason.RequiredPackage);

        var quantityOnly = spec with
        {
            Constraints = new AgentConstraints
            {
                RequiredPackages = [new AgentRequiredPackage { Cards = [Entry(Land, 99)] }]
            }
        };
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(Deck(), quantityOnly).Status);
        var overPackage = quantityOnly with
        {
            Constraints = new AgentConstraints
            {
                RequiredPackages = [new AgentRequiredPackage { Cards = [Entry(Land, 98)] }]
            }
        };
        Assert.Contains(Validate(Deck(), overPackage).Failures, issue => issue.Reason == AgentDeckValidationReason.RequiredPackage);
        Assert.Contains(Validate(Deck(101), Spec(original), requireComplete: false).Failures,
            issue => issue.Reason == AgentDeckValidationReason.Pool);

        var approved = Spec(original, AgentMode.Tune) with
        {
            Pool = new AgentPoolSeal
            {
                Mode = AgentPoolMode.ApprovedList,
                OriginalEntries = original,
                Entries = [Entry(Land, 98), Entry(Other, 1)],
                ExplicitUserApproval = true
            }
        };
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(deck, approved).Status);
        var removalsOnly = approved with { Pool = approved.Pool with { RemovalsOnly = true } };
        Assert.Contains(Validate(deck, removalsOnly).Failures, issue => issue.Reason == AgentDeckValidationReason.Pool);

        var excessive = new[] { Entry(AgentDeckValidationTests.Commander, 1, AgentZone.CommandZone), Entry(Land, 99) };
        Assert.Contains(Validate(excessive, approved).Failures, issue => issue.Reason == AgentDeckValidationReason.Pool);
    }

    [Fact]
    public void Validate_DraftCount_ModeAware()
    {
        var oversized = Deck(149);
        var undersized = Deck(49);
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(oversized, requireComplete: false).Status);
        Assert.Equal(AgentDeckValidationStatus.Fail, Validate(oversized).Status);
        Assert.Equal(AgentDeckValidationStatus.Fail, Validate(undersized, requireComplete: false).Status);
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(undersized, Spec(undersized, AgentMode.Build), requireComplete: false).Status);
        Assert.Equal(AgentDeckValidationStatus.Fail, Validate(undersized, Spec(undersized, AgentMode.Build)).Status);
        Assert.Equal(AgentDeckValidationStatus.Fail, Validate(oversized, Spec(oversized, AgentMode.Build), requireComplete: false).Status);
        Assert.Equal(AgentDeckValidationStatus.Fail, Validate(undersized, Spec(undersized, AgentMode.Tune), requireComplete: false).Status);

        var commanderOnly = new[] { Entry(AgentDeckValidationTests.Commander, 1, AgentZone.CommandZone) };
        var build = Spec(commanderOnly, AgentMode.Build) with
        {
            Pool = new AgentPoolSeal { Mode = AgentPoolMode.AllLegal, ExplicitUserApproval = true, OriginalEntries = commanderOnly }
        };
        Assert.Equal(AgentDeckValidationStatus.Pass, Validate(undersized, build, requireComplete: false).Status);
        Assert.Contains(Validate(undersized, build with { Pool = build.Pool with { ExplicitUserApproval = false } },
            requireComplete: false).Failures, issue => issue.Reason == AgentDeckValidationReason.InvalidRunSpec);
    }

    private static AgentCardQuantity[] Deck(int lands = 99, bool pair = false) => pair
        ? [Entry(AgentDeckValidationTests.Commander, 1, AgentZone.CommandZone), Entry(Partner, 1, AgentZone.CommandZone), Entry(Land, lands)]
        : [Entry(AgentDeckValidationTests.Commander, 1, AgentZone.CommandZone), Entry(Land, lands)];

    private static AgentCardQuantity Entry(Guid card, int quantity, AgentZone zone = AgentZone.MainDeck) =>
        new() { CardId = card, Quantity = quantity, Zone = zone };

    private static Dictionary<Guid, string> Names() => new()
    {
        [AgentDeckValidationTests.Commander] = "First",
        [Partner] = "Second",
        [Land] = "Island",
        [Other] = "Other"
    };

    private static AgentRunSpec Spec(IReadOnlyList<AgentCardQuantity> deck, AgentMode mode = AgentMode.Trim) => new()
    {
        Mode = mode,
        Commanders = deck.Where(entry => entry.Zone == AgentZone.CommandZone)
            .Select((entry, index) => new AgentCommanderSlot { CardId = entry.CardId, Slot = index + 1 }).ToArray(),
        Pool = new AgentPoolSeal { Mode = AgentPoolMode.OriginalOnly, OriginalEntries = deck, Entries = deck, RemovalsOnly = mode == AgentMode.Trim }
    };

    private static AgentDeckValidationResult Validate(IReadOnlyList<AgentCardQuantity> deck, AgentRunSpec? spec = null,
        FakeCatalog? catalog = null, FakeCommanders? commanders = null, bool requireComplete = true) =>
        new AgentDeckValidator(commanders ?? Commanders(), catalog ?? Catalog()).Validate(spec ?? Spec(deck), deck, Names(), requireComplete);

    private static AgentCommanderFacts Creature(string ability) => new()
    {
        TypeLine = "Legendary Creature — Human",
        OracleText = ability,
        Keywords = [ability],
        FaceTexts = []
    };

    private static FakeCommanders Commanders() => new()
    {
        Facts = { [AgentDeckValidationTests.Commander] = Creature("Partner"), [Partner] = Creature("Partner") }
    };

    private static ModularCardLegalityFacts Legal(IReadOnlyList<string> identity, bool exempt = false, int? maxCopies = null) =>
        new() { ColorIdentity = identity, IsBanned = false, IsSingletonExempt = exempt, MaxCopies = maxCopies };

    private static FakeCatalog Catalog() => new()
    {
        Facts =
        {
            [CardNormalizer.Normalize("First")] = Legal(["U"]),
            [CardNormalizer.Normalize("Second")] = Legal(["U"]),
            [CardNormalizer.Normalize("Island")] = Legal(["U"], exempt: true),
            [CardNormalizer.Normalize("Other")] = Legal(["U"])
        }
    };

    private sealed class FakeCommanders : IAgentCommanderFacts
    {
        public Dictionary<Guid, AgentCommanderFacts> Facts { get; } = new();

        public AgentCommanderFacts? GetFacts(Guid cardId) => Facts.GetValueOrDefault(cardId);
    }

    private sealed class FakeCatalog : IModularCardLegalityCatalog
    {
        public Dictionary<string, ModularCardLegalityFacts?> Facts { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ModularCardLegalityFacts? GetFacts(string normalizedCardName) => Facts.GetValueOrDefault(normalizedCardName);
    }
}
