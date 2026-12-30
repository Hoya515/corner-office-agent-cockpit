# Corner Office Agent Cockpit

A boss-themed multi-agent manager: you are "the boss in a corner office" and agents are employees, organized around an office metaphor (in-tray, red-ink stamp, org chart, cubicle window, filing cabinet). Builds on **[Agents Observe](https://github.com/simple10/agents-observe)** (Claude Code hooks → SQLite API server → React dashboard) as the event-capture layer, wrapped in a corner-office frontend.

Source of record: https://github.com/Hoya515/corner-office-agent-cockpit

## Office metaphor (UI)

- **Your Desk** — editable nameplate ("The Boss"), in-tray of papers awaiting your decision (agent, one-line task, risk/evidence flag, time waiting), red-ink stamps (**APPROVED / REJECTED / NEEDS REVISION**), searchable out-tray history, blinking phone light for urgent needs, intercom/buzzer, private notepad.
- **Office Floor** — persistent employee desks by department/project with name, role, status light (green busy / yellow waiting on you / red stuck / blue idle / gray offline), current task, real checklist, call button.
- **Org Chart** — hierarchy on the wall with you at the top; click a node to jump to an agent's desk.
- **Corner Window** — fleet health as weather: sunny, cloudy, stormy, night, fog (stale telemetry never implies healthy).
- **Filing Cabinet** — append-only team memory of approved work, decisions, templates, performance notes.

## Agent roles

Presets (effective rights = project policy ∩ actual provider permissions; no role overrides a native denial): Intern, Associate, Senior, Specialist, Team Lead.

## Boss decision mechanics

Stamp decisions (immutable records: actor, UTC timestamp, comment, target, revision fingerprint, outcome), veto of pending calls, mid-run corrections, promote/fire, reassign, intercom/meeting, and scoped approval batching.

## Architecture

Corner Office UI (React/TypeScript) → Office Control Engine (scheduler, permission policy, immutable approval records, durable command queue, outcome reconciliation, audit log, project/GitHub integration, Office SQLite separate from observe.db) → Provider adapters (Agents Observe telemetry, provider-native control, GitHub).

## Roadmap

Milestone-gated phases (no calendar deadlines): Phase 0 validation → Phase 1 local foundation → Phase 2 office UI → Phase 3 tasks/worktrees → Phase 4 decisions/approvals → Phase 5 GitHub lifecycle → Phase 6 messaging/filing cabinet → Phase 7 multi-project → Phase 8 packaging/release.

## Contributing

Workflow per CONTRIBUTING.md: open an issue → obtain scope approval → create a scoped branch from verified main → implement + tests → open a PR → independent QA (exact-head SHA check) → Owner decision (APPROVED / REJECTED / NEEDS REVISION) → authorized merge at the current head.

See `corner-office-agent-cockpit-spec.md` and `docs/` for the full specification and acceptance criteria.
