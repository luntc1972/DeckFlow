using DeckFlow.Core.CutLab;
using DeckFlow.Core.OracleTags;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Provides empty oracle tag role lookups when no index is available.</summary>
internal sealed class NullOracleTagRoleIndexProvider : IOracleTagRoleIndexProvider
{
    internal static readonly NullOracleTagRoleIndexProvider Instance = new();

    private NullOracleTagRoleIndexProvider() { }

    /// <inheritdoc />
    public IReadOnlyList<string> GetRoles(Guid oracleId) => Array.Empty<string>();

    /// <inheritdoc />
    public OracleTagRoleIndexLoadStatus LoadStatus => OracleTagRoleIndexLoadStatus.Missing;

    /// <inheritdoc />
    public OracleTagRoleIndex? Index => null;
}
