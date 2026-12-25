using System.Text.Json;
using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentSpellbookProofTests
{
    private const string PackageId = "combo";
    private static readonly AgentCardQuantity Card = AgentRunReaderFixture.Card(AgentRunReaderFixture.First);
    private static readonly AgentDeckRevision Revision = new()
    {
        RevisionId = new Guid(1, 0, 0, new byte[8]),
        IntentRevisionId = new Guid(2, 0, 0, new byte[8]),
        DeckHash = "deck"
    };
    private static readonly DateTimeOffset ObservedAt = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Rejects unsupported quantities and conditions before considering matching rows.</summary>
    [Theory]
    [InlineData(true, AgentSpellbookPackageReason.QuantityAboveOne)]
    [InlineData(false, AgentSpellbookPackageReason.RequiredConditionsPresent)]
    public void Build_UnsupportedPackage_IsBlocked(bool quantity, AgentSpellbookPackageReason reason)
    {
        var package = Package() with
        {
            Cards = [Card with { Quantity = quantity ? 2 : 1 }],
            RequiredConditions = quantity ? [] : ["Have priority."]
        };
        var inventory = Build(included: [Path("match", package.Cards[0].Quantity)], packages: [package]);
        var result = Result(inventory);
        Assert.Equal(AgentSpellbookPackageStatus.Unsupported, result.Status);
        Assert.Equal(reason, result.Reason);
        Assert.Empty(result.Witnesses);
        Assert.Equal([PackageId], inventory.RequiredPackageBlockers);
    }

    /// <summary>Requires exact coverage even when an included row matches.</summary>
    [Fact]
    public void Build_InexactCoverageWithMatchingRow_IsUnknownAndBlocked()
    {
        var inventory = Build(included: [Path("match")], exact: false);
        Assert.Equal(AgentSpellbookPackageStatus.Unknown, Result(inventory).Status);
        Assert.Empty(Result(inventory).Witnesses);
        Assert.Equal([PackageId], inventory.RequiredPackageBlockers);
    }

    /// <summary>Uses candidate rows as proof without appending them to the display lists.</summary>
    [Fact]
    public void Build_CandidateOnlyWitness_UnblocksWithoutChangingDisplay()
    {
        var inventory = Build(candidates: [Candidate(Path("witness"))]);
        var witness = Assert.Single(Result(inventory).Witnesses);
        Assert.Equal("witness", witness.Id);
        Assert.Equal(AgentAuthority.Source, witness.Authority);
        Assert.True(witness.IsVerified);
        Assert.Equal(AgentSpellbookPackageStatus.Witnessed, Result(inventory).Status);
        Assert.Empty(inventory.RequiredPackageBlockers);
        Assert.Empty(inventory.Included);
        Assert.Empty(inventory.AlmostIncluded);
    }

    /// <summary>Filters wrong quantities, commander requirements and unverified rows before applying the cap.</summary>
    [Fact]
    public void Build_ThreeInvalidCandidatesBeforeWitness_RetainsOnlyWitness()
    {
        var piece = Path("piece").Pieces[0];
        var inventory = Build(candidates:
        [
            Candidate(Path("01", 2)),
            Candidate(Path("02") with { Pieces = [piece with { MustBeCommander = true }] }),
            Candidate(Path("03") with { Pieces = [piece with { IsMissing = true }] }),
            Candidate(Path("04"))
        ]);
        Assert.Equal(AgentSpellbookPackageStatus.Witnessed, Result(inventory).Status);
        Assert.Equal("04", Assert.Single(Result(inventory).Witnesses).Id);
    }

    /// <summary>Retains the three lowest variant IDs using ordinal order across included and candidate rows.</summary>
    [Fact]
    public void Build_MoreThanThreeWitnesses_RetainsLowestOrdinalIds()
    {
        var inventory = Build(included: [Path("Z")],
            candidates: new[] { "2", "10", "z", "A" }.Select(id => Candidate(Path(id))).ToArray());
        Assert.Equal(["10", "2", "A"], Result(inventory).Witnesses.Select(path => path.Id));
    }

    /// <summary>Excludes a matching variant with template dependencies.</summary>
    [Fact]
    public void Build_TemplateRequirement_RetainsOnlyPlainVariant()
    {
        var inventory = Build(candidates:
        [
            Candidate(Path("01") with { RequiredTemplates = ["A creature"], HasTemplateDependencies = true }),
            Candidate(Path("02"))
        ]);
        Assert.Equal("02", Assert.Single(Result(inventory).Witnesses).Id);
    }

    /// <summary>Separates positive witnesses and scan completeness from display absence.</summary>
    [Theory]
    [InlineData(AgentSpellbookScan.Incomplete, true, AgentSpellbookPackageStatus.Witnessed)]
    [InlineData(AgentSpellbookScan.Incomplete, false, AgentSpellbookPackageStatus.Unknown)]
    [InlineData(AgentSpellbookScan.Complete, false, AgentSpellbookPackageStatus.NotListed)]
    public void Build_ScanAndWitnessCombinations_ReportsPackageStatus(
        AgentSpellbookScan scan, bool witness, AgentSpellbookPackageStatus expected)
    {
        var inventory = Build(candidates: witness ? [Candidate(Path("match"))] : [], scan: scan);
        Assert.False(inventory.AbsenceKnown);
        Assert.Equal(expected, Result(inventory).Status);
    }

    /// <summary>Rejects a package with a missing card regardless of scan completeness.</summary>
    [Theory]
    [InlineData(AgentSpellbookScan.Complete)]
    [InlineData(AgentSpellbookScan.Incomplete)]
    public void Build_PackageCardMissing_IsUnsupported(AgentSpellbookScan scan)
    {
        var beta = AgentRunReaderFixture.Card(AgentRunReaderFixture.Second);
        var gamma = AgentRunReaderFixture.Card(AgentRunReaderFixture.Third);
        var package = Package() with { Cards = [Card, beta] };
        var result = Result(Build(packages: [package], scan: scan, deck: [Card, gamma]));

        Assert.Equal(AgentSpellbookPackageStatus.Unsupported, result.Status);
        Assert.Equal("CardsNotInDeck", result.Reason?.ToString());
        Assert.Empty(result.Witnesses);
    }

    /// <summary>Keeps a package with a missing card unknown when deck identity is ambiguous.</summary>
    [Fact]
    public void Build_PackageCardMissingWithAmbiguousIdentity_IsUnknown()
    {
        var beta = AgentRunReaderFixture.Card(AgentRunReaderFixture.Second);
        var package = Package() with { Cards = [Card, beta] };
        var result = Result(Build(packages: [package], scan: AgentSpellbookScan.Incomplete,
            reasons: [AgentSpellbookScanReason.AmbiguousIdentity], deck: [Card]));

        Assert.Equal(AgentSpellbookPackageStatus.Unknown, result.Status);
        Assert.Null(result.Reason);
    }

    /// <summary>Accepts a valid witness for an owned package despite ambiguous deck identity.</summary>
    [Fact]
    public void Build_OwnedPackageWithAmbiguousIdentityAndCandidate_IsWitnessed()
    {
        var beta = AgentRunReaderFixture.Card(AgentRunReaderFixture.Second);
        var package = Package() with { Cards = [Card, beta] };
        var path = Path("match");
        var candidate = Candidate(path with { Pieces = [path.Pieces[0], path.Pieces[0] with { CardId = beta.CardId }] });

        var result = Result(Build(packages: [package], candidates: [candidate], scan: AgentSpellbookScan.Incomplete,
            reasons: [AgentSpellbookScanReason.AmbiguousIdentity], deck: [Card, beta]));

        Assert.Equal(AgentSpellbookPackageStatus.Witnessed, result.Status);
        Assert.Single(result.Witnesses);
    }

    /// <summary>Keeps a package with unmet deck-card requirements unknown despite a matching candidate.</summary>
    [Theory]
    [InlineData(AgentSpellbookScan.Incomplete, 2, AgentZone.MainDeck)]
    [InlineData(AgentSpellbookScan.Incomplete, 1, null)]
    [InlineData(AgentSpellbookScan.Complete, 2, AgentZone.MainDeck)]
    [InlineData(AgentSpellbookScan.Complete, 1, null)]
    [InlineData(AgentSpellbookScan.Incomplete, 1, AgentZone.CommandZone)]
    public void Build_PackageCardsNotInDeckWithAmbiguousIdentityAndCandidate_IsUnknown(
        AgentSpellbookScan scan, int cardQuantity, AgentZone? betaZone)
    {
        var beta = AgentRunReaderFixture.Card(AgentRunReaderFixture.Second);
        var package = Package() with { Cards = [Card, beta] };
        var path = Path("match");
        var candidate = Candidate(path with { Pieces = [path.Pieces[0], path.Pieces[0] with { CardId = beta.CardId }] });
        AgentCardQuantity[] deck = betaZone is { } zone
            ? [Card with { Quantity = cardQuantity }, beta with { Zone = zone }]
            : [Card];
        var result = Result(Build(packages: [package], candidates: [candidate], scan: scan,
            reasons: [AgentSpellbookScanReason.AmbiguousIdentity], deck: deck));

        Assert.Equal(AgentSpellbookPackageStatus.Unknown, result.Status);
        Assert.Null(result.Reason);
        Assert.Empty(result.Witnesses);
    }

    /// <summary>Requires the package card at the specified zone and quantity.</summary>
    [Theory]
    [InlineData(AgentZone.CommandZone, 1)]
    [InlineData(AgentZone.MainDeck, 2)]
    public void Build_PackageCardAtWrongZoneOrQuantity_IsUnsupported(AgentZone zone, int quantity)
    {
        var beta = AgentRunReaderFixture.Card(AgentRunReaderFixture.Second);
        var package = Package() with { Cards = [Card, beta] };
        var result = Result(Build(packages: [package], deck: [Card, beta with { Zone = zone, Quantity = quantity }]));

        Assert.Equal(AgentSpellbookPackageStatus.Unsupported, result.Status);
        Assert.Equal("CardsNotInDeck", result.Reason?.ToString());
        Assert.Empty(result.Witnesses);
    }

    /// <summary>Preserves the unsupported shape reason when another package card is missing.</summary>
    [Theory]
    [InlineData(true, AgentSpellbookPackageReason.QuantityAboveOne)]
    [InlineData(false, AgentSpellbookPackageReason.RequiredConditionsPresent)]
    public void Build_UnsupportedPackageWithMissingCard_KeepsShapeReason(bool quantity, AgentSpellbookPackageReason reason)
    {
        var beta = AgentRunReaderFixture.Card(AgentRunReaderFixture.Second);
        var alpha = Card with { Quantity = quantity ? 2 : 1 };
        var package = Package() with { Cards = [alpha, beta], RequiredConditions = ["Have priority."] };
        var result = Result(Build(packages: [package], deck: [alpha]));

        Assert.Equal(AgentSpellbookPackageStatus.Unsupported, result.Status);
        Assert.Equal(reason, result.Reason);
        Assert.Empty(result.Witnesses);
    }

    /// <summary>Preserves the legacy serialized payload and package blocker rule when proof is omitted.</summary>
    [Fact]
    public void Build_NoProofArgument_PreservesLegacyJsonAndBlockers()
    {
        var spec = Spec([Package()]);
        var blocked = AgentComboInventory.Build(Envelope(Revision), spec, [Card], [], []);
        const string legacy = """
            {"included":[],"almostIncluded":[],"userConfirmed":[],"modelHypotheses":[],"sourceStatus":0,"truncation":null,"absenceKnown":false,"matchesDeckRevision":true,"requiredPackageBlockers":["combo"]}
            """;
        var legacyInventory = JsonSerializer.Deserialize<AgentComboInventory>(legacy, AgentRunStore.JsonOptions);
        Assert.NotNull(legacyInventory);
        Assert.Equal(legacy, Serialize(legacyInventory));
        Assert.Equal(legacy, Serialize(blocked));
        Assert.Equal([PackageId], blocked.RequiredPackageBlockers);
        Assert.Null(blocked.Proof);
        Assert.Empty(AgentComboInventory.Build(Envelope(Revision), spec, [Card], [Path("match")], [])
            .RequiredPackageBlockers);
    }

    /// <summary>Hashes all projected fields and detects edits to the projection version and retained rows.</summary>
    [Fact]
    public void Build_ProofFieldChanges_ChangesHashAndRejectsEditedProof()
    {
        var candidates = new[] { Candidate(Path("match")) };
        var inventory = Build(candidates: candidates);
        var proof = Assert.IsType<AgentSpellbookProof>(inventory.Proof);
        Assert.Equal(Build(candidates: candidates).Proof!.ProofHash, proof.ProofHash);
        Assert.Matches("^[0-9a-f]{64}$", proof.ProofHash);
        var result = Result(inventory);
        var changedVersion = proof with { ProjectionVersion = proof.ProjectionVersion + 1 };
        var changedWitness = proof with { PackageResults = [result with { Witnesses = [Path("edited")] }] };
        AgentSpellbookProof[] changes =
        [
            changedVersion,
            proof with { RequestHash = "changed" },
            proof with { Coverage = AgentSpellbookCoverage.Unsupported },
            proof with { CoverageReason = AgentSpellbookCoverageReason.EntryNotSent },
            proof with { Scan = AgentSpellbookScan.Incomplete },
            proof with { ScanReasons = [AgentSpellbookScanReason.MissingBucket] },
            proof with { PackageResults = [result with { PackageId = "other" }] },
            proof with { PackageResults = [result with { Status = AgentSpellbookPackageStatus.Unknown }] },
            proof with { PackageResults = [result with { Reason = AgentSpellbookPackageReason.QuantityAboveOne }] },
            changedWitness
        ];
        Assert.All(changes, changed => Assert.NotEqual(proof.ProofHash, changed.ComputeHash()));
        Assert.False(Eligible(inventory with { Proof = changedVersion }));
        Assert.False(Eligible(inventory with { Proof = changedVersion with { ProofHash = changedVersion.ComputeHash() } }));
        Assert.False(Eligible(inventory with { Proof = changedWitness }));
    }

    /// <summary>Deduplicates scan reasons and serializes the closed reason codes by name.</summary>
    [Fact]
    public void Build_RepeatedUnorderedScanReasons_StoresDistinctNamedReasonsInOrder()
    {
        var inventory = Build(scan: AgentSpellbookScan.Incomplete, reasons:
        [
            AgentSpellbookScanReason.ResolverFailure,
            AgentSpellbookScanReason.MalformedRow,
            AgentSpellbookScanReason.ResolverFailure
        ]);
        Assert.Equal([AgentSpellbookScanReason.MalformedRow, AgentSpellbookScanReason.ResolverFailure],
            inventory.Proof!.ScanReasons);
        Assert.Contains("""["MalformedRow","ResolverFailure"]""", Serialize(inventory), StringComparison.Ordinal);
    }

    /// <summary>Requires intact current proof, exact coverage and a deck hash for attach.</summary>
    [Fact]
    public void IsEligibleForAttach_ProofCoverageAndDeckHash_RequiresAllThree()
    {
        var inventory = Build();
        Assert.True(Eligible(inventory));
        Assert.False(Eligible(inventory with { Proof = null }));
        Assert.False(AgentSpellbookProof.IsEligibleForAttach(Envelope(Revision) with { Result = inventory, DeckHash = null }));
        Assert.False(Eligible(Build(exact: false)));
    }

    /// <summary>Checks all bound provenance fields and accepts legacy evidence without a deck hash.</summary>
    [Theory]
    [InlineData("deck")]
    [InlineData("revision")]
    [InlineData("intent")]
    [InlineData(null)]
    public void Check_EvidenceProvenance_RejectsMismatches(string? mismatch)
    {
        var evidence = WithMismatch(Envelope(Revision) with { Result = Build() }, mismatch);
        Assert.Equal(mismatch is null, AgentEvaluationEvidence.Check(Request(), Revision, evidence) is null);
    }

    /// <summary>Accepts the two stored evidence schema versions and rejects unknown versions.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Check_StoredSchemaVersion_AcceptsOnlySupportedVersions(int version, bool accepted)
    {
        var evidence = Envelope(Revision) with { SchemaVersion = version, Result = Build() };
        Assert.Equal(accepted, AgentEvaluationEvidence.Check(Request(), Revision, evidence) is null);
    }

    /// <summary>Checks stored observation provenance through the public outcome reader.</summary>
    [Theory]
    [InlineData("deck", false)]
    [InlineData("revision", false)]
    [InlineData("intent", false)]
    [InlineData(null, true)]
    [InlineData("missing-deck-hash", false)]
    [InlineData("matching", true)]
    public void BuildOutcome_StoredObservationProvenance_RejectsMismatches(string? mismatch, bool accepted)
    {
        using var run = new AgentRunReaderFixture(
            AgentRunReaderFixture.Deck(100, Card), constraints: Spec([Package()]).Constraints);
        var store = Store(run);
        var path = Path("match");
        var inventory = mismatch is null
            ? AgentComboInventory.Build(Envelope(Revision), Spec([Package()]), [Card], [path], [])
            : Build(candidates: [Candidate(path)]);
        StoreObservation(run, store, WithMismatch(Observation(run.Initial, inventory), mismatch));

        var outcome = Assert.IsType<AgentRunOutcome>(store.BuildOutcome(run.RunId).Value);
        Assert.Equal(!accepted, outcome.UnverifiedRequiredPackageIds.Contains(PackageId));
    }

    /// <summary>Checks the applied preview baseline against its parent and preserves the legacy fallback.</summary>
    [Theory]
    [InlineData("deck", false)]
    [InlineData("revision", false)]
    [InlineData("intent", false)]
    [InlineData("legacy", true)]
    [InlineData("matching", true)]
    public void BuildOutcome_AppliedPreviewBaselineProvenance_UsesParentRevision(string kind, bool usable)
    {
        using var run = new AgentRunReaderFixture(AgentRunReaderFixture.Deck(101, Card,
            AgentRunReaderFixture.Card(AgentRunReaderFixture.Second)));
        var store = Store(run);
        var preview = run.Preview(removes: [Card]);
        var evidence = Envelope(preview.Baseline.Revision) with
        {
            Result = new AgentComboInventory { MatchesDeckRevision = true, AbsenceKnown = true }
        };
        evidence = kind switch
        {
            "legacy" => evidence with { DeckHash = null, DeckRevisionId = Guid.Empty, IntentRevisionId = Guid.Empty },
            "matching" => evidence,
            _ => WithMismatch(evidence, kind)
        };
        preview = preview with { Baseline = preview.Baseline with { PackageEvidence = evidence } };
        Assert.Null(store.SaveRevisionPreview(run.RunId, preview, reservationId: null).Error);
        Assert.Equal(preview.Candidate.Revision.RevisionId, run.Apply(preview).CurrentRevisionId);

        var outcome = Assert.IsType<AgentRunOutcome>(store.BuildOutcome(run.RunId).Value);
        var removed = Assert.Single(Assert.Single(outcome.AppliedRevisions).Removes);
        Assert.Equal(usable, removed.ComboImpact.AbsenceKnown);
    }

    /// <summary>Preserves provider, freshness, deck hash and inventory in the shared observation conversion.</summary>
    [Fact]
    public void FromObservation_StoredEnvelope_CopiesProvenanceAndProof()
    {
        var inventory = Build();
        var observation = Observation(Revision, inventory) with { Freshness = AgentEvidenceFreshness.Stale };
        var packageEvidence = AgentPackageEvidence.FromObservation(observation, inventory);
        Assert.Equal(observation.Provider, packageEvidence.Provider);
        Assert.Equal(observation.Freshness, packageEvidence.Freshness);
        Assert.Equal(observation.DeckHash, packageEvidence.DeckHash);
        Assert.Same(inventory, packageEvidence.Result);
    }

    /// <summary>Carries the stored observation deck hash and proof into Analyze package evidence.</summary>
    [Fact]
    public void ReadAnalyzeEvidence_StoredSpellbookObservation_PreservesDeckHashAndProof()
    {
        using var run = new AgentRunReaderFixture(AgentRunReaderFixture.Deck(100, Card));
        var store = Store(run);
        var inventory = Build();
        var observation = Observation(run.Initial, inventory) with
        {
            Fingerprint = new AgentSourceFingerprint { Source = "local", LocalContentHash = "source" }
        };
        StoreObservation(run, store, observation);
        var stored = Assert.IsType<AgentAnalyzeStoredEvidence>(store.ReadAnalyzeEvidence(run.RunId, run.State,
            new Dictionary<Guid, AgentDeckRevision> { [run.Initial.RevisionId] = run.Initial }).Value);
        var packageEvidence = stored.Packages[run.Initial.RevisionId];
        Assert.Equal(run.Initial.DeckHash, packageEvidence.DeckHash);
        Assert.Equal(observation.Provider, packageEvidence.Provider);
        Assert.Equal(observation.Freshness, packageEvidence.Freshness);
        Assert.Equal(inventory.Proof!.ProofHash, packageEvidence.Result!.Proof!.ProofHash);
        Assert.True(AgentSpellbookProof.IsEligibleForAttach(packageEvidence));
    }

    /// <summary>Reports a proved absence as not listed and keeps unknown and legacy evidence uncertain.</summary>
    [Theory]
    [InlineData("not-listed", "Required package 'combo' was not listed by Spellbook.")]
    [InlineData("unknown", "Required package 'combo' could not be verified.")]
    [InlineData("legacy", "Required package 'combo' could not be verified.")]
    public void BuildOutcome_PackageProofStatus_ReportsExpectedSummary(string kind, string expected)
    {
        using var run = new AgentRunReaderFixture(
            AgentRunReaderFixture.Deck(100, Card), constraints: Spec([Package()]).Constraints);
        var store = Store(run);
        var inventory = kind switch
        {
            "not-listed" => Build(),
            "unknown" => Build(scan: AgentSpellbookScan.Incomplete),
            _ => AgentComboInventory.Build(Envelope(run.Initial), run.State.RunSpec, run.Initial.Entries, [], [])
        };
        StoreObservation(run, store, Observation(run.Initial, inventory));

        var outcome = Assert.IsType<AgentRunOutcome>(store.BuildOutcome(run.RunId).Value);
        Assert.Contains(expected, outcome.Uncertainties);
        Assert.Equal([PackageId], outcome.UnverifiedRequiredPackageIds);
    }

    /// <summary>Keeps the evidence payload well below the artifact limit with ten packages at witness capacity.</summary>
    [Fact]
    public void Build_TenPackagesAtWitnessCapacity_SerializesBelowOneMiB()
    {
        var packages = Enumerable.Range(0, 10).Select(index => Package() with { Id = $"package-{index}" }).ToArray();
        var candidates = packages.SelectMany(package => new[] { "1", "2", "3", "4" }
            .Select(id => Candidate(Path(id)) with { PackageId = package.Id })).ToArray();
        const string longCardName = "Our Market Research Shows That Players Like Really Long Card Names So We Made this Card to Have the Absolute Longest Card Name Ever Elemental";
        var description = AgentUntrustedText.FromProvider(new string('é', AgentUntrustedText.MaxLength));
        var included = Enumerable.Range(1, 20).Select(index => FullRow($"included-{index}")).ToArray();
        var almostIncluded = Enumerable.Range(1, 15).Select(index =>
        {
            var row = FullRow($"almost-{index}");
            return row with { Pieces = [.. row.Pieces, new AgentComboPiece { Name = longCardName, IsMissing = true }] };
        }).ToArray();
        var inventory = Build(included, candidates, packages, almostIncluded: almostIncluded);
        Assert.Equal(20, inventory.Included.Count);
        Assert.Equal(15, inventory.AlmostIncluded.Count);
        Assert.Equal(10, inventory.Proof!.PackageResults.Count);
        Assert.All(inventory.Proof.PackageResults, result => Assert.Equal(3, result.Witnesses.Count));
        Assert.InRange(JsonSerializer.SerializeToUtf8Bytes(inventory, AgentRunStore.JsonOptions).Length, 1, 1024 * 1024);

        AgentComboPath FullRow(string id)
        {
            var row = Path(id);
            return row with
            {
                Pieces = [Assert.Single(row.Pieces) with { Name = longCardName }],
                UntrustedPrerequisites = [description, description],
            };
        }
    }

    [Fact]
    public void ReadBlob_ProofEditedInStoredBlob_RejectsEvidence()
    {
        using var run = new AgentRunReaderFixture(
            AgentRunReaderFixture.Deck(100, Card), constraints: Spec([Package()]).Constraints);
        var store = Store(run);
        var inventory = Build(candidates: [Candidate(Path("match"))]);
        StoreObservation(run, store, Observation(run.Initial, inventory));
        var before = Assert.IsType<AgentRunOutcome>(store.BuildOutcome(run.RunId).Value);
        Assert.DoesNotContain(PackageId, before.UnverifiedRequiredPackageIds);

        var state = store.Open(run.RunId).Value!;
        var hash = Assert.Single(state.BlobHashes, hash =>
            store.ReadBlob(run.RunId, hash).Value.TryGetProperty("comboInventory", out _));
        var path = AgentRunStore.BlobPath(run.RunDirectory, hash);
        var blob = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        blob["comboInventory"]!["proof"]!["requestHash"] = "edited";
        File.WriteAllText(path, blob.ToJsonString());

        Assert.Equal(AgentErrorCode.StateCorrupt, store.ReadBlob(run.RunId, hash).Error);
        Assert.Equal(AgentErrorCode.StateCorrupt, store.BuildOutcome(run.RunId).Error);
    }

    private static AgentComboInventory Build(
        AgentComboPath[]? included = null, AgentSpellbookCandidate[]? candidates = null,
        AgentRequiredPackage[]? packages = null, bool exact = true, AgentSpellbookScan scan = AgentSpellbookScan.Complete,
        AgentSpellbookScanReason[]? reasons = null, AgentComboPath[]? almostIncluded = null,
        AgentCardQuantity[]? deck = null)
    {
        packages ??= [Package()];
        return AgentComboInventory.Build(Envelope(Revision), Spec(packages), deck ?? packages[0].Cards, included ?? [], almostIncluded ?? [],
            matchesDeckRevision: exact, proof: new AgentSpellbookProofInput
            {
                RequestHash = "request",
                CoverageReason = exact ? null : AgentSpellbookCoverageReason.EntryNotSent,
                Scan = scan,
                ScanReasons = reasons ?? [],
                Candidates = candidates ?? []
            });
    }

    private static AgentRunSpec Spec(AgentRequiredPackage[] packages) =>
        new() { Constraints = new AgentConstraints { RequiredPackages = packages } };

    private static AgentRequiredPackage Package() =>
        new() { Id = PackageId, Cards = [Card], RequiresSpellbookEvidence = true };

    private static AgentComboPath Path(string id, int quantity = 1) =>
        new() { Id = id, Pieces = [new AgentComboPiece { CardId = Card.CardId, DeckZone = Card.Zone, Quantity = quantity }] };

    private static AgentSpellbookCandidate Candidate(AgentComboPath path) => new() { PackageId = PackageId, Path = path };

    private static AgentSpellbookPackageResult Result(AgentComboInventory inventory) =>
        Assert.Single(Assert.IsType<AgentSpellbookProof>(inventory.Proof).PackageResults);

    private static string Serialize(AgentComboInventory inventory) =>
        JsonSerializer.Serialize(inventory, AgentRunStore.JsonOptions);

    private static bool Eligible(AgentComboInventory inventory) =>
        AgentSpellbookProof.IsEligibleForAttach(Envelope(Revision) with { Result = inventory });

    private static AgentEvaluationRequest Request() => new()
    {
        Spec = Spec([Package()]),
        Baseline = new AgentEvaluationRevision
        {
            Revision = Revision,
            Validation = new AgentDeckValidationResult
            {
                Status = default,
                TotalCardCount = 0,
                Failures = [],
                Unknowns = []
            }
        },
        EvidenceWindowStart = ObservedAt,
        EvidenceWindowEnd = ObservedAt
    };

    private static AgentEvidence<AgentComboInventory> Envelope(AgentDeckRevision revision) => new()
    {
        EvidenceId = Revision.RevisionId,
        Tool = "spellbook",
        Provider = AgentProvider.Spellbook,
        DeckRevisionId = revision.RevisionId,
        IntentRevisionId = revision.IntentRevisionId,
        DeckHash = revision.DeckHash,
        ParameterHash = "request",
        ObservedAt = ObservedAt,
        Fingerprint = new AgentSourceFingerprint { Source = "prod", LocalContentHash = "source" },
        Status = AgentEvidenceStatus.Available,
        Freshness = AgentEvidenceFreshness.Fresh,
        Completeness = AgentEvidenceCompleteness.Complete
    };

    private static AgentRunStore Store(AgentRunReaderFixture run) =>
        new(run.Root, new FixedProbe(), new FixedClock(run.Initial.CreatedAt));

    private static AgentEvidence<JsonElement> Observation(AgentDeckRevision revision, AgentComboInventory inventory) =>
        new()
        {
            SchemaVersion = 2,
            Tool = "spellbook",
            Provider = AgentProvider.Spellbook,
            DeckRevisionId = revision.RevisionId,
            IntentRevisionId = revision.IntentRevisionId,
            DeckHash = revision.DeckHash,
            ParameterHash = "request",
            Fingerprint = new AgentSourceFingerprint { Source = "prod", LocalContentHash = "source" },
            ObservedAt = revision.CreatedAt,
            Status = AgentEvidenceStatus.Available,
            Freshness = AgentEvidenceFreshness.Fresh,
            Completeness = AgentEvidenceCompleteness.Complete,
            ComboInventory = inventory
        };

    private static void StoreObservation(
        AgentRunReaderFixture run, AgentRunStore store, AgentEvidence<JsonElement> observation)
    {
        var reservation = Assert.IsType<AgentReservation>(store.Reserve(run.RunId, AgentOperation.Observe).Value);
        Assert.Null(store.CompleteObservation(run.RunId, reservation.ReservationId, AgentReservationStatus.Succeeded,
            observation with { EvidenceId = reservation.ReservationId, Result = JsonSerializer.SerializeToElement("fixture") },
            health: null, cacheKeys: []).Error);
    }

    private sealed class FixedProbe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static AgentEvidence<T> WithMismatch<T>(AgentEvidence<T> evidence, string? mismatch) =>
        mismatch switch
        {
            "deck" => evidence with { DeckHash = "different" },
            "revision" => evidence with { DeckRevisionId = Guid.Empty },
            "intent" => evidence with { IntentRevisionId = Guid.Empty },
            "matching" => evidence,
            _ => evidence with { DeckHash = null }
        };
}
