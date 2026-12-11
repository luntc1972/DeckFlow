using DeckFlow.Core.Agent;
using DeckFlow.Web.Services.Scryfall;
using RestSharp;

namespace DeckFlow.Web.Services.Modular;

/// <summary>Loads a run-local snapshot of commander rules facts through shared Scryfall collection lookup.</summary>
public sealed class AgentCommanderFactsResolver(IScryfallCardResolver scryfallCardResolver) : IAgentCommanderFacts
{
    private IReadOnlyDictionary<Guid, AgentCommanderFacts> _facts = new Dictionary<Guid, AgentCommanderFacts>();

    /// <summary>Replaces the loaded snapshot with facts for the requested canonical IDs.</summary>
    public async Task LoadAsync(IReadOnlyCollection<Guid> cardIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cardIds);
        _facts = new Dictionary<Guid, AgentCommanderFacts>();
        var facts = new Dictionary<Guid, AgentCommanderFacts>();
        var ids = cardIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        foreach (var batch in ScryfallBatching.Chunk(ids, ScryfallLimits.CollectionBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var request = new RestRequest("cards/collection", Method.Post);
            request.AddJsonBody(new { identifiers = batch.Select(id => new { id }).ToArray() });
            var response = await scryfallCardResolver.ExecuteCollectionAsync(request, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if ((int)response.StatusCode is < 200 or >= 300 || response.Data?.Data is null)
            {
                continue;
            }

            var requested = batch.ToHashSet();
            foreach (var card in response.Data.Data)
            {
                if (Guid.TryParse(card.Id, out var cardId) && requested.Contains(cardId))
                {
                    facts[cardId] = MapFacts(card);
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        _facts = facts;
    }

    /// <inheritdoc />
    public AgentCommanderFacts? GetFacts(Guid cardId) => _facts.GetValueOrDefault(cardId);

    private static AgentCommanderFacts MapFacts(ScryfallCard card)
    {
        string? typeLine = card.TypeLine;
        var oracleText = card.OracleText;
        IReadOnlyList<string?>? faceTexts;
        if (card.CardFaces is { Count: > 0 } faces)
        {
            // Preserve ordered face types in the existing combined type-line contract.
            typeLine = typeLine is not null && faces.All(face => !string.IsNullOrWhiteSpace(face.TypeLine))
                ? string.Join(" // ", faces.Select(face => face.TypeLine))
                : null;
            faceTexts = faces.Select(face => face.OracleText).ToArray();
            if (oracleText is null && faces.Count >= 2 && faceTexts.All(text => text is not null))
            {
                // Multi-faced cards may have all Oracle text on their faces, not the card object.
                oracleText = string.Empty;
            }

            if (faces.Count < 2)
            {
                faceTexts = null;
            }
        }
        else
        {
            // A missing face collection on a multi-faced card is not evidence of no faces.
            var expectsFaces = card.TypeLine?.Contains(" // ", StringComparison.Ordinal) == true
                || card.Name?.Contains(" // ", StringComparison.Ordinal) == true
                || card.Layout is "split" or "flip" or "transform" or "modal_dfc" or "adventure"
                    or "double_faced_token" or "reversible_card" or "art_series";
            faceTexts = expectsFaces ? null : [];
        }

        return new AgentCommanderFacts
        {
            TypeLine = typeLine,
            OracleText = oracleText,
            Keywords = card.Keywords?.ToArray(),
            FaceTexts = faceTexts
        };
    }
}
