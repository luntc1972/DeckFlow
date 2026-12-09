# 0010 — Scryfall e2e stub seam

**Date:** 2026-12-08

## Context

Browser legality tests need lookup enabled without live Scryfall. Phase 5 recorded this as a blocker: Playwright `page.route` cannot intercept server-to-Scryfall traffic. The legality resolution described in [ADR 0009](0009-deck-modules-legality-resolution.md) must remain in the tested path, including upstream failure handling. The deliberately separate collection resolution and cache mechanisms in [ADR 0006](0006-scryfall-collection-resolution-divergence.md) remain unchanged.

## Decision

Replace the primary HTTP handler of the named `scryfall-rest` client with `E2eScryfallStubHandler` when the stub is active. The real resolver, ScryfallThrottle and named Polly pipeline continue to run. Embedded JSON fixtures provide deterministic card facts: the handler rejects unsupported methods or paths (R1) and malformed bodies (R2), simulates an outage for sentinel names (R3), returns fixture cards in request order with an empty `not_found` array (R4), and rejects a whole collection containing an unknown name (R5). Rejections are logged 400 responses; see the handler for exact validation and log templates. Tests use real card names but do not depend on the current live banlist.

`DECKFLOW_E2E_SCRYFALL_STUB` activates only for trimmed `1` or case-insensitive `true` in Development. Blank values leave the stub inactive. Any other nonblank value in Development, or any nonblank value outside Development, throws during startup. The Deck Modules page emits `data-deck-modules-scryfall-stub="e2e"` only when active; browser helpers require that attribute and lookup enabled before compiling, and block browser requests to live Scryfall.

Playwright starts a second webServer with lookup enabled and the stub active. Only `chromium-legality-stub` targets it; primary projects retain lookup disabled. Its port is `DECKFLOW_E2E_STUB_PORT` when set, otherwise the primary port plus 10000. The second server uses `--no-build` because Playwright starts servers sequentially and the primary build has already finished; rebuilding would contend with Windows output locks. WSLENV forwards the stub variable to Windows dotnet.exe.

Failure is selected by data, with no runtime toggle or control endpoint. Any trimmed identifier starting with `E2E Outage Sentinel`, case-insensitively, throws HttpRequestException before fixture lookup. RestSharp converts that exception to status 0 with ErrorException and no data. Unlike a 503, status 0 does not match the Polly retry predicate, so this takes one throttled attempt while still setting the resolver outage gate. The browser verifies compile, Download and Copy preserve unverifiable notices and never claim verified legality.

Flag writes use the primary server's existing enabledTools fixture. AdminToolsController.cs:66 reads its process cache, and :129-130 reload only the writer's cache, so writing through the stub could leave the primary stale and cause a fixture restore to write the wrong state. Both servers share feedback.db; the stub only reads and waits for flag convergence. If sharing proves flaky, the authorized fallback is a separate MTG_DATA_DIR under gitignored artifacts on the Windows filesystem, forwarded through WSLENV with `/p`, with flag writes then routed through the stub.

## Consequences

The stub server and its project are included for unfiltered runs (including CI), explicit stub project or legality-stub spec selections, or when `DECKFLOW_E2E_STUB=1` is set. Other filtered runs start only the primary server, so a stub startup failure cannot block unrelated specs.

The seam is compiled into the production assembly, but an enabled stub cannot start outside Development. Every other Scryfall-backed feature on the stub server receives a logged 400 by design.

The singleton resolver's two-minute outage gate makes the stub spec order-dependent: it runs serially, with outage last and retries disabled. Immediate reruns rely on the Findings names already being in the 24-hour positive cache. A cold-cache Findings compile during an existing outage window fails with an explicit instruction to stop the reused stub server or wait two minutes.

The 05-01 summary records successful two-server startup and verification; it does not report feedback.db or shared-log contention requiring isolation. The fallback remains available if later evidence demonstrates contention.

SC4 covers only lookup-on legality specs. Older primary-server specs using Scryfall-backed features, including manabase specs, still reach live Scryfall and remain outside this phase.
