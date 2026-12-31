# Security

## Scope

Corner Office Agent Cockpit is a local boss-themed multi-agent manager. The Office
Control Engine runs on `http://127.0.0.1:5173` only and is never exposed to the
network. Agents observe telemetry (read-only); observation is explicitly **not**
control. Control commands flow through a durable, claim-fenced queue and require
boss stamp decisions before dispatch.

## Trust boundaries

| Boundary | Trust model |
|---|---|
| Office SQLite database | Local, single writer; separate from the Agents Observe `observe.db` |
| Event store | Events are untrusted telemetry; never treated as executable control instructions |
| Provider adapters | Honest capability reporting; unsupported operations disabled with an explanation |
| Control API | Localhost-only, CSRF-protected, local operator bearer authorization (launch secret) |
| Cross-session identity | Session → employee → project relationships enforced fail-closed |

## Design principles

- **Fail closed.** Unknown sessions, mismatched employee/project attribution, missing
  grants, and ambiguous revisions are rejected rather than guessed.
- **No fake success.** Command execution uses typed states
  `queued → claimed → dispatched → acknowledged → verified`, or
  `failed / expired / uncertain / unsupported`. Only `verified` is terminal success;
  `dispatched` and `acknowledged` are never reported as success. Uncertain
  non-idempotent claims are never auto-retried.
- **Immutable, append-only audit.** Approvals are stamped against a target revision
  fingerprint; decisions are recorded separately from dispatch and verified outcome.
- **Atomic, recoverable schema.** Versioned transactional migrations with
  `schema_migrations` tracking; each migration applies in its own transaction.
- **Claim-token fencing.** Command completion requires the current claim token, so a
  stale worker cannot complete a newer claim. Non-idempotent expired claims become
  `uncertain` and require operator review.

## Key enforcement points

- **EventStore.AppendAsync** validates that an event's `employee_id` and `project_id`
  match the session's authoritative records, rejecting cross-project attribution.
  Cursor allocation runs inside a transaction with a `UNIQUE(session_id, cursor)`
  guard so concurrent appends cannot share a cursor; a retry loop handles contention.
- **PermissionPolicy** uses an explicit action allowlist, requires grant verification
  through `IGrantStore` (synchronously denies when a grant store is configured),
  restricts Specialist to recognized domain actions, and fails closed on missing
  grants/principal/store.
- **ApprovalStore** tracks server-assigned revision sequences; conflicting fingerprints invalidate authority. IsStaleAsync fails closed on unknown or ambiguous targets. Trusted reconciliation is not yet implemented.
- **CommandQueue** completes only with a matching claim token; `ReconcileStaleClaimsAsync`
  resets only idempotent claims and transitions non-idempotent ones to `uncertain`.
- **Scheduler** canonicalizes worktree paths before comparison and reserves them
  atomically via a `UNIQUE(worktree_path)` index where `released_at IS NULL`.

## Reporting

Security concerns should be raised through the repository's issue tracker or directly
with the project Owner. Do not disclose potential vulnerabilities in public comments
until they have been triaged.

## Limitations

- Local operator bearer authorization requires a launch secret. Persistent per-install provisioning and distinct user identities remain unimplemented; do not expose beyond loopback.
- `start_resume`, `gate`, `cancel`, `message`, and `acknowledge` are not yet
  implemented against provider-native control surfaces; they are reported unsupported.
- No `IGrantStore` implementation is wired to parse project policy text; the
  registered `ProjectPolicyGrantStore` fails closed (returns false for all grants)
  until the policy text format is versioned and parsed. `PermissionPolicy.EvaluateAsync`
  therefore denies all grant-aware requests.

## Phase 0 evidence status

| Evidence item | Status | Notes |
|---|---|---|
| P0-01 Agents Observe pinned | Not started | Adapter reads telemetry only; no integration with live observe.db |
| P0-02 Windows-first local dev | Partial | Build/test and isolated authenticated API smoke verified on Windows SDK 9.0.321; packaging and live telemetry unverified |
| P0-03 Claude Code capabilities | Partial | ClaudeCodeAdapter reports capabilities honestly; start/resume unsupported |
| P0-04 Codex capabilities | Not started | No Codex integration in this tree |
| P0-05 GitHub workflow | Partial | CI workflow added; PR #4 open for QA/Owner review |
| P0-06 Threat model and reliability | Partial | SECURITY.md documents trust boundaries and design principles |
| P0-07 Architecture decision records | Partial | Stack selection documented; no formal ADRs |

See [local engine validation](docs/local-engine-validation.md) for the startup contract, verified local smoke evidence, and remaining capability exclusions.
