namespace DeckFlow.Web.Services.Harvest;

/// <summary>The persisted nightly board-role summary schedule.</summary>
/// <param name="Enabled">Whether nightly rebuilds are enabled.</param>
/// <param name="UtcHour">The scheduled hour in UTC.</param>
/// <param name="EffectiveFromUtc">The time before or at which slots are ineligible.</param>
/// <param name="UpdatedUtc">The last time the settings were written.</param>
public sealed record BoardRoleSummaryScheduleSnapshot(
    bool Enabled,
    int UtcHour,
    DateTimeOffset? EffectiveFromUtc,
    DateTimeOffset UpdatedUtc)
{
    /// <summary>Returns the latest eligible elapsed UTC slot.</summary>
    public DateTime? GetDueSlotUtc(DateTime nowUtc)
    {
        if (!Enabled) return null;

        var effectiveUtc = EffectiveFromUtc?.UtcDateTime;
        var slot = nowUtc.Date.AddHours(UtcHour);
        if (slot > nowUtc) slot = slot.AddDays(-1);

        return slot <= effectiveUtc ? null : slot;
    }

    /// <summary>Returns the next scheduled UTC slot.</summary>
    public DateTime? GetNextSlotUtc(DateTime nowUtc)
    {
        if (!Enabled) return null;

        var effectiveUtc = EffectiveFromUtc?.UtcDateTime;
        var nextBoundary = effectiveUtc is { } effective && effective > nowUtc ? effective : nowUtc;
        var nextSlot = nextBoundary.Date.AddHours(UtcHour);
        if (nextSlot <= nextBoundary) nextSlot = nextSlot.AddDays(1);

        return nextSlot;
    }
}
