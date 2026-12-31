# Corner Office Agent Cockpit — Full Spec

**Vision:** A multi-agent manager that makes you *feel like the boss in a corner office*, not a SOC analyst staring at a gray dashboard. Your agents are employees; you manage them from a big desk with an in-tray, a red-ink stamp, an org chart on the wall, and a window onto the fleet.

**Technical foundation:** Build on **[Agents Observe](https://github.com/simple10/agents-observe)** (Claude Code hooks → SQLite API server → React dashboard) as the event capture layer, then wrap it in the corner-office frontend. Reuse its available Claude Code/Codex telemetry. Observation is not control: authorized intervention and reliable delivery need separate provider adapters and a control engine.

---

## 1. The Office Metaphor (UI Layout)

The screen is one continuous office scene, not a grid of widgets.

### Your Desk (center stage)
Your personal command surface, always visible.

| Element | Purpose |
|---------|---------|
| **Nameplate** | Your name + title ("The Boss"). Personal, editable. |
| **In-Tray** | A stack of papers = items awaiting *your* decision. Each paper: agent name, task one-liner, risk and evidence flag, time waiting. Click a paper to open it for review. |
| **Red Ink Stamp** | The star interaction. Three physical stamps: **APPROVED**, **REJECTED**, **NEEDS REVISION**. Review the exact target and evidence → confirm stamp → persist decision → show delivery/verification status; only file completed work after the intended action succeeds. Animation and optional sound acknowledge the recorded decision, not an unconfirmed execution. |
| **Out-Tray** | Completed, signed-off work. Searchable history of what you've approved. |
| **Phone** | Escalations & urgent alerts. Blinking light = something needs you *now* (stuck agent, error loop, runaway cost). |
| **Intercom / Buzzer** | Quick direct message to one agent, or broadcast to the whole team. |
| **Notepad** | Your private scratchpad / reminders to self. |

### The Office Floor (around your desk)
Each employee gets a **cubicle / desk station** arranged around your desk. A department represents a project; employees may hold assignments across departments. A desk summarizes a persistent employee and their active sessions, not a transient process.

| Element | Purpose |
|---------|---------|
| **Agent desk** | Name + title/role (Intern, Associate, Senior, Specialist, Team Lead). |
| **Status light** | Green = busy working; Yellow = waiting on you; Red = stuck/error; Blue = idle/on break; Gray = offline or unknown (explicitly distinguish confirmed offline from stale/disconnected telemetry). |
| **Current task** | One-line task description above the desk. |
| **Progress** | A real task checklist (done/in-progress/blocked) — *no fake percentage bars*. |
| **Call button** | Buzz that agent's intercom. |

### The Org Chart (on the wall)
A hierarchy view behind your desk showing who reports to whom. You at the top. Team leads mid-level. Interns at the bottom. Click any node to jump to that agent's desk.

### The Corner Window (background / perimeter)
The view outside your office = fleet health, told as **weather**:
- **Sunny** = all agents green, nothing stuck
- **Cloudy** = a few yellow (waiting on you)
- **Stormy** = red agents, errors, escalations
- **Night** = everyone confirmed offline / after hours
- **Fog** = telemetry stale or unavailable; never imply that silence means healthy

### The Filing Cabinet (sidebar / drawer)
Team memory: approved work history, past decisions, reusable templates, agent performance notes. Filed decisions are append-only; corrections are linked amendments. Retention/purge of sensitive artifacts is explicitly controlled, with audit metadata preserved.

---

## 2. Agent Hierarchy & Roles

You're the Boss. Agents are employees with clear roles:

| Role | What they can do | What needs your stamp |
|------|-----------------|----------------------|
| **Intern** | Approved read-only tools within assigned scope | Any attempted mutation or additional capability requires explicit authorization and provider support |
| **Associate** | Policy-allowed edits/tests within assigned non-critical paths | Writes or commands outside preauthorized scope, exports, sensitive actions |
| **Senior** | Policy-allowed autonomous work within project boundaries | Deploys, destructive commands, permission changes and sensitive cross-session actions |
| **Specialist** | One domain (OCR, export, camera, import) | Anything outside their domain |
| **Team Lead** | Supervises and delegates to existing approved employees | Structural changes or spawning new agents beyond explicit limits |

These are proposed presets, not runtime guarantees; all effective rights are the intersection of project policy and actual provider permissions. No role may override a native denial.

Each agent has:
- Name, title/role, avatar (subtle — avoid cute anthropomorphism per Swarm UI anti-patterns)
- Permissions level
- Current status + task
- Performance / decision history (verified outcomes, review rounds, regressions, and time; not raw approval rate)
- "Hired on" date

---

## 3. Boss Decision Mechanics (the fun part)

This is what separates a cockpit from a dashboard. You don't *watch* agents; you *decide* on them.

### A. Stamp Decisions (in-tray)
When an agent finishes a task or reaches a gate, a paper lands in your in-tray. You:
- **APPROVED** → authorize only the scoped action; dispatch if supported and file only on verified completion
- **REJECTED** → deny the specific operation or return the work with a note (typed into a "marginalia" box)
- **NEEDS REVISION** → agent must redo specific parts; you mark which

Each stamp records actor, UTC timestamp, comment, target type, immutable target revision/operation fingerprint, and outcome. A task/PR sign-off is not a tool-call authorization. A newer revision invalidates stale approvals; history remains immutable. A failed delivery remains actionable, not marked complete.

### B. Veto a Single Step (intervention)
Block a pending tool call before execution using a verified provider gate. For already running work, request cancellation only when supported; a cancellation request is not a guaranteed stop or rollback. Unsupported actions are disabled.

### C. Mid-Run Correction
Send a correction through an authenticated, supported provider adapter or queue it for a safe handoff. Distinguish queued, delivered, acknowledged, failed and unsupported states.

### D. Promote / Fire
- **Promote:** request an explicit, owner-approved policy change within the provider's enforceable capabilities. A title alone changes no authority.
- **Fire:** archive the employee identity after explicit confirmation; revoke new assignments, request supported cancellation, and reassign or cancel outstanding tasks. Preserve audit history and do not silently delete provider sessions or data.

### E. Reassign
Reassign at a safe checkpoint or after the previous run is reconciled; preserve the original handoff, worktree, attempt and audit trail. Avoid concurrent ownership of the same mutable workspace.

### F. Call / Meeting
- **Intercom:** direct message to one agent.
- **Team meeting:** broadcast to all agents at once.

### G. Approval Batching
Batch related, individually enumerated approvals only when policy and risk permit. Recheck every scope and revision at execution; never batch sensitive/destructive operations into an open-ended grant.

---

## 4. Product scope and technical architecture

### Department and project management

Every department maps to a project and may link a canonical GitHub repository, working root, roadmap, policies, budget, documentation, and assigned employees. Project selection scopes tasks, agent events, permissions and credentials.

Add an assignment board (priority, dependencies, blocked reasons), office calendar (scheduled and recurring tasks), project briefcases (requirements, diff, test/QA artifacts and handoff), employee handbook (versioned policies), accounting (measured usage and clearly labeled estimates), performance reports (verified outcomes, not approval quotas), and emergency controls (pause dispatch; cancel/deny only supported operations). Local notepad and filing cabinet remain available without external integrations. Obsidian sync is optional, explicit, and never a source of authority.

### Layered architecture

```
Corner Office UI (React / TypeScript)
    |
Office Control Engine (local application service)
    |-- task and dependency scheduler
    |-- permission policy + immutable approval records
    |-- durable command queue, outcome reconciliation, audit log
    |-- project and GitHub integration
    |-- Office SQLite database (separate ownership from observe.db)
    |
Provider adapters (Claude Code, Codex, GitHub, future providers)
    |-- Agents Observe (telemetry only)
    |-- provider-native control interfaces
    |-- GitHub repository workflow
```

Use supported REST/WebSocket contracts to read telemetry; do not write directly to upstream SQLite. Pin the upstream version/commit and preserve its MIT license and copyright when copying or distributing code. Investigate the existing dashboard-theme registry as a reusable UI surface rather than assuming a fork is required. Favor a local browser deployment first; assess Electron/plugin packaging after the core is proven.

### Provider capabilities

Adapters must expose observed capabilities and version, identity, health, available operations, and safe failure semantics. Supported candidates:
- **Claude Code:** telemetry via Agents Observe; synchronous provider-native approval gates and lifecycle operations require validation.
- **Codex:** telemetry support exists upstream; a documented local app-server/SDK integration is a candidate for control, subject to validation.
- **Hosted ChatGPT / remote agents:** GitHub-based handoffs until an authorized, supported control integration is proven. Do not claim local process control of hosted sessions.
- **GitHub:** project/issue/PR/check/review evidence and authorized mutations; never infer authority from an agent display name.

For each adapter, validate start/resume, observe, gate, cancel, message, and acknowledgement separately. An unsupported capability stays disabled (with an explanation). A provider's native permission restrictions are always authoritative and cannot be broadened by a cockpit stamp.

### FCC development execution profile

The [FCC development routing and independent QA profile](docs/fcc-development-routing.md) defines an approved local inference routing preset (Inkling lead, Nemotron Super bounded tasks), not a new source of agent authority. Model selection, verified actual model, fallback provenance, task/attempt state and telemetry freshness are separate from employee role and provider control capabilities. Unknown actual routes must remain unknown; no OpenAI route is allowed for this FCC profile. Rune operates independently through ChatGPT and authorized GitHub handoffs. Read-only configuration discovery, drift reporting, bounded parallelism and native permission enforcement are gated by capability validation. Do not silently change FCC settings, grant new permissions or claim unverified controls.

### Identity, execution and safety

Use stable employee IDs (role + provider bindings) separate from execution session IDs, project IDs, and task/run IDs. Link GitHub work by repository identity, issue/PR number and exact head SHA. Isolate assignments in worktrees; detect conflicting branch/worktree ownership and require explicit resolution. Keep agent-generated text and tool payloads untrusted; never treat them as executable control instructions.

Use localhost-only binding by default, per-install authorization for control endpoints, origin/CSRF protection, least-privilege credentials, local secret storage, and redaction of logs/exports. Keep project/transcript data local by default. A disconnected, expired, ambiguous, or stale high-risk approval must fail closed; monitoring can degrade to read-only. Never bypass provider sandbox or permission settings.

Use persistent event cursors, deduplicate/reconcile out-of-order events, distinguish unknown/stale from offline, and recover after sleep/restart. Commands use unique IDs, expirations and preconditions; retry only safely idempotent operations, reconcile uncertain outcomes before reissuing. Record the decision separately from dispatch, acknowledgement and verified outcome.

A full security, workflow and failure-case contract is in [Roadmap and acceptance gates](docs/roadmap-and-acceptance.md).

## 5. Data model

Logical entities (schema, indexes, constraints and migrations are Phase 1 design deliverables):

| Entity | Key responsibility |
|---|---|
| Projects | Repository identity, working root, policies and configuration |
| Providers | Type, version, capability set, health and credential reference (no secrets) |
| Employees | Persistent identity, name, role, parent, policy, provider bindings |
| Sessions | Provider session identity, employee/project/run links, freshness and state |
| Desks | Employee layout and display preferences |
| Tasks | Requirements, acceptance criteria, assignment, lifecycle, project and issue link |
| Task dependencies | Directed dependency graph; reject cycles |
| Runs | Task attempts, session/worktree/branch/commit links; optional requested and observed route provenance, verification, fallback reason and correlated attempt identifiers |
| Events | Normalized telemetry with source event ID, cursor and observed timestamps |
| Approval requests | Specific action or PR head, risk, scope, expiry, state and evidence |
| Decisions | Append-only actor, target fingerprint, decision, comment, time |
| Commands | Unique operation ID, preconditions, delivery, acknowledgement and reconciliation |
| QA reviews | Independent reviewer identity, exact head SHA, findings and verification evidence |
| Artifacts | References to diffs, reports and test evidence with access policy |
| Permission policies | Versioned capability, project/path/scope and risk constraints |
| Escalations | Severity, reason, affected task/session, acknowledgement |
| Messages | Sender/recipient and delivery/acknowledgement state |
| Usage records | Measured tokens/resource usage, source, time and estimated cost when available |

Derive status lights, weather, progress and reports from validated state and events; do not use a visual status as a permission decision. Keep migration versioning, foreign keys, transactions, uniqueness constraints, UTC timestamps, backup/restore checks and an append-only audit trail.

## 6. Implementation roadmap

The original week-based estimate is replaced by milestone gates. No arbitrary calendar deadline authorizes a phase transition.

| Phase | Scope |
|---|---|
| 0 | Validate upstream, Windows setup, GitHub, provider capabilities and genuine approval enforcement |
| 1 | Local foundation, provider contracts, projects, storage, recoverable telemetry |
| 2 | Office UI, agent desks and fleet/run/step evidence |
| 3 | Tasks, dependencies, worktrees and handoff state |
| 4 | Persistent decisions, safe approvals, policy engine and supported interventions |
| 5 | GitHub lifecycle, independent exact-head QA and owner-stamped merge |
| 6 | Messaging, escalations, filing cabinet, handbook and optional documentation sync |
| 7 | Multi-project operations, scheduling, workload and resource reporting |
| 8 | Accessibility, sound/animation polish, packaging and release verification |

See [Roadmap and acceptance gates](docs/roadmap-and-acceptance.md) for dependencies, stop conditions, and testable definitions of done. The initial end-to-end product milestone is a small assigned task implemented by Claude, independently reviewed by ChatGPT/Codex, owner-approved against the exact SHA, merged through authorized GitHub controls, and archived with evidence.

## 7. What Makes It "Fun" (Design Principles)

From the Swarm UI research, the anti-patterns to **avoid**:
- ❌ "Fancier chat log" dashboards
- ❌ Over-animation (constant motion degrades anomaly-spotting)
- ❌ Fake progress bars for unknown-length processes
- ❌ Cute names/avatars that make failures harder to reason about
- ❌ Hiding cost/token usage

The **boss** principles to **embrace**:
- ✅ Decide, don't just monitor — the core loop is *stamp → act*
- ✅ Three altitudes of observability (fleet → run → step) via the window → desk → cubicle
- ✅ Gate approvals on reversibility + blast radius, not importance
- ✅ Treat it like an inbox you're pulled back to (Linear-style), not a screen you stare at
- ✅ Show evidence (actual tool calls / file edits), not confidence scores

---

## 8. Immediate next steps

1. Owner reviews and approves the revised plan and Phase 0 gate.
2. Developer performs the isolated Phase 0 validation spikes (no production data or privileged destructive tests).
3. QA independently verifies evidence against the exact pinned revisions and documents supported capabilities, limitations and risks.
4. Owner approves the Phase 0 exit before implementation begins.
5. Work proceeds in scoped branches/PRs using [CONTRIBUTING.md](CONTRIBUTING.md).

---

**Sources:**
- Agents Observe (technical foundation): https://github.com/simple10/agents-observe
- Swarm UI / Agent Cockpit design principles: https://usevibestack.com/blog/ui-for-multi-agent-systems
- Claude Code agent-view / parallel agents docs: https://code.claude.com/docs/en/agent-view and https://code.claude.com/docs/en/agents
- Nimbalyst (open-source agent manager): https://nimbalyst.com/
- AgentsRoom (desktop + mobile agent dashboard): https://agentsroom.dev/multi-agent-dashboard
- AGENTRA visual inspiration: https://dribbble.com/shots/27981859-AGENTRA-AI-Agent-Operations-Dashboard-UI-UX-Design-Motion
- AgentOS design system: https://www.figma.com/community/file/1668287900487266061/agentos-ai-agent-dashboard-design-system
