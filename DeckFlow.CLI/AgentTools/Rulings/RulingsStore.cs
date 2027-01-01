using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DeckFlow.Core.CutLab;

namespace DeckFlow.CLI.AgentTools.Rulings;

internal sealed class RulingsStore(
    string rulingsFolder,
    TimeProvider timeProvider,
    TimeSpan? lockWait = null,
    Action? beforeReplace = null)
{
    internal const FileShare ReaderSharing = FileShare.ReadWrite | FileShare.Delete;
    private const int SchemaVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(static typeInfo =>
        {
            if (typeInfo.Type == typeof(DeckRuling) || typeInfo.Type == typeof(WaitingRuling))
            {
                // Why: Older CLIs reject unknown members. Keep their owner-only files readable.
                typeInfo.Properties.Single(property => property.Name == "savedBy").ShouldSerialize =
                    static (_, value) => !Equals(value, RulingSavedBy.Owner);
            }
        }),
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        WriteIndented = true,
        NewLine = "\n"
    };

    private readonly string _filePath = Path.Combine(rulingsFolder, "cutlab-rulings.json");
    private readonly string _lockPath = Path.Combine(rulingsFolder, "cutlab-rulings.lock");
    private readonly TimeSpan _lockTimeout = lockWait ?? TimeSpan.FromSeconds(5);

    /// <summary>Reads one complete snapshot, taking the writer lock only if a save may be replacing the file.</summary>
    public RulingsSnapshot Read() => ReadSnapshot(retryUnderLock: true);

    /// <summary>Saves a ruling to the waiting list, the named deck, or both as one change.</summary>
    /// <exception cref="RulingSaveRefusedException">The agent save would replace an owner ruling.</exception>
    public RulingSaveResult Save(RulingException ruling, bool saveToWaitingList, string? deckName, bool nameChecked,
        RulingSavedBy savedBy)
    {
        RulingRules.RequireValidRuling(ruling.Name, ruling.Add, ruling.Remove, ruling.Reason);
        deckName = RulingRules.DeckNameForSave(deckName, saveToWaitingList);
        ruling = RulingRules.NormalizeRuling(ruling);

        return Change(RulingRules.SaveFailed, snapshot =>
        {
            string cardKey = CutLabCardNames.Normalize(ruling.Name);
            DateTimeOffset savedAt = timeProvider.GetUtcNow();
            var suggestions = snapshot.Suggestions.ToList();
            var decks = new Dictionary<string, IReadOnlyList<DeckRuling>>(snapshot.Decks, StringComparer.Ordinal);
            WaitingRuling? replacedWaiting = null;
            DeckRuling? replacedDeck = null;
            bool firstRulingForDeck = false;

            if (saveToWaitingList)
            {
                replacedWaiting = Put(suggestions, cardKey, entry => entry.Exception.Name, new WaitingRuling
                {
                    Exception = ruling,
                    SavedAtUtc = savedAt,
                    SavedBy = savedBy,
                    DeckName = deckName,
                    NameChecked = nameChecked
                });
                if (savedBy == RulingSavedBy.Agent && replacedWaiting?.SavedBy == RulingSavedBy.Owner)
                {
                    throw new RulingSaveRefusedException(
                        "The owner saved a ruling for this card on the every-deck waiting list, and only the owner can change it.");
                }
            }

            if (deckName is not null)
            {
                var deck = decks.GetValueOrDefault(deckName)?.ToList() ?? [];
                firstRulingForDeck = deck.Count == 0;
                replacedDeck = Put(deck, cardKey, entry => entry.Name, new DeckRuling
                {
                    Name = ruling.Name,
                    Add = ruling.Add,
                    Remove = ruling.Remove,
                    Reason = ruling.Reason,
                    SavedAtUtc = savedAt,
                    SavedBy = savedBy,
                    NameChecked = nameChecked,
                    FromEveryDeckRuling = saveToWaitingList
                });
                if (savedBy == RulingSavedBy.Agent && replacedDeck?.SavedBy == RulingSavedBy.Owner)
                {
                    throw new RulingSaveRefusedException(
                        "The owner saved a ruling for this card in this deck, and only the owner can change it.");
                }

                if (deck.Count > RulingRules.MaxRulingsPerDeck)
                {
                    throw new AgentToolInputException($"{DeckSizeProblem(deckName)} {RulingRules.SaveFailed}");
                }

                decks[deckName] = deck;
            }

            string[] decksWithEarlierCopy = [];
            if (saveToWaitingList)
            {
                var addedRoles = ruling.Add.ToHashSet(StringComparer.Ordinal);
                var removedRoles = ruling.Remove.ToHashSet(StringComparer.Ordinal);
                decksWithEarlierCopy = decks
                    .Where(pair => pair.Key != deckName && pair.Value.Any(entry =>
                        entry.FromEveryDeckRuling && Matches(entry.Name, cardKey) &&
                        (entry.Reason != ruling.Reason || !addedRoles.SetEquals(entry.Add) ||
                         !removedRoles.SetEquals(entry.Remove))))
                    .Select(pair => pair.Key)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToArray();
            }

            return (snapshot with { Suggestions = suggestions, Decks = decks },
                new RulingSaveResult(replacedWaiting, replacedDeck, firstRulingForDeck, decksWithEarlierCopy));
        });
    }

    /// <summary>Removes a deck ruling, or a waiting entry and its copies when no deck is specified.</summary>
    public RulingRemovalResult Remove(string cardName, string? deckName = null)
    {
        if (string.IsNullOrWhiteSpace(cardName))
        {
            throw new AgentToolInputException($"{RulingRules.NameRequired} {RulingRules.ChangeFailed}");
        }

        cardName = cardName.Trim();
        string cardKey = CutLabCardNames.Normalize(cardName);
        if (deckName is not null)
        {
            deckName = RulingRules.NormalizeDeckName(deckName, RulingRules.ChangeFailed);
        }

        return Change(RulingRules.ChangeFailed, snapshot =>
        {
            var waiting = snapshot.Suggestions.FirstOrDefault(entry => Matches(entry.Exception.Name, cardKey));
            if (deckName is null && waiting is null)
            {
                throw NotFound(cardName);
            }

            var decks = new Dictionary<string, IReadOnlyList<DeckRuling>>(snapshot.Decks, StringComparer.Ordinal);
            var removedDecks = new Dictionary<string, DeckRuling>();
            foreach (var (key, rulings) in snapshot.Decks)
            {
                if (deckName is not null && key != deckName)
                {
                    continue;
                }

                var removed = rulings.FirstOrDefault(entry => Matches(entry.Name, cardKey)
                    && (deckName is not null || entry.FromEveryDeckRuling));
                if (removed is null)
                {
                    continue;
                }

                removedDecks.Add(key, removed);
                if (rulings.Count == 1)
                {
                    decks.Remove(key);
                }
                else
                {
                    decks[key] = rulings.Where(entry => entry != removed).ToArray();
                }
            }

            if (deckName is not null && removedDecks.Count == 0)
            {
                throw NotFound(cardName);
            }

            var updated = snapshot with
            {
                Suggestions = deckName is null
                    ? snapshot.Suggestions.Where(entry => entry != waiting).ToArray()
                    : snapshot.Suggestions,
                Decks = decks
            };
            return (updated, new RulingRemovalResult(
                deckName is null ? waiting : null, removedDecks, deckName is not null && waiting is not null));
        });
    }

    private TResult Change<TResult>(string failureSuffix, Func<RulingsSnapshot, (RulingsSnapshot Snapshot, TResult Result)> update)
    {
        using var writerLock = AcquireLock();
        var (snapshot, result) = update(ReadSnapshot(failureSuffix));
        try
        {
            WriteSnapshot(snapshot);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw FileError(exception.Message, failureSuffix);
        }

        return result;
    }

    private RulingsSnapshot ReadSnapshot(string? failureSuffix = null, bool retryUnderLock = false)
    {
        try
        {
            // Why: Delete sharing lets a writer replace the path while this reader finishes on the old file.
            using var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, ReaderSharing);
            var snapshot = JsonSerializer.Deserialize<RulingsSnapshot>(stream, JsonOptions)
                ?? throw new JsonException("The snapshot must be a JSON object.");
            ValidateSnapshot(snapshot);
            return snapshot;
        }
        catch (IOException exception) when (retryUnderLock &&
            (exception is FileNotFoundException || exception.HResult == unchecked((int)0x80070020)) &&
            File.Exists(_lockPath))
        {
            // File.Replace can briefly hide the path or deny sharing on Windows.
            using var readerLock = AcquireLock(FileMode.Open);
            return ReadSnapshot();
        }
        catch (FileNotFoundException)
        {
            return new RulingsSnapshot
            {
                SchemaVersion = SchemaVersion,
                Suggestions = [],
                Decks = new Dictionary<string, IReadOnlyList<DeckRuling>>()
            };
        }
        catch (JsonException exception)
        {
            throw FileError($"Invalid JSON or ruling data. {exception.Message}", failureSuffix);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw FileError(exception.Message, failureSuffix);
        }
    }

    private static void ValidateSnapshot(RulingsSnapshot snapshot)
    {
        if (snapshot.SchemaVersion != SchemaVersion)
        {
            throw new JsonException($"Unsupported schemaVersion {snapshot.SchemaVersion}.");
        }

        if (snapshot.Suggestions is null || snapshot.Decks is null)
        {
            throw new JsonException("The suggestions and decks collections are required.");
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in snapshot.Suggestions)
        {
            if (entry?.Exception is not RulingException ruling)
            {
                throw new JsonException("Each suggestion must contain an exception object.");
            }

            if (entry.DeckName is not null && !RulingRules.IsDeckName(entry.DeckName))
            {
                throw new JsonException($"Invalid deck name '{entry.DeckName}' in the waiting list.");
            }

            CheckStoredRuling(ruling.Name, ruling.Add, ruling.Remove, ruling.Reason, names, "the waiting list");
        }

        foreach (var (deckName, rulings) in snapshot.Decks)
        {
            if (!RulingRules.IsDeckName(deckName) || rulings is null)
            {
                throw new JsonException($"Invalid deck name or ruling list for '{deckName}'.");
            }

            if (rulings.Count > RulingRules.MaxRulingsPerDeck)
            {
                throw new JsonException(DeckSizeProblem(deckName));
            }

            names.Clear();
            foreach (var ruling in rulings)
            {
                if (ruling is null)
                {
                    throw new JsonException($"Deck '{deckName}' contains a null ruling.");
                }

                CheckStoredRuling(ruling.Name, ruling.Add, ruling.Remove, ruling.Reason, names, $"deck '{deckName}'");
            }
        }
    }

    private static void CheckStoredRuling(string name, IReadOnlyList<string> add, IReadOnlyList<string> remove,
        string reason, HashSet<string> names, string location)
    {
        var errors = RulingRules.Check(name, add, remove, reason);
        if (errors.Count > 0)
        {
            throw new JsonException($"Invalid ruling in {location}. {string.Join(" ", errors)}");
        }

        if (name != name.Trim() || reason != reason.Trim() || add.Distinct().Count() != add.Count
            || remove.Distinct().Count() != remove.Count)
        {
            throw new JsonException($"Ruling '{name}' in {location} must have trimmed text and no repeated roles.");
        }

        if (!names.Add(CutLabCardNames.Normalize(name)))
        {
            throw new JsonException($"Duplicate ruling for '{name}' in {location}.");
        }
    }

    private FileStream AcquireLock(FileMode mode = FileMode.OpenOrCreate)
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(_lockPath, mode, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                var remaining = _lockTimeout - elapsed.Elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    throw mode == FileMode.Open
                        ? FileError("The file is in use by another save.", null)
                        : new AgentToolInputException($"The rulings folder is in use by another save. {RulingRules.ChangeFailed}");
                }

                Thread.Sleep(remaining < TimeSpan.FromMilliseconds(25) ? remaining : TimeSpan.FromMilliseconds(25));
            }
        }
    }

    private void WriteSnapshot(RulingsSnapshot snapshot)
    {
        string temporaryPath = Path.Combine(rulingsFolder, Path.GetRandomFileName());
        bool deleteTemporaryFile = false;
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                deleteTemporaryFile = true;
                JsonSerializer.Serialize(stream, snapshot, JsonOptions);
                stream.WriteByte((byte)'\n');
            }

            // Why: Publish both lists together while the writer still holds the lock.
            beforeReplace?.Invoke();
            if (File.Exists(_filePath))
            {
                File.Replace(temporaryPath, _filePath, null);
            }
            else
            {
                File.Move(temporaryPath, _filePath);
            }
            deleteTemporaryFile = false;
        }
        finally
        {
            if (deleteTemporaryFile)
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static T? Put<T>(List<T> entries, string cardKey, Func<T, string> getName, T entry) where T : class
    {
        int index = entries.FindIndex(existing => Matches(getName(existing), cardKey));
        if (index < 0)
        {
            entries.Add(entry);
            return null;
        }

        var replaced = entries[index];
        entries[index] = entry;
        return replaced;
    }

    private static bool Matches(string name, string cardKey) => CutLabCardNames.Normalize(name) == cardKey;

    private static string DeckSizeProblem(string deckName) =>
        $"Deck '{deckName}' may hold at most {RulingRules.MaxRulingsPerDeck} rulings.";

    private static AgentToolInputException NotFound(string cardName) =>
        new($"No ruling for '{cardName}' was found. {RulingRules.ChangeFailed}");

    private AgentToolInputException FileError(string problem, string? failureSuffix) =>
        new(failureSuffix is null ? $"Rulings file '{_filePath}': {problem}" : $"Rulings file '{_filePath}': {problem} {failureSuffix}");
}
