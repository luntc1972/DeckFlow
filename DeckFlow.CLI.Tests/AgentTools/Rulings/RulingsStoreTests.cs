using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.Core.CutLab;

namespace DeckFlow.CLI.Tests.AgentTools.Rulings;

public sealed class RulingsStoreTests : IDisposable
{
    private static readonly DateTimeOffset SavedAt = new(2026, 12, 27, 12, 34, 56, TimeSpan.Zero);
    private static readonly TimeProvider Clock = new FixedTimeProvider(SavedAt);

    /// <summary>Creates a store for this test folder with the fixed test clock.</summary>
    private RulingsStore Store => new(_folder.Path, Clock);
    private readonly RulingsTestFolder _folder = new();

    private string FilePath => Path.Combine(_folder.Path, "cutlab-rulings.json");
    private string LockPath => Path.Combine(_folder.Path, "cutlab-rulings.lock");

    /// <summary>Checks the waiting and deck shapes, save time, and file encoding.</summary>
    [Fact]
    public void Save_WaitingEntryAndDeckCopy_RoundTripAllFields()
    {
        var store = Store;
        var ruling = Example("  Sol Ring  ") with { Add = ["ramp", "ramp"], Reason = "  Counts as ramp.  " };
        store.Save(ruling, saveToWaitingList: true, deckName: "first-deck", nameChecked: true);

        byte[] bytes = File.ReadAllBytes(FilePath);
        Assert.Equal((byte)'{', bytes[0]);
        Assert.Equal((byte)'\n', bytes[^1]);
        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.Contains("\n  \"schemaVersion\": 1,", File.ReadAllText(FilePath));

        var snapshot = store.Read();
        Assert.Equal(1, snapshot.SchemaVersion);
        var waiting = Assert.Single(snapshot.Suggestions);
        Assert.Equal("Sol Ring", waiting.Exception.Name);
        Assert.Equal(new[] { "ramp" }, waiting.Exception.Add);
        Assert.Equal(new[] { "wincons" }, waiting.Exception.Remove);
        Assert.Equal("Counts as ramp.", waiting.Exception.Reason);
        Assert.Equal(SavedAt, waiting.SavedAtUtc);
        Assert.Equal("first-deck", waiting.DeckName);
        Assert.True(waiting.NameChecked);

        var deck = Assert.Single(snapshot.Decks["first-deck"]);
        Assert.Equal("Sol Ring", deck.Name);
        Assert.Equal(new[] { "ramp" }, deck.Add);
        Assert.Equal(new[] { "wincons" }, deck.Remove);
        Assert.Equal("Counts as ramp.", deck.Reason);
        Assert.Equal(SavedAt, deck.SavedAtUtc);
        Assert.True(deck.NameChecked);
        Assert.True(deck.FromEveryDeckRuling);
    }

    /// <summary>Checks that the saved exception can be passed unchanged to the live loader.</summary>
    [Fact]
    public void Save_WaitingException_IsAcceptedByLiveLoader()
    {
        var store = Store;
        store.Save(Example(), saveToWaitingList: true, deckName: null, nameChecked: false);
        using var document = JsonDocument.Parse(File.ReadAllBytes(FilePath));
        var suggestion = document.RootElement.GetProperty("suggestions")[0];
        string exception = suggestion.GetProperty("exception").GetRawText();

        var live = Assert.Single(CutLabRoleExceptions.Parse($"[{exception}]")).Value;
        Assert.Equal("Sol Ring", live.Name);
        Assert.Equal(new[] { "ramp" }, live.Add);
        Assert.Equal(new[] { "wincons" }, live.Remove);
        Assert.Equal("Counts as ramp.", live.Reason);
        Assert.Equal(JsonValueKind.Null, suggestion.GetProperty("deckName").ValueKind);
        Assert.False(suggestion.GetProperty("nameChecked").GetBoolean());
    }

    /// <summary>Checks normalized identity and replacement results for both lists.</summary>
    [Fact]
    public void Save_SameCardWithDifferentCaseAndSpaces_ReturnsAndReplacesEarlierRulings()
    {
        var store = Store;
        store.Save(Example(), saveToWaitingList: true, deckName: "deck", nameChecked: false);
        var result = store.Save(Example("  sOL riNG  ") with { Reason = "Updated reason." },
            saveToWaitingList: true, deckName: "deck", nameChecked: true);

        Assert.Equal("Counts as ramp.", result.ReplacedWaitingEntry?.Exception.Reason);
        Assert.Equal("Counts as ramp.", result.ReplacedDeckRuling?.Reason);
        Assert.False(result.FirstRulingForDeck);
        var snapshot = store.Read();
        Assert.Equal("sOL riNG", Assert.Single(snapshot.Suggestions).Exception.Name);
        Assert.Equal("Updated reason.", Assert.Single(snapshot.Decks["deck"]).Reason);
    }

    /// <summary>Checks refusals for invalid names, reasons and role changes.</summary>
    [Theory]
    [InlineData("name", "must not be empty")]
    [InlineData("reason", "must not be empty")]
    [InlineData("line break", "one line")]
    [InlineData("301 characters", "300 characters")]
    [InlineData("unknown role", "'unknown-role' is not editable")]
    [InlineData("lands", "'lands' is not editable")]
    [InlineData("overlap", "both add and remove")]
    [InlineData("no roles", "at least one role")]
    public void Save_InvalidRuling_RefusesWithRule(string invalidField, string expectedProblem)
    {
        var store = Store;
        var valid = Example();
        var invalid = invalidField switch
        {
            "name" => valid with { Name = " " },
            "reason" => valid with { Reason = " " },
            "line break" => valid with { Reason = "First line\nSecond line" },
            "301 characters" => valid with { Reason = new string('r', 301) },
            "unknown role" => valid with { Add = ["unknown-role"] },
            "lands" => valid with { Add = ["lands"] },
            "overlap" => valid with { Add = ["wincons"] },
            "no roles" => valid with { Add = [], Remove = [] },
            _ => throw new ArgumentOutOfRangeException(nameof(invalidField))
        };

        var error = Assert.Throws<AgentToolInputException>(() =>
            store.Save(invalid, saveToWaitingList: true, deckName: null, nameChecked: true));
        Assert.Contains(expectedProblem, error.Message);
        Assert.EndsWith("Nothing was saved.", error.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder.Path));
    }

    /// <summary>Checks that a full deck cannot gain a 201st ruling or partially save a waiting entry.</summary>
    [Fact]
    public void Save_DeckAlreadyHas200Rulings_Refuses201stWithoutChangingFile()
    {
        var deck = Enumerable.Range(0, 200).Select(index => new DeckRuling
        {
            Name = $"Card {index}",
            Add = ["ramp"],
            Remove = [],
            Reason = "Counts as ramp.",
            SavedAtUtc = SavedAt,
            NameChecked = true,
            FromEveryDeckRuling = false
        }).ToArray();
        File.WriteAllText(FilePath, JsonSerializer.Serialize(
            new { schemaVersion = 1, suggestions = Array.Empty<WaitingRuling>(), decks = new { deck } },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        byte[] before = File.ReadAllBytes(FilePath);
        var store = Store;

        var error = Assert.Throws<AgentToolInputException>(() =>
            store.Save(Example(), saveToWaitingList: true, deckName: "deck", nameChecked: true));
        Assert.Contains("at most 200 rulings", error.Message);
        Assert.EndsWith("Nothing was saved.", error.Message);
        Assert.Equal(before, File.ReadAllBytes(FilePath));
    }

    /// <summary>Checks that deck names use lower-case keys.</summary>
    [Fact]
    public void Save_MixedCaseDeckName_StoresLowerCaseName()
    {
        var store = Store;
        store.Save(Example(), saveToWaitingList: true, deckName: "Fourth-Doctor", nameChecked: true);

        var snapshot = store.Read();
        Assert.Equal("fourth-doctor", Assert.Single(snapshot.Decks).Key);
        Assert.Equal("fourth-doctor", Assert.Single(snapshot.Suggestions).DeckName);
    }

    /// <summary>Checks invalid slug shapes and lengths.</summary>
    [Theory]
    [InlineData("fourth doctor")]
    [InlineData("-x")]
    [InlineData("x--y")]
    [InlineData("")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public void Save_InvalidDeckName_RefusesWithoutWriting(string deckName)
    {
        var store = Store;

        var error = Assert.Throws<AgentToolInputException>(() =>
            store.Save(Example(), saveToWaitingList: false, deckName: deckName, nameChecked: true));
        Assert.Contains("^[a-z0-9]+(-[a-z0-9]+)*$", error.Message);
        Assert.EndsWith("Nothing was saved.", error.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder.Path));
    }

    /// <summary>Checks that waiting removal cascades only to copies in decks.</summary>
    [Fact]
    public void Remove_WaitingEntry_RemovesCopiesAndKeepsDeckOnlyRuling()
    {
        var store = Store;
        store.Save(Example(), saveToWaitingList: true, deckName: "first", nameChecked: true);
        store.Save(Example(), saveToWaitingList: true, deckName: "second", nameChecked: true);
        store.Save(Example(), saveToWaitingList: false, deckName: "third", nameChecked: true);

        var result = store.Remove("  sol ring  ");

        Assert.Equal("Sol Ring", result.RemovedWaitingEntry?.Exception.Name);
        Assert.Equal(new[] { "first", "second" }, result.RemovedDeckRulings.Keys.OrderBy(key => key));
        Assert.All(result.RemovedDeckRulings.Values, ruling => Assert.True(ruling.FromEveryDeckRuling));
        var snapshot = store.Read();
        Assert.Empty(snapshot.Suggestions);
        var remainingDeck = Assert.Single(snapshot.Decks);
        Assert.Equal("third", remainingDeck.Key);
        Assert.False(Assert.Single(remainingDeck.Value).FromEveryDeckRuling);
    }

    /// <summary>Checks that deck removal reports the removed copy and the remaining waiting entry.</summary>
    [Fact]
    public void Remove_DeckCopy_PreservesWaitingEntry()
    {
        var store = Store;
        store.Save(Example(), saveToWaitingList: true, deckName: "deck", nameChecked: true);

        var result = store.Remove("sol ring", "DECK");

        Assert.Null(result.RemovedWaitingEntry);
        Assert.True(result.WaitingEntryExists);
        Assert.True(Assert.Single(result.RemovedDeckRulings).Value.FromEveryDeckRuling);
        var snapshot = store.Read();
        Assert.Single(snapshot.Suggestions);
        Assert.Empty(snapshot.Decks);
    }

    /// <summary>Checks that a missing card leaves the existing file byte-for-byte intact.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("deck")]
    public void Remove_MissingCard_ReportsNotFoundWithoutChangingFile(string? deckName)
    {
        var store = Store;
        store.Save(Example(), saveToWaitingList: true, deckName: "deck", nameChecked: true);
        byte[] before = File.ReadAllBytes(FilePath);

        var error = Assert.Throws<AgentToolInputException>(() => store.Remove("Missing Card", deckName));

        Assert.Equal("No ruling for 'Missing Card' was found. Nothing was changed.", error.Message);
        Assert.Equal(before, File.ReadAllBytes(FilePath));
    }

    /// <summary>Checks that unreadable or invalid content is never replaced by a save.</summary>
    [Theory]
    [InlineData("not JSON", "JSON")]
    [InlineData("unknown field", "unexpected")]
    [InlineData("schemaVersion 2", "schemaVersion 2")]
    [InlineData("duplicate card", "Duplicate ruling")]
    [InlineData("unknown role", "'unknown-role' is not editable")]
    public void Save_BadRulingsFile_ReportsProblemAndPreservesBytes(string defect, string expectedProblem)
    {
        var store = Store;
        store.Save(Example(), saveToWaitingList: true, deckName: "deck", nameChecked: true);
        var root = JsonNode.Parse(File.ReadAllText(FilePath))!.AsObject();
        var deck = root["decks"]!["deck"]!.AsArray();

        switch (defect)
        {
            case "not JSON":
                File.WriteAllText(FilePath, "{");
                break;
            case "unknown field":
                root["suggestions"]![0]!["exception"]!["unexpected"] = true;
                break;
            case "schemaVersion 2":
                root["schemaVersion"] = 2;
                break;
            case "duplicate card":
                var duplicate = deck[0]!.DeepClone();
                duplicate["name"] = "SOL RING";
                deck.Add(duplicate);
                break;
            case "unknown role":
                deck[0]!["add"]![0] = "unknown-role";
                break;
        }

        if (defect != "not JSON")
        {
            File.WriteAllText(FilePath, root.ToJsonString());
        }

        byte[] before = File.ReadAllBytes(FilePath);

        var error = Assert.Throws<AgentToolInputException>(() =>
            store.Save(Example("Another Card"), saveToWaitingList: true, deckName: null, nameChecked: true));
        Assert.Contains(FilePath, error.Message);
        Assert.Contains(expectedProblem, error.Message);
        Assert.Equal(before, File.ReadAllBytes(FilePath));
    }

    /// <summary>Checks read and save refusals when another handle denies access.</summary>
    [Fact]
    public void ReadAndSave_FileInUse_ReportFileAndLeaveNoTemporaryFile()
    {
        var store = Store;
        store.Save(Example(), saveToWaitingList: true, deckName: null, nameChecked: true);
        byte[] before = File.ReadAllBytes(FilePath);

        using (File.Open(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var readError = Assert.Throws<AgentToolInputException>(() => store.Read());
            var saveError = Assert.Throws<AgentToolInputException>(() =>
                store.Save(Example("Another Card"), saveToWaitingList: true, deckName: null, nameChecked: true));
            Assert.Contains(FilePath, readError.Message);
            Assert.Contains(FilePath, saveError.Message);
        }

        Assert.Equal(before, File.ReadAllBytes(FilePath));
        AssertOnlyStoreFiles();
    }

    /// <summary>Checks that a failure after the temporary write publishes neither part of a save.</summary>
    [Fact]
    public void Save_FailureBeforeReplace_PreservesExistingBytesAndDeletesTemporaryFile()
    {
        var store = new RulingsStore(_folder.Path, Clock);
        store.Save(Example(), saveToWaitingList: true, deckName: "deck", nameChecked: true);
        byte[] before = File.ReadAllBytes(FilePath);
        var failingStore = new RulingsStore(_folder.Path, Clock, beforeReplace: () =>
        {
            string temporaryPath = Assert.Single(Directory.EnumerateFiles(_folder.Path),
                path => path != FilePath && path != LockPath);
            using var temporary = JsonDocument.Parse(File.ReadAllBytes(temporaryPath));
            Assert.Equal(2, temporary.RootElement.GetProperty("suggestions").GetArrayLength());
            Assert.Equal(2, temporary.RootElement.GetProperty("decks").GetProperty("deck").GetArrayLength());
            throw new IOException("Injected failure before replace.");
        });

        var error = Assert.Throws<AgentToolInputException>(() =>
            failingStore.Save(Example("Another Card"), saveToWaitingList: true, deckName: "deck", nameChecked: true));

        Assert.Contains("Injected failure before replace.", error.Message);
        Assert.Equal(before, File.ReadAllBytes(FilePath));
        AssertOnlyStoreFiles();
    }

    /// <summary>Checks that a shared reader keeps its original snapshot during replacement.</summary>
    [Fact]
    public void Save_ReaderHoldsFileOpen_ReplacesFileAndPreservesOldStream()
    {
        var store = Store;
        store.Save(Example(), saveToWaitingList: true, deckName: null, nameChecked: true);
        using var heldReader = File.Open(FilePath, FileMode.Open, FileAccess.Read, RulingsStore.ReaderSharing);

        store.Save(Example("Another Card"), saveToWaitingList: true, deckName: null, nameChecked: true);

        using var original = JsonDocument.Parse(heldReader);
        var oldSuggestion = Assert.Single(original.RootElement.GetProperty("suggestions").EnumerateArray());
        Assert.Equal("Sol Ring", oldSuggestion.GetProperty("exception").GetProperty("name").GetString());
        Assert.Equal(new[] { "Sol Ring", "Another Card" },
            store.Read().Suggestions.Select(entry => entry.Exception.Name));
    }

    /// <summary>Checks that only the first concurrent writer sees an empty deck.</summary>
    [Fact]
    public async Task Save_ConcurrentFirstDeckSaves_ExactlyOneReportsEmptyDeck()
    {
        var results = await SaveTogetherAsync("deck");
        Assert.Single(results, result => result.FirstRulingForDeck);
    }

    /// <summary>Checks that concurrent changes from separate stores are both retained.</summary>
    [Fact]
    public async Task Save_ConcurrentSavesOfDifferentCards_KeepsBothRulings()
    {
        await SaveTogetherAsync(deckName: null);
        var snapshot = Store.Read();
        Assert.Equal(new[] { "Another Card", "Sol Ring" },
            snapshot.Suggestions.Select(entry => entry.Exception.Name).OrderBy(name => name));
    }

    /// <summary>Checks the lock timeout and reuse of a lock file after its handle closes.</summary>
    [Fact]
    public void Save_ExclusiveLockHeld_TimesOutThenSucceedsAfterRelease()
    {
        var store = new RulingsStore(_folder.Path, Clock, lockWait: TimeSpan.FromMilliseconds(30));

        using (File.Open(LockPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            var error = Assert.Throws<AgentToolInputException>(() =>
                store.Save(Example(), saveToWaitingList: true, deckName: null, nameChecked: true));
            Assert.Equal("The rulings folder is in use by another save. Nothing was changed.", error.Message);
            Assert.Equal(LockPath, Assert.Single(Directory.EnumerateFileSystemEntries(_folder.Path)));
        }

        Assert.True(File.Exists(LockPath));
        store.Save(Example(), saveToWaitingList: true, deckName: null, nameChecked: true);
        Assert.Single(store.Read().Suggestions);
    }

    [Fact]
    public async Task Read_ConcurrentSaves_AlwaysSeesSeededRulings()
    {
        const string deck = "deck";
        string[] seededCards = ["Sol Ring", "Mind Stone", "Arcane Signet"];
        var writer = new RulingsStore(_folder.Path, Clock);
        foreach (string card in seededCards)
        {
            writer.Save(Example(card), saveToWaitingList: false, deckName: deck, nameChecked: false);
        }

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var finished = new CancellationTokenSource();

        Task StartReader() => Task.Run(async () =>
        {
            var reader = new RulingsStore(_folder.Path, Clock);
            await start.Task;
            do
            {
                var rulings = reader.Read().Decks[deck];
                foreach (string card in seededCards)
                {
                    Assert.Contains(rulings, ruling => ruling.Name == card);
                }
            }
            while (!finished.IsCancellationRequested);
        });

        Task firstReader = StartReader();
        Task secondReader = StartReader();
        Task save = Task.Run(async () =>
        {
            await start.Task;
            try
            {
                var ruling = Example("Wayfarer's Bauble");
                for (int i = 0; i < 300; i++)
                {
                    writer.Save(ruling, saveToWaitingList: false, deckName: deck, nameChecked: false);
                }
            }
            finally
            {
                finished.Cancel();
            }
        });

        start.SetResult();
        await Task.WhenAll(firstReader, secondReader, save);
    }

    [Fact]
    public void Read_MissingSnapshotWhileWriterLockHeld_RefusesWhenLockWaitExpires()
    {
        var store = new RulingsStore(_folder.Path, Clock, lockWait: TimeSpan.Zero);
        using var writerLock = File.Open(LockPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);

        var error = Assert.Throws<AgentToolInputException>(() => store.Read());

        Assert.Contains(FilePath, error.Message);
        Assert.Contains("in use", error.Message);
    }

    /// <summary>Checks that reading a missing file returns an empty snapshot without creating files.</summary>
    [Fact]
    public void Read_MissingFile_ReturnsEmptySnapshotWithoutCreatingFiles()
    {
        var snapshot = Store.Read();

        Assert.Equal(1, snapshot.SchemaVersion);
        Assert.Empty(snapshot.Suggestions);
        Assert.Empty(snapshot.Decks);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder.Path));
    }

    [Theory]
    [InlineData(null, false, null)]
    [InlineData("z", false, null)]
    [InlineData("z", true, null)]
    [InlineData("z", false, "payoffs")]
    public void Save_ResavedEveryDeckRuling_ReportsEarlierCopiesWithoutChangingThem(
        string? deckName, bool reasonOnly, string? removedRole)
    {
        var store = Store;
        var earlier = Example();
        store.Save(earlier, saveToWaitingList: true, deckName: "z", nameChecked: false);
        store.Save(earlier, saveToWaitingList: true, deckName: "a", nameChecked: false);
        store.Save(earlier, saveToWaitingList: false, deckName: "deck-only", nameChecked: false);
        store.Save(Example("Mind Stone"), saveToWaitingList: true, deckName: "other-card", nameChecked: false);

        var updated = (reasonOnly, removedRole) switch
        {
            (true, _) => earlier with { Reason = "Updated reason." },
            (_, string role) => earlier with { Remove = [role] },
            _ => earlier with { Name = "sol ring", Add = ["draw"] }
        };
        var result = store.Save(updated, saveToWaitingList: true, deckName: deckName, nameChecked: false);

        string[] expectedDecks = deckName is null ? ["a", "z"] : ["a"];
        Assert.Equal(expectedDecks, result.DecksWithEarlierCopy);
        var snapshot = store.Read();
        foreach (string earlierDeck in expectedDecks)
        {
            var copy = Assert.Single(snapshot.Decks[earlierDeck]);
            Assert.True(copy.FromEveryDeckRuling);
            Assert.Equal(earlier.Add, copy.Add);
            Assert.Equal(earlier.Reason, copy.Reason);
        }
        if (deckName is not null)
        {
            Assert.Equal(updated.Add, Assert.Single(snapshot.Decks[deckName]).Add);
        }
    }

    [Theory]
    [InlineData(true, "a", false)]
    [InlineData(false, "c", false)]
    [InlineData(true, "a", true)]
    public void Save_IdenticalCopiesOrDeckOnly_DoesNotReportEarlierCopies(bool saveToWaitingList, string deckName,
        bool reverseRoles)
    {
        var store = Store;
        var earlier = Example() with { Add = ["ramp", "draw"], Remove = ["wincons", "payoffs"] };
        store.Save(earlier, saveToWaitingList: true, deckName: "a", nameChecked: true);
        store.Save(earlier, saveToWaitingList: true, deckName: "b", nameChecked: true);

        var ruling = reverseRoles ? earlier with { Add = ["draw", "ramp"], Remove = ["payoffs", "wincons"] } : earlier;
        if (!saveToWaitingList)
        {
            ruling = ruling with { Reason = "Deck-specific reason." };
        }

        var result = store.Save(ruling, saveToWaitingList, deckName, nameChecked: true);

        Assert.Empty(result.DecksWithEarlierCopy);
    }

    /// <inheritdoc/>
    public void Dispose() => _folder.Dispose();

    private async Task<RulingSaveResult[]> SaveTogetherAsync(string? deckName)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int ready = 0;
        Task<RulingSaveResult> StartSave(string cardName) => Task.Run(async () =>
        {
            if (Interlocked.Increment(ref ready) == 2)
            {
                start.SetResult();
            }

            await start.Task;
            var store = new RulingsStore(_folder.Path, Clock);
            return store.Save(Example(cardName), saveToWaitingList: deckName is null, deckName: deckName, nameChecked: true);
        });

        var first = StartSave("Sol Ring");
        var second = StartSave("Another Card");
        return await Task.WhenAll(first, second);
    }

    private void AssertOnlyStoreFiles() =>
        Assert.Equal(new[] { FilePath, LockPath }, Directory.EnumerateFileSystemEntries(_folder.Path).OrderBy(path => path));

    private static RulingException Example(string name = "Sol Ring") => new()
    {
        Name = name,
        Add = ["ramp"],
        Remove = ["wincons"],
        Reason = "Counts as ramp."
    };
}
