using DeckFlow.Core.OracleTags;

namespace DeckFlow.Web.Services.CutLab;

internal sealed class NullOracleTagRoleIndexProvider : IOracleTagRoleIndexProvider
{
    internal static readonly NullOracleTagRoleIndexProvider Instance = new();

    private NullOracleTagRoleIndexProvider() { }

    public IReadOnlyList<string> GetRoles(Guid oracleId) => Array.Empty<string>();

    public OracleTagRoleIndexLoadStatus LoadStatus => OracleTagRoleIndexLoadStatus.Missing;

    public OracleTagRoleIndex? Index => null;
}
