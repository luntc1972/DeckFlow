using System.Security;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Rulings;
using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

internal sealed class AgentRulingSession(
    AgentRunStore runStore,
    Func<string, string?> getEnvironment,
    IAgentRunRootProbe rootProbe,
    Func<string, RulingsStore> createRulingsStore,
    Action? afterStoreAnswer = null)
{
    private const string NoDeckName = "This run has no deck name, so it can only send every-deck suggestions (scope all).";
    private const string ReadFailure = "Card rulings are not available for this run: the rulings file could not be read.";
    private const string WriteFailure = "The ruling was not saved: the rulings file could not be written.";

    internal async Task<object> RunAsync(string runId, TextReader stdin, string? inputDirectory, string? inputName,
        CancellationToken cancellationToken = default)
    {
        const string inputDescription = "ruling input";
        var input = inputName is null
            ? await AgentCommandJson.ReadAsync<AgentRulingInput>(stdin, inputDescription, cancellationToken)
            : AgentCommandJson.Parse<AgentRulingInput>(
                AgentCommandJson.ReadPreviewFile(inputDirectory, inputName, inputDescription), inputDescription);

        return input.Action switch
        {
            "list" when !input.HasSaveFields => List(runId),
            "list" => throw new AgentCommandException("List does not accept save fields."),
            "save" => Save(runId, input, RequireSaveScope(input)),
            _ => throw new AgentCommandException("The action must be list or save.")
        };
    }

    private AgentRulingListReply List(string runId)
    {
        var state = AgentCommandException.Require(runStore.MarkRulingSaveLeftovers(runId));
        var folder = RequireFolder();
        RulingsSnapshot snapshot;
        try
        {
            snapshot = createRulingsStore(folder).Read();
        }
        catch (Exception exception) when (IsRulingsStoreFailure(exception))
        {
            throw Unavailable(ReadFailure);
        }

        var deckName = state.RunSpec.DeckName;
        // Why: The waiting list and other decks are shared with runs outside this session.
        IReadOnlyList<DeckRuling> rulings = deckName is null ? [] : snapshot.Decks.GetValueOrDefault(deckName) ?? [];
        return new AgentRulingListReply(deckName, rulings.Select(ruling => new AgentRulingListReply.Entry(
            ruling.Name, ruling.Add, ruling.Remove, ruling.SavedAtUtc, ruling.FromEveryDeckRuling,
            new AgentRulingUntrusted(ruling.Reason))).ToArray(), deckName is null ? NoDeckName : null);
    }

    private AgentRulingSaveReply Save(string runId, AgentRulingInput input, AgentRulingSaveScope scope)
    {
        try
        {
            RulingRules.RequireValidRolesAndReason(input.Add, input.Remove, input.Reason);
        }
        catch (AgentToolInputException exception)
        {
            throw new AgentCommandException(exception.Message);
        }

        string? folder = null;
        string? deckName = null;
        var result = runStore.SaveRuling<AgentRulingSaveReply?>(runId, state =>
        {
            folder = RequireFolder();
            var cardName = RequireCurrentCardName(runId, state, input.CardId);
            deckName = state.RunSpec.DeckName;
            if (scope == AgentRulingSaveScope.Deck && deckName is null)
            {
                throw Unavailable(NoDeckName);
            }

            var ruling = RulingRules.NormalizeRuling(new RulingException
            {
                Name = cardName,
                Add = input.Add,
                Remove = input.Remove,
                Reason = input.Reason
            });
            return new AgentRulingSaveRequest(input.CardId, ruling.Name, scope, ruling.Add, ruling.Remove, ruling.Reason);
        }, record =>
        {
            var saveToWaitingList = record.Scope == AgentRulingSaveScope.All;
            RulingSaveResult? saved;
            try
            {
                saved = createRulingsStore(folder!).Save(new RulingException
                {
                    Name = record.CardName,
                    Add = record.RolesAdded,
                    Remove = record.RolesRemoved,
                    Reason = record.Reason
                }, saveToWaitingList, deckName, nameChecked: true);
            }
            catch (Exception exception) when (IsRulingsStoreFailure(exception))
            {
                saved = null;
            }

            // Why: A test can simulate process loss before the run commits the store's answer.
            afterStoreAnswer?.Invoke();
            return saved is null
                ? (false, null)
                : (true, new AgentRulingSaveReply(record.SaveId, record.CardId, record.CardName,
                    record.RolesAdded, record.RolesRemoved, input.Scope, deckName, saveToWaitingList, deckName is not null,
                    saved.ReplacedDeckRuling is not null, saved.FirstRulingForDeck, new AgentRulingUntrusted(record.Reason)));
        });

        return AgentCommandException.Require(result) ?? throw Unavailable(WriteFailure);
    }

    private string RequireCurrentCardName(string runId, AgentRunState state, Guid cardId)
    {
        // Why: ReadRevision takes the run lock again. Read the verified immutable blob indexed by the locked state.
        if (state.RevisionHashes.TryGetValue(state.CurrentRevisionId, out var hash))
        {
            var revision = AgentCommandException.Require(runStore.ReadBlob(runId, hash))
                .Deserialize<AgentDeckRevision>(AgentCommandJson.Stored);
            if (revision is null || revision.RevisionId != state.CurrentRevisionId)
            {
                throw new AgentCommandException("The run's current revision is invalid.", AgentErrorCode.StateCorrupt);
            }

            if (revision.Entries.Any(entry => entry.CardId == cardId) &&
                AgentCommandSession.ReadCatalog(runStore, state).Names.GetValueOrDefault(cardId) is { } name &&
                !string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
        }

        throw new AgentCommandException("The card id is not in the run's current decklist.");
    }

    private string RequireFolder()
    {
        var path = getEnvironment(RulingsFolderResolver.EnvironmentVariableName);
        if (string.IsNullOrWhiteSpace(path))
        {
            throw Unavailable("Card rulings are not available for this run: no rulings folder is set.");
        }

        try
        {
            var folder = AgentRunRootRules.Normalize(path);
            // Why: Refuse unsafe volumes before probing any path component.
            if (folder is not null && AgentRunRootRules.IsAcceptedVolume(rootProbe.GetVolume(folder)) &&
                !AgentRunRootRules.HasReparsePointComponent(folder) && Directory.Exists(folder) &&
                !AgentRunRootRules.HasGitAncestor(folder))
            {
                return folder;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or SecurityException)
        {
            // The shared checks can throw when the path is inaccessible.
        }

        throw Unavailable("Card rulings are not available for this run: the rulings folder cannot be used.");
    }

    private static AgentRulingSaveScope RequireSaveScope(AgentRulingInput input)
    {
        if (!input.HasCardId || input.Scope is null || input.Add is null || input.Remove is null || input.Reason is null)
        {
            throw new AgentCommandException("Save requires cardId, scope, add, remove, and reason.");
        }

        return input.Scope switch
        {
            "deck" => AgentRulingSaveScope.Deck,
            "all" => AgentRulingSaveScope.All,
            _ => throw new AgentCommandException(RulingRules.InvalidScope)
        };
    }

    private static bool IsRulingsStoreFailure(Exception exception) =>
        exception is AgentToolInputException or IOException or UnauthorizedAccessException or SecurityException;

    private static AgentCommandException Unavailable(string message) => new(message, AgentErrorCode.RulingsUnavailable);
}
