using System.Net;
using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Goldfish.Swaps;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services.Goldfish;
using RestSharp;
using Xunit;

namespace DeckFlow.Web.Tests.Services.Goldfish;

/// <summary>Checks preparation of independently profiled swap variants.</summary>
public sealed class GoldfishSwapServiceTests
{
    private const int IslandCount = 58;

    /// <summary>Checks that removing two basic land copies preserves the library and the aligned contribution slots.</summary>
    [Fact]
    public async Task Review10TwoBasicCutsPreserveLibraryAndContributionPositions()
    {
        var result = await new Fixture().PrepareAsync([[new("Island", "Candidate"), new("Island", "Other")]]);
        var original = result.Current.Deck;
        var variant = Assert.Single(result.Variants);
        var expected = original.Library.Select(card => card.Name).ToArray();
        expected[IslandCount - 1] = "Candidate";
        expected[IslandCount - 2] = "Other";

        Assert.Equal(expected, variant.Deck.Library.Select(card => card.Name));
        var baseline = Assert.IsType<GoldfishDeck>(SwapTester.ContributionBaseline(original, ["Island", "Island"]));
        expected[IslandCount - 1] = "";
        expected[IslandCount - 2] = "";
        Assert.Equal(expected, baseline.Library.Select(card => card.Name));
    }

    /// <summary>Checks that the error reports how many basic copies the request tried to remove.</summary>
    [Fact]
    public async Task Review10RemovingMoreBasicCopiesThanAvailableReportsTheAttemptedCount()
    {
        var fixture = new Fixture { BasicCopies = 2 };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.PrepareAsync([[new("Island", "Candidate"), new("Island", "Other"), new("Island", "Front // Back")]]));

        Assert.StartsWith("Card 'Island' is removed ", error.Message);
        Assert.Contains("3", error.Message.Replace("three", "3", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("in one variant", error.Message);
    }

    /// <summary>Rejects two cuts for a singleton when only one copy is available.</summary>
    [Fact]
    public async Task RemovingTheSameSingletonTwiceStillFails()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new Fixture().PrepareAsync([[new("Pièce", "Candidate"), new("Pièce", "Other")]]));

        Assert.Equal("Card 'Pièce' is removed twice in one variant.", error.Message);
    }

    /// <summary>Checks library order when the last copy in a stack is replaced.</summary>
    [Fact]
    public async Task IncomingCardTakesTheSamePosition()
    {
        var result = await new Fixture().PrepareAsync("Island", "Candidate");

        var currentNames = result.Current.Deck.Library.Select(card => card.Name).ToArray();
        var variantNames = Assert.Single(result.Variants).Deck.Library.Select(card => card.Name).ToArray();
        Assert.Equal(Enumerable.Repeat("Island", IslandCount).Concat(["Pièce", "Anchor"]), currentNames);
        Assert.Equal(currentNames.Length, variantNames.Length);
        for (int index = 0; index < currentNames.Length; index++)
        {
            Assert.Equal(index == IslandCount - 1 ? "Candidate" : currentNames[index], variantNames[index]);
        }
    }

    /// <summary>Checks that a removed piece takes its combo out of the variant.</summary>
    [Fact]
    public async Task RemovingAPieceRemovesItsCombo()
    {
        var fixture = new Fixture { Combos = WinsWith("Pièce", "Anchor") };

        var result = await fixture.PrepareAsync("Pièce", "Candidate");

        Assert.Single(result.Current.Deck.Combos);
        var variant = Assert.Single(result.Variants);
        Assert.Empty(variant.Deck.Combos);
        Assert.Empty(variant.SkippedCombos);
    }

    [Fact]
    public async Task PrepareAsync_TableOnlyTookVendingLoop_ReportsNoSupportedPayoff()
    {
        var fixture = TookVendingFixture();

        var prepared = await fixture.PrepareAsync("Pièce", "Candidate");

        var skipped = Assert.Single(prepared.Current.SkippedCombos);
        Assert.Contains("Peregrin Took", skipped.CardNames);
        Assert.Contains("Nuka-Cola Vending Machine", skipped.CardNames);
        Assert.True(skipped.NoSupportedPayoff);
        Assert.Empty(prepared.Current.Deck.Combos);
    }

    [Fact]
    public async Task PrepareTableAsync_TookVendingLoopWithAltar_ListsPlayableCombo()
    {
        var fixture = TookVendingFixture();
        var service = new GoldfishPodService(new GoldfishCardLoader(fixture, fixture), fixture);

        var prepared = await service.PrepareTableAsync(["deck", "deck", "deck", "deck"]);

        Assert.Equal(4, prepared.Count);
        Assert.All(prepared, seat =>
        {
            var combo = Assert.Single(seat.Deck.Combos);
            Assert.Contains("Peregrin Took", combo.CardNames);
            Assert.Contains("Nuka-Cola Vending Machine", combo.CardNames);
            Assert.Empty(seat.SkippedCombos);
        });
    }

    private static Fixture TookVendingFixture() => new()
    {
        ExtraDeckCards =
        [
            Fixture.Card("Peregrin Took", "Legendary Creature — Halfling Citizen") with
            {
                OracleText = "If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead.\n"
                    + "Sacrifice three Foods: Draw a card.",
            },
            Fixture.Card("Nuka-Cola Vending Machine") with
            {
                OracleText = "Whenever you sacrifice a Food, create a tapped Treasure token.",
            },
            Fixture.Card("Altar of the Brood") with
            {
                OracleText = "Whenever another permanent you control enters, each opponent mills a card.",
            },
        ],
        Combos = new([new SpellbookCombo(["Peregrin Took", "Nuka-Cola Vending Machine"], ["Near-infinite card draw"], "")], []),
    };

    /// <summary>Checks that repeated full-face collection data resolves the combo's single-face name.</summary>
    [Fact]
    public async Task RepeatedFaceCollectionNameCountsComboWithSingleFaceName()
    {
        var fixture = new Fixture
        {
            TwoFacedDeckName = "Anointed Procession",
            Combos = WinsWith("Anointed Procession", "Anchor"),
        };

        var result = await fixture.PrepareAsync("Pièce", "Candidate");

        Assert.Contains(Assert.Single(fixture.ComboRequests), entry => entry.Name == "Anointed Procession // Anointed Procession");
        Assert.Single(result.Current.Deck.Combos);
        Assert.Empty(result.Current.SkippedCombos);
    }

    [Fact]
    public async Task PrepareAsync_RepeatedFaceDeckNameWithSingleFaceInCollection_CountsComboWithoutWarning()
    {
        var fixture = new Fixture
        {
            TwoFacedDeckName = "Candidate // Candidate",
            Combos = WinsWith("Candidate", "Anchor"),
        };

        var prepared = await fixture.PrepareAsync("Pièce", "Other");

        Assert.Contains(prepared.Current.Deck.Library, card => card.Name == "Candidate");
        Assert.Single(prepared.Current.Deck.Combos);
        Assert.Empty(prepared.Current.SkippedCombos);
        Assert.Empty(prepared.Warnings);
        Assert.Empty(fixture.FallbackRequests);
    }

    [Fact]
    public async Task PrepareAsync_RepeatedFaceCommanderWithSingleFaceInCollection_LoadsDeck()
    {
        var fixture = new Fixture { CommanderName = "Commander // Commander" };

        var prepared = await fixture.PrepareAsync("Pièce", "Candidate");

        Assert.Single(prepared.Variants);
        var commander = Assert.Single(Assert.Single(fixture.ComboRequests), entry => entry.Board == "commander");
        Assert.Equal("Commander", commander.Name);
        Assert.Empty(fixture.FallbackRequests);
    }

    /// <summary>Checks that an incoming piece can complete a combo.</summary>
    [Fact]
    public async Task AddingAPieceCompletesACombo()
    {
        var fixture = new Fixture { Combos = WinsWith("Candidate", "Anchor") };

        var result = await fixture.PrepareAsync("Pièce", "Candidate");

        Assert.Empty(result.Current.Deck.Combos);
        Assert.Empty(result.Current.SkippedCombos);
        Assert.Single(Assert.Single(result.Variants).Deck.Combos);
    }

    /// <summary>Checks that each variant only reports combos whose pieces it contains.</summary>
    [Fact]
    public async Task OneCandidatesComboDoesNotReachAnotherVariant()
    {
        var fixture = new Fixture
        {
            Combos = new([new SpellbookCombo(["Candidate", "Anchor"], ["Draw a card"], "")], [])
        };

        var result = await fixture.PrepareAsync([[new("Pièce", "Candidate")], [new("Pièce", "Other")]]);

        Assert.Single(result.Variants[0].SkippedCombos);
        Assert.Empty(result.Variants[1].Deck.Combos);
        Assert.Empty(result.Variants[1].SkippedCombos);
    }

    /// <summary>Checks that the shared lookups include all candidates in a single batch.</summary>
    [Fact]
    public async Task LooksUpCardsAndCombosOnce()
    {
        var fixture = new Fixture();

        var result = await fixture.PrepareAsync(
            [[new("Pièce", "Candidate"), new("Anchor", "Other")], [new("Pièce", "Other")], [new("Pièce", "Front")]]);

        Assert.Equal("Pièce > Candidate; Anchor > Other", result.Variants[0].Id);
        Assert.Equal(Enumerable.Repeat("Island", IslandCount).Concat(["Candidate", "Other"]),
            result.Variants[0].Deck.Library.Select(card => card.Name));
        var cardNames = Assert.Single(fixture.CollectionRequests);
        var comboNames = Assert.Single(fixture.ComboRequests).Select(entry => entry.Name).ToArray();
        Assert.Empty(fixture.FallbackRequests);
        Assert.All(new[] { "Commander", "Island", "Pièce", "Anchor", "Candidate", "Other", "Front" },
            name => Assert.Contains(name, cardNames));
        Assert.All(new[] { "Commander", "Island", "Pièce", "Anchor", "Candidate", "Other", "Front // Back" },
            name => Assert.Contains(name, comboNames));
    }

    /// <summary>Verifies that combo lookup receives canonical names after deck cards are resolved.</summary>
    [Fact]
    public async Task ComboLookupReceivesOfficialNamesForResolvedDeckCards()
    {
        var fixture = new Fixture
        {
            TwoFacedDeckName = "Front",
            DeckFallbackName = "Balin's Tomb",
            FallbackCard = Fixture.Card("Ancient Tomb"),
            IncludeUnknown = true,
        };

        await fixture.PrepareAsync("Pièce", "Candidate");

        Assert.Contains("Balin's Tomb", fixture.FallbackRequests);
        Assert.Contains("Unknown", fixture.FallbackRequests);
        var entries = Assert.Single(fixture.ComboRequests);
        Assert.Equal("Commander", Assert.Single(entries, entry => entry.Board == "commander").Name);
        Assert.Equal(new[] { "Anchor", "Ancient Tomb", "Candidate", "Commander", "Front // Back", "Island", "Pièce" },
            entries.Select(entry => entry.Name).OrderBy(name => name, StringComparer.Ordinal));
    }

    /// <summary>Checks that repeated incoming names share one fallback when absent from the collection response.</summary>
    [Fact]
    public async Task IncomingCardMissingFromCollectionUsesFallbackOnce()
    {
        var fixture = new Fixture { FallbackCard = Fixture.Card("Candidate") };

        var result = await fixture.PrepareAsync([[new("Pièce", "Candidate")], [new("Anchor", "candidate")]]);

        Assert.Equal("Candidate", Assert.Single(fixture.FallbackRequests));
        Assert.Contains("Candidate", Assert.Single(fixture.CollectionRequests));
        Assert.All(result.Variants, variant =>
        {
            Assert.Equal("Candidate", Assert.Single(variant.Swaps).In);
            Assert.Single(variant.Deck.Library, card => card.Name == "Candidate");
        });
    }

    /// <summary>Checks that aliases produce canonical names in the prepared swap.</summary>
    [Fact]
    public async Task NamesResolveByCaseFrontFaceAndAccent()
    {
        var result = await new Fixture().PrepareAsync("pIECE", "front");

        var variant = Assert.Single(result.Variants);
        Assert.Equal("Pièce > Front // Back", variant.Id);
        Assert.Equal(new CardSwap("Pièce", "Front // Back"), Assert.Single(variant.Swaps));
    }

    /// <summary>Checks that invalid swap requests name the card implicated in the error.</summary>
    [Theory]
    [InlineData("Commander", "Candidate", null, false, "Commander", "commander")]
    [InlineData("Pièce", "Candidate", "piece", false, "Pièce", "keep list")]
    [InlineData("Pièce", "anchor", null, false, "Anchor", "already in the deck")]
    [InlineData("Pièce", "Mountain", null, false, "Mountain", "color identity")]
    [InlineData("Pièce", "Candidate", null, true, "Pièce", "twice")]
    [InlineData("Pièce", "Unknown", null, false, "Unknown", "resolve")]
    public async Task RejectsInvalidSwaps(string outgoing, string incoming, string? keep, bool repeat,
        string cardName, string reason)
    {
        var fixture = new Fixture();
        IReadOnlyList<CardSwap> swaps = repeat ? [new(outgoing, incoming), new("piece", "Other")] : [new(outgoing, incoming)];

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.PrepareAsync([swaps], keep is null ? [] : [keep]));

        Assert.Contains($"'{cardName}'", error.Message);
        Assert.Contains(reason, error.Message);
    }

    /// <summary>Checks deck-only suggestions for outgoing and keep names before combo lookup.</summary>
    [Theory]
    [InlineData("Piècce", null, "'Piècce' is not in the deck. Did you mean 'Pièce'?")]
    [InlineData("Pièce", "Anchorr", "'Anchorr' is not in the deck. Did you mean 'Anchor'?")]
    [InlineData("Xyzzy", null, "'Xyzzy' is not in the deck.")]
    [InlineData("Other", null, "'Other' is not in the deck.")]
    public async Task RejectsUnknownDeckNamesBeforeComboLookup(string outgoing, string? keep, string message)
    {
        var fixture = new Fixture { Combos = null };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.PrepareAsync([[new(outgoing, "Candidate")]], keep is null ? [] : [keep]));

        Assert.Equal(message, error.Message);
        Assert.Empty(fixture.ComboRequests);
    }

    /// <summary>Checks that the keep list protects a split card identified by its front face.</summary>
    [Fact]
    public async Task KeepResolvesByFrontFace()
    {
        var fixture = new Fixture { TwoFacedDeckName = "Front // Back" };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.PrepareAsync([[new("Front // Back", "Candidate")]], ["fRoNt"]));

        Assert.Equal("Card 'Front // Back' is on the keep list.", error.Message);
        Assert.Empty(fixture.ComboRequests);
    }

    /// <summary>Checks duplicate variant IDs after aliases have been resolved.</summary>
    [Fact]
    public async Task RejectsDuplicateResolvedVariantsBeforeComboLookup()
    {
        var fixture = new Fixture();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.PrepareAsync([[new("Pièce", "Front // Back")], [new("piece", "front")]]));

        Assert.Equal("The swap 'Pièce > Front // Back' is listed twice.", error.Message);
        Assert.Empty(fixture.ComboRequests);
    }

    /// <summary>Checks the exact error when the combo lookup is unavailable.</summary>
    [Fact]
    public async Task UnavailableComboLookupReportsSwapCouldNotBeTested()
    {
        var fixture = new Fixture { Combos = null };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.PrepareAsync("Pièce", "Candidate"));

        Assert.Equal("Combo lookup was unavailable, so this swap could not be tested.", error.Message);
    }

    /// <summary>Checks that another copy of an existing basic land is legal.</summary>
    [Fact]
    public async Task ABasicLandCanBeAddedAgain()
    {
        var result = await new Fixture().PrepareAsync("Pièce", "Island");

        Assert.Equal(IslandCount + 1, Assert.Single(result.Variants).Deck.Library.Count(card => card.Name == "Island"));
    }

    /// <summary>Checks that a keep-listed card can be swapped for itself without changing the library.</summary>
    [Fact]
    public async Task SwappingACardForItselfIsAllowed()
    {
        var result = await new Fixture().PrepareAsync([[new("piece", "Pièce")]], ["PIECE"]);

        var variant = Assert.Single(result.Variants);
        Assert.Equal("Pièce > Pièce", variant.Id);
        Assert.Equal(result.Current.Entries.ToArray(), variant.Entries.ToArray());
        Assert.Equal(result.Current.Deck.Library.Select(card => card.Name), variant.Deck.Library.Select(card => card.Name));
    }

    /// <summary>Checks that an unresolved deck card remains in the library with a warning.</summary>
    [Fact]
    public async Task UnresolvedDeckCardRemainsABlankDraw()
    {
        var result = await new Fixture { IncludeUnknown = true }.PrepareAsync("Pièce", "Candidate");

        Assert.Contains("Could not resolve 'Unknown'. It counts as a blank draw.", result.Warnings);
        Assert.Equal("Unknown", result.Current.Deck.Library.Last().Name);
        Assert.Equal("Unknown", Assert.Single(result.Variants).Deck.Library.Last().Name);
    }

    /// <summary>Creates a Spellbook response listing the two named cards as a winning combo.</summary>
    private static CommanderSpellbookResult WinsWith(string first, string second) =>
        new([new SpellbookCombo([first, second], ["Win the game"], "")], []);

    /// <summary>Classifies collection cards by Commander legality under their official names.</summary>
    [Theory]
    [InlineData("banned")]
    [InlineData("not_legal")]
    [InlineData("legal")]
    [InlineData(null)]
    public async Task PrepareAsync_CollectionIncoming_ListsOfficialNameByLegality(string? status)
    {
        var fixture = new Fixture { CandidateCommanderStatus = status };

        var result = await fixture.PrepareAsync("Pièce", "candidate");

        Assert.Equal<string>(status is "banned" or "not_legal" ? ["Candidate"] : [], result.IllegalIncoming);
        Assert.Equal<string>(status is null ? ["Candidate"] : [], result.UnknownLegalityIncoming);
    }

    /// <summary>Classifies fallback cards by Commander legality and reports each official name once.</summary>
    [Theory]
    [InlineData("banned")]
    [InlineData("not_legal")]
    [InlineData("legal")]
    [InlineData(null)]
    public async Task PrepareAsync_FallbackIncoming_ListsOfficialNameByLegality(string? status)
    {
        var fixture = new Fixture
        {
            FallbackCard = Fixture.Card("Candidate") with
            {
                Legalities = status is null ? null : new Dictionary<string, string> { ["commander"] = status },
            },
        };

        var result = await fixture.PrepareAsync([[new("Pièce", "candidate")], [new("Island", "Candidate")]]);

        Assert.Equal<string>(status is "banned" or "not_legal" ? ["Candidate"] : [], result.IllegalIncoming);
        Assert.Equal<string>(status is null ? ["Candidate"] : [], result.UnknownLegalityIncoming);
        Assert.Single(fixture.FallbackRequests);
    }

    [Theory]
    [InlineData("banned")]
    [InlineData("legal")]
    public async Task PrepareAsync_BannedIncomingFromDeckFallback_ListsOfficialName(string status)
    {
        var fixture = new Fixture
        {
            FallbackCard = Fixture.Card("Pièce") with
            {
                Legalities = new Dictionary<string, string> { ["commander"] = status },
            },
        };

        var result = await fixture.PrepareAsync("Pièce", "pièce");

        Assert.Equal<string>(status == "banned" ? ["Pièce"] : [], result.IllegalIncoming);
        Assert.Equal("Pièce", Assert.Single(fixture.FallbackRequests));
    }

    /// <summary>Checks that repeated banned cards are listed once in request order.</summary>
    [Fact]
    public async Task PrepareAsync_BannedIncoming_ListsDistinctNamesInFirstSeenOrder()
    {
        var fixture = new Fixture
        {
            CandidateCommanderStatus = "banned",
            FallbackCard = Fixture.Card("Other") with
            {
                Legalities = new Dictionary<string, string> { ["commander"] = "banned" },
            },
        };

        var result = await fixture.PrepareAsync([
            [new("Pièce", "Other")],
            [new("Pièce", "Candidate")],
            [new("Island", "other")],
            [new("Island", "candidate")],
        ]);

        Assert.Equal<string>(["Other", "Candidate"], result.IllegalIncoming);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrepareAsync_RepeatedFaceIncomingWithSingleFaceProviderAnswer_PreparesSwap(bool useFallback)
    {
        const string requested = "Candidate // Candidate";
        var fixture = new Fixture
        {
            FallbackRequestName = requested,
            FallbackCard = useFallback ? Fixture.Card("Candidate") : null,
        };

        var prepared = await fixture.PrepareAsync("Pièce", requested);

        var variant = Assert.Single(prepared.Variants);
        Assert.Equal("Candidate", Assert.Single(variant.Swaps).In);
        Assert.Contains(variant.Deck.Library, card => card.Name == "Candidate");
        if (useFallback)
        {
            Assert.Equal(requested, Assert.Single(fixture.FallbackRequests));
        }
        else
        {
            Assert.Empty(fixture.FallbackRequests);
        }
    }

    /// <summary>Checks that an exact full name in fallback wins over a sibling returned by the collection lookup.</summary>
    [Theory]
    [InlineData("Front // Alternate")]
    [InlineData("Frönt / Altérnate")]
    public async Task PrepareAsync_IncomingCompleteNameWithSiblingInCollection_UsesExactFallback(string requested)
    {
        var fixture = new Fixture
        {
            TwoFacedDeckName = "Front // Back",
            FallbackRequestName = requested,
            FallbackCard = Fixture.Card("Front // Alternate"),
        };

        var prepared = await fixture.PrepareAsync("Pièce", requested);
        var variant = Assert.Single(prepared.Variants);

        Assert.Equal("Front // Alternate", Assert.Single(variant.Swaps).In);
        Assert.Equal(requested, Assert.Single(fixture.FallbackRequests));
        Assert.Contains(variant.Deck.Library, card => card.Name == "Front // Back");
        Assert.Contains(variant.Deck.Library, card => card.Name == "Front // Alternate");
    }

    [Theory]
    [InlineData("Ætherblade Agent // Gitaxian Mindstinger", "Aetherblade Agent // Gitaxian Mindstinger")]
    [InlineData("Aetherblade Agent // Gitaxian Mindstinger", "Ætherblade Agent // Gitaxian Mindstinger")]
    [InlineData("Firstface // Back Face", "First Face // Back Face")]
    public async Task PrepareAsync_EquivalentCompleteNameFromFallback_PreparesSwap(string requested, string providerName)
    {
        var fixture = new Fixture
        {
            FallbackRequestName = requested,
            FallbackCard = Fixture.Card(providerName),
        };

        var prepared = await fixture.PrepareAsync("Pièce", requested);

        var variant = Assert.Single(prepared.Variants);
        Assert.Equal(providerName, Assert.Single(variant.Swaps).In);
        Assert.Equal(requested, Assert.Single(fixture.FallbackRequests));
    }

    [Fact]
    public async Task PrepareAsync_SingleFaceIncomingWithRepeatedFaceCollectionAnswer_PreparesSwap()
    {
        var fixture = new Fixture { ExtraCollectionCard = Fixture.Card("X // X") };

        var prepared = await fixture.PrepareAsync("Pièce", "X");

        var variant = Assert.Single(prepared.Variants);
        Assert.Equal("X // X", Assert.Single(variant.Swaps).In);
        Assert.Contains(variant.Deck.Library, card => card.Name == "X // X");
        Assert.Empty(fixture.FallbackRequests);
    }

    [Fact]
    public async Task PrepareAsync_SingleFaceIncomingWithUnrelatedCollectionAnswer_RejectsSwap()
    {
        var fixture = new Fixture { ExtraCollectionCard = Fixture.Card("Unrelated Card") };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.PrepareAsync("Pièce", "Firstface"));

        Assert.Contains("Could not resolve incoming card 'Firstface'", error.Message);
        Assert.Equal("Firstface", Assert.Single(fixture.FallbackRequests));
        Assert.Empty(fixture.ComboRequests);
    }

    /// <summary>Rejects a full-name request when the provider answer does not match all its faces.</summary>
    [Theory]
    [InlineData("Unlisted // Requested", "Unlisted // Other")]
    [InlineData("Unlisted // Requested", "Unlisted")]
    [InlineData("Unlisted // Unlisted", "Other")]
    public async Task PrepareAsync_ProviderReturnsMismatchedIncomingCompleteName_RejectsSwap(
        string requested, string providerName)
    {
        var fixture = new Fixture
        {
            FallbackRequestName = requested,
            FallbackCard = Fixture.Card(providerName),
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.PrepareAsync("Pièce", requested));

        Assert.Contains($"Could not resolve incoming card '{requested}'", error.Message);
        Assert.Equal(requested, Assert.Single(fixture.FallbackRequests));
        Assert.Empty(fixture.ComboRequests);
    }

    /// <summary>Treats a full-name cut or keep as absent when only a different back face is in the deck.</summary>
    [Theory]
    [InlineData("Front // Missing", false)]
    [InlineData("Frönt / Missing", false)]
    [InlineData("Front // Missing", true)]
    public async Task PrepareAsync_OutgoingOrKeptCompleteNameWithDifferentBack_IsAbsent(string requested, bool keep)
    {
        var fixture = new Fixture { TwoFacedDeckName = "Front // Back" };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => keep
            ? fixture.PrepareAsync([[new("Pièce", "Candidate")]], [requested])
            : fixture.PrepareAsync(requested, "Candidate"));

        Assert.Contains($"'{requested}' is not in the deck.", error.Message);
        Assert.Empty(fixture.ComboRequests);
    }

    /// <summary>Checks that an exact fallback resolves the baseline slot and a failed match leaves a blank draw.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrepareAsync_BaselineCompleteName_UsesExactFallbackOrPreservesBlankDraw(bool providerMatches)
    {
        const string requested = "Front // Alternate";
        var fixture = new Fixture
        {
            TwoFacedDeckName = requested,
            FallbackRequestName = requested,
            FallbackCard = Fixture.Card(providerMatches ? requested : "Front // Back"),
        };

        var prepared = await fixture.PrepareAsync("Pièce", "Candidate");

        Assert.Equal(requested, Assert.Single(fixture.FallbackRequests));
        Assert.Contains(prepared.Current.Deck.Library, card => card.Name == requested);
        Assert.DoesNotContain(prepared.Current.Deck.Library, card => card.Name == "Front // Back");
        var comboInput = Assert.Single(fixture.ComboRequests);
        if (providerMatches)
        {
            Assert.Contains(comboInput, entry => entry.Name == requested);
            Assert.DoesNotContain(prepared.Warnings, warning => warning.Contains(requested));
        }
        else
        {
            Assert.DoesNotContain(comboInput, entry => entry.Name == requested);
            Assert.Contains($"Could not resolve '{requested}'. It counts as a blank draw.", prepared.Warnings);
        }
    }

    /// <summary>Checks that front-face aliases and accented full names resolve to the same unique split card.</summary>
    [Fact]
    public async Task PrepareAsync_FrontAliasesAndAccentedCompleteName_ResolveTheUniqueSplitCard()
    {
        var fixture = new Fixture();

        var prepared = await fixture.PrepareAsync([[new("Pièce", "Front")], [new("Anchor", "Frönt")], [new("Island", "Frönt / Bäck")]]);

        Assert.All(prepared.Variants, variant => Assert.Equal("Front // Back", Assert.Single(variant.Swaps).In));
        Assert.Empty(fixture.FallbackRequests);
    }

    /// <summary>Separates cards with no legality data and preserves unknown names in first-use order.</summary>
    [Fact]
    public async Task PrepareAsync_IncomingWithoutLegalityData_HonorsBanRuleset()
    {
        var fixture = new Fixture { FallbackCard = Fixture.Card("Mana Crypt") };

        var result = await fixture.PrepareAsync([
            [new("Pièce", "Other"), new("Island", "Mana Crypt")],
            [new("Pièce", "candidate")],
            [new("Island", "other")],
        ]);

        Assert.Equal<string>(["Mana Crypt"], result.IllegalIncoming);
        Assert.Equal<string>(["Other", "Candidate"], result.UnknownLegalityIncoming);
    }

    /// <summary>Supplies controlled deck loading, card lookup, legality, and combo lookup for swap preparation tests.</summary>
    private sealed class Fixture : IDeckEntryLoader, IScryfallCardResolver, ICompleteComboLookup, ICommanderSpellbookService
    {
        private static readonly ScryfallCard[] Cards =
        [
            Card("Commander", "Legendary Creature — Fish", ["U"]),
            Card("Island", "Basic Land — Island", ["U"]),
            Card("Pièce"),
            Card("Anchor"),
            Card("Candidate"),
            Card("Other"),
            Card("Front // Back"),
            Card("Anointed Procession // Anointed Procession"),
            Card("Mountain", "Basic Land — Mountain", ["R"]),
        ];

        public IReadOnlyList<ScryfallCard> ExtraDeckCards { get; init; } = [];
        public CommanderSpellbookResult? Combos { get; init; } = new([], []);
        public int BasicCopies { get; init; } = IslandCount;
        public bool IncludeUnknown { get; init; }
        public string CommanderName { get; init; } = "Commander";
        public string? TwoFacedDeckName { get; init; }
        public string? DeckFallbackName { get; init; }
        public string? FallbackRequestName { get; init; }
        public ScryfallCard? FallbackCard { get; init; }
        public ScryfallCard? ExtraCollectionCard { get; init; }
        public string? CandidateCommanderStatus { get; init; }
        public List<string> FallbackRequests { get; } = [];
        public List<string[]> CollectionRequests { get; } = [];
        public List<IReadOnlyList<DeckEntry>> ComboRequests { get; } = [];

        /// <summary>Runs preparation for a single outgoing and incoming card pair.</summary>
        public Task<PreparedSwapTest> PrepareAsync(string outgoing, string incoming) =>
            PrepareAsync([[new(outgoing, incoming)]]);

        /// <summary>Runs preparation for the supplied variants and optional keep list.</summary>
        public Task<PreparedSwapTest> PrepareAsync(IReadOnlyList<IReadOnlyList<CardSwap>> variants,
            IReadOnlyList<string>? keep = null) =>
            new GoldfishSwapService(new GoldfishCardLoader(this, this), this)
                .PrepareAsync(new SwapRequest("deck", null, variants, keep ?? []));

        /// <summary>Returns the fixture deck and commander entries for a deck-source request.</summary>
        public Task<DeckSourceLoadResult> LoadFromSourceAsync(string deckSource,
            UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
            CancellationToken cancellationToken = default)
        {
            List<DeckEntry> entries = [Entry(CommanderName, board: "commander"), Entry("Island", BasicCopies), Entry("Pièce"), Entry("Anchor")];
            if (BasicCopies < IslandCount)
            {
                entries.Add(Entry("Mountain", IslandCount - BasicCopies));
            }
            if (IncludeUnknown)
            {
                entries.Add(Entry("Unknown"));
            }

            if (TwoFacedDeckName is { } twoFacedDeckName)
            {
                entries.Add(Entry(twoFacedDeckName));
            }

            if (DeckFallbackName is { } deckFallbackName)
            {
                entries.Add(Entry(deckFallbackName));
            }

            entries.AddRange(ExtraDeckCards.Select(card => Entry(card.Name)));

            return Task.FromResult(new DeckSourceLoadResult(entries, null));
        }

        /// <summary>Returns the fixture's batched Scryfall collection response.</summary>
        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
            RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted)
        {
            var body = request.Parameters.Single(parameter => parameter.Type == ParameterType.RequestBody);
            var payload = JsonSerializer.SerializeToElement(body.Value);
            var names = payload.GetProperty("identifiers").EnumerateArray()
                .Select(identifier => identifier.GetProperty("name").GetString()!).ToArray();
            CollectionRequests.Add(names);

            var cards = Cards.Concat(ExtraDeckCards).Where(card => card.Name != FallbackCard?.Name &&
                names.Contains(card.Name.Split(" // ")[0], StringComparer.OrdinalIgnoreCase))
                .Select(card => card.Name == "Candidate" && CandidateCommanderStatus is { } status
                    ? card with { Legalities = new Dictionary<string, string> { ["commander"] = status } }
                    : card)
                .ToList();
            if (ExtraCollectionCard is { } extraCard)
            {
                cards.Add(extraCard);
            }

            return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse(cards, null),
            });
        }

        /// <summary>Captures the resolved card names and returns the configured Spellbook response.</summary>
        public Task<CommanderSpellbookResult?> FindAllCombosAsync(
            IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
        {
            ComboRequests.Add(entries);
            return Task.FromResult(Combos);
        }

        public Task<CommanderSpellbookResult?> FindCombosAsync(
            IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default) =>
            FindAllCombosAsync(entries, cancellationToken);

        /// <summary>Looks up the fixture's controlled exact-name fallback result.</summary>
        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
        {
            FallbackRequests.Add(cardName);
            return Task.FromResult(string.Equals(cardName, FallbackRequestName ?? DeckFallbackName ?? FallbackCard?.Name, StringComparison.OrdinalIgnoreCase)
                ? FallbackCard
                : null);
        }

        /// <summary>Rejects unexpected single-card lookup requests in this batch lookup fixture.</summary>
        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        /// <summary>Rejects unexpected printing-based fallback requests in the name lookup fixture.</summary>
        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        /// <summary>Rejects raw requests because the fixture supplies deck entries through its source-loading method.</summary>
        public Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <summary>Rejects direct size validation because the fixture supplies the prepared deck entries.</summary>
        public void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100) =>
            throw new NotSupportedException();

        /// <summary>Builds a deck entry with the requested name, quantity, and board.</summary>
        private static DeckEntry Entry(string name, int quantity = 1, string board = "mainboard") =>
            new() { Name = name, NormalizedName = name.ToLowerInvariant(), Board = board, Quantity = quantity };

        /// <summary>Builds a Scryfall card fixture with the supplied official name, type, and colors.</summary>
        public static ScryfallCard Card(string name, string type = "Artifact", IReadOnlyList<string>? colors = null) =>
            new(name, "{0}", type, null, null, null, [], colors?.ToArray() ?? [], null, null, null);
    }
}
