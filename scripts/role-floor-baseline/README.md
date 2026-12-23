# Role-floor baseline drift thresholds

`drift-thresholds.json` sets the drift checks used when regenerating the commander role-floor baseline. `minPopulousN` is 95 because `HarvestRetention__PerCommanderCap` caps each commander at about 100 decks. See the [harvest retention rollout](../../docs/ops/harvest-retention-rollout.md).

The 2026-12-23 regeneration against the 2026-07-28 snapshot used `--thresholds scripts/role-floor-baseline/drift-thresholds.transition-2026-12.json` once. The transition file sets `minEstablishedN` and `minPopulousN` to 875, above the largest July sample of 874. This disabled the dropped-commander, dropped-role, and sample-collapse rules for that comparison. The adopted-pair and one-sided rules still ran.

Use `drift-thresholds.json` for later regenerations. The transition file must not be used again.
