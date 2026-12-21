using DeckFlow.Core.OracleTags;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Web.Services.Scryfall;

/// <summary>Lazily loads the bundled Scryfall oracle-tag card index.</summary>
public sealed class OracleTagCardIndexProvider(string indexPath, ILogger? logger = null)
{
    private readonly Lazy<(OracleTagCardIndexLoadStatus Status, OracleTagCardIndex? Index)> _load =
        new(() => Load(indexPath, logger ?? NullLogger.Instance));

    /// <summary>Gets the bundled card index path under the given content root.</summary>
    public static string DataFilePathFor(string contentRootPath) =>
        Path.Combine(contentRootPath, "Data", "oracle-tags", "latest.json");

    /// <summary>Gets the result of loading the bundled card index.</summary>
    public OracleTagCardIndexLoadStatus LoadStatus => _load.Value.Status;

    /// <summary>Gets the bundled card index, or null if it could not be loaded.</summary>
    public OracleTagCardIndex? Index => _load.Value.Index;

    private static (OracleTagCardIndexLoadStatus, OracleTagCardIndex?) Load(string indexPath, ILogger logger)
    {
        var status = OracleTagCardIndexJson.Load(indexPath, out var index);
        if (status == OracleTagCardIndexLoadStatus.Ok)
            return (status, index);

        logger.LogWarning("Oracle tag card index unavailable at {IndexPath}: {LoadStatus}.", indexPath, status);
        return (status, null);
    }
}
