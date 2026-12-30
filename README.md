# Corner Office Agent Cockpit

A boss-themed multi-agent manager where **you are the boss** and your agents are employees. Manage them from a corner office with an in-tray, a red-ink stamp, an org chart on the wall, and a window onto the fleet.

## Team & Workflow

```
Me — Project Owner (The Boss)
  └─ Feature decisions, priorities, final merge approval

Claude — Developer
  └─ Implementation, bug fixes, unit tests

ChatGPT — QA Engineer (independent)
  └─ Testing, code review, regression checks

GitHub — The Office
  └─ Issues, branches, PRs, review comments, commits
```

### How work flows through the office

1. **Issue opened** — A job ticket (bug, feature, or task) lands on your desk.
2. **Developer branches** — Claude creates a feature branch from `main` and implements.
3. **PR opened** — The paper lands in your in-tray as a pull request.
4. **QA reviews** — ChatGPT (independent reviewer) tests and reviews the PR, leaves comments.
5. **Developer fixes** — Claude addresses QA feedback, pushes updates.
6. **Owner stamps** — You review QA's sign-off and stamp **APPROVED**, **REJECTED**, or **NEEDS REVISION**.
7. **Merge** — Approved PRs merge to `main`; the branch desk is cleared.

### Labels

| Label | Meaning |
|-------|---------|
| `type: bug` / `type: feature` / `type: task` | What kind of work |
| `status: dev-impl` | In development |
| `status: qa-review` | With QA for independent review |
| `status: owner-approved` | Stamped APPROVED, ready to merge |
| `status: blocked` | Stalled, waiting on decision or fix |
| `priority: p0-critical` / `p1-high` / `p2-medium` / `p3-low` | Urgency |

### Branch protection

`main` requires:
- At least 1 approving review (QA)
- Owner approval before merge
- All conversations resolved
- Dismiss stale reviews on new commits

## Repo contents

- `corner-office-agent-cockpit-spec.md` — Full project spec (office metaphor, decision mechanics, data model, roadmap)

## Resources

- [Agents Observe](https://github.com/simple10/agents-observe) — technical foundation (Claude Code hooks → SQLite → React dashboard)
- [Swarm UI / Agent Cockpit](https://usevibestack.com/blog/ui-for-multi-agent-systems) — design principles
