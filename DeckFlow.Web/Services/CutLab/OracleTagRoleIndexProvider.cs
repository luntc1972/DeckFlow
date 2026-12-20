using DeckFlow.Core.CutLab;
using DeckFlow.Core.OracleTags;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Lazily loads the oracle tag role index and fails open when loading fails.</summary>
public sealed class OracleTagRoleIndexProvider : IOracleTagRoleIndexProvider
{
    private readonly Lazy<(OracleTagRoleIndexLoadStatus Status, OracleTagRoleIndex? Index)> _load;

    /// <summary>Locates the shipped oracle-tag role index relative to the content root.</summary>
    public static string DataFilePathFor(string contentRootPath) =>
        Path.Combine(contentRootPath, "Data", "oracle-tag-role-index", "latest.json");

    /// <summary>Loads the oracle-tag role index from <paramref name="indexPath"/>.</summary>
    public OracleTagRoleIndexProvider(string indexPath, ILogger? logger = null)
        : this(File.ReadAllText, indexPath, logger)
    {
    }

    internal OracleTagRoleIndexProvider(Func<string, string> fileReader, string indexPath, ILogger? logger = null)
    {
        _load = new(() => Load(fileReader, indexPath, logger ?? NullLogger.Instance));
    }

    /// <inheritdoc />
    public OracleTagRoleIndexLoadStatus LoadStatus => _load.Value.Status;

    /// <inheritdoc />
    public OracleTagRoleIndex? Index => _load.Value.Index;

    /// <inheritdoc />
    public IReadOnlyList<string> GetRoles(Guid oracleId) =>
        Index is { } index && index.Roles.TryGetValue(oracleId, out var roles)
            ? roles
            : Array.Empty<string>();

    private static (OracleTagRoleIndexLoadStatus, OracleTagRoleIndex?) Load(
        Func<string, string> fileReader, string indexPath, ILogger logger)
    {
        OracleTagRoleIndexLoadStatus status;
        Exception? failure = null;

        try
        {
            status = OracleTagRoleIndexJson.TryDeserialize(fileReader(indexPath), out var index);
            if (status == OracleTagRoleIndexLoadStatus.Loaded)
                return (status, index);
        }
        catch (Exception exception)
        {
            // Lazy caches exceptions, so convert read failures into a fail-open result.
            failure = exception;
            status = exception is FileNotFoundException or DirectoryNotFoundException
                ? OracleTagRoleIndexLoadStatus.Missing
                : OracleTagRoleIndexLoadStatus.Corrupt;
        }

        logger.LogWarning(failure, "Oracle tag role index unavailable at {IndexPath}: {LoadStatus}; continuing without roles.",
            indexPath, status);
        return (status, null);
    }
}
