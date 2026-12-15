# 0009 — Resolve Deck Modules legality facts during compile

**Date:** 2026-12-06

## Context

LEG-01 through LEG-04 introduce compile-time legality facts, diagnostics, bounded lookup behavior and transparent wording. The synchronous `Compile` method previously served three call paths: the Compile endpoint, Export and Analyze. The shared collection cache flag `service.scryfall-collection-cache.enabled` is off by default. [ADR 0006](0006-scryfall-collection-resolution-divergence.md) keeps cache mechanisms separate, so legality resolution must not depend on the shared collection cache.

## Decision

The Compile and Export endpoints both resolve card facts asynchronously through `CompileAsync` on `IDeckModulesPageService`, subject to a shared per-client rate limit. The resolver uses only `IScryfallCardResolver.ExecuteCollectionAsync` to look up names via Scryfall's `POST cards/collection` endpoint, subject to DeckFlow's shared `ScryfallThrottle` rate limit. There is no search or fuzzy fallback.

The resolver owns a private, bounded `ModularLegalityFactsCache`. Its cache and outage marker are per resolver instance, registered as a DI singleton.

- `ModularLegalityFactsCache.MaxEntries` limits the cache to 20,000 entries.
- `CachedNameResolution.PositiveCacheTtl` retains found cards for 24 h; `CachedNameResolution.NegativeCacheTtl` retains names returned in `not_found` for 1 h. Names unresolved for other reasons, including timeout, outage or cap, are not cached.
- `ModularCardLegalityResolver.DefaultLookupBudget` is 15 s per compile.
- `ModularCardLegalityResolver.DefaultMaxUpstreamNames` limits each resolve to 150 uncached names.
- `ModularCardLegalityResolver.OutageBackoff` skips further uncached lookups for 2 min after a genuine upstream failure or budget expiry after throttle admission. Budget expiry while queued at the shared throttle does not start backoff.

The rules treat Scryfall Commander status `not_legal` the same as `banned`, reporting cards as banned or not legal. The default copy limit is one, except for basic lands and cards whose oracle text permits any number of copies. For cards whose oracle text permits up to N copies, `MaxCopies` sets the limit to N. Color identity is compared with the command zone's combined identity; when commander facts are unverifiable, `ColorIdentityUnchecked` replaces the color identity check.

`DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP` enables lookup by default; `false`, `0`, `off`, `no` or `disabled` (any case) turn it off; any unrecognized non-blank value keeps lookup on and is logged once at startup. `DeckModulesLegalityServiceCollectionExtensions.ParseLookupSwitch` is the canonical list. Every test server sets it to `false`.

## Consequences

Compile and Export depend on Scryfall but fail soft: they return even if facts cannot be resolved, and report unverified cards separately rather than treating them as legality findings. Download and Copy remain available. Export text includes a "== Legality ==" section. Analyze continues to use synchronous `Compile` without lookup. At most 150 uncached names go upstream per resolve. Verified status means only that the three checks passed for every card.

Commander eligibility is not checked. Partner or Background pairing is not checked. Companion is not checked. Deck size beyond the existing 100-card count and printing or set legality are not checked.

Cut Lab's static any-number card list remains a follow-up (research O11).

## Amendment — 2026-12-14

The embedded Core Commander ruleset is the source for official named bans, companion-only bans, and dated unban overrides. The resolver checks rules in this order.

1. A companion-only card resolves as officially banned in the companion slot. In any other slot or when placement is unknown, it resolves legal if the upstream status is `banned` and defers otherwise.
2. A named ban resolves as officially banned regardless of the upstream status, including when that status is missing.
3. An unban override resolves legal if the upstream status is `banned` and defers otherwise.
4. A remaining upstream `banned` status resolves as banned with upstream as its source. This preserves category bans and newly announced bans.
5. The resolver defers every other case to the caller's existing status mapping.

Remove an override in the first ruleset edit after Scryfall reports the card legal. If Wizards re-bans an overridden card before that edit, confirm the ban manually and update the snapshot by moving the card to the named list. The drift report flags overrides that Scryfall still reports as banned for this check.
