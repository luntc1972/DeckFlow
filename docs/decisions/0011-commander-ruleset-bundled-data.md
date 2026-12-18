# 0011 — Commander ruleset is bundled data in Core

**Date:** 2026-12-18

## Context

Bracket Check, the analysis and prompt tools, and the CLI need to apply the same Commander tiers, Game Changer limits, and ban rules. The December 2026 release changes tier names and limits while existing packets and community data still carry older bracket references. A live banned-list scrape can also fail or disagree with the ruleset being applied.

## Decision

Embed [commander-ruleset.json](../../DeckFlow.Core/Commander/commander-ruleset.json) in DeckFlow.Core and load it through `ICommanderRulesetProvider`. The snapshot includes the ruleset ID and effective date, tier definitions, Game Changer categories, detection lists, named bans, companion-only bans, and dated unban overrides. Web and CLI assessments use the shared evaluator. Legality lookups apply the bundled ban rules before deferring to upstream status, as described in [ADR 0009](0009-deck-modules-legality-resolution.md).

Use tier numbers as stable identifiers and read display names from the ruleset. Analysis, Comparison, and Primer packets carry the ruleset ID as their version marker. The current ID is `commander-2026-12-14`. Carry competitive intent separately where the tool supports it. Keep the scale of older community baselines explicit so consumers can map rows and identify approximations.

## Consequences

A ruleset update requires a data change and a release. Bracket and legality checks can use the bundled snapshot without fetching a live ruleset. Changing the ruleset ID lets tools detect older saved prompts and ask users to regenerate them. Stored Content KB tags require a separate [preview and retag operation](../ops/legacy-bracket-retag.md).
