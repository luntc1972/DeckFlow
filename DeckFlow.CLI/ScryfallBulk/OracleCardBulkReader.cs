using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.OracleTags;

namespace DeckFlow.CLI.ScryfallBulk;

internal static class OracleCardBulkReader
{
    internal sealed record Card(Guid OracleId, ScryfallCardData Data, string Name, int? EdhrecRank, bool CommanderLegal)
    {
        internal OracleTagCardFacts ToFacts() => new(OracleId, Data.Keywords ?? [],
            Data.OracleText ?? string.Join('\n', Data.CardFaces?.Select(face => face.OracleText) ?? []));
    }

    private sealed record CardProjection(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("edhrec_rank")] int? EdhrecRank,
        [property: JsonPropertyName("legalities")] Dictionary<string, string>? Legalities);

    internal static async IAsyncEnumerable<Card> ReadAsync(string path,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(path);
        await using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        var lineNumber = 0;
        while (true)
        {
            string? line;
            try
            {
                line = await reader.ReadLineAsync(cancellationToken);
            }
            catch (InvalidDataException exception)
            {
                throw new FormatException($"Invalid gzip payload in {path}. Refresh the cache and retry.", exception);
            }
            catch (IOException exception)
            {
                throw new IOException($"Could not read oracle_cards cache {path}: {exception.Message}", exception);
            }

            if (line is null) yield break;
            cancellationToken.ThrowIfCancellationRequested();
            lineNumber++;
            if (!string.IsNullOrWhiteSpace(line)) yield return ParseCardLine(line, path, lineNumber);
        }
    }

    private static Card ParseCardLine(string line, string path, int lineNumber)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var data = document.RootElement.Deserialize<ScryfallCardData>()
                ?? throw new FormatException("Bulk line must contain a card.");
            var projection = document.RootElement.Deserialize<CardProjection>()
                ?? throw new FormatException("Bulk line must contain card report fields.");
            if (string.IsNullOrWhiteSpace(projection.Name))
                throw new FormatException("Bulk card must have a name.");
            if (!Guid.TryParse(data.OracleId, out var oracleId))
                throw new FormatException($"Invalid oracle_id for {projection.Name}.");
            var status = projection.Legalities?.GetValueOrDefault("commander");
            // Why: the named-ban snapshot and unban overrides outrank Scryfall's status (PLAN 4.4).
            var commanderLegal = CommanderBanResolver.Default.Resolve(projection.Name, upstreamCommanderStatus: status).Status switch
            {
                CommanderBanStatus.Banned => false,
                CommanderBanStatus.Legal => true,
                _ => status == CommanderLegalityStatus.Legal,
            };
            return new Card(oracleId, data, projection.Name, projection.EdhrecRank, commanderLegal);
        }
        catch (Exception exception) when (OracleTagCommandFailures.IsInvalidJson(exception))
        {
            throw new FormatException($"Malformed oracle_cards JSONL in {path}, line {lineNumber}: {exception.Message}", exception);
        }
    }
}
