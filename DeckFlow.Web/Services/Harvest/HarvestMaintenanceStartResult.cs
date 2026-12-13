namespace DeckFlow.Web.Services.Harvest;

/// <summary>Outcome of reserving and recording a maintenance start.</summary>
public sealed class HarvestMaintenanceStartResult
{
    private readonly string _name;

    private HarvestMaintenanceStartResult(string name, string? refusalReason = null)
    {
        _name = name;
        RefusalReason = refusalReason;
    }

    /// <summary>Indicates that the runner recorded and queued the maintenance run.</summary>
    public static HarvestMaintenanceStartResult Started { get; } = new(nameof(Started));
    /// <summary>Indicates that another maintenance start or run is active.</summary>
    public static HarvestMaintenanceStartResult AlreadyActive { get; } = new(nameof(AlreadyActive));
    /// <summary>Indicates that the runner could not record and queue the requested start.</summary>
    public static HarvestMaintenanceStartResult NotRecorded { get; } = new(nameof(NotRecorded));
    internal static HarvestMaintenanceStartResult NotDue { get; } = new(nameof(NotDue));

    /// <summary>Gets the reason a refused start can display to the operator.</summary>
    public string? RefusalReason { get; }

    /// <summary>Creates a refused start result with a reason for the operator.</summary>
    public static HarvestMaintenanceStartResult Refused(string reason) => new(nameof(Refused), reason);

    /// <inheritdoc/>
    public override string ToString() => _name;
}
