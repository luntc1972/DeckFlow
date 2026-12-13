using DeckFlow.Core.OracleTags;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Provides fail-open oracle tag role lookups when the role index is unavailable.</summary>
public interface IOracleTagRoleIndexProvider
{
    /// <summary>Returns roles for the oracle ID, or an empty list if unknown or unavailable; never throws for index load failures.</summary>
    IReadOnlyList<string> GetRoles(Guid oracleId);

    /// <summary>Gets the index load status: Loaded, Missing, Corrupt, or IncompatibleVersion.</summary>
    OracleTagRoleIndexLoadStatus LoadStatus { get; }

    /// <summary>Gets the role index, or null unless the load status is Loaded.</summary>
    OracleTagRoleIndex? Index { get; }
}
