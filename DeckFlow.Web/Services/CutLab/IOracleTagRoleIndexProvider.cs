using DeckFlow.Core.OracleTags;

namespace DeckFlow.Web.Services.CutLab;

public interface IOracleTagRoleIndexProvider
{
    IReadOnlyList<string> GetRoles(Guid oracleId);

    OracleTagRoleIndexLoadStatus LoadStatus { get; }

    OracleTagRoleIndex? Index { get; }
}
