# FCC development routing and independent QA

Status: proposed Corner Office integration profile, reflecting the Owner-approved local Free Claude Code (FCC) routing setup. This is a planning and acceptance contract, not an implemented integration. Existing Phase 0 stabilization and the Owner's phase gates remain authoritative.

## 1. Model assignment and execution profile

FCC is an inference gateway for Claude Code, not an agent-control API. The Claude tier names below are routing aliases, not claims that the underlying model is an Anthropic model.

| Claude Code tier | Requested FCC model | Effort | Intended use |
| --- | --- | --- | --- |
| Default | Inkling 2 Small | Medium | General development and multi-step implementation |
| Opus | Inkling 2 Small | Medium | Lead implementation, architecture and difficult debugging |
| Fable | Nemotron 3.5 Super | Inherit (medium) | Substantial bounded development or a second developer |
| Sonnet | Nemotron 3.5 Super | Inherit (medium) | Isolated implementation, tests and maintenance |
| Haiku | Nemotron 3.5 Super | Low | Small edits, triage and routine tasks |

Exact FCC model IDs:

- Inkling: `nvidia_nim/thinkingmachines/inkling-2-small`
- Super: `nvidia_nim/nvidia/nemotron-3.5-super-vl-120b-a12b`

The shared, ordered pre-output fallback configuration is Super, then Inkling, both with inherited effort. This is not a per-tier fallback mapping: validate how FCC handles a fallback equal to the primary route, exhausted attempts, and native Anthropic requests before promising behavior. Do not infer the actual model from the requested alias. A fallback is not a second independent review and may consume additional provider usage. These routes share NVIDIA NIM; they do not provide independent provider-outage redundancy.

Local reliability preset: one request per two-second window, at most two concurrent provider requests, three maximum attempts, 180-second HTTP read timeout, 30-second connect and write timeouts. The specific set must be checked in the local FCC dashboard and revalidated after upgrades. These are gateway request settings, not a maximum task duration, guaranteed capacity, or a scheduler retry policy.

OpenAI models are excluded from all Claude/FCC primary, fallback and dispatch routes. Rune (ChatGPT) remains an independent QA and planning contributor through ChatGPT and authorized GitHub handoffs. An existing connected account need not be deleted; it must not be selected by the FCC execution profile. No direct hosted ChatGPT control, background access, or API use is implied.

## 2. Why the profile was selected

Local synthetic long-task experiments were more useful than advertised model rankings. The observed results support the initial assignments, but are not a guarantee of quality or production capacity:

| Model | Python supplied tests | Independent Python probes | C# supplied tests | Independent C# probes |
| --- | --- | --- | --- | --- |
| Inkling 2 Small | 25/25 | 4/5 | 27/27 | 9/10 |
| Nemotron Super | 23/23 | 4/5 | 27/27 | 8/10 |

Both had a historical migration edge case; Super also needed attention to partial rollback and scope discipline. These are synthetic workloads with differing added regressions and limited samples; supplied test totals are not directly comparable between runs. The exact production preset and fallback paths were not benchmarked end-to-end. Other candidates that stalled or had incomplete independent verification remain experimental, not automatic fallbacks. The model identity of any fallback generation must be verified when telemetry allows; otherwise mark it unknown. Rebenchmark on representative, non-sensitive workloads before promoting replacements. Do not treat model capability as authority.

## 3. Office workflow

1. The Owner approves a job ticket, repository/project scope, expected deliverables, cost/usage limits where measurable, and permitted operations.
2. Assign lead implementation to Inkling or a bounded task to Super. A second worker can use another isolated worktree only when the task dependencies and file ownership permit parallel work. Start with at most two concurrent FCC jobs, separate from gateway request concurrency. Never allow simultaneous conflicting writes.
3. Claude Code uses its normal Auto Mode when supported and selected for that session. Native permission denials remain authoritative. Use normal manual approval where Auto Mode cannot evaluate a command; do not bypass, rewrite commands to evade a denial, or globally disable permissions. Prompt-only instructions are not a sandbox. Validate workspace isolation and denied out-of-scope operations separately.
4. Capture requested route, verified actual route when available, fallback reason/index, attempts, state and timestamps. Show a visible fallback or unknown/unverified indicator. Checkpoint work and record local tests; report stalls distinctly from user approval waits or network errors. Do not blindly replay mutations after an uncertain outcome. Reassignment requires an explicit checkpoint, conflict check and newly attributed run under authorized scope.
5. Developer opens a PR with tests, exact head SHA and useful sanitized evidence. Rune independently inspects and tests that exact head from an isolated checkout, then reports findings; developer remediates and new heads require new QA. Rune-authored plans or code require a different independent reviewer. Role, reviewer identity and model route are separate evidence.
6. The Owner alone approves the final merge, subject to the existing project gate and branch-protection rules. An automatic model fallback, passing test suite or AI self-review cannot substitute for independent QA.

## 4. Planned architecture

Extend the existing provider capability boundary rather than introduce an unrestricted controller. An FCC profile describes inference configuration, not authority over Claude Code. Discover local gateway status and configuration read-only only through documented, authorized mechanisms; surface drift and request Owner approval for changes. Do not silently modify the FCC environment, expose its admin endpoint, store credentials, copy private transcripts, or claim unsupported controls. Distinguish configured route from observed route, request from task, telemetry freshness from actual progress, and reported cost/usage from unknown.

At the typed-contract phase, attach optional route provenance to a session/run and correlated attempt records: requested tier/model, observed provider/model (nullable), evidence source/verification, fallback index/reason, attempt identifier, event time and freshness. Stable task/run identifiers must not be replaced by provider-specific session IDs. Unknown provenance stays unknown. Use redacted configuration summaries and synthetic fixtures; do not persist API keys, auth tokens, local private paths or raw private prompt content in the Office database or public repository.

Planned UI: desk assignment selects an approved profile; org chart retains employee roles independent of models; agent cards show intended and verified actual routes, last progress and approval/fallback/stale indicators; in-tray holds scope exceptions, denied/stalled requests and model drift. A fallback changes execution attribution, not employee authority. Unsupported provider operations remain disabled even if telemetry exists.

## 5. Acceptance extension

Implement through the existing phased roadmap. If local FCC capability has not been validated during Phase 0, record the FCC control/telemetry extension as explicitly excluded from that exit and validate it before enabling FCC-specific dispatch or reporting. Do not reopen unrelated verified Phase 0 work solely for this document. Owner approval and independent review remain required.

| ID | Phase | Acceptance evidence |
| --- | --- | --- |
| FCC-01 | 0 extension / 1 | Redacted read-only preset discovery validates expected routes and reports drift; faults do not leak credentials or mark unknown values verified. |
| FCC-02 | 0 extension / 1 | Synthetic pre-output failure tests show ordered fallback, behavior when primary equals fallback, exhausted attempts, and accurate route attribution; unavailable evidence yields unknown. |
| FCC-03 | 1 / 3 | Primary, fallback and explicit dispatch routes reject OpenAI for this profile; Rune QA remains separate. Unsupported control capabilities default to unavailable. |
| FCC-04 | 2 / 6 | Agent-card and in-tray fixtures distinguish requested/observed route, stale telemetry, approval wait, stalled request and fallback with accessible labels. |
| FCC-05 | 3 | Two concurrent isolated worktrees complete bounded tasks; third job waits; conflicting tasks serialize; job and provider request limits are distinct. |
| FCC-06 | 4 | Native permission denial and project scope denial prevent out-of-scope operations; Auto Mode does not expand privileges. Manual approval is explicit and auditable. |
| FCC-07 | 3 / 6 | Timeouts, rate limits, uncertain mutations and worker restart preserve checkpoints, avoid duplicate side effects and require authorized reassignment when necessary. |
| FCC-08 | 5 | Developer PR handoff records exact head; independent QA findings bind to that head; changed heads and author self-review cannot grant merge eligibility. Owner stamp required. |
| FCC-09 | 7 | Synthetic usage, actual-route quality and latency evidence are attributed correctly; unknown costs/telemetry are visibly unknown. No unsupported leaderboard or automatic promotion. |
| FCC-10 | 8 | Clean restart preserves assignments, attribution, pending approvals and run state; secrets remain excluded; rollback and manual handoff are documented and exercised. |

The profile is ready for operational implementation only after the relevant capability tests pass and the Owner approves scope. No adapter, direct agent control, provider credentials or production settings mutation is introduced by this planning change.
