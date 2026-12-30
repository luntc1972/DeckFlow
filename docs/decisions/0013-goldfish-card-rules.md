# 0013 · Configure selected goldfish actions with local JSON

## Decision

Use strict per-card definitions compiled during profiling and an immutable selection per command. Reuse the existing entry, cast and protection paths. Local overrides replace complete card definitions. Bundled defaults travel with Core.

## Evidence

The existing reading vocabulary covers effects such as draw, life gain and tokens. It cannot express a filtered search with destination and shuffle order, taking the first artifact from the top six, or continuous protection with a charge threshold. Expanding approximate readings would obscure exact coverage. The three pilot cards already have appropriate execution sites.

## Consequences

Authors can add combinations of supported operations without a build. Searches retain the pilot and random streams. Native claims and line matches must be checked as the engine evolves. The small surface excludes most Magic mechanics. Consider finer ownership when a card must keep one native behavior alongside a rule. Introduce new timing machinery only after demonstrating a case the existing hooks cannot represent.

See [the rule guide](../goldfish-card-rules.md) for the supported operations and rollback procedure.
