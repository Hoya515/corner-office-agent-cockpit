# Corner Office Agent Cockpit

A boss-themed multi-agent manager where **you are the boss** and your agents are employees. Manage them from a corner office with an in-tray, a red-ink stamp, an org chart on the wall, and a window onto the fleet.

## Team & Workflow

```
Me — Project Owner (The Boss)
  └─ Feature decisions, priorities, final merge approval

Claude — Developer
  └─ Implementation, bug fixes, unit tests

ChatGPT (Rune) — QA Engineer (independent) and planning contributor
  └─ Independent testing, code review, regression checks, architecture review

GitHub — The Office
  └─ Issues, branches, PRs, review comments, commits
```

### How work flows through the office

1. **Issue opened** — A job ticket (bug, feature, or task) lands on your desk.
2. **Developer branches** — After Owner scope approval, Claude creates an isolated branch/worktree from `main` and implements.
3. **PR opened** — The paper lands in your in-tray as a pull request.
4. **QA reviews** — ChatGPT (independent reviewer) tests and reviews the PR, leaves comments.
5. **Developer fixes** — Claude addresses QA feedback, pushes updates.
6. **Owner stamps** — You review QA's sign-off against the exact current head and stamp **APPROVED**, **REJECTED**, or **NEEDS REVISION**. New commits invalidate earlier stamps.
7. **Merge** — Authorized, fully verified PRs merge to `main`; the branch desk is cleared only after confirmation.

### Labels

| Label | Meaning |
|-------|---------|
| `type: bug` / `type: feature` / `type: task` | What kind of work |
| `status: dev-impl` | Initial developer queue / in development; not a scope approval |
| `status: qa-review` | With QA for independent review |
| `status: owner-approved` | Stamped APPROVED, ready to merge |
| `status: blocked` | Stalled, waiting on decision or fix |
| `priority: p0-critical` / `p1-high` / `p2-medium` / `p3-low` | Urgency |

New issue templates retain the initial `status: dev-impl` label for kanban visibility. Move a ticket to `status: qa-review` when submitted for QA, or `status: owner-approved` only after the Owner approves the exact reviewed head. Keep one current status label; use `status: blocked` for stalls. Labels and checkboxes do not grant authority.

### Intended branch protection and merge policy

Verify the actual GitHub configuration in Phase 0. The project policy for `main` requires:
- At least 1 approving review (QA)
- Owner approval before merge
- All conversations resolved
- Dismiss stale reviews on new commits
- Required checks when CI is established; QA and Owner decisions must match the exact current head SHA
- A distinct authenticated reviewer where available; otherwise document the limitation and use an Owner-approved manual workflow. A template checkbox is not enforcement.

## Pre-build status

The architecture and roadmap are **proposed, pending Owner approval and Phase 0 validation**. Agents Observe supplies telemetry, not a complete control engine; validate provider-native approval/interrupt capabilities and Windows setup before feature implementation. Unsupported controls remain disabled. Initial milestone: a real Developer -> independent QA -> Owner stamp -> authorized merge workflow, with evidence preserved.

## Repo contents

- [Project specification](corner-office-agent-cockpit-spec.md) — office metaphor, layered architecture, decisions, data model and roadmap.
- [Roadmap and acceptance gates](docs/roadmap-and-acceptance.md) — Phase 0 spikes, phased QA and end-to-end milestones.
- [Contributors and workflow](CONTRIBUTING.md) — Owner, Claude and ChatGPT (Rune) roles, attribution and exact-head review protocol.

## Resources

- [Agents Observe](https://github.com/simple10/agents-observe) — technical foundation (Claude Code hooks → SQLite → React dashboard)
- [Swarm UI / Agent Cockpit](https://usevibestack.com/blog/ui-for-multi-agent-systems) — design principles
