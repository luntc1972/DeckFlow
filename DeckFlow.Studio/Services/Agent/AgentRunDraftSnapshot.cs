using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.ViewModels.Agent;

namespace DeckFlow.Studio.Services.Agent;

// Allowlist of owner inputs. Server options, operation results and diagnostics stay in the circuit.
internal sealed record AgentRunDraftSnapshot
{
    public required int Version { get; init; }
    public int Step { get; init; }
    public DateTimeOffset SavedAtUtc { get; init; }
    public long SaveCounter { get; init; }
    public Guid SavingSessionId { get; init; }
    public JsonElement? ImportedSpec { get; init; }
    /// <summary>Gets the warnings returned by the deck import.</summary>
    public string[] ImportWarnings { get; init; } = [];

    public AgentDraftLegalityNotice[] LegalityWarnings { get; init; } = [];
    public AgentDraftDeckSourceKind SourceKind { get; init; }
    public string Source { get; init; } = "";
    public AgentMode Mode { get; init; } = AgentMode.Tune;
    public AgentPoolMode? Pool { get; init; }
    public bool ApproveAllLegal { get; init; }
    public int? GameChangerCap { get; init; }
    public string PackageName { get; init; } = "";
    public Guid[] PackageCards { get; init; } = [];
    public int? BracketFloor { get; init; }
    public bool ImproveCastability { get; init; }
    public string Strategy { get; init; } = "";
    public Guid[] ProtectedCards { get; init; } = [];
    public Guid[] ApprovedCards { get; init; } = [];

    /// <summary>Gets the owner-added cards in the order they were added.</summary>
    public AgentAddedCard[] AddedCards { get; init; } = [];
    public AgentProvider Knowledge { get; init; } = AgentProvider.Local;
    public AgentProviderPermission[] Permissions { get; init; } = [];
    public string ObservationsText { get; init; } = "30";
    public string ProposalsText { get; init; } = "10";
    public string RevisionsText { get; init; } = "5";
    public string DurationMinutesText { get; init; } = "240";

    internal static AgentRunDraftSnapshot Capture(AgentRunDraftState draft, int step) => new()
    {
        Version = 2,
        Step = step,
        SourceKind = draft.SourceKind,
        Source = draft.Source,
        Mode = draft.Mode,
        Pool = draft.Pool,
        ApproveAllLegal = draft.ApproveAllLegal,
        GameChangerCap = draft.GameChangerCap,
        PackageName = draft.PackageName,
        PackageCards = draft.PackageCards.ToArray(),
        BracketFloor = draft.BracketFloor,
        ImproveCastability = draft.ImproveCastability,
        Strategy = draft.Strategy,
        ProtectedCards = draft.ProtectedCards.ToArray(),
        ApprovedCards = draft.ApprovedCards.ToArray(),
        AddedCards = draft.AddedCards.ToArray(),
        Knowledge = draft.Knowledge,
        Permissions = draft.Permissions.GroupBy(item => item.Provider).Select(group => new AgentProviderPermission
        {
            Provider = group.Key,
            AllowedData = group.Select(item => item.Data).ToArray()
        }).ToArray(),
        ObservationsText = draft.ObservationsText,
        ProposalsText = draft.ProposalsText,
        RevisionsText = draft.RevisionsText,
        DurationMinutesText = draft.DurationMinutesText,
    };

    internal AgentRunDraftState Restore()
    {
        if (Source is null || PackageName is null || Strategy is null || ObservationsText is null
            || ProposalsText is null || RevisionsText is null || DurationMinutesText is null
            || PackageCards is null || ProtectedCards is null || ApprovedCards is null || Permissions is null
            || AddedCards is null || AddedCards.Any(card => card is null || card.CardId == Guid.Empty
                || string.IsNullOrWhiteSpace(card.Name))
            || AddedCards.Select(card => card.CardId).Distinct().Count() != AddedCards.Length
            || !Enum.IsDefined(SourceKind) || !Enum.IsDefined(Mode) || !Enum.IsDefined(Knowledge)
            || (Pool is { } pool && !Enum.IsDefined(pool))
            || Permissions.Any(item => item is null || !Enum.IsDefined(item.Provider)
                || item.AllowedData is null || item.AllowedData.Any(data => !Enum.IsDefined(data)))
            || ImportWarnings is null || ImportWarnings.Any(warning => warning is null)
            || LegalityWarnings is null || LegalityWarnings.Any(item => item is null || item.Code is null
                || item.Cards is null || item.Cards.Any(card => card is null)))
        {
            throw new JsonException("Invalid wizard inputs.");
        }

        var draft = new AgentRunDraftState
        {
            SourceKind = SourceKind,
            Source = Source,
            Mode = Mode,
            Pool = Pool,
            ApproveAllLegal = ApproveAllLegal,
            GameChangerCap = GameChangerCap,
            PackageName = PackageName,
            BracketFloor = BracketFloor,
            ImproveCastability = ImproveCastability,
            Strategy = Strategy,
            Knowledge = Knowledge,
            ObservationsText = ObservationsText,
            ProposalsText = ProposalsText,
            RevisionsText = RevisionsText,
            DurationMinutesText = DurationMinutesText,
        };
        draft.PackageCards.UnionWith(PackageCards);
        draft.ProtectedCards.UnionWith(ProtectedCards);
        draft.ApprovedCards.UnionWith(ApprovedCards);
        draft.AddedCards.AddRange(AddedCards);
        draft.Permissions.UnionWith(Permissions.SelectMany(item => item.AllowedData.Select(data => (item.Provider, data))));
        if (ImportedSpec is { } imported)
        {
            var spec = AgentWorkbenchSpecJson.ReadSpec(imported) ?? throw new JsonException("Missing imported deck.");
            if (!AgentRunDraftStorage.CanStoreImport(spec))
            {
                throw new JsonException("Unsupported imported deck settings.");
            }

            draft.Import = AgentWorkbenchResult<AgentRunSpecDraft>.Succeeded(Guid.Empty,
                new AgentRunSpecDraft
                {
                    Spec = spec,
                    LegalityWarnings = LegalityWarnings,
                    Warnings = ImportWarnings
                }, "Deck imported.");
        }

        return draft;
    }
}
