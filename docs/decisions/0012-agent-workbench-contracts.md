# 0012. Host-neutral Agent Workbench contracts

## Context

The Studio Workbench needs a stable surface for run status, deck revisions, proposals, and conversation jobs. The current CLI owns command dispatch and emits envelopes whose projections include anonymous and internal types.

## Decision

Define public contracts in `DeckFlow.Core/Agent/Workbench`. Use the operation catalog as the UI and adapter rule table for caller, mode, pool, nominal charges, and pre-call exhaustion. Bind run state from the envelope and evaluate action availability against the catalog, including the counter snapshot and deadline. A positive acceptance hint allows the UI to offer Apply. The run store still decides whether to accept the preview.

Keep all file paths inside the adapter. Initialization carries the reviewed spec, canonical card identities, initial deck, and budget limits. Draft warnings and owner-setting reminders are siblings of the spec because init rejects unknown spec members. Unresolved initial-deck cards are reported with code `unresolved-cards` and the names in `error.unresolvedCards`. A wrong commander count is reported with code `invalid-deck`.

OperationId is a correlation ID and an in-flight de-duplication key for the UI and adapter. The run store has no knowledge of it. Preview replay uses the change-set hash. If an adapter offers idempotency, it must persist the recorded result by OperationId and return it for a known ID without invoking the command again. After a failed or lost call, reconcile through GetStatusAsync before retrying. A retry may charge under CLI and store rules regardless of OperationId.

The view token carries the preview ID, the preview content hash when available, and the current revision ID shown to the owner. The adapter refuses Accept or Reject if the run no longer matches the token. The run store enforces one decision per proposal under its lock. The view token is not a security boundary. Every implementation that dispatches decisions must check the token before dispatch. An implementation that dispatches nothing only takes it as a parameter.

## Adapter wiring

- Invoke a known CLI executable with typed arguments and no shell. Validate caller, IDs, and operation-specific input at the adapter boundary. Supply a URL as the draft deck argument and inline decklist text through stdin with `--deck -`. Own draft output, init inputs, and authorization files.
- Validate the envelope `schemaVersion` and reject unknown versions. Use `AgentWorkbenchOutcome` for the separate agent-command and draft-tool exit mappings. Preserve post-call status on failures when the CLI opened a run. Sanitize error messages for display and render all supplied text as untrusted.
- After init succeeds, read `agent status` for the new run. Map Analyze comparisons from `data` and finalization from `data.outcome`. Read the actual selected revision after finish. After a failed import, reload status and revision history because the new version may have committed before measurement failed.
- Register the adapters in Studio DI when wiring the Workbench. Report unenforced autonomy accurately until the runner enforces it. Resume an existing conversation by subscribing after the last observed sequence.

## Known wiring gaps

- Run listing has no CLI verb. Enumerate using validated run-root logic and read commander names from the stored catalog blob.
- Revision history and details have no single CLI verb. Compose lineage, deck snapshots, and available evaluations from stored run state.
- `agent status` omits pool mode and knowledge source. Read them from `RunSpec.Pool.Mode` and `RunSpec.Authorization.KnowledgeSource` on the stored run.
- Observation payloads stay opaque JSON. Typed payload records are a wiring-time addition.
- Autonomy enforcement belongs at the runner or adapter boundary and is pending.

## Wiring acceptance tests

- Confirm a stored preview replay reserves no additional Proposal in `AgentCommandTests.Preview_StoredReplay_ReservesNoAdditionalProposal`. Confirm goal-measurement retry can reserve an Observation. If the adapter implements OperationId idempotency, confirm a known ID returns the recorded result without invoking the command again.
- Verify exhaustion behavior per counter and deadline, including finish after exhaustion.
- Verify reconnect and cancellation against an existing conversation job. Reloading must not start a second job.
- Verify finish can select an ancestor while the current revision differs.
- Verify zero external calls when a provider is not authorized. The sealed permissions govern calls after init, and the owner's init may resolve cards at Scryfall and look up categories for the card names at the DeckFlow production API when the owner provides a key.
