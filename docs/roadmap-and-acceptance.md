# Roadmap and acceptance gates

Status: proposed pre-build baseline, pending Owner approval. These are requirements and validation targets, not claims that integrations already work. No feature implementation begins until Phase 0 exits. GitHub issues should track work and link this plan; update it through reviewed PRs.

## Phase 0 — Feasibility and risk validation (blocking)

Setup evidence: Rune's GitHub App has authenticated and created planning PR #2 under `rune-qa-hoya515[bot]`. This confirms PR creation only; automated review, event delivery, distinct reviewer/Owner enforcement, and persistent app wiring remain unvalidated. The Owner has deferred ongoing app integration until Corner Office is ready. Use independent manual reviews in the meantime and track remaining P0-05 capability checks; if not yet available, record the manual fallback and explicit exclusion rather than claim completion.

Use an isolated workspace and synthetic fixtures. Do not modify production repositories, record live private transcripts, collect secrets, or run privileged/destructive demonstrations.

| ID | Spike | Required evidence |
|---|---|---|
| P0-01 | Pin Agents Observe; inspect MIT license, API, session/agent schema, event ordering, reconnect and theme registry | Pinned commit/version, integration strategy (adapter/theme vs maintained fork), license preservation plan and reproducible startup instructions |
| P0-02 | Windows-first local development | Clean setup on intended Windows machine; record exact Node, package manager, Bash/Docker or native prerequisites; health check, sample telemetry, clean shutdown, data locations |
| P0-03 | Claude Code capabilities | Synthetic harmless tool call observed, a separate native blocking gate genuinely denies it before execution, allow/reject/timeout documented, session/message/cancel capabilities checked |
| P0-04 | Codex capabilities | Synthetic task and event stream via supported local integration; test native approval/interrupt where exposed, document gaps; hosted ChatGPT is GitHub-only unless authorized direct support is proven |
| P0-05 | GitHub workflow | Test sandbox issue, branch, PR and exact head identity; fetch checks/reviews and demonstrate stale-head rejection; confirm distinct authorized reviewer/owner identity and actual rules or documented manual fallback; record Rune App PR-authorship proof and deferred automated QA wiring |
| P0-06 | Threat model and reliability | Document trust boundaries, credential scopes, untrusted event content, local binding/auth, timeouts, disconnect, stale approvals, command reconciliation, and data retention |
| P0-07 | Architecture decision records | Runtime and packaging choice, provider API/capability contract, persistence strategy, test harness and accepted MVP exclusions |

Exit: Developer submits evidence for each ID, independent QA reproduces/assesses it, critical gaps are resolved or explicitly remove the affected operation from MVP, and Owner approves the exact planning/evidence revision. If direct provider control cannot be proven, ship read-only observation and GitHub work handoffs first; never simulate enforcement or claim success. If separate authenticated GitHub roles cannot be established, keep merge manual and record the limitation. No estimated calendar date overrides the gate.

## MVP workflow milestone

A small synthetic or approved project task can be assigned to Claude; isolated implementation links a GitHub PR. QA independently reviews the exact head, posts actionable findings and verified tests; new heads invalidate earlier QA/owner decisions. Owner stamps approval of the reviewed head, an authorized merge succeeds (manual if automation is not supported), and history archives the verified outcome. Restart during pending review or decision does not lose state.

## Phases 1–8

| Phase | Build scope | Minimum exit evidence |
|---|---|---|
| 1 Foundation | Typed provider contracts, local React shell, control API, SQLite migrations, project settings, event inbox/reconciliation | Fresh install and upgrade tests, synthetic event replay, duplicate/out-of-order events deduplicated, disconnect/reconnect and restart recovery, authorization denial tests |
| 2 Office UI | Desk, in/out trays, employee stations, status, org chart, fleet/run/step evidence | Visual checks on target desktop sizes, keyboard navigation and non-color status cues, high-volume replay with meaningful stale/unknown status, no fake progress |
| 3 Task management | Backlog, assignment/dependency graph, attempts, worktree reservations, handoffs | Dependency cycles rejected, concurrent claims isolated, blocked reasons visible, cancellation/reassignment preserves history, no changes outside approved worktrees |
| 4 Decision engine | Policy evaluation, scoped approval records, durable commands, safe provider interventions | Synthetic allow/deny/expiry/timeout tests, changed target loses approval, offline fail-closed sensitive ops, duplicate stamps idempotent, native policy deny wins, delivery and outcome states verified |
| 5 GitHub + QA | Issue/PR correlation, checks, findings, exact-head review, owner stamp and merge | End-to-end milestone; stale head, self-approval, unresolved findings, duplicate events, failed checks, merge conflicts and permission failures tested; actual merge status reconciled |
| 6 Communications + records | Intercom, alerts, escalation, handbook, filing cabinet, private notes, optional Obsidian handoffs | Ack/failed/unsupported messaging visible, deduped rate-limited alerts, redact exports, amendments preserve decision history, no silent external data sync |
| 7 Multi-project operations | Departments, schedules, dependencies, workload, budgets and usage/quality reports | Project scope isolation, no duplicate scheduled dispatch, timezone and overnight handling, missing usage clearly unknown, caps enforceable only where supported |
| 8 Polish/release | Installer/packaging decision, themes, optional sound, accessibility, performance, support docs | Clean Windows installation, upgrade/backup/restore, offline startup, visual and keyboard checks, measured performance baselines and no open release-blocking issues |

After each phase: record the tested commit and environment, clean build/test commands with results, focused integration probes, known gaps, independent QA disposition and explicit Owner approval. CI should execute deterministic unit, SQLite integration and fixture-based adapter tests without live secrets; on-machine provider smoke tests are separate and authorized. Add security and regression tests at the same time as implementation, not only in Phase 8.

## FCC profile integration track (planned)

The [FCC development routing and independent QA profile](fcc-development-routing.md) adds FCC-01 through FCC-10 acceptance criteria across the existing phases. Treat gateway configuration and fallback attribution as a capability extension: if not validated at Phase 0 exit, explicitly exclude it from enabled capabilities and validate before FCC-specific dispatch. This does not replace Phase 0 stabilization or the Owner's existing phase gates. Phase 1 defines provenance contracts; Phase 2 exposes requested/actual route and freshness; Phase 3 bounds dispatch and worktree concurrency; Phase 4 preserves native permission denials; Phase 5 retains exact-head independent QA; Phases 6–8 cover escalation, attribution/usage and restart. No new live integration is claimed by the plan.

## Workflow and state contracts

- Task: backlog -> ready -> assigned -> in progress -> review -> revision needed / owner decision -> done or cancelled; blocked is tracked with reason. Done means outcome verified, not merely a stamp. A fresh assignment/run has a new ID.
- PR approval: bind repository identity, PR number, head SHA, reviewer identity, findings disposition, required checks and owner decision. Re-fetch at execution, reject if the head or prerequisites changed; use an atomic expected-head merge guard where available. Never take author claims, labels, or PR checkbox edits as sufficient evidence.
- Operation approval: bind provider/session, task, normalized operation fingerprint, scope, policy version, risk, requester and expiry. Different target, stale session, revoked policy or expired request requires fresh evaluation. Low-risk preauthorized operations may proceed only within explicit policy.
- Decision: append-only; record superseding decisions rather than overwrite. Command execution: queued -> dispatched -> acknowledged -> verified, or failed/expired/uncertain/unsupported. A timeout or disconnect is not success; reconcile before retrying. Never retry an uncertain non-idempotent action automatically.
- Emergency stop: pause new dispatch locally, deny pending gated operations, request cancellation only through supported provider control. Already-completed effects cannot be undone merely by cancellation. Owner handles explicit recovery.
- Agent status: active, waiting, blocked, failed, idle, confirmed offline or stale/unknown. Derive from provider evidence/heartbeat and time; no inference of success from silence.

## MVP exclusions and later decisions

Defer fully autonomous cross-provider teams, remote browser/network exposure, mobile control, automated spend enforcement without reliable usage signals, complex 3D office, and Electron/plugin packaging until the core workflow is proven. Choose new provider integrations by capability support and authorized access. Obsidian remains an optional documentation export/sync surface; GitHub is the repository workflow source of truth. The owner approves external storage, unattended scheduling, new permission scopes and any new integration.

## Reference baselines

- Agents Observe inspected at `b3a7238b3913976c10da052f75c73e29ad084c61`: [source](https://github.com/simple10/agents-observe/tree/b3a7238b3913976c10da052f75c73e29ad084c61). Revalidate installed version; current collector's background hook and metadata callbacks are telemetry, not an approval engine.
- [Claude Code hook reference](https://code.claude.com/docs/en/hooks)
- [Codex integration overview](https://developers.openai.com/blog/codex-as-a-platform)
- [Project specification](../corner-office-agent-cockpit-spec.md)
- [Contribution and review protocol](../CONTRIBUTING.md)
