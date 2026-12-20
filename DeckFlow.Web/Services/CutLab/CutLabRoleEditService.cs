using System.Diagnostics;
using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Applies role edits and rebuilds their original-pool baseline.</summary>
public interface ICutLabRoleEditService
{
    /// <summary>Applies an edit and rebuilds the baseline only when roles change.</summary>
    Task<CutLabRoleEditResult> ApplyAsync(CutLabState state, string cardName, string? role, CutLabRoleOverrideOperation operation, CancellationToken cancellationToken = default);
}

/// <summary>Rebuilds changed role-edit baselines at in-loop simulation fidelity.</summary>
public sealed class CutLabRoleEditService : ICutLabRoleEditService
{
    private readonly ICutLabSimulationService _simulationService;
    private readonly ILogger<CutLabRoleEditService> _logger;
    private readonly ICutLabSimRolesProvider? _simRolesProvider;
    private readonly ICutLabSimMode? _simMode;

    /// <summary>Creates a role editor with its simulation service and logger.</summary>
    public CutLabRoleEditService(
        ICutLabSimulationService simulationService,
        ILogger<CutLabRoleEditService> logger,
        ICutLabSimRolesProvider? simRolesProvider = null,
        ICutLabSimMode? simMode = null)
    {
        ArgumentNullException.ThrowIfNull(simulationService);
        ArgumentNullException.ThrowIfNull(logger);
        _simulationService = simulationService;
        _logger = logger;
        _simRolesProvider = simRolesProvider;
        _simMode = simMode;
    }

    /// <inheritdoc />
    public async Task<CutLabRoleEditResult> ApplyAsync(CutLabState state, string cardName, string? role, CutLabRoleOverrideOperation operation, CancellationToken cancellationToken = default)
    {
        if (!CutLabRoleOverrideEditor.TryApplyEdit(state, cardName, role, operation, out CutLabState updated, out string? error))
        {
            return new() { State = state, Error = error, Changed = false };
        }
        if (CutLabRoleOverrideRules.Fingerprint(updated.RoleOverrides) == CutLabRoleOverrideRules.Fingerprint(state.RoleOverrides))
        {
            return new() { State = state, Changed = false };
        }

        var watch = Stopwatch.StartNew();
        try
        {
            CutLabSimRoles? simRoles = null;
            string? baselineRoleSource = null;
            if (_simMode?.FinalRolesOn == true)
            {
                var provider = _simRolesProvider ?? throw new InvalidOperationException("Displayed-role simulation requires a roles provider.");
                IReadOnlyList<string> commanderNames = CutLabCommanderNames.Resolve(updated);
                simRoles = await provider.BuildAsync(updated.Pool, updated.Intent.PlayExperience, commanderNames,
                    updated.RoleOverrides, cancellationToken: cancellationToken);
                if (!simRoles.Degraded)
                {
                    baselineRoleSource = simRoles.BaselineStampFor(updated.Pool, commanderNames,
                        CutLabRoleAssigner.ResolveMode(updated.Intent.PlayExperience), updated.Goals);
                }
            }

            CutLabSimulationResult result = await _simulationService.BuildSnapshotResult(
                updated.Pool,
                updated.Intent.PlayExperience,
                // Why: the role-edit baseline trades fidelity for latency; a fresh import keeps DefaultTrials.
                trialsOverride: ICutLabSimulationService.InLoopTrials,
                poolKey: null,
                goals: updated.Goals,
                roleOverrides: updated.RoleOverrides,
                simRoles: simRoles,
                cancellationToken: cancellationToken);
            bool keepBaseline = simRoles?.Degraded != true;
            updated = updated with
            {
                BaselineSnapshot = keepBaseline ? result.Snapshot : null,
                BaselineActualLands = keepBaseline ? result.ActualLands : null,
                BaselineTargetLands = keepBaseline ? result.TargetLands : null,
                BaselineRoleSource = baselineRoleSource,
                Pool = CutLabSimulationResult.ApplySimulationCardData(updated.Pool, result.CastabilityByCardName),
            };
            _logger.LogInformation("Cut Lab role edit rebuilt baseline at {Trials} trials in {ElapsedMs} ms", ICutLabSimulationService.InLoopTrials, watch.ElapsedMilliseconds);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Cut Lab role edit baseline rebuild failed after {ElapsedMs} ms; saving the edit without a baseline", watch.ElapsedMilliseconds);
        }
        return new() { State = updated, Changed = true };
    }
}
