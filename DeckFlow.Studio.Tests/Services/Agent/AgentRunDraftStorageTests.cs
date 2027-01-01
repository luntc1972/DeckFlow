using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;
using DeckFlow.Studio.ViewModels.Agent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Tests.Services.Agent;

public sealed class AgentRunDraftStorageTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    private readonly Guid _draftId = Guid.NewGuid();
    private readonly Guid _wizardId = Guid.NewGuid();
    private string DraftFolder => Path.Combine(_folder.FullName, AgentRunDraftStorage.DraftFolderName);
    private string DraftPath => Path.Combine(DraftFolder, $"{_draftId:D}.json");

    private async Task SaveAsync(AgentRunDraftStorage storage, AgentRunDraftState draft, int step)
    {
        var result = await storage.SaveAsync(_draftId, _wizardId, default, true, true, draft, step, default);
        Assert.False(result.Changed);
        Assert.False(result.Removed);
    }

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task SaveAsync_OwnerInputsAndImportedDeck_RoundTripsEverySavedField()
    {
        var card = Guid.NewGuid();
        var draft = new AgentRunDraftState
        {
            SourceKind = AgentDraftDeckSourceKind.DecklistText,
            Source = "1 Commander",
            Mode = AgentMode.Trim,
            Pool = AgentPoolMode.OriginalOnly,
            ApproveAllLegal = true,
            GameChangerCap = 0,
            PackageName = "Ramp",
            BracketFloor = 3,
            ImproveCastability = true,
            Strategy = "Keep cheap interaction.",
            Knowledge = AgentProvider.Edhrec,
            ObservationsText = "17",
            ProposalsText = "11",
            RevisionsText = "4",
            DurationMinutesText = "55",
            LibraryChecked = true,
            IsDrafting = true
        };
        draft.ApprovedCards.Add(card);
        draft.ProtectedCards.Add(card);
        draft.PackageCards.Add(card);
        draft.Permissions.Add((AgentProvider.Edhrec, AgentProviderData.CommanderName));
        var import = Import(card, "Commander");
        draft.Import = import with { Value = import.Value! with { Warnings = ["Some cards were skipped."] } };
        var storage = CreateStorage();

        var before = DateTimeOffset.UtcNow;
        await SaveAsync(storage, draft, 4);
        var stored = await File.ReadAllTextAsync(DraftPath);
        var restored = Assert.IsType<AgentRunDraftFile>(await storage.LoadAsync(_draftId, default));

        Assert.Equal(4, restored.Step);
        Assert.Equal(TimeSpan.Zero, restored.SavedAtUtc.Offset);
        Assert.InRange(restored.SavedAtUtc, before, DateTimeOffset.UtcNow);
        Assert.Equal("Some cards were skipped.", Assert.Single(restored.Fields.Import!.Value!.Warnings));
        var warning = Assert.Single(restored.Fields.Import!.Value!.LegalityWarnings);
        Assert.Equal("illegal-card", warning.Code);
        Assert.Equal("Commander", Assert.Single(warning.Cards));
        Assert.Equal(1, warning.Count);
        Assert.Equal(99L, warning.Total);
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(AgentRunDraftSnapshot.Capture(draft, 4)),
            System.Text.Json.JsonSerializer.Serialize(AgentRunDraftSnapshot.Capture(restored.Fields, 4)));
        var importedSpec = Assert.IsType<AgentRunSpecDraft>(restored.Fields.Import?.Value).Spec;
        Assert.Equal(card, Assert.Single(importedSpec.Commanders).CardId);
        Assert.Equal("Commander", importedSpec.CanonicalCards[card].Name);
        Assert.False(restored.Fields.LibraryChecked);
        Assert.False(restored.Fields.IsDrafting);
        Assert.Null(restored.Fields.ImportFailure);
        Assert.Null(restored.Fields.InitializeResult);
        Assert.Null(restored.Fields.InitializeFailure);
        Assert.DoesNotContain("IsDrafting", stored);
        Assert.DoesNotContain("InitializeResult", stored);
        Assert.DoesNotContain("OperationId", stored);
        Assert.DoesNotContain("ApiKeyFile", stored);
        Assert.DoesNotContain("AgentPrivateDir", stored);
    }

    [Fact]
    public async Task SaveAsync_ImportWithPrivatePaths_PreservesPreviousDraft()
    {
        const string privatePath = "/private/agent/key.txt";
        var storage = CreateStorage();
        await SaveAsync(storage, new AgentRunDraftState { Source = "Previous deck" }, 1);
        var before = await File.ReadAllTextAsync(DraftPath);
        var imported = Import(Guid.NewGuid(), "Commander");
        var value = imported.Value!;
        imported = imported with
        {
            Value = value with
            {
                Spec = value.Spec with
                {
                    Providers = [new() { Provider = AgentProvider.Local, ApprovedLocalPaths = [privatePath] }]
                }
            }
        };

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            SaveAsync(storage, new AgentRunDraftState { Import = imported }, 2));
        Assert.Equal(before, await File.ReadAllTextAsync(DraftPath));
        Assert.DoesNotContain(privatePath, before);
        Assert.DoesNotContain("ApprovedLocalPaths", before);
    }

    [Theory]
    [InlineData("Unresolved board card omitted: Fire // Ice", true)]
    [InlineData("Unresolved board card omitted: Fire /Ice", true)]
    [InlineData("Unresolved board card omitted: and/or", true)]
    [InlineData("Unresolved board card omitted: Fire // Ice (C:)", true)]
    [InlineData("Could not read https://archidekt.com/decks/1.", true)]
    [InlineData("See https://moxfield.com/decks/abc for the list.", true)]
    [InlineData(@"Could not read C:\Users\x\d.txt.", false)]
    [InlineData("Could not read C:/Users/x/d.txt.", false)]
    [InlineData(@"Could not read \\server\share\a.", false)]
    [InlineData("//server/share/a could not be read.", false)]
    [InlineData("Could not read //server/share/a.", false)]
    [InlineData("/home/x/d.txt could not be read.", false)]
    [InlineData("Could not read /home/x/d.txt.", false)]
    [InlineData("Could not read file=/home/x/d.txt.", false)]
    [InlineData("Could not read [/home/x/d.txt].", false)]
    [InlineData("Could not read `/home/x/d.txt`.", false)]
    [InlineData("Could not read list,/home/x/d.txt.", false)]
    [InlineData("Could not read “/home/x/d.txt”.", false)]
    [InlineData("Could not read C:/deck.txt.", false)]
    [InlineData("Could not read file:///home/x/d.txt.", false)]
    [InlineData("Could not read file://server/share/a.", false)]
    [InlineData("Could not read ~/decks/d.txt.", false)]
    public async Task SaveAsync_ImportWarning_RoundTripsOnlyWithoutFileSystemPath(string warning, bool kept)
    {
        var import = Import(Guid.NewGuid(), "Commander");
        var draft = new AgentRunDraftState
        {
            Import = import with { Value = import.Value! with { Warnings = [warning] } }
        };
        var storage = CreateStorage();

        await SaveAsync(storage, draft, 2);

        var saved = Assert.IsType<AgentRunDraftFile>(await storage.LoadAsync(_draftId, default));
        var warnings = saved.Fields.Import!.Value!.Warnings;
        if (kept)
        {
            Assert.Equal(warning, Assert.Single(warnings));
        }
        else
        {
            Assert.Empty(warnings);
        }
    }

    /// <summary>Checks that split-card warnings survive a round trip while path warnings are omitted.</summary>
    [Fact]
    public async Task SaveAsync_SplitCardWarningSurvivesWhilePathWarningsAreDropped()
    {
        var import = Import(Guid.NewGuid(), "Commander");
        const string warning = "Unresolved board card omitted: Fire // Ice";
        var draft = new AgentRunDraftState
        {
            Import = import with
            {
                Value = import.Value! with
                {
                    Warnings = [warning, @"Could not read C:\Users\x\deck.txt",
                        @"Could not read \\server\share\a", "Could not read (/home/x/deck.txt)"]
                }
            }
        };
        var storage = CreateStorage();

        await SaveAsync(storage, draft, 2);

        var saved = Assert.IsType<AgentRunDraftFile>(await storage.LoadAsync(_draftId, default));
        Assert.Equal(warning, Assert.Single(saved.Fields.Import!.Value!.Warnings));
    }

    [Fact]
    public async Task SaveAsync_ImportWarningsWithPaths_AreOnlyVisibleInMemory()
    {
        var draft = new AgentRunDraftState();
        var import = Import(Guid.NewGuid(), "Commander");
        string[] warnings = ["Some cards were skipped.", "Could not read /private/deck.txt.",
            @"Could not read C:\private\deck.txt."];
        draft.Import = import with { Value = import.Value! with { Warnings = warnings } };
        var storage = CreateStorage();

        await storage.SaveAsync(_draftId, Guid.NewGuid(), default, true, false, draft, 2, default);

        var saved = Assert.IsType<AgentRunDraftFile>(await storage.LoadAsync(_draftId, default));
        Assert.Equal(warnings[0], Assert.Single(saved.Fields.Import!.Value!.Warnings));
        Assert.Equal(warnings, draft.Import!.Value!.Warnings);
    }

    [Fact]
    public async Task SaveAsync_MissingResumedDraftWithDefaultRevision_IsNotRecreated()
    {
        var storage = CreateStorage();

        var result = await storage.SaveAsync(_draftId, Guid.NewGuid(), default, false, false,
            new AgentRunDraftState(), 1, default);

        Assert.True(result.Removed);
        Assert.Null(await storage.LoadAsync(_draftId, default));
    }

    /// <summary>Rejects filesystem paths in imported tool parameters before replacing the previous draft.</summary>
    [Theory]
    [InlineData("analyze.maxLineageDepth")]
    [InlineData("other.tool.parameter")]
    public async Task SaveAsync_ImportWithPathInToolParameter_PreservesPreviousDraft(string parameter)
    {
        const string path = "/private/agent/input.txt";
        var storage = CreateStorage();
        await SaveAsync(storage, new AgentRunDraftState { Source = "Previous deck" }, 1);
        var before = await File.ReadAllTextAsync(DraftPath);
        var imported = Import(Guid.NewGuid(), "Commander");
        var value = imported.Value!;
        var spec = value.Spec with
        {
            ToolSettings = value.Spec.ToolSettings with
            {
                Parameters = new Dictionary<string, string> { [parameter] = path }
            }
        };
        var draft = new AgentRunDraftState { Import = imported with { Value = value with { Spec = spec } } };

        await Assert.ThrowsAsync<InvalidDataException>(() => SaveAsync(storage, draft, 2));

        Assert.Equal(before, await File.ReadAllTextAsync(DraftPath));
        Assert.DoesNotContain(path, before);
    }

    /// <summary>Checks that a save advances the revision and transfers ownership to the writer.</summary>
    [Fact]
    public async Task SaveAsync_Overwrite_AdvancesCounterAndTransfersOwnership()
    {
        var storage = CreateStorage();
        var draft = new AgentRunDraftState { Source = "Previous deck" };
        var original = await storage.SaveAsync(_draftId, _wizardId, default, true, false, draft, 1, default);
        var otherWriter = Guid.NewGuid();

        var replacement = await storage.SaveAsync(_draftId, otherWriter, default, false, true, draft, 2, default);
        var saved = Assert.IsType<AgentRunDraftFile>(await storage.LoadAsync(_draftId, default));

        Assert.Equal(original.Counter + 1, replacement.Counter);
        Assert.Equal(replacement.Counter, saved.SaveCounter);
        Assert.Equal(otherWriter, saved.SavingSessionId);
        var staleWriter = await storage.SaveAsync(_draftId, _wizardId, (saved.SaveCounter, _wizardId),
            false, false, draft, 3, default);
        Assert.True(staleWriter.Changed);
        var staleCounter = await storage.SaveAsync(_draftId, otherWriter, (original.Counter, otherWriter),
            false, false, draft, 3, default);
        Assert.True(staleCounter.Changed);
    }

    [Fact]
    public async Task SaveAsync_Imported250CardDeck_RoundTripsWithoutTemporaryFiles()
    {
        var commander = Guid.NewGuid();
        var import = Import(commander, "Commander");
        var value = import.Value!;
        var cards = value.Spec.InitialDeck.Concat(Enumerable.Range(0, 249).Select(_ =>
            value.Spec.InitialDeck[0] with { CardId = Guid.NewGuid() })).ToArray();
        var names = cards.ToDictionary(card => card.CardId, _ => new AgentWorkbenchCardIdentity
        {
            Name = new string('x', 150)
        });
        var draft = new AgentRunDraftState
        {
            Import = import with { Value = value with { Spec = value.Spec with { InitialDeck = cards, CanonicalCards = names } } }
        };
        var storage = CreateStorage();

        await SaveAsync(storage, draft, 2);
        await SaveAsync(storage, draft, 3);

        Assert.Equal(DraftPath, Assert.Single(Directory.GetFiles(DraftFolder)));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(DraftPath));
        }
        var restored = Assert.IsType<AgentRunDraftFile>(await storage.LoadAsync(_draftId, default));
        Assert.Equal(3, restored.Step);
        Assert.Equal(cards.Select(card => card.CardId),
            restored.Fields.Import!.Value!.Spec.InitialDeck.Select(card => card.CardId));
    }

    [Fact]
    public async Task SaveAsync_BlockedReplacement_PreservesPreviousDraftAndRemovesTemporaryFile()
    {
        var storage = CreateStorage();
        await SaveAsync(storage, new AgentRunDraftState { Source = "Original deck" }, 1);
        var original = await File.ReadAllTextAsync(DraftPath);
        if (OperatingSystem.IsWindows())
        {
            using var held = File.Open(DraftPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var error = await Record.ExceptionAsync(() => SaveAsync(storage, new AgentRunDraftState(), 2));
            Assert.True(error is IOException or UnauthorizedAccessException);
        }
        else
        {
            // A directory at the destination also makes rename fail on Unix, including when running as root.
            var previous = DraftPath + ".previous";
            File.Move(DraftPath, previous);
            Directory.CreateDirectory(DraftPath);
            try
            {
                var error = await Record.ExceptionAsync(() => SaveAsync(storage, new AgentRunDraftState(), 2));
                Assert.True(error is IOException or UnauthorizedAccessException);
                Assert.Equal(original, await File.ReadAllTextAsync(previous));
                Assert.Empty(Directory.GetFileSystemEntries(DraftPath));
            }
            finally
            {
                Directory.Delete(DraftPath);
                File.Move(previous, DraftPath);
            }
        }

        Assert.Equal(original, await File.ReadAllTextAsync(DraftPath));
        Assert.Equal(DraftPath, Assert.Single(Directory.GetFileSystemEntries(DraftFolder)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveAsync_AddedCards_RoundTrip(bool withImport)
    {
        var draft = new AgentRunDraftState
        {
            Import = withImport ? Import(Guid.NewGuid(), "Commander") : null,
            CommanderColors = ["G"]
        };
        var first = new AgentAddedCard(Guid.NewGuid(), "Zebra");
        var second = new AgentAddedCard(Guid.NewGuid(), "Apple");
        draft.AddedCards.AddRange([first, second]);

        var storage = CreateStorage();
        await SaveAsync(storage, draft, step: 2);

        var restored = Assert.IsType<AgentRunDraftFile>(await storage.LoadAsync(_draftId, default));
        Assert.Equal<AgentAddedCard>([first, second], restored.Fields.AddedCards);
        Assert.Equal(withImport, restored.Fields.Import is not null);
        Assert.Null(restored.Fields.CommanderColors);
        using var stored = JsonDocument.Parse(await File.ReadAllTextAsync(DraftPath));
        Assert.Equal(2, stored.RootElement.GetProperty("Version").GetInt32());
        Assert.False(stored.RootElement.TryGetProperty("CommanderColors", out _));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task LoadAsync_DraftWithoutAddedCards_Opens(int version)
    {
        var storage = CreateStorage();
        await SaveAsync(storage, new AgentRunDraftState(), step: 2);
        var file = JsonNode.Parse(await File.ReadAllTextAsync(DraftPath))!.AsObject();
        file.Remove("AddedCards");
        file["Version"] = version;
        if (version == 1)
        {
            file.Remove("SaveCounter");
            file.Remove("SavingSessionId");
        }
        await File.WriteAllTextAsync(DraftPath, file.ToJsonString());

        var restored = Assert.IsType<AgentRunDraftFile>(await storage.LoadAsync(_draftId, default));
        Assert.Empty(restored.Fields.AddedCards);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("""[{"CardId":"00000000-0000-0000-0000-000000000000","Name":"Card"}]""")]
    [InlineData("""[{"CardId":"11111111-1111-1111-1111-111111111111","Name":null}]""")]
    [InlineData("""[{"CardId":"11111111-1111-1111-1111-111111111111","Name":"  "}]""")]
    [InlineData("""
        [{"CardId":"11111111-1111-1111-1111-111111111111","Name":"First"},
         {"CardId":"11111111-1111-1111-1111-111111111111","Name":"Second"}]
        """)]
    public async Task LoadAsync_BadAddedCards_Rejected(string addedCards)
    {
        var logger = new RecordingLogger();
        var storage = CreateStorage(logger);
        await SaveAsync(storage, new AgentRunDraftState(), step: 2);
        var file = JsonNode.Parse(await File.ReadAllTextAsync(DraftPath))!.AsObject();
        file["AddedCards"] = JsonNode.Parse(addedCards);
        await File.WriteAllTextAsync(DraftPath, file.ToJsonString());

        Assert.Null(await storage.LoadAsync(_draftId, default));
        Assert.False(File.Exists(DraftPath));
        Assert.Contains(nameof(JsonException), Assert.Single(logger.Entries));
    }

    [Theory]
    [InlineData("malformed", false)]
    [InlineData("wrong-version", false)]
    [InlineData("over-cap", true)]
    public async Task LoadAsync_UnreadableFile_LogsTypeAndHandlesFile(string scenario, bool remains)
    {
        const string secret = "PRIVATE CONTENT";
        var logger = new RecordingLogger();
        Directory.CreateDirectory(DraftFolder);
        if (scenario == "over-cap")
        {
            await using var file = File.Create(DraftPath);
            file.SetLength(AgentRunDraftStorage.MaxFileBytes + 1);
        }
        else
        {
            await File.WriteAllTextAsync(DraftPath, scenario == "malformed" ? secret
                : JsonSerializer.Serialize(new { Version = 99, Step = 1, Source = secret }));
        }

        Assert.Null(await CreateStorage(logger).LoadAsync(_draftId, default));
        Assert.Equal(remains, File.Exists(DraftPath));
        var entry = Assert.Single(logger.Entries);
        Assert.DoesNotContain(secret, entry);
        Assert.Contains(scenario == "over-cap" ? "InvalidDataException" : "JsonException", entry);
    }

    [Fact]
    public async Task LoadAsync_MissingFile_ReturnsNoDraftAndLogsNothing()
    {
        var logger = new RecordingLogger();

        Assert.Null(await CreateStorage(logger).LoadAsync(_draftId, default));
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task LoadAsync_BlockedRead_LeavesFileAndLogsOnce()
    {
        var logger = new RecordingLogger();
        Directory.CreateDirectory(DraftFolder);
        await File.WriteAllTextAsync(DraftPath, "private file content");
        if (OperatingSystem.IsWindows())
        {
            using var held = File.Open(DraftPath, FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.Null(await CreateStorage(logger).LoadAsync(_draftId, default));
        }
        else
        {
            // The draft location can be inaccessible as a file even to a privileged Unix test runner.
            File.Delete(DraftPath);
            Directory.CreateDirectory(DraftPath);
            Assert.Null(await CreateStorage(logger).LoadAsync(_draftId, default));
            Assert.True(Directory.Exists(DraftPath));
            Assert.DoesNotContain("private file content", Assert.Single(logger.Entries));
            return;
        }

        Assert.True(File.Exists(DraftPath));
        Assert.DoesNotContain("private file content", Assert.Single(logger.Entries));
    }

    [Fact]
    public async Task Storage_IgnoresFormerSingleFile()
    {
        var path = Path.Combine(_folder.FullName, "agent-run-draft.json");
        await File.WriteAllTextAsync(path, "ignored");
        var storage = CreateStorage();

        Assert.Empty((await storage.ListAsync(default)).Rows);
        Assert.Null(await storage.LoadAsync(Guid.Empty, default));
        await storage.ClearAsync(Guid.Empty, default);

        Assert.Equal("ignored", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task ListAsync_LockedFile_LogsOnceAndListsOtherDraft()
    {
        var logger = new RecordingLogger();
        var storage = CreateStorage(logger);
        await SaveAsync(storage, new AgentRunDraftState(), 1);
        var lockedId = Guid.NewGuid();
        var path = Path.Combine(DraftFolder, $"{lockedId:D}.json");
        await using var locked = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        var result = await storage.ListAsync(default);

        Assert.Equal(_draftId, Assert.Single(result.Rows).Id);
        Assert.Contains(lockedId.ToString(), Assert.Single(logger.Entries));
    }

    /// <summary>Checks that enumeration skips non-GUID names and never follows nested draft paths.</summary>
    [Fact]
    public async Task ListAsync_OnlyReadsTopLevelGuidDrafts()
    {
        var nested = Directory.CreateDirectory(Path.Combine(DraftFolder, "nested"));
        var invalidName = Path.Combine(DraftFolder, "..not-a-guid.json");
        var nestedFile = Path.Combine(nested.FullName, $"{Guid.NewGuid():D}.json");
        var outside = Path.Combine(_folder.FullName, $"{Guid.NewGuid():D}.json");
        await File.WriteAllTextAsync(invalidName, "invalid");
        await File.WriteAllTextAsync(nestedFile, "invalid");
        await File.WriteAllTextAsync(outside, "invalid");
        var storage = CreateStorage();

        Assert.Empty((await storage.ListAsync(default)).Rows);
        Assert.True(File.Exists(invalidName));
        Assert.True(File.Exists(nestedFile));
        Assert.True(File.Exists(outside));

        await SaveAsync(storage, new AgentRunDraftState(), 1);
        Assert.Equal(_draftId, Assert.Single((await storage.ListAsync(default)).Rows).Id);
    }

    [Fact]
    public async Task ListAsync_MixedSavedFiles_ReturnsNewestTwentyWithoutDeletingIgnoredFiles()
    {
        Directory.CreateDirectory(DraftFolder);
        var ignored = Path.Combine(DraftFolder, "not-a-guid.json");
        await File.WriteAllTextAsync(ignored, "ignored");
        var otherExtension = Path.Combine(DraftFolder, $"{Guid.NewGuid():D}.tmp");
        await File.WriteAllTextAsync(otherExtension, "ignored");
        var snapshot = AgentRunDraftSnapshot.Capture(new AgentRunDraftState(), 1) with
        {
            SaveCounter = 1,
            SavingSessionId = _wizardId
        };
        var ids = new List<Guid>();
        for (var minute = 0; minute < 22; minute++)
        {
            var id = Guid.NewGuid();
            ids.Add(id);
            await File.WriteAllTextAsync(Path.Combine(DraftFolder, $"{id:D}.json"),
                JsonSerializer.Serialize(snapshot with { SavedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(minute) }));
        }

        var result = await CreateStorage().ListAsync(default);

        Assert.Equal(2, result.OlderCount);
        Assert.Equal(ids.AsEnumerable().Reverse().Take(20), result.Rows.Select(row => row.Id));
        Assert.All(result.Rows, row => Assert.Equal("No deck yet", row.DeckLabel));
        Assert.Equal(24, Directory.GetFiles(DraftFolder).Length);
        Assert.Equal("ignored", await File.ReadAllTextAsync(ignored));
        Assert.Equal("ignored", await File.ReadAllTextAsync(otherExtension));
    }

    [Theory]
    [InlineData(false, "First · Analyze")]
    [InlineData(true, "First + Second · Analyze")]
    public async Task ListAsync_ImportedDeck_FormatsSameLabelAcrossStorageInstances(bool partners, string label)
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var import = Import(first, "First").Value!;
        var spec = import.Spec;
        if (partners)
        {
            spec = spec with
            {
                Commanders = [.. spec.Commanders, new() { CardId = second, Slot = 2 }],
                InitialDeck = [.. spec.InitialDeck, new() { CardId = second, Zone = AgentZone.CommandZone, Quantity = 1 }],
                CanonicalCards = new Dictionary<Guid, AgentWorkbenchCardIdentity>(spec.CanonicalCards)
                {
                    [second] = new() { Name = "Second" }
                }
            };
        }

        var storage = CreateStorage();
        await SaveAsync(storage, new AgentRunDraftState
        {
            Import = AgentWorkbenchResult<AgentRunSpecDraft>.Succeeded(Guid.NewGuid(), new AgentRunSpecDraft
            {
                Spec = spec
            }, "Imported."),
            Mode = AgentMode.Analyze
        }, 1);

        var saved = Assert.Single((await storage.ListAsync(default)).Rows);
        var reloaded = Assert.Single((await CreateStorage().ListAsync(default)).Rows);
        Assert.Equal(_draftId, reloaded.Id);
        Assert.Equal(label, saved.DeckLabel);
        Assert.Equal(saved.DeckLabel, reloaded.DeckLabel);
    }

    [Fact]
    public async Task ListAsync_CalledFromDispatcher_ValidatesDraftOnWorker()
    {
        Directory.CreateDirectory(DraftFolder);
        await File.WriteAllTextAsync(DraftPath, "malformed");
        var logger = new RecordingLogger();
        var storage = CreateStorage(logger);
        var originalContext = SynchronizationContext.Current;
        var dispatcherContext = new SynchronizationContext();
        Task<(IReadOnlyList<AgentRunDraftSummary> Rows, int OlderCount, bool SkippedUnreadable)> read;
        try
        {
            SynchronizationContext.SetSynchronizationContext(dispatcherContext);
            read = storage.ListAsync(default);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(originalContext);
        }

        Assert.Empty((await read).Rows);
        Assert.Single(logger.Entries);
        Assert.NotSame(dispatcherContext, logger.LastContext);
    }

    [Fact]
    public void Snapshot_StringMembersWithPathLikeNames_MatchAllowlist()
    {
        const System.Reflection.BindingFlags members = System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        string[] pathMemberAllowlist = [];
        var snapshot = typeof(AgentRunDraftSnapshot);
        var stringMembers = snapshot.GetProperties(members).Where(property => property.PropertyType == typeof(string))
            .Select(property => property.Name)
            .Concat(snapshot.GetFields(members).Where(field => field.FieldType == typeof(string))
                .Select(field => field.Name));
        string[] pathTerms = ["Path", "File", "Dir"];

        Assert.Equal(pathMemberAllowlist, stringMembers.Where(name =>
            pathTerms.Any(term => name.Contains(term, StringComparison.OrdinalIgnoreCase))).Order().ToArray());
    }

    private AgentRunDraftStorage CreateStorage(ILogger<AgentRunDraftStorage>? logger = null) =>
        new(_folder.FullName, TimeProvider.System, logger ?? NullLogger<AgentRunDraftStorage>.Instance);

    private sealed class RecordingLogger : ILogger<AgentRunDraftStorage>
    {
        public List<string> Entries { get; } = [];
        public SynchronizationContext? LastContext { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Assert.Equal(LogLevel.Warning, logLevel);
            Assert.Null(exception);
            LastContext = SynchronizationContext.Current;
            Entries.Add(formatter(state, exception));
        }
    }

    private static AgentWorkbenchResult<AgentRunSpecDraft> Import(Guid card, string name) =>
        AgentWorkbenchResult<AgentRunSpecDraft>.Succeeded(Guid.NewGuid(), new AgentRunSpecDraft
        {
            LegalityWarnings = [new() { Code = "illegal-card", Cards = [name], Count = 1, Total = 99 }],
            Spec = new AgentWorkbenchRunSpec
            {
                SchemaVersion = 1,
                Mode = AgentMode.Analyze,
                Commanders = [new() { CardId = card, Slot = 1 }],
                InitialDeck = [new() { CardId = card, Zone = AgentZone.CommandZone, Quantity = 1 }],
                KnowledgeSource = AgentProvider.Local,
                CanonicalCards = new Dictionary<Guid, AgentWorkbenchCardIdentity>
                {
                    [card] = new() { Name = name }
                }
            }
        }, "Imported.");
}
