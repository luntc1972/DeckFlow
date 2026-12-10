# 0010 — Count qualifying Cut Lab combo pieces as Win conditions

**Date:** 2026-12-09

## Context

Commit `33157132` removed combo-piece Win conditions because incidental combo pieces such as Sol Ring received that role even when the combo did not close the game.

## Decision

Apply a result-filtered Commander Spellbook pass to complete combos. Count each participating card as a Win condition when the combo wins the game or has a qualifying infinite result. Exclude infinite mana, Treasure and Powerstone production, opponent-benefiting infinite results, game draws and game losses. Preserve independently inferred roles.

## Consequences

A two-card qualifying combo contributes two Win conditions, so RedundantFinishers can appear sooner. The pass adds the displayed role, but does not automatically add the associated plan-affinity flag; role overrides and plan flags remain distinct.
