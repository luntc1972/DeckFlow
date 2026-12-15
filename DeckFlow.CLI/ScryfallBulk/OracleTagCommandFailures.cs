using System.Text.Json;
using DeckFlow.Core.OracleTags;

namespace DeckFlow.CLI.ScryfallBulk;

internal static class OracleTagCommandFailures
{
    public static bool IsExpected(Exception exception) =>
        exception is OracleTagMapException or FormatException or ScryfallBulkTypeNotFoundException
            or IOException or UnauthorizedAccessException or HttpRequestException;

    public static bool IsInvalidJson(Exception exception) =>
        exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException;
}
